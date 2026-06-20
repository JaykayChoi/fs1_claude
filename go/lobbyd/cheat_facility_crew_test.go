package main

import (
	"database/sql"
	"fs1/cms"
	"fs1/common/color"
	"fs1/lobbyd/wdb"
	"fs1/proto/l2c"
	"fs1/serr"
	"strings"
	"testing"

	"fs1/botm/kaiju"
)

// cheat_facility_crew_test.go — route-level (server + dev DB) tests for the unified
// item-grant pipeline (plan unify-item-grant-pipeline, Test Plan T3 Cheat R1–R7).
//
// Subject: /secure/cheat/item granting a facility-type / crew-type / exp item must
// route through the SINGLE item pipeline (witem.IncItemGroupToDiff → diff →
// saveInventoryBatch routing → memory apply → response). The grant lands in the
// facilities / crews / vaults table (NEVER items), the response carries the new
// l2c.FCheatItem.Facility / .Crew arrays, and a fresh status read reconstructs the
// same entity from DB — proving the persisted row, the response, and the in-session
// view all agree on the single minted facility_id (R1's single-source invariant).
//
// Why a status re-fetch after the cheat: the kaiju bot's onCheatItem only applies the
// response's co.FItem ItemStatus into its inven mirror (onpacket_cheat.go) — it does
// NOT mirror the new Facility/Crew response fields into its store. So GetFacility()/
// GetCrew() reflect a cheated facility/crew only after ReqFacilityStatus()/
// ReqCrewStatus() reloads the store from DB. That re-load IS the in-session-reachable
// assertion: a future status sweep sees the grant. The response-field assertions
// (resp.Facility / resp.Crew) cover the wire payload independently.

// findFacilityTypeItem returns a Facility-type CMS item whose row maps to at least one
// FacilityNo (so saveFacilitiesBatch/apply can resolve a facility_no), plus that
// chosen facilityNo. Skips (loudly, naming the missing CMS type) when none exists —
// NOT a silent pass (FC-1 loud presence gate).
func findFacilityTypeItem(t *testing.T) (*cms.FItemRow, cms.FFacilityNo) {
	t.Helper()
	for _, row := range cms.ItemArr {
		if !cms.IsFacilityType(row.ItemType) {
			continue
		}
		if len(row.FacilityNo) == 0 {
			continue // facility item with no FacilityNo mapping cannot create a facility
		}
		return row, row.FacilityNo[0]
	}
	t.Skip("FC-1: no Facility-type (ItemType==Facility) CMS item with a FacilityNo mapping — " +
		"cannot exercise the facility grant pipeline; add one to Item.csv")
	return nil, 0
}

// findStorageFacilityTypeItem returns a Facility-type item whose mapped facility is a
// Storage facility (so InitialOpt yields {"level":1}). Skips when none exists.
func findStorageFacilityTypeItem(t *testing.T) (*cms.FItemRow, cms.FFacilityNo) {
	t.Helper()
	for _, row := range cms.ItemArr {
		if !cms.IsFacilityType(row.ItemType) || len(row.FacilityNo) == 0 {
			continue
		}
		for _, fno := range row.FacilityNo {
			frow, ok := cms.Facility[fno]
			if ok && frow.FacilityType == cms.FacilityTypeStorage {
				return row, fno
			}
		}
	}
	t.Skip("no Facility-type CMS item mapping to a Storage facility — R5 storageLevel opt cannot be checked")
	return nil, 0
}

// findCappedFacilityTypeItem returns a Facility-type item with a FINITE MaxAmount (so
// the per-type cap can be driven to its boundary), plus its facilityNo and max. Skips
// when every facility item is unlimited (MaxAmount==0 → math.MaxInt).
func findCappedFacilityTypeItem(t *testing.T) (*cms.FItemRow, cms.FFacilityNo, int) {
	t.Helper()
	for _, row := range cms.ItemArr {
		if !cms.IsFacilityType(row.ItemType) || len(row.FacilityNo) == 0 {
			continue
		}
		if row.MaxAmount <= 0 {
			continue // unlimited — no boundary to hit
		}
		max := cms.GetItemMaxAmount(row)
		// Keep the boundary cheap to reach (the cheat mints `max` facilities).
		if max < 1 || max > 20 {
			continue
		}
		return row, row.FacilityNo[0], max
	}
	t.Skip("no Facility-type CMS item with a small finite MaxAmount — R7 cap boundary not exercisable")
	return nil, 0, 0
}

// defaultSeededCrews returns the set of crew_nos a fresh account already owns (a crew-type
// DEFAULT item seeds the crews table at signup). A grant test must target a crew OUTSIDE this
// set, otherwise the cheat trips the MaxAmount=1 cap on an already-owned crew.
func defaultSeededCrews() map[cms.FCrewNo]bool {
	owned := map[cms.FCrewNo]bool{}
	for _, d := range cms.DefaultItemArr {
		if d.ItemNoRow == nil || !cms.IsCrewType(d.ItemNoRow.ItemType) {
			continue
		}
		for _, cn := range d.ItemNoRow.CrewNo {
			owned[cn] = true
		}
	}
	return owned
}

// findCrewTypeItem returns a Crew-type CMS item whose row maps to a crew the fresh account
// does NOT already own (so a grant is exercisable, not capped), plus that crewNo. Skips
// loudly (FC-1) when none exists.
func findCrewTypeItem(t *testing.T) (*cms.FItemRow, cms.FCrewNo) {
	t.Helper()
	owned := defaultSeededCrews()
	for _, row := range cms.ItemArr {
		if !cms.IsCrewType(row.ItemType) || len(row.CrewNo) == 0 {
			continue
		}
		if owned[row.CrewNo[0]] {
			continue // already seeded — cheating it would hit the cap
		}
		return row, row.CrewNo[0]
	}
	t.Skip("FC-1: no Crew-type (ItemType==Crew) CMS item mapping to a non-default crew — " +
		"cannot exercise a fresh crew grant; add one to Item.csv")
	return nil, 0
}

// findHighCapFacilityTypeItem returns a Facility-type item whose MaxAmount allows at least
// `min` instances (so an amount=N>1 grant is not capped), plus its facilityNo. Skips when
// none. Used by R2 (amount=3); the generic findFacilityTypeItem may return a cap-1 item.
func findHighCapFacilityTypeItem(t *testing.T, min int) (*cms.FItemRow, cms.FFacilityNo) {
	t.Helper()
	for _, row := range cms.ItemArr {
		if !cms.IsFacilityType(row.ItemType) || len(row.FacilityNo) == 0 {
			continue
		}
		if cms.GetItemMaxAmount(row) < min {
			continue
		}
		return row, row.FacilityNo[0]
	}
	t.Skipf("no Facility-type CMS item with MaxAmount >= %d — multi-grant not exercisable", min)
	return nil, 0
}

// findExpItem returns the single Exp (vault) item resolved by cms.ExpItemNo. Skips
// loudly (FC-1) when CMS has no Exp item.
func findExpItem(t *testing.T) cms.FItemNo {
	t.Helper()
	if cms.ExpItemNo.IsInvalid() {
		t.Skip("FC-1: cms.ExpItemNo unresolved (no ItemType==Exp item) — exp grant pipeline not exercisable")
	}
	return cms.ExpItemNo
}

// hasStorageLevel1 reports whether an opt JSON string encodes storageLevel 1, tolerating
// the whitespace difference between the DB-normalized form (`{"level": 1}`) and the
// in-memory marshal (`{"level":1}`).
func hasStorageLevel1(opt string) bool {
	collapsed := strings.ReplaceAll(opt, " ", "")
	return strings.Contains(collapsed, `"level":1`)
}

// dbCountFacilities returns the number of facilities rows for the user with the given
// facility_no (authoritative read-back, no kaiju involvement).
func dbCountFacilities(t *testing.T, k *kaiju.FKaiju, facilityNo cms.FFacilityNo) int {
	t.Helper()
	var n int
	if err := wdb.GetDbe().QueryRow(
		"SELECT COUNT(*) FROM facilities WHERE user_id = ? AND facility_no = ?",
		k.UserId(), facilityNo).Scan(&n); err != nil {
		t.Fatalf(color.Red("read-back facilities count failed: %v"), err)
	}
	return n
}

// dbFacilityRow returns (facility_id, state, opt) for the single facilities row of the
// given facility_no. Fatals when not exactly one row.
func dbFacilityRow(t *testing.T, k *kaiju.FKaiju, facilityNo cms.FFacilityNo) (cms.FFacilityId, int, string) {
	t.Helper()
	var id uint64
	var state int
	var opt string
	if err := wdb.GetDbe().QueryRow(
		"SELECT facility_id, state, opt FROM facilities WHERE user_id = ? AND facility_no = ?",
		k.UserId(), facilityNo).Scan(&id, &state, &opt); err != nil {
		t.Fatalf(color.Red("read-back single facility row failed: %v"), err)
	}
	return cms.FFacilityId(id), state, opt
}

// dbFacilityIds returns all facility_ids for a facility_no (R2 distinct-id check).
func dbFacilityIds(t *testing.T, k *kaiju.FKaiju, facilityNo cms.FFacilityNo) []cms.FFacilityId {
	t.Helper()
	rows, err := wdb.GetDbe().Query(
		"SELECT facility_id FROM facilities WHERE user_id = ? AND facility_no = ?",
		k.UserId(), facilityNo)
	if err != nil {
		t.Fatalf(color.Red("read-back facility ids failed: %v"), err)
	}
	defer rows.Close()
	var ids []cms.FFacilityId
	for rows.Next() {
		var id uint64
		if err := rows.Scan(&id); err != nil {
			t.Fatalf(color.Red("scan facility id failed: %v"), err)
		}
		ids = append(ids, cms.FFacilityId(id))
	}
	return ids
}

// dbCountCrews returns the number of crews rows for a crew_no.
func dbCountCrews(t *testing.T, k *kaiju.FKaiju, crewNo cms.FCrewNo) int {
	t.Helper()
	var n int
	if err := wdb.GetDbe().QueryRow(
		"SELECT COUNT(*) FROM crews WHERE user_id = ? AND crew_no = ?",
		k.UserId(), crewNo).Scan(&n); err != nil {
		t.Fatalf(color.Red("read-back crews count failed: %v"), err)
	}
	return n
}

// dbCountItems returns the number of items rows for an item_no — used to prove a
// facility/crew grant produced NO phantom items row.
func dbCountItems(t *testing.T, k *kaiju.FKaiju, itemNo cms.FItemNo) int {
	t.Helper()
	var n int
	if err := wdb.GetDbe().QueryRow(
		"SELECT COUNT(*) FROM items WHERE user_id = ? AND item_no = ?",
		k.UserId(), itemNo).Scan(&n); err != nil {
		t.Fatalf(color.Red("read-back items count failed: %v"), err)
	}
	return n
}

// dbVaultAmount returns the vaults amount for an item_no (0 when no row). Exp is a
// vault currency (D2), so an exp grant must land here.
func dbVaultAmount(t *testing.T, k *kaiju.FKaiju, itemNo cms.FItemNo) int64 {
	t.Helper()
	var amount sql.NullInt64
	if err := wdb.GetDbe().QueryRow(
		"SELECT amount FROM vaults WHERE user_id = ? AND item_no = ?",
		k.UserId(), itemNo).Scan(&amount); err != nil {
		if err == sql.ErrNoRows {
			return 0
		}
		t.Fatalf(color.Red("read-back vaults amount failed: %v"), err)
	}
	if !amount.Valid {
		return 0
	}
	return amount.Int64
}

// TestCheatFacilityGrantSingle (R1): cheat one facility item → response Facility len 1;
// after a status re-load GetFacility().MapByFacilityId has it; exactly 1 facilities row;
// the facility_id is EQUAL across response / Store / DB (single-source); NO co.FItem for
// it in the response ItemStatus; 0 items rows.
func TestCheatFacilityGrantSingle(t *testing.T) {
	itemRow, facilityNo := findFacilityTypeItem(t)

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.CheatItem(itemRow.No, 1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat facility item failed: %v"), k.GetLastErr())
	}

	resp, ok := k.LastL2cPacket().(*l2c.FCheatItem)
	if !ok {
		t.Fatalf(color.Red("expected *l2c.FCheatItem, got %T"), k.LastL2cPacket())
	}
	if len(resp.Facility) != 1 {
		t.Fatalf(color.Red("response Facility len: want 1, got %d"), len(resp.Facility))
	}
	respId := resp.Facility[0].Id
	if respId == 0 {
		t.Fatal(color.Red("response facility id is zero"))
	}
	// No phantom co.FItem for a facility-type grant (R5 guard / no double emission).
	for _, it := range resp.ItemStatus {
		if it.No == itemRow.No {
			t.Fatalf(color.Red("facility grant must NOT appear as a co.FItem in ItemStatus, got item_no=%d"), it.No)
		}
	}

	// DB: exactly 1 facilities row, 0 items rows.
	if got := dbCountFacilities(t, k, facilityNo); got != 1 {
		t.Fatalf(color.Red("facilities rows: want 1, got %d"), got)
	}
	if got := dbCountItems(t, k, itemRow.No); got != 0 {
		t.Fatalf(color.Red("items rows for a facility grant: want 0 (no phantom), got %d"), got)
	}
	dbId, state, _ := dbFacilityRow(t, k, facilityNo)

	// Single-source: response id == DB id.
	if respId != dbId {
		t.Fatalf(color.Red("facility_id divergence: response=%d DB=%d"), respId, dbId)
	}
	if state != int(cms.FacilityStateInventory) {
		t.Fatalf(color.Red("granted facility state: want Inventory(%d), got %d"),
			int(cms.FacilityStateInventory), state)
	}

	// In-session reachability: a fresh status sweep reconstructs the facility into the store
	// with the SAME id (the kaiju bot mirrors facilities only via status, not the cheat response).
	k.ReqFacilityStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/status reload failed: %v"), k.GetLastErr())
	}
	storeItem, ok := k.GetFacility().MapByFacilityId[dbId]
	if !ok {
		t.Fatalf(color.Red("Store().Facility.MapByFacilityId missing the granted facility id=%d"), dbId)
	}
	if storeItem.No != facilityNo {
		t.Fatalf(color.Red("store facility_no: want %d, got %d"), facilityNo, storeItem.No)
	}
	t.Log(color.Green("✓ R1 cheat facility: resp.Facility[1], facilities row, no items row, id equal resp/Store/DB"))
}

// TestCheatFacilityGrantAmount3 (R2): cheat facility amount=3 → response Facility len 3;
// 3 DB rows; 3 DISTINCT ids.
func TestCheatFacilityGrantAmount3(t *testing.T) {
	itemRow, facilityNo := findHighCapFacilityTypeItem(t, 3)

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.CheatItem(itemRow.No, 3)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat facility amount=3 failed: %v"), k.GetLastErr())
	}

	resp, ok := k.LastL2cPacket().(*l2c.FCheatItem)
	if !ok {
		t.Fatalf(color.Red("expected *l2c.FCheatItem, got %T"), k.LastL2cPacket())
	}
	if len(resp.Facility) != 3 {
		t.Fatalf(color.Red("response Facility len: want 3, got %d"), len(resp.Facility))
	}

	ids := dbFacilityIds(t, k, facilityNo)
	if len(ids) != 3 {
		t.Fatalf(color.Red("facilities rows: want 3, got %d"), len(ids))
	}
	seen := map[cms.FFacilityId]bool{}
	for _, id := range ids {
		if id == 0 {
			t.Fatal(color.Red("a granted facility id is zero"))
		}
		if seen[id] {
			t.Fatalf(color.Red("duplicate facility_id %d — ids must be distinct"), id)
		}
		seen[id] = true
	}
	if got := dbCountItems(t, k, itemRow.No); got != 0 {
		t.Fatalf(color.Red("items rows for facility grant: want 0, got %d"), got)
	}
	t.Log(color.Green("✓ R2 cheat facility amount=3: resp.Facility[3], 3 DB rows, 3 distinct ids"))
}

// TestCheatCrewGrant (R3): cheat a crew item → response Crew len 1; after status reload
// GetCrew() has the crew_no; exactly 1 crews row; 0 items rows.
func TestCheatCrewGrant(t *testing.T) {
	itemRow, crewNo := findCrewTypeItem(t)

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// A fresh account already owns the default crews (a crew-type DEFAULT item seeds the
	// crews table); cheating an already-owned crew would trip the MaxAmount cap. Only
	// exercise a crew the account does not already own.
	if crew := k.GetCrew(); crew != nil {
		if _, owned := crew.Map[crewNo]; owned {
			t.Skipf("crew %d already owned via default seed — cannot test a fresh grant", crewNo)
		}
	}

	k.CheatItem(itemRow.No, 1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat crew item failed: %v"), k.GetLastErr())
	}

	resp, ok := k.LastL2cPacket().(*l2c.FCheatItem)
	if !ok {
		t.Fatalf(color.Red("expected *l2c.FCheatItem, got %T"), k.LastL2cPacket())
	}
	if len(resp.Crew) != 1 {
		t.Fatalf(color.Red("response Crew len: want 1, got %d"), len(resp.Crew))
	}
	if resp.Crew[0].No != crewNo {
		t.Fatalf(color.Red("response crew_no: want %d, got %d"), crewNo, resp.Crew[0].No)
	}
	for _, it := range resp.ItemStatus {
		if it.No == itemRow.No {
			t.Fatalf(color.Red("crew grant must NOT appear as co.FItem, got item_no=%d"), it.No)
		}
	}

	if got := dbCountCrews(t, k, crewNo); got != 1 {
		t.Fatalf(color.Red("crews rows: want 1, got %d"), got)
	}
	if got := dbCountItems(t, k, itemRow.No); got != 0 {
		t.Fatalf(color.Red("items rows for a crew grant: want 0, got %d"), got)
	}

	k.ReqCrewStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("crew/status reload failed: %v"), k.GetLastErr())
	}
	if _, ok := k.GetCrew().Map[crewNo]; !ok {
		t.Fatalf(color.Red("Store().Crew missing the granted crew_no=%d"), crewNo)
	}
	t.Log(color.Green("✓ R3 cheat crew: resp.Crew[1], crews row, no items row, Store has crew_no"))
}

// TestCheatExpVault (R4): cheat exp → vaults increment (DB + a value confirmed by reload);
// no facility/crew. Exp stays a vault currency (D2).
func TestCheatExpVault(t *testing.T) {
	expNo := findExpItem(t)
	const grant = 500

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	before := dbVaultAmount(t, k, expNo)

	k.CheatItem(expNo, grant)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat exp failed: %v"), k.GetLastErr())
	}

	resp, ok := k.LastL2cPacket().(*l2c.FCheatItem)
	if !ok {
		t.Fatalf(color.Red("expected *l2c.FCheatItem, got %T"), k.LastL2cPacket())
	}
	if len(resp.Facility) != 0 || len(resp.Crew) != 0 {
		t.Fatalf(color.Red("exp grant must not produce facility/crew, got facility=%d crew=%d"),
			len(resp.Facility), len(resp.Crew))
	}

	after := dbVaultAmount(t, k, expNo)
	if after != before+grant {
		t.Fatalf(color.Red("vaults amount: want %d, got %d"), before+grant, after)
	}
	// Exp lives in vaults, never the facilities/crews tables.
	if got := dbCountItems(t, k, expNo); got != 0 {
		// Exp is a vault item, not an items row.
		t.Fatalf(color.Red("exp grant must not create an items row, got %d"), got)
	}
	t.Log(color.Green("✓ R4 cheat exp: vaults increment, no facility/crew, no items row"))
}

// TestCheatStorageFacilityOpt (R5): cheat a storage-type facility → response opt and DB
// opt JSON both carry storageLevel 1 ({"level":1}).
func TestCheatStorageFacilityOpt(t *testing.T) {
	itemRow, facilityNo := findStorageFacilityTypeItem(t)

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.CheatItem(itemRow.No, 1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat storage facility failed: %v"), k.GetLastErr())
	}

	resp, ok := k.LastL2cPacket().(*l2c.FCheatItem)
	if !ok {
		t.Fatalf(color.Red("expected *l2c.FCheatItem, got %T"), k.LastL2cPacket())
	}
	if len(resp.Facility) != 1 {
		t.Fatalf(color.Red("response Facility len: want 1, got %d"), len(resp.Facility))
	}
	// Whitespace-tolerant: the DB round-trips JSON normalized with a space (`{"level": 1}`),
	// the in-memory marshal may emit `{"level":1}` — collapse spaces before matching.
	if !hasStorageLevel1(resp.Facility[0].Opt) {
		t.Fatalf(color.Red("response opt must carry storageLevel 1, got %q"), resp.Facility[0].Opt)
	}

	_, _, dbOpt := dbFacilityRow(t, k, facilityNo)
	if !hasStorageLevel1(dbOpt) {
		t.Fatalf(color.Red("DB opt must carry storageLevel 1, got %q"), dbOpt)
	}
	t.Log(color.Green("✓ R5 cheat storage facility: resp + DB opt storageLevel==1"))
}

// TestCheatFacilityCrewDecRejected (R6, named code): cheat a NEGATIVE-amount facility or
// crew item → server rejects with serr.CodeFacilityCrewDecUnsupported (asserted by NAME),
// and NO DB mutation happens (facility/crew Dec is out of scope, DD3).
func TestCheatFacilityCrewDecRejected(t *testing.T) {
	facItemRow, facilityNo := findFacilityTypeItem(t)

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	beforeFacilities := dbCountFacilities(t, k, facilityNo)

	k.CheatItem(facItemRow.No, -1)
	if k.GetLastSerr() != serr.CodeFacilityCrewDecUnsupported {
		t.Fatalf(color.Red("negative facility cheat: want CodeFacilityCrewDecUnsupported, got %v (err=%v)"),
			k.GetLastSerr(), k.GetLastErr())
	}
	if got := dbCountFacilities(t, k, facilityNo); got != beforeFacilities {
		t.Fatalf(color.Red("facilities rows mutated on a rejected Dec: was %d, now %d"), beforeFacilities, got)
	}

	// Crew Dec on a fresh clone (a reject may close the session).
	crewItemRow, crewNo := findCrewTypeItem(t)
	kc, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("clone failed: %v"), err)
	}
	beforeCrews := dbCountCrews(t, kc, crewNo)
	kc.CheatItem(crewItemRow.No, -1)
	if kc.GetLastSerr() != serr.CodeFacilityCrewDecUnsupported {
		t.Fatalf(color.Red("negative crew cheat: want CodeFacilityCrewDecUnsupported, got %v (err=%v)"),
			kc.GetLastSerr(), kc.GetLastErr())
	}
	if got := dbCountCrews(t, kc, crewNo); got != beforeCrews {
		t.Fatalf(color.Red("crews rows mutated on a rejected Dec: was %d, now %d"), beforeCrews, got)
	}
	t.Log(color.Green("✓ R6 cheat negative facility/crew: CodeFacilityCrewDecUnsupported, no DB mutation"))
}

// TestCheatFacilityCapBoundary (R7, cap): cheat a facility up to its GetItemMaxAmount,
// then +1 → the +1 is rejected with CodeItemLimitExceeded at the exact boundary.
func TestCheatFacilityCapBoundary(t *testing.T) {
	itemRow, facilityNo, max := findCappedFacilityTypeItem(t)

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// Fill exactly to the cap (owned 0 → max). owned+amount == max passes.
	k.CheatItem(itemRow.No, max)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat to cap (%d) should succeed, got: %v"), max, k.GetLastErr())
	}
	if got := dbCountFacilities(t, k, facilityNo); got != max {
		t.Fatalf(color.Red("facilities at cap: want %d, got %d"), max, got)
	}

	// One more crosses the cap → rejected, no extra row. A reject may close the session,
	// so drive the boundary +1 on a fresh clone.
	kc, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("clone failed: %v"), err)
	}
	kc.CheatItem(itemRow.No, 1)
	if kc.GetLastSerr() != serr.CodeItemLimitExceeded {
		t.Fatalf(color.Red("cheat past cap: want CodeItemLimitExceeded, got %v (err=%v)"),
			kc.GetLastSerr(), kc.GetLastErr())
	}
	if got := dbCountFacilities(t, kc, facilityNo); got != max {
		t.Fatalf(color.Red("facilities after rejected over-cap: want %d (unchanged), got %d"), max, got)
	}
	t.Log(color.Green("✓ R7 cheat facility cap: owned==max passes, +1 → CodeItemLimitExceeded, no extra row"))
}
