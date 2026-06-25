package main

import (
	"database/sql"
	"fs1/cms"
	"fs1/common/color"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
	"fs1/proto/l2c"
	"fs1/serr"
	"testing"

	"fs1/botm/kaiju"
)

// facility_cargo_test.go — route-level (server + dev DB) tests for the 선창 (cargo)
// fallback on a facility material consume: when the itemstore is short AND the
// FirstFleet is docked at the homestead (CMS port No.1), the shortfall is drawn from
// the fleet's cargo. These are the end-to-end counterpart to the pure-arithmetic
// witem.splitConsume / genv.DecrementCargo unit tests and to the localbackend mirror's
// RunLocalFacilityTests cargo cases — exercising the real handleBuy → SaveFacilityBuy
// (items + fleets in one tx, lock order items → facilities → fleets) path.
//
// The facility/buy path is chosen because a buyable facility with a GOODS build
// material (loadable into cargo) exists in CMS; trade/buy gold materials are Money and
// never live in cargo. Harness reused from cargo_test.go (dockedBotWithStorage / the
// item/loadCargo flow that moves itemstore goods into the docked fleet's hold).

// findCargoTestableFacility returns a buyable facility whose build cost is a SINGLE
// goods material (so the whole cost can be parked in cargo), with that material's
// itemNo and per-buy amount. Non-Storage so it can't collide with the seeded storage's
// per-item count cap. Skips when CMS has no such facility.
func findCargoTestableFacility(t *testing.T) (*cms.FFacilityRow, cms.FItemNo, int) {
	t.Helper()
	for _, row := range cms.FacilityArr {
		if row.ItemNoRow == nil { // not buyable (no backing item)
			continue
		}
		if row.FacilityType == cms.FacilityTypeStorage { // avoid the seeded-storage count cap
			continue
		}
		if len(row.MaterialItemNos) != 1 {
			continue
		}
		matNo := row.MaterialItemNos[0]
		matRow, ok := cms.Item[matNo]
		if !ok || matRow.ItemType != cms.ItemTypeGoods {
			continue
		}
		amount := 1
		if len(row.MaterialItemAmounts) > 0 {
			amount = int(row.MaterialItemAmounts[0])
		}
		// Fits the level-1 storage capacity (100) and the cargo cap (100) with margin.
		if amount < 1 || amount > 40 {
			continue
		}
		return row, matNo, amount
	}
	t.Skip("no buyable single-goods-material facility in CMS for the cargo-fallback test")
	return nil, 0, 0
}

// dbCargoAmount reads the FirstFleet's persisted cargo amount for itemNo STRAIGHT from
// the fleets row (authoritative — the kaiju bot does not apply the facility response's
// optional Fleet field, so an in-memory read would be stale). Reuses the production
// genv.UnmarshalCargo + genv.CargoAmountByNo so the assertion shares the server's parse.
func dbCargoAmount(t *testing.T, k *kaiju.FKaiju, fleetIdx cms.FDefaultFleetNo, itemNo cms.FItemNo) int64 {
	t.Helper()
	var ns sql.NullString
	err := wdb.GetDbe().QueryRow(
		"SELECT cargo FROM fleets WHERE user_id = ? AND fleet_idx = ?",
		k.UserId(), fleetIdx).Scan(&ns)
	if err != nil {
		t.Fatalf(color.Red("read-back fleets.cargo failed: %v"), err)
	}
	cargo, err := genv.UnmarshalCargo(ns)
	if err != nil {
		t.Fatalf(color.Red("unmarshal fleets.cargo failed: %v"), err)
	}
	return genv.CargoAmountByNo(cargo, itemNo)
}

// TestFacilityBuyCargoFallbackDocked: itemstore fully drained into the docked fleet's
// cargo, then buy. The server must draw the ENTIRE material cost from cargo (invPart 0,
// cargoPart = amount), succeed, persist items + fleets atomically, and return the
// updated Fleet (cargo changed → non-zero fleet idx in the response).
func TestFacilityBuyCargoFallbackDocked(t *testing.T) {
	k, idx := dockedBotWithStorage(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	row, matNo, amount := findCargoTestableFacility(t)

	// Put the whole material cost in cargo, leaving the itemstore empty for that good.
	k.CheatItem(matNo, amount)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat material failed: %v"), k.GetLastErr())
	}
	k.ReqItemLoadCargo(idx, matNo, int32(amount))
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("loadCargo failed: %v"), k.GetLastErr())
	}
	if got := authoritativeCount(t, k, matNo); got != 0 {
		t.Fatalf(color.Red("setup: itemstore should be 0 after loading all into cargo, got %d"), got)
	}
	if got := dbCargoAmount(t, k, idx, matNo); got != int64(amount) {
		t.Fatalf(color.Red("setup: cargo should hold %d, got %d"), amount, got)
	}

	k.ReqFacilityBuy(row.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("docked cargo-fallback buy should succeed, got: %v"), k.GetLastErr())
	}

	resp, ok := k.LastL2cPacket().(*l2c.FFacilityBuy)
	if !ok {
		t.Fatalf(color.Red("expected FFacilityBuy response, got %T"), k.LastL2cPacket())
	}
	// The updated Fleet rides the response ONLY when cargo changed; fleet_idx 0 is the
	// "no fleet update" sentinel (DefaultFleet No is 1).
	if resp.Fleet.No == 0 {
		t.Fatal(color.Red("response must carry the updated Fleet when cargo was drawn (fleet_idx != 0)"))
	}
	// Cargo drained, itemstore still empty — the cost came entirely from cargo.
	if got := dbCargoAmount(t, k, idx, matNo); got != 0 {
		t.Fatalf(color.Red("cargo should be drained to 0 after the buy, got %d"), got)
	}
	if got := authoritativeCount(t, k, matNo); got != 0 {
		t.Fatalf(color.Red("itemstore must remain 0 (cost drawn from cargo), got %d"), got)
	}
	t.Log(color.Green("✓ 선창 fallback Buy(docked): itemstore 0 + cargo 보충 → 성공, cargo 차감, Fleet 응답 동봉"))
}

// TestFacilityBuyCargoFallbackPartialSplit: itemstore covers PART of the cost, cargo
// the rest. The server must draw the itemstore FIRST (invPart = min(need, inv)) then the
// remainder from cargo — both end at 0.
func TestFacilityBuyCargoFallbackPartialSplit(t *testing.T) {
	k, idx := dockedBotWithStorage(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	row, matNo, amount := findCargoTestableFacility(t)
	if amount < 2 {
		t.Skip("material amount < 2 — cannot split itemstore/cargo")
	}

	// itemstore keeps 1; the rest (amount-1) goes to cargo.
	k.CheatItem(matNo, amount)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat material failed: %v"), k.GetLastErr())
	}
	k.ReqItemLoadCargo(idx, matNo, int32(amount-1))
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("loadCargo failed: %v"), k.GetLastErr())
	}
	if got := authoritativeCount(t, k, matNo); got != 1 {
		t.Fatalf(color.Red("setup: itemstore should hold 1, got %d"), got)
	}
	if got := dbCargoAmount(t, k, idx, matNo); got != int64(amount-1) {
		t.Fatalf(color.Red("setup: cargo should hold %d, got %d"), amount-1, got)
	}

	k.ReqFacilityBuy(row.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("partial-split cargo-fallback buy should succeed, got: %v"), k.GetLastErr())
	}

	// itemstore drained first (1 → 0), cargo took the remaining (amount-1 → 0).
	if got := authoritativeCount(t, k, matNo); got != 0 {
		t.Fatalf(color.Red("itemstore should be 0 (drawn first), got %d"), got)
	}
	if got := dbCargoAmount(t, k, idx, matNo); got != 0 {
		t.Fatalf(color.Red("cargo should be 0 (took the shortfall), got %d"), got)
	}
	t.Log(color.Green("✓ 선창 fallback Buy(docked) 부분 분할: itemstore 우선 차감 후 잔여 cargo 차감"))
}

// TestFacilityBuyCargoFallbackNotDockedRejects: the regression guard — the fleet carries
// the material in cargo but is NOT docked (mid-voyage), so cargo is NOT counted; the buy
// must reject with CodeInsufficientItem and leave the cargo untouched (byte-identical to
// the pre-feature itemstore-only path).
func TestFacilityBuyCargoFallbackNotDockedRejects(t *testing.T) {
	k, idx := dockedBotWithStorage(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	row, matNo, amount := findCargoTestableFacility(t)

	// Load the whole cost into cargo while still docked, then start a voyage so the
	// fleet is no longer docked when the buy runs.
	k.CheatItem(matNo, amount)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat material failed: %v"), k.GetLastErr())
	}
	k.ReqItemLoadCargo(idx, matNo, int32(amount))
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

	k.ReqFacilityBuy(row.No)
	if k.GetLastSerr() != serr.CodeInsufficientItem {
		t.Fatalf(color.Red("not-docked buy with cargo-only cost: want CodeInsufficientItem, got %v"),
			k.GetLastSerr())
	}
	// Cargo must be unchanged — a rejected buy writes nothing.
	if got := dbCargoAmount(t, k, idx, matNo); got != int64(amount) {
		t.Fatalf(color.Red("cargo must be unchanged on a rejected buy, want %d got %d"), amount, got)
	}
	t.Log(color.Green("✓ 선창 fallback Buy(미정박) 거부: cargo 미집계 → InsufficientItem, cargo 불변"))
}

// findTwoFacilityCrews returns two DISTINCT facility-assign-type crews (to crew two
// contending facilities), skipping when CMS has fewer than two.
func findTwoFacilityCrews(t *testing.T) (*cms.FCrewRow, *cms.FCrewRow) {
	t.Helper()
	var crews []*cms.FCrewRow
	for _, row := range cms.CrewArr {
		if row.CrewAssignType == cms.CrewAssignTypeFacility {
			crews = append(crews, row)
			if len(crews) == 2 {
				return crews[0], crews[1]
			}
		}
	}
	t.Skip("need 2 facility-type crews in CMS for the two-facility settle test")
	return nil, nil
}

// TestFacilityStatusSettleCargoFallbackTwoFacility is the route-level server mirror of the
// localbackend two-facility/one-cargo-slot settle double-spend test — the highest-risk economy
// path (an intra-batch cargo double-spend would be an exploit). Two crewed mills (recipe 30,
// 1 wheat/cycle) are both clock-backdated well past the cargo supply; the itemstore holds 0
// wheat and the docked fleet's cargo holds exactly 10. settleAllFacilities settles in
// facility_id ASCENDING order, so the lower-id mill A drains all 10 from cargo (material-
// limited to 10 produced) and the higher-id mill B is STARVED — proving the cumulative
// consumedCargo map stops B from re-drawing the cargo A already consumed (cargo ends at
// exactly 0, never negative; B produces 0). It also exercises the all-cargo settle path
// (mergedDiff is empty, so the handler's `!IsEmptyItemDiff` guard skips ValidateDiff and
// still writes the merged cargo delta).
func TestFacilityStatusSettleCargoFallbackTwoFacility(t *testing.T) {
	const wheatItemNo cms.FItemNo = 3000 // recipe 30's single goods material (1 per cycle)
	const cargoWheat = 10                // exactly enough for ONE mill's full draw
	const backdateCycles int32 = 20      // > cargoWheat, so mill A is material-limited to 10

	millRow := requireBuyableProductionFacility(t, millFacilityNo)
	recipe := requireProductionRecipe(t, millRecipe30No, millFacilityNo)
	crewA, crewB := findTwoFacilityCrews(t)

	// Custom two-crew bot: grant BOTH facility crews to k0, THEN clone so the fresh
	// session's crew store contains both (the item pipeline writes the crews row to DB only).
	k0, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k0)
	}
	if err := grantCrew(k0, crewA); err != nil {
		t.Fatalf(color.Red("grant crew A failed: %v"), err)
	}
	if err := grantCrew(k0, crewB); err != nil {
		t.Fatalf(color.Red("grant crew B failed: %v"), err)
	}
	k, err := prepareDevCloneToPlay(k0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	idx := firstFleetIdx(t, k)

	// Storage (cheated high) so the itemstore can briefly hold the wheat before it is loaded
	// into cargo — recipe materials are capacity-gated Goods.
	k, storageId := buyStorage(t, k)
	placeFacility(t, k, storageId, 5, 5)
	k.ReqCheatStorageLevel(maxStorageLevel(t))
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat storage level failed: %v"), k.GetLastErr())
	}

	// Mill A (bought first → lower facility_id, settles first) and Mill B.
	millA := buyAndPlaceProductionFacility(t, k, millRow, 10, 10)
	millB := buyAndPlaceProductionFacility(t, k, millRow, 20, 20)
	if millA >= millB {
		t.Fatalf(color.Red("expected mill A id (%d) < mill B id (%d) (snowflake monotonic)"), millA, millB)
	}

	// Crew + recipe + backdated clock on BOTH (a crewed changeProduction stamps the clock;
	// the cheat then backdates it past the cargo supply so each WANTS more wheat than cargo holds).
	mills := []struct {
		id   cms.FFacilityId
		crew cms.FCrewNo
	}{{millA, crewA.No}, {millB, crewB.No}}
	for _, m := range mills {
		k.ReqFacilityAssignCrew(m.id, m.crew)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("assign crew to %d failed: %v"), m.id, k.GetLastErr())
		}
		k.ReqFacilityChangeProduction(m.id, millRecipe30No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("changeProduction on %d failed: %v"), m.id, k.GetLastErr())
		}
		k.ReqCheatFacilityProducingStart(m.id, backdateCycles*recipe.DurationSec)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("backdate %d failed: %v"), m.id, k.GetLastErr())
		}
	}

	// itemstore wheat = 0; docked fleet cargo wheat = 10 (exactly one mill's worth).
	k.CheatItem(wheatItemNo, cargoWheat)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat wheat failed: %v"), k.GetLastErr())
	}
	k.ReqItemLoadCargo(idx, wheatItemNo, int32(cargoWheat))
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("load wheat to cargo failed: %v"), k.GetLastErr())
	}
	if got := authoritativeCount(t, k, wheatItemNo); got != 0 {
		t.Fatalf(color.Red("setup: itemstore wheat should be 0, got %d"), got)
	}
	if got := dbCargoAmount(t, k, idx, wheatItemNo); got != int64(cargoWheat) {
		t.Fatalf(color.Red("setup: cargo wheat should be %d, got %d"), cargoWheat, got)
	}

	// Batch settle. A (lower id) drains the cargo; B is starved.
	k.ReqFacilityStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/status settle failed: %v"), k.GetLastErr())
	}

	// No double-spend: cargo drained to EXACTLY 0 (never negative), the merged draw was one
	// slot's worth — mill A produced 10 (material-limited by the 10 wheat), mill B produced 0.
	if got := dbCargoAmount(t, k, idx, wheatItemNo); got != 0 {
		t.Fatalf(color.Red("cargo wheat must be 0 after the contested settle (no double-spend), got %d"), got)
	}
	snapA := facilityField(t, k, millA)
	snapB := facilityField(t, k, millB)
	if snapA.ProducedCount != int32(cargoWheat) {
		t.Fatalf(color.Red("mill A produced_count: want %d (material-limited by cargo), got %d"),
			cargoWheat, snapA.ProducedCount)
	}
	if snapB.ProducedCount != 0 {
		t.Fatalf(color.Red("mill B produced_count: want 0 (starved — cargo drained by A), got %d"),
			snapB.ProducedCount)
	}
	t.Log(color.Green("✓ 선창 fallback settle 2-facility/1-slot: A 전량(10) 소진, B 기아(0), cargo 0 — 더블스펜드 없음"))
}

// dbCargoSlot reads the FirstFleet's persisted cargo slot (amount, averageCost, found) for
// itemNo STRAIGHT from the fleets row — the authoritative end-to-end view (the kaiju bot
// does not apply the facility response's optional Fleet field).
func dbCargoSlot(t *testing.T, k *kaiju.FKaiju, fleetIdx cms.FDefaultFleetNo, itemNo cms.FItemNo) (int64, int32, bool) {
	t.Helper()
	var ns sql.NullString
	if err := wdb.GetDbe().QueryRow(
		"SELECT cargo FROM fleets WHERE user_id = ? AND fleet_idx = ?",
		k.UserId(), fleetIdx).Scan(&ns); err != nil {
		t.Fatalf(color.Red("read-back fleets.cargo failed: %v"), err)
	}
	cargo, err := genv.UnmarshalCargo(ns)
	if err != nil {
		t.Fatalf(color.Red("unmarshal fleets.cargo failed: %v"), err)
	}
	for _, slot := range cargo {
		if slot.ItemNo == itemNo {
			return slot.Amount, slot.AverageCost, true
		}
	}
	return 0, 0, false
}

// TestFacilityBuyCargoFallbackCargoSlotSurvives covers the PARTIAL-slot path the other buy
// tests miss: the cargo slot holds MORE than the consume needs, so after the draw the slot
// SURVIVES with the surplus (the persisted non-empty cargo round-trips, vs the full-drain
// tests' empty→NULL). It also asserts the response carries the post-draw Fleet whose Cargos
// the client ingests — verifying the wire payload, not just the DB. (Non-zero AverageCost
// preservation on a partial decrement is pinned by the genv.DecrementCargo unit test; cheat-
// loaded goods carry cost 0, so this route test confirms the amount + round-trip only.)
func TestFacilityBuyCargoFallbackCargoSlotSurvives(t *testing.T) {
	const surplus = 5

	k, idx := dockedBotWithStorage(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	row, matNo, amount := findCargoTestableFacility(t)

	// Load amount+surplus of the material into the docked fleet's cargo; itemstore stays 0.
	total := amount + surplus
	k.CheatItem(matNo, total)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat material failed: %v"), k.GetLastErr())
	}
	k.ReqItemLoadCargo(idx, matNo, int32(total))
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("loadCargo failed: %v"), k.GetLastErr())
	}
	if got := authoritativeCount(t, k, matNo); got != 0 {
		t.Fatalf(color.Red("setup: itemstore should be 0, got %d"), got)
	}
	if a, _, ok := dbCargoSlot(t, k, idx, matNo); !ok || a != int64(total) {
		t.Fatalf(color.Red("setup cargo: want %d, got %d (ok=%v)"), total, a, ok)
	}

	k.ReqFacilityBuy(row.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("partial-slot cargo-fallback buy should succeed, got: %v"), k.GetLastErr())
	}
	resp, ok := k.LastL2cPacket().(*l2c.FFacilityBuy)
	if !ok {
		t.Fatalf(color.Red("expected FFacilityBuy response, got %T"), k.LastL2cPacket())
	}
	if resp.Fleet.No == 0 {
		t.Fatal(color.Red("response must carry the updated Fleet (cargo changed)"))
	}

	// Surviving slot: amount reduced by the consumed `amount` (slot persists, not dropped).
	a, c, ok := dbCargoSlot(t, k, idx, matNo)
	if !ok || a != surplus || c != 0 {
		t.Fatalf(color.Red("surviving cargo slot: want (%d, cost 0), got (%d, %d, ok=%v)"),
			surplus, a, c, ok)
	}
	// The response Fleet (what the client ingests) carries the same post-draw cargo.
	var respAmt int64 = -1
	for _, cg := range resp.Fleet.Cargos {
		if cg.ItemNo == matNo {
			respAmt = cg.Amount
			break
		}
	}
	if respAmt != surplus {
		t.Fatalf(color.Red("response Fleet cargo amount for %d: want %d, got %d"), matNo, surplus, respAmt)
	}
	t.Log(color.Green("✓ 선창 fallback Buy 부분 슬롯 생존: 남은 수량 정확, 응답 Fleet.Cargos 일치"))
}

// TestFacilityAddProducedCountCargoFallbackDocked exercises the addProducedCount handler's
// DISTINCT integration — it makes its OWN ownedByNo cargo-aware BEFORE productionMaterialCount,
// then consumes via the shared helper. A docked mill with 0 wheat in the itemstore but the
// whole recipe supply in cargo settles produced≥1, drawing the materials from cargo.
func TestFacilityAddProducedCountCargoFallbackDocked(t *testing.T) {
	const wheatItemNo cms.FItemNo = 3000 // recipe 30's single goods material (1 per cycle)
	const cargoWheat = 5
	const backdateCycles int32 = 5 // == cargoWheat, so produced is bounded to 5 either way

	millRow := requireBuyableProductionFacility(t, millFacilityNo)
	recipe := requireProductionRecipe(t, millRecipe30No, millFacilityNo)
	k, crewNo := prepareProductionBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	idx := firstFleetIdx(t, k)

	millId := buyAndPlaceProductionFacility(t, k, millRow, 10, 10)
	k.ReqFacilityAssignCrew(millId, crewNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("assign crew failed: %v"), k.GetLastErr())
	}
	k.ReqFacilityChangeProduction(millId, millRecipe30No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("changeProduction failed: %v"), k.GetLastErr())
	}
	k.ReqCheatFacilityProducingStart(millId, backdateCycles*recipe.DurationSec)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("backdate failed: %v"), k.GetLastErr())
	}

	// itemstore wheat 0; docked fleet cargo wheat = 5 (covers the 5 backdated cycles).
	k.CheatItem(wheatItemNo, cargoWheat)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat wheat failed: %v"), k.GetLastErr())
	}
	k.ReqItemLoadCargo(idx, wheatItemNo, int32(cargoWheat))
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("load wheat to cargo failed: %v"), k.GetLastErr())
	}
	if got := authoritativeCount(t, k, wheatItemNo); got != 0 {
		t.Fatalf(color.Red("setup: itemstore wheat should be 0, got %d"), got)
	}

	k.ReqFacilityAddProducedCount(millId)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("addProducedCount with cargo-only materials should succeed, got: %v"), k.GetLastErr())
	}
	resp, ok := k.LastL2cPacket().(*l2c.FFacilityAddProducedCount)
	if !ok {
		t.Fatalf(color.Red("expected FFacilityAddProducedCount response, got %T"), k.LastL2cPacket())
	}
	if resp.Fleet.No == 0 {
		t.Fatal(color.Red("response must carry the updated Fleet when cargo was drawn"))
	}
	// produced = min(timeCount 5, materialCount 5) = 5, all material drawn from cargo.
	snap := facilityField(t, k, millId)
	if snap.ProducedCount != cargoWheat {
		t.Fatalf(color.Red("produced_count: want %d (cargo-fed), got %d"), cargoWheat, snap.ProducedCount)
	}
	if got := dbCargoAmount(t, k, idx, wheatItemNo); got != 0 {
		t.Fatalf(color.Red("cargo wheat should be drained to 0, got %d"), got)
	}
	if got := authoritativeCount(t, k, wheatItemNo); got != 0 {
		t.Fatalf(color.Red("itemstore wheat must remain 0 (drawn from cargo), got %d"), got)
	}
	t.Log(color.Green("✓ 선창 fallback addProducedCount(docked): 자재 전량 cargo → produced 5, itemstore 불변, cargo 0"))
}

// TestFacilityLevelUpStorageCargoFallbackDocked gives the 4th consume handler its route-level
// cargo coverage (its SaveStorageLevelUp tail writes the fleets cargo via the same shared
// appendCargoUpdate). The level-2 upgrade material sits entirely in the docked fleet's cargo;
// the itemstore is empty for it, so the upgrade must draw it from cargo.
func TestFacilityLevelUpStorageCargoFallbackDocked(t *testing.T) {
	nextRow, ok := cms.StorageLevel[cms.FStorageLevelNo(2)]
	if !ok || len(nextRow.MaterialItemNos) == 0 {
		t.Skip("no StorageLevel row 2 with materials in CMS")
	}
	matNo := nextRow.MaterialItemNos[0]
	amount := 1
	if len(nextRow.MaterialItemAmounts) > 0 {
		amount = int(nextRow.MaterialItemAmounts[0])
	}

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	// Seed Exp to clear the level-2 UnlockLevel gate (buyStorage re-logs, loading it).
	if !cms.ExpItemNo.IsInvalid() {
		seedItemRow(t, k.UserId(), cms.ExpItemNo, 1_000_000_000)
	}
	k, storageId := buyStorage(t, k)
	placeFacility(t, k, storageId, 5, 5)
	idx := firstFleetIdx(t, k)

	// Upgrade material entirely in cargo; itemstore empty for it.
	k.CheatItem(matNo, amount)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat upgrade material failed: %v"), k.GetLastErr())
	}
	k.ReqItemLoadCargo(idx, matNo, int32(amount))
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("load upgrade material to cargo failed: %v"), k.GetLastErr())
	}
	if got := authoritativeCount(t, k, matNo); got != 0 {
		t.Fatalf(color.Red("setup: itemstore material should be 0, got %d"), got)
	}

	k.ReqFacilityLevelUpStorage(storageId)
	if k.GetLastSerr() == serr.CodeStorageUnlockRequired {
		t.Skip("CMS exp curve does not reach the level-2 unlock with the seeded Exp")
	}
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("levelUpStorage drawing material from cargo should succeed, got: %v"), k.GetLastErr())
	}
	resp, ok := k.LastL2cPacket().(*l2c.FFacilityLevelUpStorage)
	if !ok {
		t.Fatalf(color.Red("expected FFacilityLevelUpStorage response, got %T"), k.LastL2cPacket())
	}
	if resp.Fleet.No == 0 {
		t.Fatal(color.Red("response must carry the updated Fleet when cargo was drawn"))
	}
	if got := dbCargoAmount(t, k, idx, matNo); got != 0 {
		t.Fatalf(color.Red("cargo material should be drained to 0, got %d"), got)
	}
	// The storage facility is now level 2 (read back from DB).
	loaded, err := wdb.LoadFacility(k.UserId())
	if err != nil {
		t.Fatalf(color.Red("reload facilities failed: %v"), err)
	}
	if f, ok := loaded.MapByFacilityId[storageId]; !ok || f.StorageLevel() != 2 {
		t.Fatalf(color.Red("storage level after cargo-fed upgrade: want 2, got %v"),
			func() any {
				if f != nil {
					return f.StorageLevel()
				}
				return "missing"
			}())
	}
	t.Log(color.Green("✓ 선창 fallback levelUpStorage(docked): 증설 자재 전량 cargo → 레벨 2, cargo 0"))
}
