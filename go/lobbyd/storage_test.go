package main

import (
	"fmt"
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/proto/l2c"
	"fs1/serr"
	"testing"
)

// reloadFromDb forces the session store to be rebuilt from the DB. The server
// caches each account's FStore in an in-memory store cache (session.gCache), so a
// plain re-login returns the cached store, not freshly-seeded DB rows. Logging out
// flushes the store to the cache; RemoveCache evicts it; the next login then loads
// from DB. Used after any direct DB seed/UPDATE so the new state is observed.
func reloadFromDb(t *testing.T, k *kaiju.FKaiju) *kaiju.FKaiju {
	t.Helper()
	acc := k.AccountId()
	k.Logout()
	session.RemoveCache(acc)
	// prepareDevCloneToPlay re-logs the SAME dev account, so the returned kaiju
	// shares accountId/userId with the original — a caller's deferred
	// removeKaijuFromDb(originalK) still deletes the same rows (no leak).
	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("reloadFromDb re-login failed: %v"), err)
	}
	return k2
}

// ---------------------------------------------------------------------------
// Shared helpers (storage test fixtures)
// ---------------------------------------------------------------------------

// findStorageFacilityRow returns the CMS storage facility row (FacilityType ==
// Storage). Derived at runtime so the suite tracks CMS, never a hardcoded No.
func findStorageFacilityRow(t *testing.T) *cms.FFacilityRow {
	t.Helper()
	for _, row := range cms.FacilityArr {
		if row.FacilityType == cms.FacilityTypeStorage {
			return row
		}
	}
	t.Skip("no storage-typed facility in CMS")
	return nil
}

// maxStorageLevel returns the highest StorageLevel row No present in CMS.
func maxStorageLevel(t *testing.T) int32 {
	t.Helper()
	var maxLv int32
	for no := range cms.StorageLevel {
		if int32(no) > maxLv {
			maxLv = int32(no)
		}
	}
	if maxLv == 0 {
		t.Skip("no StorageLevel rows in CMS")
	}
	return maxLv
}

// seedItemRow INSERTs one stack item row directly into the items table for the
// given user, bypassing the API capacity gate. Used to set up over-capacity /
// pre-seeded Goods state that the buy/levelUp/grandfathered tests need: with no
// placed storage, capacity is 0, so cheat-granting Goods would itself be blocked
// (CodeStorageCapacityExceeded). A direct INSERT followed by a fresh login (load
// path does not validate) reproduces a loaded over-capacity / pre-stocked state.
func seedItemRow(t *testing.T, userId cms.FUserId, itemNo cms.FItemNo, amount int64) {
	t.Helper()
	// UPSERT by item_no, NOT a blind INSERT. A stackable item has exactly ONE row per
	// item_no in production (the grant pipeline coalesces into a single item_id), so seeding
	// an item the user ALREADY holds — e.g. a storage build material that ReqFacilityBuy just
	// consumed to amount 0, or a default item — must ADD onto that row, not create a SECOND
	// row with a fresh item_id. Two rows sharing an item_no make the inventory load
	// (`SELECT ... ORDER BY item_no`, with MapByItemNo overwrite) tie-order dependent, since
	// ORDER BY item_no does not disambiguate the duplicates — an intermittent
	// "loaded the wrong (e.g. amount-0) row" flake (TestCapacity_Grandfathered: "got 0").
	// CLIENT_FOUND_ROWS makes the UPDATE report MATCHED rows, so a 0-amount existing row still
	// returns affected=1 and accumulates; only a genuinely-absent item_no falls through to INSERT.
	affected, err := wdb.GetDbe().Modify(
		`UPDATE items SET amount = amount + ? WHERE user_id = ? AND item_no = ?`,
		amount, userId, itemNo,
	)
	if err != nil {
		t.Fatalf(color.Red("seedItemRow(no=%d amount=%d) update failed: %v"), itemNo, amount, err)
	}
	if affected == 0 {
		itemId := witem.GenId()
		if _, err := wdb.GetDbe().Modify(
			`INSERT INTO items(user_id, item_id, item_no, amount, lv, opt)
			 VALUES (?, ?, ?, ?, 0, '{}')`,
			userId, itemId, itemNo, amount,
		); err != nil {
			t.Fatalf(color.Red("seedItemRow(no=%d amount=%d) insert failed: %v"), itemNo, amount, err)
		}
	}
}

// buyStorage seeds the storage facility's material items via direct DB insert,
// re-logs the account so the seeded materials load, then buys the storage. It
// returns the (reloaded) kaiju and the bought storage facility id.
//
// Materials must be seeded by DB insert (not cheat) because some storage
// materials are Goods-typed; cheat-granting Goods with no placed storage is
// blocked by the capacity gate (capacity 0). The load path does not validate, so
// the seeded materials survive the re-login as a grandfathered loaded state.
func buyStorage(t *testing.T, k *kaiju.FKaiju) (*kaiju.FKaiju, cms.FFacilityId) {
	t.Helper()
	storageRow := findStorageFacilityRow(t)

	for i, matItemNo := range storageRow.MaterialItemNos {
		amount := int64(1)
		if i < len(storageRow.MaterialItemAmounts) {
			amount = int64(storageRow.MaterialItemAmounts[i])
		}
		if amount <= 0 {
			continue
		}
		seedItemRow(t, k.UserId(), matItemNo, amount)
	}

	// Reload so the seeded material rows are loaded into the session inventory.
	k2 := reloadFromDb(t, k)

	k2.ReqFacilityBuy(storageRow.No)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/buy storage failed: %v"), k2.GetLastErr())
	}
	buyPacket := k2.LastL2cPacket().(*l2c.FFacilityBuy)
	return k2, buyPacket.Facility.Id
}

// buyNonStorageFacility buys any non-storage facility (materials seeded via DB +
// reload to sidestep the capacity gate regardless of material type), returning
// the reloaded kaiju and the new facility id. Skips if CMS has no buyable
// non-storage facility.
func buyNonStorageFacility(t *testing.T, k *kaiju.FKaiju) (*kaiju.FKaiju, cms.FFacilityId) {
	t.Helper()
	var target *cms.FFacilityRow
	for _, row := range cms.FacilityArr {
		if row.ItemNoRow == nil || row.FacilityType == cms.FacilityTypeStorage {
			continue
		}
		target = row
		break
	}
	if target == nil {
		t.Skip("no buyable non-storage facility in CMS")
	}

	for i, matItemNo := range target.MaterialItemNos {
		amount := int64(1)
		if i < len(target.MaterialItemAmounts) {
			amount = int64(target.MaterialItemAmounts[i])
		}
		if amount <= 0 {
			continue
		}
		seedItemRow(t, k.UserId(), matItemNo, amount)
	}

	k2 := reloadFromDb(t, k)
	k2.ReqFacilityBuy(target.No)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/buy non-storage (no=%d) failed: %v"), target.No, k2.GetLastErr())
	}
	buyPacket := k2.LastL2cPacket().(*l2c.FFacilityBuy)
	return k2, buyPacket.Facility.Id
}

// placeFacility places an Inventory facility onto a tile via /facility/move
// (there is no separate /facility/place route — placement is an Inventory ->
// Placed move).
func placeFacility(t *testing.T, k *kaiju.FKaiju, facilityId cms.FFacilityId, posX, posY int32) {
	t.Helper()
	k.ReqFacilityMove(facilityId, posX, posY, 0)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/move (place) failed: %v"), k.GetLastErr())
	}
}

// ---------------------------------------------------------------------------
// AC1 — second storage buy rejected
// ---------------------------------------------------------------------------

func TestStorageSecondBuyRejected(t *testing.T) {
	// AC1: the generic Item.MaxAmount path must reject the second storage buy.
	// cms.CanIncItemAmount enforces owned+amount > maxAmount (strict cap) — a
	// MaxAmount=1 facility cannot go 1 -> 2 in a single buy.

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	storageRow := findStorageFacilityRow(t)
	k, _ = buyStorage(t, k)

	countAfterFirst := len(k.GetFacility().MapByFacilityNo[storageRow.No])
	if countAfterFirst != 1 {
		t.Fatalf(color.Red("expected 1 storage after first buy, got %d"), countAfterFirst)
	}

	// Seed materials again and buy a SECOND time — must be rejected by the max
	// amount (MaxAmount == 1) check with CodeItemLimitExceeded.
	for i, matItemNo := range storageRow.MaterialItemNos {
		amount := int64(1)
		if i < len(storageRow.MaterialItemAmounts) {
			amount = int64(storageRow.MaterialItemAmounts[i])
		}
		if amount <= 0 {
			continue
		}
		seedItemRow(t, k.UserId(), matItemNo, amount)
	}
	k = reloadFromDb(t, k)

	k.ReqFacilityBuy(storageRow.No)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("expected second storage buy to be rejected"))
	}
	if k.GetLastSerr() != serr.CodeItemLimitExceeded {
		t.Fatalf(color.Red("expected CodeItemLimitExceeded, got %v"), k.GetLastSerr())
	}

	// Storage facility count must stay at 1.
	count := len(k.GetFacility().MapByFacilityNo[storageRow.No])
	if count != 1 {
		t.Fatalf(color.Red("storage count should remain 1 after rejected buy, got %d"), count)
	}
}

// ---------------------------------------------------------------------------
// AC3 — buy inits opt {"level":1} in DB row AND in response
// ---------------------------------------------------------------------------

func TestStorageBuyInitsOptLevel1(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k, storageId := buyStorage(t, k)

	// (a) Response Facility carries level 1.
	buyPacket := k.LastL2cPacket().(*l2c.FFacilityBuy)
	if buyPacket.Facility.Opt != `{"level":1}` {
		t.Fatalf(color.Red("buy response opt = %q, want {\"level\":1}"), buyPacket.Facility.Opt)
	}

	// (b) DB row carries level 1 — load straight from DB.
	loaded, err := wdb.LoadFacility(k.UserId())
	if err != nil {
		t.Fatalf(color.Red("LoadFacility failed: %v"), err)
	}
	dbItem, ok := loaded.MapByFacilityId[storageId]
	if !ok {
		t.Fatal(color.Red("bought storage missing from DB"))
	}
	if dbItem.StorageLevel() != 1 {
		t.Fatalf(color.Red("DB storage level = %d, want 1 (opt=%q)"), dbItem.StorageLevel(), dbItem.Opt)
	}

	// (c) facility/status response also carries level 1.
	k.ReqFacilityStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/status failed: %v"), k.GetLastErr())
	}
	statusPacket := k.LastL2cPacket().(*l2c.FFacilityStatus)
	found := false
	for _, f := range statusPacket.Facilities {
		if f.Id == storageId {
			found = true
			if f.Opt != `{"level":1}` {
				t.Fatalf(color.Red("status opt = %q, want {\"level\":1}"), f.Opt)
			}
		}
	}
	if !found {
		t.Fatal(color.Red("storage not found in facility/status"))
	}
}

// ---------------------------------------------------------------------------
// AC5 — levelUpStorage success: materials deducted, opt {"level":2}
// ---------------------------------------------------------------------------

func TestLevelUpStorage_Success(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	nextRow, ok := cms.StorageLevel[cms.FStorageLevelNo(2)]
	if !ok {
		t.Skip("no StorageLevel row 2 in CMS")
	}

	// Buy + place the storage (lv1, capacity 100 — so cheat-grant of the small
	// level-2 materials below will fit). buyStorage re-logs internally.
	k, storageId := buyStorage(t, k)
	placeFacility(t, k, storageId, 5, 5)

	// Seed enough Exp to clear the level-2 UnlockLevel gate. Exp is not Goods, so
	// it is never capacity-gated. Seed via DB then re-login. Use a large amount so
	// the derived user level comfortably meets UnlockLevel.
	if !cms.ExpItemNo.IsInvalid() {
		seedItemRow(t, k.UserId(), cms.ExpItemNo, 1_000_000_000)
		k = reloadFromDb(t, k)
		// Placement is persisted, so the storage stays Placed across the reload;
		// guard defensively in case a fresh load reports it differently.
		if f := k.GetFacility().MapByFacilityId[storageId]; f != nil &&
			f.State != cms.FacilityStatePlaced {
			placeFacility(t, k, storageId, 5, 5)
		}
	}

	// Grant the level-2 materials by cheat (storage is placed lv1, cap 100; the
	// material amounts are small and fit).
	for i, matItemNo := range nextRow.MaterialItemNos {
		amount := 1
		if i < len(nextRow.MaterialItemAmounts) {
			amount = int(nextRow.MaterialItemAmounts[i])
		}
		if amount <= 0 {
			continue
		}
		k.CheatItem(matItemNo, amount)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("cheat material no=%d failed: %v"), matItemNo, k.GetLastErr())
		}
	}

	// Snapshot material counts before level-up.
	before := make(map[cms.FItemNo]int)
	for _, matItemNo := range nextRow.MaterialItemNos {
		before[matItemNo] = k.CountItem(matItemNo)
	}

	k.ReqFacilityLevelUpStorage(storageId)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/levelUpStorage failed: %v"), k.GetLastErr())
	}

	// (a) Response carries the new opt {"level":2} + a non-empty ItemDiff.
	lvPacket := k.LastL2cPacket().(*l2c.FFacilityLevelUpStorage)
	if lvPacket.Facility.Opt != `{"level":2}` {
		t.Fatalf(color.Red("levelUp response opt = %q, want {\"level\":2}"), lvPacket.Facility.Opt)
	}
	if len(nextRow.MaterialItemNos) > 0 && len(lvPacket.ItemDiff) == 0 {
		t.Fatal(color.Red("levelUp response ItemDiff should carry spent materials"))
	}

	// (b) Materials deducted in memory.
	for i, matItemNo := range nextRow.MaterialItemNos {
		amount := 1
		if i < len(nextRow.MaterialItemAmounts) {
			amount = int(nextRow.MaterialItemAmounts[i])
		}
		got := k.CountItem(matItemNo)
		want := before[matItemNo] - amount
		if got != want {
			t.Fatalf(color.Red("material no=%d after levelUp = %d, want %d"), matItemNo, got, want)
		}
	}

	// (c) DB facility opt is level 2.
	loaded, err := wdb.LoadFacility(k.UserId())
	if err != nil {
		t.Fatalf(color.Red("LoadFacility after levelUp failed: %v"), err)
	}
	if dbItem, ok := loaded.MapByFacilityId[storageId]; !ok || dbItem.StorageLevel() != 2 {
		t.Fatalf(color.Red("DB storage level after levelUp = %d (opt=%q), want 2"),
			loaded.MapByFacilityId[storageId].StorageLevel(),
			loaded.MapByFacilityId[storageId].Opt)
	}
}

// ---------------------------------------------------------------------------
// AC6 — levelUpStorage failure cases (table-driven), no mutation on failure
// ---------------------------------------------------------------------------

func TestLevelUpStorage_Fails(t *testing.T) {
	nextRow, ok := cms.StorageLevel[cms.FStorageLevelNo(2)]
	if !ok {
		t.Skip("no StorageLevel row 2 in CMS")
	}
	maxLv := maxStorageLevel(t)

	// assertNoStorageMutation verifies opt + materials are unchanged after a
	// failed level-up attempt.
	assertUnchanged := func(t *testing.T, k *kaiju.FKaiju, storageId cms.FFacilityId,
		wantLevel int, materials map[cms.FItemNo]int) {
		t.Helper()
		loaded, err := wdb.LoadFacility(k.UserId())
		if err != nil {
			t.Fatalf(color.Red("LoadFacility failed: %v"), err)
		}
		if dbItem, ok := loaded.MapByFacilityId[storageId]; ok {
			if dbItem.StorageLevel() != wantLevel {
				t.Fatalf(color.Red("storage level mutated on failure: got %d, want %d"),
					dbItem.StorageLevel(), wantLevel)
			}
		}
		for itemNo, want := range materials {
			if got := k.CountItem(itemNo); got != want {
				t.Fatalf(color.Red("material no=%d mutated on failure: got %d, want %d"),
					itemNo, got, want)
			}
		}
	}

	t.Run("insufficient materials", func(t *testing.T) {
		k, err := prepareDevToPlay()
		if err != nil {
			t.Fatalf(color.Red("%v"), err)
		}
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		if len(nextRow.MaterialItemNos) == 0 {
			t.Skip("level-2 has no material cost — cannot test insufficiency")
		}

		k, storageId := buyStorage(t, k)
		placeFacility(t, k, storageId, 5, 5)

		// Meet the unlock gate so the failure is specifically insufficient items.
		if !cms.ExpItemNo.IsInvalid() {
			seedItemRow(t, k.UserId(), cms.ExpItemNo, 1_000_000_000)
			k = reloadFromDb(t, k)
			if f := k.GetFacility().MapByFacilityId[storageId]; f != nil &&
				f.State != cms.FacilityStatePlaced {
				placeFacility(t, k, storageId, 5, 5)
			}
		}

		materials := make(map[cms.FItemNo]int)
		for _, matItemNo := range nextRow.MaterialItemNos {
			materials[matItemNo] = k.CountItem(matItemNo)
		}

		k.ReqFacilityLevelUpStorage(storageId)
		if k.GetLastSerr() != serr.CodeInsufficientItem {
			t.Fatalf(color.Red("expected CodeInsufficientItem, got %v (err=%v)"),
				k.GetLastSerr(), k.GetLastErr())
		}
		assertUnchanged(t, k, storageId, 1, materials)
	})

	t.Run("user level below unlock", func(t *testing.T) {
		if cms.ExpItemNo.IsInvalid() {
			t.Skip("no Exp item — unlock gate is skipped, cannot test")
		}
		if nextRow.UnlockLevel <= cms.UserLevelFromExp(0) {
			t.Skip("level-2 unlock met at zero Exp — cannot test below-unlock")
		}

		k, err := prepareDevToPlay()
		if err != nil {
			t.Fatalf(color.Red("%v"), err)
		}
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}

		k, storageId := buyStorage(t, k)
		placeFacility(t, k, storageId, 5, 5)

		// Grant the materials so the ONLY failing gate is the user level.
		for i, matItemNo := range nextRow.MaterialItemNos {
			amount := 1
			if i < len(nextRow.MaterialItemAmounts) {
				amount = int(nextRow.MaterialItemAmounts[i])
			}
			if amount <= 0 {
				continue
			}
			k.CheatItem(matItemNo, amount)
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("cheat material no=%d failed: %v"), matItemNo, k.GetLastErr())
			}
		}

		materials := make(map[cms.FItemNo]int)
		for _, matItemNo := range nextRow.MaterialItemNos {
			materials[matItemNo] = k.CountItem(matItemNo)
		}

		k.ReqFacilityLevelUpStorage(storageId)
		if k.GetLastSerr() != serr.CodeStorageUnlockRequired {
			t.Fatalf(color.Red("expected CodeStorageUnlockRequired (unlock unmet), got %v (err=%v)"),
				k.GetLastSerr(), k.GetLastErr())
		}
		assertUnchanged(t, k, storageId, 1, materials)
	})

	t.Run("at max level", func(t *testing.T) {
		k, err := prepareDevToPlay()
		if err != nil {
			t.Fatalf(color.Red("%v"), err)
		}
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}

		k, storageId := buyStorage(t, k)
		placeFacility(t, k, storageId, 5, 5)

		// Cheat to the max level — there is no next row above it.
		k.ReqCheatStorageLevel(maxLv)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("cheat to max level failed: %v"), k.GetLastErr())
		}

		k.ReqFacilityLevelUpStorage(storageId)
		if k.GetLastSerr() != serr.CodeStorageMaxLevel {
			t.Fatalf(color.Red("expected CodeStorageMaxLevel (max level), got %v (err=%v)"),
				k.GetLastSerr(), k.GetLastErr())
		}
		assertUnchanged(t, k, storageId, int(maxLv), nil)
	})

	t.Run("non-storage facility id", func(t *testing.T) {
		k, err := prepareDevToPlay()
		if err != nil {
			t.Fatalf(color.Red("%v"), err)
		}
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}

		// Buy a non-storage facility, then attempt to level-up-storage on it —
		// the handler rejects non-storage facilities with CodeInvalidParam.
		k, nonStorageId := buyNonStorageFacility(t, k)

		k.ReqFacilityLevelUpStorage(nonStorageId)
		if k.GetLastSerr() != serr.CodeInvalidParam {
			t.Fatalf(color.Red("expected CodeInvalidParam (non-storage), got %v (err=%v)"),
				k.GetLastSerr(), k.GetLastErr())
		}
	})

	t.Run("bogus facility id", func(t *testing.T) {
		k, err := prepareDevToPlay()
		if err != nil {
			t.Fatalf(color.Red("%v"), err)
		}
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}

		k.ReqFacilityStatus()
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("facility/status failed: %v"), k.GetLastErr())
		}

		k.ReqFacilityLevelUpStorage(cms.FFacilityId(999_999_999))
		if k.GetLastSerr() != serr.CodeInvalidParam {
			t.Fatalf(color.Red("expected CodeInvalidParam (bogus id), got %v (err=%v)"),
				k.GetLastSerr(), k.GetLastErr())
		}
	})
}

// ---------------------------------------------------------------------------
// AC7 — cheat storageLevel: jump 1->5; invalid levels (0, max+1) rejected
// ---------------------------------------------------------------------------

func TestCheatStorageLevel(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	maxLv := maxStorageLevel(t)
	const targetLevel int32 = 5
	if _, ok := cms.StorageLevel[cms.FStorageLevelNo(targetLevel)]; !ok {
		t.Skip("no StorageLevel row 5 in CMS")
	}

	k, storageId := buyStorage(t, k)

	// Jump 1 -> 5.
	k.ReqCheatStorageLevel(targetLevel)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/storageLevel to 5 failed: %v"), k.GetLastErr())
	}
	cheatPacket := k.LastL2cPacket().(*l2c.FCheatStorageLevel)
	if cheatPacket.Facility.Opt != fmt.Sprintf(`{"level":%d}`, targetLevel) {
		t.Fatalf(color.Red("cheat response opt = %q, want level %d"), cheatPacket.Facility.Opt, targetLevel)
	}

	// DB carries level 5.
	loaded, err := wdb.LoadFacility(k.UserId())
	if err != nil {
		t.Fatalf(color.Red("LoadFacility failed: %v"), err)
	}
	if dbItem := loaded.MapByFacilityId[storageId]; dbItem == nil || dbItem.StorageLevel() != int(targetLevel) {
		t.Fatalf(color.Red("DB storage level after cheat = %d, want %d"),
			loaded.MapByFacilityId[storageId].StorageLevel(), targetLevel)
	}

	// Invalid levels are rejected with CodeInvalidParam. The error carries
	// serr.HandleClose, so the server closes the session after the FIRST invalid
	// request (the next request on that session would get HTTP 401). Each invalid
	// case therefore runs on its own fresh session.
	for _, badLevel := range []int32{0, maxLv + 1} {
		bk, err := prepareDevToPlay()
		if err != nil {
			t.Fatalf(color.Red("%v"), err)
		}
		if !gKeepTestDb {
			defer removeKaijuFromDb(bk)
		}
		bk, _ = buyStorage(t, bk)

		bk.ReqCheatStorageLevel(badLevel)
		if bk.GetLastSerr() != serr.CodeInvalidParam {
			t.Fatalf(color.Red("expected CodeInvalidParam for level %d, got %v (err=%v)"),
				badLevel, bk.GetLastSerr(), bk.GetLastErr())
		}
	}
}

// ---------------------------------------------------------------------------
// AC9 — capacity gate blocks overflow; exactly-at-cap boundary passes
// ---------------------------------------------------------------------------

func TestCapacity_BlocksOverflow(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	lv1, ok := cms.StorageLevel[cms.FStorageLevelNo(1)]
	if !ok {
		t.Skip("no StorageLevel row 1 in CMS")
	}
	capacity := int(lv1.Capacity)
	if capacity <= 1 {
		t.Skip("lv1 capacity too small to exercise boundary")
	}

	// Pick a Goods item to grant. Prefer a storage material (known Goods); fall
	// back to scanning CMS for any Goods item.
	goodsNo := findGoodsItemNo(t)

	k, storageId := buyStorage(t, k)
	placeFacility(t, k, storageId, 5, 5)

	// Establish current used Goods capacity (buy may have left leftover Goods).
	k.ReqFacilityStatus()
	used := goodsUsedCapacity(k)
	room := capacity - used
	if room <= 1 {
		t.Skipf("not enough room under cap to exercise boundary (used=%d cap=%d)", used, capacity)
	}

	// (a) Boundary: grant exactly the remaining room — used+net == capacity passes.
	k.CheatItem(goodsNo, room)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("boundary grant (exactly to cap) should succeed: %v"), k.GetLastErr())
	}

	// (b) Overflow: one more Goods unit crosses the cap → blocked.
	k.CheatItem(goodsNo, 1)
	if k.GetLastSerr() != serr.CodeStorageCapacityExceeded {
		t.Fatalf(color.Red("expected CodeStorageCapacityExceeded on overflow, got %v (err=%v)"),
			k.GetLastSerr(), k.GetLastErr())
	}
}

// findGoodsItemNo returns a Goods-typed item No (capacity-counted).
func findGoodsItemNo(t *testing.T) cms.FItemNo {
	t.Helper()
	storageRow := findStorageFacilityRow(t)
	for _, matItemNo := range storageRow.MaterialItemNos {
		if row := cms.Item[matItemNo]; row != nil && row.ItemType == cms.ItemTypeGoods {
			return matItemNo
		}
	}
	for _, row := range cms.ItemArr {
		if row.ItemType == cms.ItemTypeGoods {
			return row.No
		}
	}
	t.Skip("no Goods-typed item in CMS")
	return 0
}

// goodsUsedCapacity sums the bot's current Goods-item amounts (mirrors the
// server's UsedCapacity over the loaded inventory).
func goodsUsedCapacity(k *kaiju.FKaiju) int {
	inven := k.GetInven()
	if inven == nil {
		return 0
	}
	used := 0
	for itemNo := range inven.MapByItemNo {
		row := cms.Item[itemNo]
		if row == nil || row.ItemType != cms.ItemTypeGoods {
			continue
		}
		used += k.CountItem(itemNo)
	}
	return used
}

// ---------------------------------------------------------------------------
// AC9 — receiveAll per-mail capacity gate + GetItem accumulation only over
//        received mails
// ---------------------------------------------------------------------------

func TestCapacity_ReceiveAllPerMail(t *testing.T) {
	goldNo := cms.ItemNoGold
	goodsNo := findGoodsItemNo(t)

	// Fake a GetItem main quest keyed on the GOODS item, with a huge QuestCount so
	// the accumulation never caps. Accumulation is asserted over this counter.
	restore := swapMainQuestCms([]*cms.FMainQuestRow{
		{No: 1, TrackingType: cms.TrackingTypeGetItem,
			ConditionValue1: int32(goodsNo), QuestCount: 1_000_000_000},
	})
	defer restore()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	lv1, ok := cms.StorageLevel[cms.FStorageLevelNo(1)]
	if !ok {
		t.Skip("no StorageLevel row 1 in CMS")
	}
	capacity := int(lv1.Capacity)

	k, storageId := buyStorage(t, k)
	placeFacility(t, k, storageId, 5, 5)

	// Drain any default mails first so they don't perturb the counter baseline.
	k.ReqMailReceiveAll()

	k.ReqFacilityStatus()
	used := goodsUsedCapacity(k)
	room := capacity - used
	if room < 2 {
		t.Skipf("not enough room for per-mail overflow test (used=%d cap=%d)", used, capacity)
	}

	// Baseline GetItem accumulation counter.
	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status failed: %v"), k.GetLastErr())
	}
	baseCount := k.LastL2cPacket().(*l2c.FTrackStatus).MainQuest.Count

	mailNo := cms.FMailNo(1)
	if len(cms.MailArr) > 0 {
		mailNo = cms.MailArr[0].No
	}

	// Mailbox:
	//   [0] fitting Goods mail  (room-1 goods)  -> received
	//   [1] overflowing Goods   (capacity+5)    -> stays unreceived
	//   [2] gold-only mail (Money, never gated) -> received
	fittingGoods := room - 1
	overflowGoods := capacity + 5
	const goldAmount = 100

	k.ReqCheatMail(mailNo, "Fit", "Body",
		fmt.Sprintf(`[{"No":"%d","Amount":"%d"}]`, goodsNo, fittingGoods), 0)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat fitting mail failed: %v"), k.GetLastErr())
	}
	k.ReqCheatMail(mailNo, "Overflow", "Body",
		fmt.Sprintf(`[{"No":"%d","Amount":"%d"}]`, goodsNo, overflowGoods), 0)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat overflow mail failed: %v"), k.GetLastErr())
	}
	k.ReqCheatMail(mailNo, "GoldOnly", "Body",
		fmt.Sprintf(`[{"No":"%d","Amount":"%d"}]`, goldNo, goldAmount), 0)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat gold mail failed: %v"), k.GetLastErr())
	}

	k.ReqMailReceiveAll()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mail/receiveAll failed: %v"), k.GetLastErr())
	}

	// The overflowing Goods mail must remain unreceived; the fitting + gold mails
	// must be received. Check via mail/status state.
	k.ReqMailStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mail/status failed: %v"), k.GetLastErr())
	}
	statusPacket := k.LastL2cPacket().(*l2c.FMailStatus)

	overflowStillPresent := false
	for _, m := range statusPacket.Mails {
		// An unreceived attachment mail still appears in status with attachments.
		if len(m.AttachedItems) > 0 {
			overflowStillPresent = true
		}
	}
	if !overflowStillPresent {
		t.Fatal(color.Red("overflowing mail should remain unreceived (still in mailbox with attachment)"))
	}

	// GetItem accumulation must reflect ONLY the received mails' Goods — i.e. the
	// fitting Goods amount, NOT the overflowing mail's Goods.
	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status failed: %v"), k.GetLastErr())
	}
	gotCount := k.LastL2cPacket().(*l2c.FTrackStatus).MainQuest.Count
	wantCount := baseCount + int32(fittingGoods)
	if gotCount != wantCount {
		t.Fatalf(color.Red("GetItem accumulation should count only received goods: got %d, want %d (base=%d fitting=%d)"),
			gotCount, wantCount, baseCount, fittingGoods)
	}
}

// TestCapacity_ReceiveAllCumulativeOverflow — REGRESSION (dual-review HIGH): two Goods
// mails that each INDIVIDUALLY fit but TOGETHER exceed storage capacity. receiveAll must
// apply each received mail to the live inventory IMMEDIATELY so the second mail's
// ValidateDiff sees the first mail's grant and is rejected — total Goods held must never
// exceed capacity. (A deferred per-mail apply validates the second mail against the
// pre-first-mail inventory, letting BOTH through and bypassing the storage cap.) GetItem
// accumulation must likewise count only the received (first) mail's Goods.
//
// Unlike TestCapacity_ReceiveAllPerMail (whose overflow mail fails on its OWN), here each
// mail passes in isolation — only the cumulative, ordering-dependent check catches it.
func TestCapacity_ReceiveAllCumulativeOverflow(t *testing.T) {
	goodsNo := findGoodsItemNo(t)

	restore := swapMainQuestCms([]*cms.FMainQuestRow{
		{No: 1, TrackingType: cms.TrackingTypeGetItem,
			ConditionValue1: int32(goodsNo), QuestCount: 1_000_000_000},
	})
	defer restore()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	lv1, ok := cms.StorageLevel[cms.FStorageLevelNo(1)]
	if !ok {
		t.Skip("no StorageLevel row 1 in CMS")
	}
	capacity := int(lv1.Capacity)

	k, storageId := buyStorage(t, k)
	placeFacility(t, k, storageId, 5, 5)

	// Drain default mails so they don't perturb the baseline / capacity room.
	k.ReqMailReceiveAll()

	k.ReqFacilityStatus()
	used := goodsUsedCapacity(k)
	room := capacity - used
	if room < 3 {
		t.Skipf("not enough room for cumulative-overflow test (used=%d cap=%d)", used, capacity)
	}

	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status failed: %v"), k.GetLastErr())
	}
	baseCount := k.LastL2cPacket().(*l2c.FTrackStatus).MainQuest.Count

	mailNo := cms.FMailNo(1)
	if len(cms.MailArr) > 0 {
		mailNo = cms.MailArr[0].No
	}

	// Two Goods mails, processed in mail-id (creation) order:
	//   [A] room-1 goods → fits (leaves room for exactly 1 more unit)
	//   [B] 2 goods      → fits ALONE (2 <= room) but A+B = room+1 > room → must be rejected
	firstGoods := room - 1
	const secondGoods = 2
	k.ReqCheatMail(mailNo, "First", "Body",
		fmt.Sprintf(`[{"No":"%d","Amount":"%d"}]`, goodsNo, firstGoods), 0)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat first mail failed: %v"), k.GetLastErr())
	}
	k.ReqCheatMail(mailNo, "Second", "Body",
		fmt.Sprintf(`[{"No":"%d","Amount":"%d"}]`, goodsNo, secondGoods), 0)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat second mail failed: %v"), k.GetLastErr())
	}
	secondMailId := cms.FMailId(k.LastL2cPacket().(*l2c.FCheatMail).Mail.MailId)

	k.ReqMailReceiveAll()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mail/receiveAll failed: %v"), k.GetLastErr())
	}

	// Authoritative re-read from DB: total Goods held must be used+firstGoods (== capacity-1),
	// NEVER used+firstGoods+secondGoods (== capacity+1) which the deferred-apply bug produced.
	k = reloadFromDb(t, k)
	gotUsed := goodsUsedCapacity(k)
	wantUsed := used + firstGoods
	if gotUsed > capacity {
		t.Fatalf(color.Red("storage capacity EXCEEDED (%d > %d) — cumulative-cap bypass regression"),
			gotUsed, capacity)
	}
	if gotUsed != wantUsed {
		t.Fatalf(color.Red("goods held = %d, want %d (only the first mail must fit; cap=%d)"),
			gotUsed, wantUsed, capacity)
	}

	// The second mail must remain UNRECEIVED (still in mailbox with attachment).
	k.ReqMailStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mail/status failed: %v"), k.GetLastErr())
	}
	statusPacket := k.LastL2cPacket().(*l2c.FMailStatus)
	secondStillUnreceived := false
	for _, m := range statusPacket.Mails {
		if cms.FMailId(m.MailId) == secondMailId && len(m.AttachedItems) > 0 {
			secondStillUnreceived = true
		}
	}
	if !secondStillUnreceived {
		t.Fatalf(color.Red("the overflowing second mail (id %d) must remain UNRECEIVED (present with attachment)"),
			uint64(secondMailId))
	}

	// GetItem accumulation must count ONLY the received first mail's goods.
	k.ReqTrackStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("track/status failed: %v"), k.GetLastErr())
	}
	gotCount := k.LastL2cPacket().(*l2c.FTrackStatus).MainQuest.Count
	wantCount := baseCount + int32(firstGoods)
	if gotCount != wantCount {
		t.Fatalf(color.Red("accumulation should count only received goods: got %d, want %d (base=%d first=%d)"),
			gotCount, wantCount, baseCount, firstGoods)
	}
}

// ---------------------------------------------------------------------------
// AC10 — zero capacity without storage: Goods blocked, Money (gold) passes
// ---------------------------------------------------------------------------

func TestCapacity_ZeroWithoutStorage(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	goodsNo := findGoodsItemNo(t)

	// No storage placed → capacity 0 → cheat-granting Goods is blocked.
	k.CheatItem(goodsNo, 1)
	if k.GetLastSerr() != serr.CodeStorageCapacityExceeded {
		t.Fatalf(color.Red("expected CodeStorageCapacityExceeded for Goods with no storage, got %v (err=%v)"),
			k.GetLastSerr(), k.GetLastErr())
	}

	// Gold (Money type) is never capacity-gated → grant succeeds.
	goldBefore := k.CountItem(cms.ItemNoGold)
	k.CheatItem(cms.ItemNoGold, 100)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("gold grant with no storage should succeed: %v"), k.GetLastErr())
	}
	if got := k.CountItem(cms.ItemNoGold); got != goldBefore+100 {
		t.Fatalf(color.Red("gold not granted: got %d, want %d"), got, goldBefore+100)
	}
}

// ---------------------------------------------------------------------------
// AC11 — grandfathered: pre-seeded over-capacity Goods load intact; new grant
//         blocked
// ---------------------------------------------------------------------------

func TestCapacity_Grandfathered(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	lv1, ok := cms.StorageLevel[cms.FStorageLevelNo(1)]
	if !ok {
		t.Skip("no StorageLevel row 1 in CMS")
	}
	capacity := int64(lv1.Capacity)
	goodsNo := findGoodsItemNo(t)

	// Buy + place a storage (lv1), then seed Goods ABOVE its capacity directly in
	// DB and re-login — the load path does not validate, so the over-capacity
	// state is grandfathered.
	k, storageId := buyStorage(t, k)
	placeFacility(t, k, storageId, 5, 5)

	overCap := capacity + 50
	seedItemRow(t, k.UserId(), goodsNo, overCap)
	k = reloadFromDb(t, k)
	// Placement is persisted; guard defensively so the capacity gate sees a
	// placed storage after the fresh load.
	if f := k.GetFacility().MapByFacilityId[storageId]; f != nil &&
		f.State != cms.FacilityStatePlaced {
		placeFacility(t, k, storageId, 5, 5)
	}

	// (a) The seeded over-capacity Goods loaded intact.
	if got := int64(k.CountItem(goodsNo)); got < overCap {
		t.Fatalf(color.Red("grandfathered goods not loaded intact: got %d, want >= %d"), got, overCap)
	}

	// (b) A new net-positive Goods grant is still blocked while over capacity.
	k.CheatItem(goodsNo, 1)
	if k.GetLastSerr() != serr.CodeStorageCapacityExceeded {
		t.Fatalf(color.Red("expected CodeStorageCapacityExceeded for new grant over cap, got %v (err=%v)"),
			k.GetLastSerr(), k.GetLastErr())
	}
}

// ---------------------------------------------------------------------------
// AC17 — storage level survives keep -> re-place
// ---------------------------------------------------------------------------

func TestStorageLevelSurvivesKeepReplace(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	const targetLevel int32 = 3
	if _, ok := cms.StorageLevel[cms.FStorageLevelNo(targetLevel)]; !ok {
		t.Skip("no StorageLevel row 3 in CMS")
	}
	storageRow := findStorageFacilityRow(t)
	if !storageRow.IsKeepable {
		t.Skip("storage facility is not keepable — cannot test keep/replace")
	}

	k, storageId := buyStorage(t, k)
	placeFacility(t, k, storageId, 5, 5)

	// Cheat to level 3.
	k.ReqCheatStorageLevel(targetLevel)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/storageLevel to 3 failed: %v"), k.GetLastErr())
	}

	// Keep (Placed -> Inventory).
	k.ReqFacilityKeep(storageId)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/keep failed: %v"), k.GetLastErr())
	}

	// Re-place (Inventory -> Placed).
	placeFacility(t, k, storageId, 6, 6)

	// Opt level must still be 3 — in memory and in DB.
	if f := k.GetFacility().MapByFacilityId[storageId]; f == nil || f.StorageLevel() != int(targetLevel) {
		t.Fatalf(color.Red("memory storage level after keep/replace = %d, want %d"),
			k.GetFacility().MapByFacilityId[storageId].StorageLevel(), targetLevel)
	}

	loaded, err := wdb.LoadFacility(k.UserId())
	if err != nil {
		t.Fatalf(color.Red("LoadFacility failed: %v"), err)
	}
	if dbItem := loaded.MapByFacilityId[storageId]; dbItem == nil || dbItem.StorageLevel() != int(targetLevel) {
		t.Fatalf(color.Red("DB storage level after keep/replace = %d (opt=%q), want %d"),
			loaded.MapByFacilityId[storageId].StorageLevel(),
			loaded.MapByFacilityId[storageId].Opt, targetLevel)
	}
}

// ---------------------------------------------------------------------------
// AC13/14 — fleet cargo round-trip: seeded cargo JSON (incl. unknown extra key)
//           parses into FleetStatus; NULL cargo -> empty
// ---------------------------------------------------------------------------

func TestFleetCargoRoundTrip(t *testing.T) {
	if len(cms.DefaultFleetArr) == 0 {
		t.Skip("no default fleets seeded — cannot test cargo round-trip")
	}

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// Two default fleets: one gets seeded cargo, the rest stay NULL (-> empty).
	cargoFleet := cms.DefaultFleetArr[0].No
	goodsNo := findGoodsItemNo(t)

	// Seed cargo JSON INCLUDING an unknown extra key — the parser must tolerate it
	// (forward-compat) and still parse the known fields.
	// item_no marshals as a QUOTED string (cms.FItemNo MarshalJSON), so the
	// seeded JSON must quote it too. amount/average_cost are plain numbers. The
	// extra "future_field" key must be tolerated by the parser (forward-compat).
	cargoJSON := fmt.Sprintf(
		`[{"item_no":"%d","amount":42,"average_cost":7,"future_field":"ignored"}]`,
		int32(goodsNo))
	if _, err := wdb.GetDbe().Modify(
		`UPDATE fleets SET cargo = ? WHERE user_id = ? AND fleet_idx = ?`,
		cargoJSON, k.UserId(), cargoFleet,
	); err != nil {
		t.Fatalf(color.Red("seed fleet cargo failed: %v"), err)
	}

	// Reload so the seeded cargo loads, then read fleet/status.
	k = reloadFromDb(t, k)
	k.ReqFleetStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/status failed: %v"), k.GetLastErr())
	}
	statusPacket := k.LastL2cPacket().(*l2c.FFleetStatus)

	var cargoFleetSeen, nullFleetSeen bool
	for _, f := range statusPacket.Fleets {
		if f.No == cargoFleet {
			cargoFleetSeen = true
			if len(f.Cargos) != 1 {
				t.Fatalf(color.Red("seeded fleet cargo count = %d, want 1"), len(f.Cargos))
			}
			c := f.Cargos[0]
			if c.ItemNo != goodsNo || c.Amount != 42 || c.AverageCost != 7 {
				t.Fatalf(color.Red("cargo mismatch: got {no=%d amount=%d cost=%d}, want {no=%d amount=42 cost=7}"),
					c.ItemNo, c.Amount, c.AverageCost, goodsNo)
			}
		} else {
			// All other fleets had NULL cargo -> empty Cargos.
			nullFleetSeen = true
			if len(f.Cargos) != 0 {
				t.Fatalf(color.Red("NULL-cargo fleet no=%d should have empty Cargos, got %d"),
					f.No, len(f.Cargos))
			}
		}
	}
	if !cargoFleetSeen {
		t.Fatal(color.Red("seeded cargo fleet missing from fleet/status"))
	}
	if len(cms.DefaultFleetArr) > 1 && !nullFleetSeen {
		t.Fatal(color.Red("expected at least one NULL-cargo fleet in status"))
	}
}
