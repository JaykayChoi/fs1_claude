package main

import (
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/lobbyd/route/fleet"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"testing"
	"time"
)

// Route-level integration coverage for the Fleet Shipyard build pipeline
// (fleet/buildShip + fleet/getShip), driven end-to-end through the kaiju
// test-bot over httptest — same harness as the fleet/crew suites.
//
// CMS data assumptions (Ship.csv): ship_no 1 = 바르카 (ShipyardLevelLimit 1,
// ShipyardExp 100, ShipbuildingTimeSec 600, materials item 3122 x10 + item 1
// x1000). The two material columns parse as PARALLEL arrays — MaterialItemNos
// "(3122,1)" → [3122, 1], MaterialItemAmounts "(10,1000)" → [10, 1000] — so the
// materials are 목재(Goods, item 3122) x10 and 골드(Money, item 1) x1000. Tests
// read shipRow.MaterialItemNos/Amounts directly rather than hardcoding, so they
// track CMS.

// seedVaultRow UPSERTs a vaults row (Money/Exp live in the vaults table, not
// items). Mirror of storage_test.go's seedItemRow for the vault side: some ship
// materials are Money-typed, and — unlike Goods — a Money cheat is not storage-
// gated, but seeding uniformly by DB keeps the multi-build setup type-agnostic
// and repeatable. The load path does not validate, so seeded amounts survive the
// reload as a grandfathered loaded state.
func seedVaultRow(t *testing.T, userId cms.FUserId, itemNo cms.FItemNo, amount int64) {
	t.Helper()
	// UPSERT by item_no (a fresh account already holds a default 골드 vault row, so
	// this ADDs onto it rather than creating a duplicate item_no row — see the
	// seedItemRow header for why duplicates are dangerous).
	affected, err := wdb.GetDbe().Modify(
		`UPDATE vaults SET amount = amount + ? WHERE user_id = ? AND item_no = ?`,
		amount, userId, itemNo,
	)
	if err != nil {
		t.Fatalf(color.Red("seedVaultRow(no=%d amount=%d) update failed: %v"), itemNo, amount, err)
	}
	if affected == 0 {
		itemId := witem.GenId()
		if _, err := wdb.GetDbe().Modify(
			`INSERT INTO vaults(user_id, item_id, item_no, amount) VALUES (?, ?, ?, ?)`,
			userId, itemId, itemNo, amount,
		); err != nil {
			t.Fatalf(color.Red("seedVaultRow(no=%d amount=%d) insert failed: %v"), itemNo, amount, err)
		}
	}
}

// seedShipMaterials grants `builds` batches of a ship's build materials directly
// into DB (Goods → items, Money/Exp → vaults), enough for `builds` consecutive
// buildShip calls. Goods materials MUST be DB-seeded rather than cheated: a
// storage-less fresh account has capacity 0, so a Goods cheat is blocked by the
// capacity gate (CodeStorageCapacityExceeded). Caller reloads the session
// afterwards so the seeded rows load into the live inventory.
func seedShipMaterials(t *testing.T, userId cms.FUserId, shipRow *cms.FShipRow, builds int64) {
	t.Helper()
	for i, matNo := range shipRow.MaterialItemNos {
		perBuild := int64(1)
		if i < len(shipRow.MaterialItemAmounts) {
			perBuild = int64(shipRow.MaterialItemAmounts[i])
		}
		if matNo == 0 || perBuild <= 0 {
			continue
		}
		amount := perBuild * builds
		if row := cms.Item[matNo]; row != nil && cms.IsVaultType(row.ItemType) {
			seedVaultRow(t, userId, matNo, amount)
		} else {
			seedItemRow(t, userId, matNo, amount)
		}
	}
}

// findLevelGatedShip returns a ship whose ShipyardLevelLimit exceeds the default
// shipyard level (1), for the level-too-low reject, or nil when CMS has none.
func findLevelGatedShip() *cms.FShipRow {
	for _, row := range cms.ShipArr {
		if row.ShipyardLevelLimit > 1 {
			return row
		}
	}
	return nil
}

// itemDiffAmount returns the ItemDiff delta reported for itemNo (0 if absent).
func itemDiffAmount(diff []co.FItem, itemNo cms.FItemNo) (cms.FI64Id, bool) {
	for _, it := range diff {
		if it.No == itemNo {
			return it.Amount, true
		}
	}
	return 0, false
}

// TestShipyardBuildShip covers the buildShip happy path (materials consumed,
// build slot stamped, negative ItemDiff deltas) plus the already-building reject.
func TestShipyardBuildShip(t *testing.T) {
	shipRow := cms.Ship[cms.FShipNo(1)]
	if shipRow == nil {
		t.Skip("ship_no 1 missing in CMS")
	}

	k0, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k0)
	}

	// Seed one build's materials, then reload so the live session inventory holds
	// them (DB seed is invisible to the already-loaded session).
	seedShipMaterials(t, k0.UserId(), shipRow, 1)
	k := reloadFromDb(t, k0)

	k.ReqFleetBuildShip(shipRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("buildShip happy path failed: %v"), k.GetLastErr())
	}
	packet, ok := k.LastL2cPacket().(*l2c.FFleetBuildShip)
	if !ok {
		t.Fatal(color.Red("last packet is not FFleetBuildShip"))
	}
	if packet.Shipyard.BuildingShipNo != shipRow.No {
		t.Fatalf(color.Red("building_ship_no: got %d want %d"),
			packet.Shipyard.BuildingShipNo, shipRow.No)
	}
	if packet.Shipyard.BuildingStartUnixSec == 0 {
		t.Fatal(color.Red("building_start_unix_sec must be non-zero after a build starts"))
	}

	// ItemDiff must carry a strictly-negative delta for every consumed material
	// (a DecStack proto-emits -amount).
	for i, matNo := range shipRow.MaterialItemNos {
		want := int64(1)
		if i < len(shipRow.MaterialItemAmounts) {
			want = int64(shipRow.MaterialItemAmounts[i])
		}
		if matNo == 0 || want <= 0 {
			continue
		}
		got, found := itemDiffAmount(packet.ItemDiff, matNo)
		if !found {
			t.Fatalf(color.Red("ItemDiff missing material %d: %+v"), matNo, packet.ItemDiff)
		}
		if int64(got) != -want {
			t.Fatalf(color.Red("ItemDiff material %d delta: got %d want %d"), matNo, got, -want)
		}
	}

	// Reject: one build at a time — a second buildShip while a build is in
	// progress rejects with CodeShipyardBusy (handle:toast, session stays open).
	k.ReqFleetBuildShip(shipRow.No)
	if k.GetLastSerr() != serr.CodeShipyardBusy {
		t.Fatalf(color.Red("second build: want ShipyardBusy, got %v (err=%v)"),
			k.GetLastSerr(), k.GetLastErr())
	}
}

// TestShipyardBuildShipRejects covers the buildShip validation rejects:
// level-too-low, insufficient materials, and unknown ship_no. The first two are
// handle:toast (session stays open); the unknown-ship InvalidParam is
// handle:close, so it runs LAST.
func TestShipyardBuildShipRejects(t *testing.T) {
	ship1 := cms.Ship[cms.FShipNo(1)]
	if ship1 == nil {
		t.Skip("ship_no 1 missing in CMS")
	}

	k0, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k0)
	}

	// Level too low: a ship whose ShipyardLevelLimit exceeds the default shipyard
	// level (1). The level check runs BEFORE the material check in handleBuildShip,
	// so no materials are needed to exercise it.
	if gated := findLevelGatedShip(); gated != nil {
		k0.ReqFleetBuildShip(gated.No)
		if k0.GetLastSerr() != serr.CodeShipyardLevelTooLow {
			t.Fatalf(color.Red("level-gated build (ship %d, limit %d): want ShipyardLevelTooLow, got %v (err=%v)"),
				gated.No, gated.ShipyardLevelLimit, k0.GetLastSerr(), k0.GetLastErr())
		}
	} else {
		t.Log("skip level-too-low: no ship with ShipyardLevelLimit > 1 in CMS")
	}

	// Insufficient materials: a fresh account has no Goods material (only a default
	// 골드 stack), so building ship_no 1 short-circuits on the missing material.
	k0.ReqFleetBuildShip(ship1.No)
	if k0.GetLastSerr() != serr.CodeInsufficientItem {
		t.Fatalf(color.Red("materialless build: want InsufficientItem, got %v (err=%v)"),
			k0.GetLastSerr(), k0.GetLastErr())
	}

	// Unknown ship_no → CodeInvalidParam (handle:close). Runs last since it closes
	// the session server-side.
	k0.ReqFleetBuildShip(cms.FShipNo(99999))
	if k0.GetLastSerr() != serr.CodeInvalidParam {
		t.Fatalf(color.Red("unknown ship build: want InvalidParam, got %v (err=%v)"),
			k0.GetLastSerr(), k0.GetLastErr())
	}
}

// ── 선창 (cargo) fallback on buildShip — the bug fix ──────────────────────────────────
//
// When the FirstFleet is docked at the homestead, ship building must count the fleet's 선창
// (cargo) toward the material cost — itemstore-first, cargo for the shortfall — exactly as
// facility/buy already does. These route-level tests mirror facility_cargo_test.go's harness
// (dockedBotWithStorage / item.loadCargo moves itemstore goods into the docked fleet's hold;
// dbCargoAmount reads the authoritative persisted cargo — the kaiju bot does not apply the
// buildShip response's optional Fleet field). They exercise the real handleBuildShip →
// SaveBuildShip (items → shipyards → fleets in one tx) path.

// shipGoodsMaterial returns the ship's SINGLE goods material (itemNo, per-build need) and
// pre-funds every NON-goods (Money/Exp, e.g. 골드×1000) material into the store so that only
// the goods material gates the build (골드 is never in 선창, so it is irrelevant to cargo
// fallback). Skips the test when the ship's cost is not exactly one goods material.
func shipGoodsMaterial(t *testing.T, k *kaiju.FKaiju, shipRow *cms.FShipRow) (cms.FItemNo, int) {
	t.Helper()
	var goodsNo cms.FItemNo
	goodsNeed := 0
	goodsCount := 0
	for i, matNo := range shipRow.MaterialItemNos {
		need := 1
		if i < len(shipRow.MaterialItemAmounts) {
			need = int(shipRow.MaterialItemAmounts[i])
		}
		if matNo == 0 || need <= 0 {
			continue
		}
		row, ok := cms.Item[matNo]
		if !ok {
			continue
		}
		if row.ItemType == cms.ItemTypeGoods {
			goodsNo = matNo
			goodsNeed = need
			goodsCount++
			continue
		}
		// Non-goods (Money 골드 / Exp) material — top it up so it never gates the build. A
		// fresh account already holds default 골드×1000; this extra cheat keeps the test robust
		// if CMS raises the Money cost. Money is not storage-capacity-gated.
		k.CheatItem(matNo, need)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("pre-fund non-goods ship material %d failed: %v"), matNo, k.GetLastErr())
		}
	}
	if goodsCount != 1 {
		t.Skipf("ship %d cost is not exactly one goods material (got %d) — cargo test N/A", shipRow.No, goodsCount)
	}
	return goodsNo, goodsNeed
}

// TestShipyardMaterialArraysEqualLength is the D1 fold-divergence gate: build_ship folds the
// parallel (MaterialItemNos, MaterialItemAmounts) arrays via witem.FoldMaterialNeeds, whose
// default-missing-amount=1 rule would SILENTLY mis-cost a row whose two arrays differ in
// length. Asserting every cms.Ship row has equal-length arrays proves that default never
// fires in production, so build_ship may safely reuse the shared fold.
func TestShipyardMaterialArraysEqualLength(t *testing.T) {
	if len(cms.ShipArr) == 0 {
		t.Skip("no ship rows in CMS")
	}
	for _, row := range cms.ShipArr {
		if len(row.MaterialItemNos) != len(row.MaterialItemAmounts) {
			t.Errorf(color.Red("ship %d: MaterialItemNos len %d != MaterialItemAmounts len %d — "+
				"FoldMaterialNeeds default-missing-amount=1 would mis-cost this row"),
				row.No, len(row.MaterialItemNos), len(row.MaterialItemAmounts))
		}
	}
}

// TestShipyardBuildShipCargoAllFromCargo (AC1): docked, itemstore goods = 0, the whole goods
// cost sits in the docked fleet's 선창. The build must draw the ENTIRE goods cost from cargo,
// succeed, persist items + shipyards + fleets atomically, and return the updated Fleet.
func TestShipyardBuildShipCargoAllFromCargo(t *testing.T) {
	shipRow := cms.Ship[cms.FShipNo(1)]
	if shipRow == nil {
		t.Skip("ship_no 1 missing in CMS")
	}
	k, idx := dockedBotWithStorage(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	goodsNo, need := shipGoodsMaterial(t, k, shipRow)

	const cargoAmt = 80 // > need, so a surviving surplus slot remains after the draw
	k.CheatItem(goodsNo, cargoAmt)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat goods failed: %v"), k.GetLastErr())
	}
	k.ReqItemLoadCargo(idx, goodsNo, cargoAmt) // itemstore → 0, cargo → 80
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("loadCargo failed: %v"), k.GetLastErr())
	}
	if got := authoritativeCount(t, k, goodsNo); got != 0 {
		t.Fatalf(color.Red("setup: itemstore goods should be 0, got %d"), got)
	}

	k.ReqFleetBuildShip(shipRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("docked all-from-cargo build should succeed, got: %v"), k.GetLastErr())
	}
	resp, ok := k.LastL2cPacket().(*l2c.FFleetBuildShip)
	if !ok {
		t.Fatalf(color.Red("expected FFleetBuildShip response, got %T"), k.LastL2cPacket())
	}
	// cargo changed → the updated Fleet rides the response (fleet_idx != 0).
	if resp.Fleet.No == 0 {
		t.Fatal(color.Red("response must carry the updated Fleet when cargo was drawn"))
	}
	// 선창 drained by exactly `need`; itemstore still 0 (cost came entirely from cargo).
	if got := dbCargoAmount(t, k, idx, goodsNo); got != int64(cargoAmt-need) {
		t.Fatalf(color.Red("cargo goods after build: want %d, got %d"), cargoAmt-need, got)
	}
	if got := authoritativeCount(t, k, goodsNo); got != 0 {
		t.Fatalf(color.Red("itemstore goods must remain 0 (drawn from cargo), got %d"), got)
	}
	// The response Fleet the client ingests carries the same post-draw cargo.
	var respAmt int64 = -1
	for _, cg := range resp.Fleet.Cargos {
		if cg.ItemNo == goodsNo {
			respAmt = cg.Amount
			break
		}
	}
	if respAmt != int64(cargoAmt-need) {
		t.Fatalf(color.Red("response Fleet cargo for %d: want %d, got %d"), goodsNo, cargoAmt-need, respAmt)
	}
	t.Log(color.Green("✓ 선창 fallback buildShip(정박) 전량 cargo: itemstore 0 → 성공, cargo 차감, Fleet 응답 동봉"))
}

// TestShipyardBuildShipCargoNotDockedRejects (AC2): the fleet carries the goods in cargo but
// is NOT docked (mid-voyage), so cargo is NOT counted; the build rejects with
// CodeInsufficientItem and leaves the cargo untouched (byte-identical to the itemstore-only path).
func TestShipyardBuildShipCargoNotDockedRejects(t *testing.T) {
	shipRow := cms.Ship[cms.FShipNo(1)]
	if shipRow == nil {
		t.Skip("ship_no 1 missing in CMS")
	}
	k, idx := dockedBotWithStorage(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	goodsNo, need := shipGoodsMaterial(t, k, shipRow)

	// Load the whole goods cost into cargo while docked, then start a voyage (not docked).
	k.CheatItem(goodsNo, need)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat goods failed: %v"), k.GetLastErr())
	}
	k.ReqItemLoadCargo(idx, goodsNo, int32(need))
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("loadCargo failed: %v"), k.GetLastErr())
	}
	_, _, dx, dy := findReachableTradablePort(t)
	if dx == 0 && dy == 0 {
		t.Skip("no navigable dock tile to start a voyage")
	}
	k.ReqFleetStatus()
	k.ReqFleetTarget(idx, dx, dy) // start voyage, do NOT arrive → not docked
	if k.GetLastErr() != nil {
		t.Skipf("cannot target dock (%d,%d): %v", dx, dy, k.GetLastErr())
	}

	k.ReqFleetBuildShip(shipRow.No)
	if k.GetLastSerr() != serr.CodeInsufficientItem {
		t.Fatalf(color.Red("not-docked build with cargo-only goods: want CodeInsufficientItem, got %v"),
			k.GetLastSerr())
	}
	if got := dbCargoAmount(t, k, idx, goodsNo); got != int64(need) {
		t.Fatalf(color.Red("cargo must be unchanged on a rejected build, want %d got %d"), need, got)
	}
	t.Log(color.Green("✓ 선창 fallback buildShip(미정박) 거부: cargo 미집계 → InsufficientItem, cargo 불변"))
}

// TestShipyardBuildShipCargoPartialSplit (AC3): the core novel logic — itemstore covers PART
// of the goods cost, 선창 the rest. The build draws itemstore FIRST (invPart), then the
// remainder from cargo; both end at 0 and invPart+cargoPart == need.
func TestShipyardBuildShipCargoPartialSplit(t *testing.T) {
	shipRow := cms.Ship[cms.FShipNo(1)]
	if shipRow == nil {
		t.Skip("ship_no 1 missing in CMS")
	}
	k, idx := dockedBotWithStorage(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	goodsNo, need := shipGoodsMaterial(t, k, shipRow)
	if need < 2 {
		t.Skip("goods need < 2 — cannot split itemstore/cargo")
	}

	invPart := need / 2
	cargoPart := need - invPart // invPart + cargoPart == need by construction
	k.CheatItem(goodsNo, need)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat goods failed: %v"), k.GetLastErr())
	}
	k.ReqItemLoadCargo(idx, goodsNo, int32(cargoPart)) // itemstore → invPart, cargo → cargoPart
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("loadCargo failed: %v"), k.GetLastErr())
	}
	if got := authoritativeCount(t, k, goodsNo); got != invPart {
		t.Fatalf(color.Red("setup: itemstore should hold %d, got %d"), invPart, got)
	}
	if got := dbCargoAmount(t, k, idx, goodsNo); got != int64(cargoPart) {
		t.Fatalf(color.Red("setup: cargo should hold %d, got %d"), cargoPart, got)
	}

	k.ReqFleetBuildShip(shipRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("partial-split build should succeed, got: %v"), k.GetLastErr())
	}
	resp, ok := k.LastL2cPacket().(*l2c.FFleetBuildShip)
	if !ok {
		t.Fatalf(color.Red("expected FFleetBuildShip response, got %T"), k.LastL2cPacket())
	}
	// itemstore part appears as a negative ItemDiff delta of exactly invPart (proves invPart).
	if got, found := itemDiffAmount(resp.ItemDiff, goodsNo); !found || int64(got) != -int64(invPart) {
		t.Fatalf(color.Red("ItemDiff goods delta: want %d (found=%v), got %d"), -invPart, found, got)
	}
	if got := authoritativeCount(t, k, goodsNo); got != 0 {
		t.Fatalf(color.Red("itemstore should be 0 (drawn first), got %d"), got)
	}
	if got := dbCargoAmount(t, k, idx, goodsNo); got != 0 {
		t.Fatalf(color.Red("cargo should be 0 (took the shortfall), got %d"), got)
	}
	t.Log(color.Green("✓ 선창 fallback buildShip 부분 분할: itemstore 우선 차감 후 잔여 cargo 차감"))
}

// TestShipyardBuildShipCargoWarehouseCoversAll (AC4): docked, but the itemstore alone covers
// the whole goods cost while 선창 also holds some. The itemstore is drawn, 선창 is UNTOUCHED,
// cargoChanged == false, so NO fleets row is written and NO Fleet rides the response.
func TestShipyardBuildShipCargoWarehouseCoversAll(t *testing.T) {
	shipRow := cms.Ship[cms.FShipNo(1)]
	if shipRow == nil {
		t.Skip("ship_no 1 missing in CMS")
	}
	k, idx := dockedBotWithStorage(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	goodsNo, need := shipGoodsMaterial(t, k, shipRow)

	const cargoAmt = 80
	warehouseAmt := need + 10 // itemstore alone covers the cost
	k.CheatItem(goodsNo, warehouseAmt+cargoAmt)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat goods failed: %v"), k.GetLastErr())
	}
	k.ReqItemLoadCargo(idx, goodsNo, cargoAmt) // itemstore → warehouseAmt, cargo → cargoAmt
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("loadCargo failed: %v"), k.GetLastErr())
	}
	if got := authoritativeCount(t, k, goodsNo); got != warehouseAmt {
		t.Fatalf(color.Red("setup: itemstore should hold %d, got %d"), warehouseAmt, got)
	}

	k.ReqFleetBuildShip(shipRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("warehouse-covers-all build should succeed, got: %v"), k.GetLastErr())
	}
	resp, ok := k.LastL2cPacket().(*l2c.FFleetBuildShip)
	if !ok {
		t.Fatalf(color.Red("expected FFleetBuildShip response, got %T"), k.LastL2cPacket())
	}
	// cargoChanged == false → NO Fleet in the response (fleet_idx 0 sentinel).
	if resp.Fleet.No != 0 {
		t.Fatalf(color.Red("response must NOT carry a Fleet when cargo was untouched, got fleet No %d"), resp.Fleet.No)
	}
	// itemstore drawn by exactly `need`; 선창 UNTOUCHED at cargoAmt.
	if got := authoritativeCount(t, k, goodsNo); got != warehouseAmt-need {
		t.Fatalf(color.Red("itemstore after build: want %d, got %d"), warehouseAmt-need, got)
	}
	if got := dbCargoAmount(t, k, idx, goodsNo); got != cargoAmt {
		t.Fatalf(color.Red("cargo must be UNTOUCHED (warehouse covered all), want %d got %d"), cargoAmt, got)
	}
	t.Log(color.Green("✓ 선창 fallback buildShip 창고 전액 충당: itemstore 차감, 선창 불변, Fleet 미동봉"))
}

// TestShipyardBuildShipCargoCombinedInsufficient (AC5): docked, but itemstore + 선창 combined
// still fall short of the goods cost → REJECT CodeInsufficientItem (distinct from the
// not-docked AC2 reject), and nothing is written.
func TestShipyardBuildShipCargoCombinedInsufficient(t *testing.T) {
	shipRow := cms.Ship[cms.FShipNo(1)]
	if shipRow == nil {
		t.Skip("ship_no 1 missing in CMS")
	}
	k, idx := dockedBotWithStorage(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	goodsNo, need := shipGoodsMaterial(t, k, shipRow)
	if need < 2 {
		t.Skip("goods need < 2 — cannot make a combined-insufficient split")
	}

	total := need - 1 // itemstore + cargo combined is one short of the cost
	invPart := total / 2
	cargoPart := total - invPart
	k.CheatItem(goodsNo, total)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat goods failed: %v"), k.GetLastErr())
	}
	if cargoPart > 0 {
		k.ReqItemLoadCargo(idx, goodsNo, int32(cargoPart)) // itemstore → invPart, cargo → cargoPart
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("loadCargo failed: %v"), k.GetLastErr())
		}
	}

	k.ReqFleetBuildShip(shipRow.No)
	if k.GetLastSerr() != serr.CodeInsufficientItem {
		t.Fatalf(color.Red("combined-insufficient build: want CodeInsufficientItem, got %v (err=%v)"),
			k.GetLastSerr(), k.GetLastErr())
	}
	// Nothing written: cargo unchanged.
	if got := dbCargoAmount(t, k, idx, goodsNo); got != int64(cargoPart) {
		t.Fatalf(color.Red("cargo must be unchanged on a rejected build, want %d got %d"), cargoPart, got)
	}
	if got := authoritativeCount(t, k, goodsNo); got != invPart {
		t.Fatalf(color.Red("itemstore must be unchanged on a rejected build, want %d got %d"), invPart, got)
	}
	t.Log(color.Green("✓ 선창 fallback buildShip 합산 부족 거부: itemstore+cargo < 비용 → InsufficientItem, 불변"))
}

// TestShipyardGetShip covers getShip: not-building reject, still-building
// (too-early) reject, and the happy collect after the build time elapses — then
// verifies the freed slot lets a subsequent build start.
func TestShipyardGetShip(t *testing.T) {
	shipRow := cms.Ship[cms.FShipNo(1)]
	if shipRow == nil {
		t.Skip("ship_no 1 missing in CMS")
	}

	k0, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k0)
	}

	// Nothing building → CodeShipNotBuilding (handle:toast).
	k0.ReqFleetGetShip()
	if k0.GetLastSerr() != serr.CodeShipNotBuilding {
		t.Fatalf(color.Red("getShip with nothing building: want ShipNotBuilding, got %v (err=%v)"),
			k0.GetLastSerr(), k0.GetLastErr())
	}

	// Seed enough for TWO builds up front so the post-collect "build again" needs
	// no second reload (which would run under the advanced test clock).
	seedShipMaterials(t, k0.UserId(), shipRow, 2)
	k := reloadFromDb(t, k0)

	// Start a build under the REAL clock so BuildingStartTime ≈ now.
	k.ReqFleetBuildShip(shipRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("setup build failed: %v"), k.GetLastErr())
	}
	buildResp, ok := k.LastL2cPacket().(*l2c.FFleetBuildShip)
	if !ok {
		t.Fatal(color.Red("setup: last packet is not FFleetBuildShip"))
	}
	prevExp := buildResp.Shipyard.Exp

	// Too early: the build time has not elapsed → CodeShipStillBuilding.
	k.ReqFleetGetShip()
	if k.GetLastSerr() != serr.CodeShipStillBuilding {
		t.Fatalf(color.Red("immediate getShip: want ShipStillBuilding, got %v (err=%v)"),
			k.GetLastSerr(), k.GetLastErr())
	}

	// Advance the fleet-package clock past ShipbuildingTimeSec so the build reads
	// as finished. Restore in cleanup.
	fleet.SetNowFn(func() time.Time {
		return time.Now().Add(time.Duration(shipRow.ShipbuildingTimeSec+10) * time.Second)
	})
	defer fleet.RestoreNowFn()

	k.ReqFleetGetShip()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("getShip after build elapsed failed: %v"), k.GetLastErr())
	}
	getResp, ok := k.LastL2cPacket().(*l2c.FFleetGetShip)
	if !ok {
		t.Fatal(color.Red("last packet is not FFleetGetShip"))
	}
	if getResp.Ship.No != shipRow.No {
		t.Fatalf(color.Red("collected ship no: got %d want %d"), getResp.Ship.No, shipRow.No)
	}
	if getResp.Ship.FleetIdx != 0 {
		t.Fatalf(color.Red("collected ship fleet_idx: got %d want 0"), getResp.Ship.FleetIdx)
	}
	if getResp.Shipyard.BuildingShipNo != 0 {
		t.Fatalf(color.Red("build slot must be freed after collect, got building_ship_no %d"),
			getResp.Shipyard.BuildingShipNo)
	}
	if getResp.Shipyard.Exp != prevExp+shipRow.ShipyardExp {
		t.Fatalf(color.Red("shipyard exp: got %d want %d (prev %d + ShipyardExp %d)"),
			getResp.Shipyard.Exp, prevExp+shipRow.ShipyardExp, prevExp, shipRow.ShipyardExp)
	}

	// The freed slot must accept a new build immediately (materials for the second
	// batch were seeded up front, so the same session still holds them).
	k.ReqFleetBuildShip(shipRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("build after collect failed: %v"), k.GetLastErr())
	}
	rebuild, ok := k.LastL2cPacket().(*l2c.FFleetBuildShip)
	if !ok {
		t.Fatal(color.Red("rebuild: last packet is not FFleetBuildShip"))
	}
	if rebuild.Shipyard.BuildingShipNo != shipRow.No {
		t.Fatalf(color.Red("rebuild building_ship_no: got %d want %d"),
			rebuild.Shipyard.BuildingShipNo, shipRow.No)
	}
}
