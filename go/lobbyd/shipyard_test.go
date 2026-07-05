package main

import (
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
