package main

import (
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/lobbyd/world/witem"
	"fs1/proto/l2c"
	"fs1/serr"
	"testing"
)

// Harvest-all (getAllProducedItems) integration suite — the batch "모두 획득" collect.
//
// Covers the consensus-approved economy logic (plan
// .omc/plans/harvest-all-getallproduceditems.md, AC-1..AC-6):
//   - nothing-to-collect → CodeFacilityNothingToCollect (AC-9 toast source)
//   - full-fit across multiple facilities (every facility collected, produced_count→0)
//   - Goods-headroom frontier partial fill (earlier facility_id filled fully, the
//     frontier facility granted only whole cycles that fit, produced_count decremented
//     to the EXACT integer leftover; later facilities untouched)
//   - zero-fit (storage full) → CodeStorageCapacityExceeded (AC-10 toast source),
//     produced_count unchanged.
//
// It reuses the production-test fixtures (prepareProductionBot / cropFacilityNo /
// cropRecipe1No — one Goods product, 1/cycle, NO materials, ideal for accruing Goods
// output cheaply) and the storage-test helpers (ReqCheatStorageLevel, seedItemRow,
// reloadFromDb) to control headroom precisely. Crop recipe 1 produces a single Goods
// product at amount 1/cycle, so cycle granularity == item-count granularity here,
// matching shipped CMS data (no Goods recipe yields >1/cycle).

// accrueCropCycles drives one placed crop facility through assignCrew → changeProduction
// → cheat-elapse(cycles*duration) → addProducedCount, leaving produced_count == cycles
// (material-free recipe, so addProducedCount yields exactly the elapsed cycle count and
// grants NO inventory — produced output is only granted at collect time). Returns the
// recipe's single Goods product item_no. The crew may be moved to another facility
// afterwards; the banked produced_count is unaffected.
func accrueCropCycles(t *testing.T, k *kaiju.FKaiju, facilityId cms.FFacilityId,
	recipe *cms.FProductionRow, crewNo cms.FCrewNo, cycles int32) cms.FItemNo {
	t.Helper()

	k.ReqFacilityAssignCrew(facilityId, crewNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("assignCrew failed: %v"), k.GetLastErr())
	}
	k.ReqFacilityChangeProduction(facilityId, recipe.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("changeProduction failed: %v"), k.GetLastErr())
	}
	k.ReqCheatFacilityProducingStart(facilityId, cycles*recipe.DurationSec)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat elapsed failed: %v"), k.GetLastErr())
	}
	k.ReqFacilityAddProducedCount(facilityId)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("addProducedCount failed: %v"), k.GetLastErr())
	}
	if got := facilityField(t, k, facilityId).ProducedCount; got != cycles {
		t.Fatalf(color.Red("setup: produced_count = %d, want %d"), got, cycles)
	}
	return recipe.ProductItemNosRows[0].No
}

// requireCropGoodsRecipe pins crop recipe 1 and asserts it is material-free and yields
// exactly one Goods product at amount 1/cycle — the data shape these tests need.
func requireCropGoodsRecipe(t *testing.T) *cms.FProductionRow {
	t.Helper()
	recipe := requireProductionRecipe(t, cropRecipe1No, cropFacilityNo)
	if len(recipe.MaterialItemNos) != 0 {
		t.Skip("expected material-free crop recipe; CMS drift")
	}
	if len(recipe.ProductItemNosRows) != 1 {
		t.Skip("expected single-product crop recipe; CMS drift")
	}
	if recipe.ProductItemNosRows[0].ItemType != cms.ItemTypeGoods {
		t.Skip("expected Goods product; CMS drift")
	}
	amount := int32(1)
	if len(recipe.ProductAmounts) > 0 {
		amount = recipe.ProductAmounts[0]
	}
	if amount != 1 {
		t.Skipf("expected product amount 1/cycle, got %d (CMS drift)", amount)
	}
	return recipe
}

// storageLevel1Capacity lowers the bot's storage to level 1 and returns its Goods
// capacity, skipping if the level row is absent.
func storageLevel1Capacity(t *testing.T, k *kaiju.FKaiju) int64 {
	t.Helper()
	k.ReqCheatStorageLevel(1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat storage level 1 failed: %v"), k.GetLastErr())
	}
	lvlRow := cms.StorageLevel[cms.FStorageLevelNo(1)]
	if lvlRow == nil {
		t.Skip("no StorageLevel 1 row in CMS")
	}
	return int64(lvlRow.Capacity)
}

// TestFacilityGetAll_NothingToCollect — no eligible facility → CodeFacilityNothingToCollect.
func TestFacilityGetAll_NothingToCollect(t *testing.T) {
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

	k.ReqFacilityGetAllProducedItems()
	if k.GetLastSerr() != serr.CodeFacilityNothingToCollect {
		t.Fatalf(color.Red("want FacilityNothingToCollect, got %v"), k.GetLastSerr())
	}
	t.Log(color.Green("✓ 수확할 시설 없음 → FacilityNothingToCollect"))
}

// TestFacilityGetAll_FullFit_MultipleFacilities — two crop facilities each accrue
// produced_count; a MAX-level storage means all output fits; harvest-all collects BOTH
// (produced_count→0) and grants the summed product. Both produce the same Goods item, so
// this also exercises shared-Goods aggregation in the full-fit case.
func TestFacilityGetAll_FullFit_MultipleFacilities(t *testing.T) {
	recipe := requireCropGoodsRecipe(t)
	cropRow := requireBuyableProductionFacility(t, cropFacilityNo)

	k, crewNo := prepareProductionBot(t) // MAX-level storage → ample headroom.
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// One facility crew can only sit on one facility, so accrue facA's cycles, then move
	// the crew to facB and accrue its cycles. Crew assignment at collect time is
	// irrelevant — produced_count is already banked.
	facA := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
	facB := buyAndPlaceProductionFacility(t, k, cropRow, 11, 11)

	const cyclesA = int32(3)
	const cyclesB = int32(4)
	productNo := accrueCropCycles(t, k, facA, recipe, crewNo, cyclesA)
	accrueCropCycles(t, k, facB, recipe, crewNo, cyclesB)

	productBefore := authoritativeCount(t, k, productNo)

	k.ReqFacilityGetAllProducedItems()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("getAllProducedItems failed: %v"), k.GetLastErr())
	}

	if got := facilityField(t, k, facA).ProducedCount; got != 0 {
		t.Fatalf(color.Red("facA produced_count after harvest = %d, want 0"), got)
	}
	if got := facilityField(t, k, facB).ProducedCount; got != 0 {
		t.Fatalf(color.Red("facB produced_count after harvest = %d, want 0"), got)
	}
	wantProduct := productBefore + int(cyclesA+cyclesB)
	if got := authoritativeCount(t, k, productNo); got != wantProduct {
		t.Fatalf(color.Red("product %d after harvest = %d, want %d"), productNo, got, wantProduct)
	}
	assertNoProductionInvariantViolation(t, k, facA, "after harvest-all (A)")
	assertNoProductionInvariantViolation(t, k, facB, "after harvest-all (B)")
	t.Log(color.Green("✓ 다중 시설 전량 수확: 두 시설 produced_count=0, 합산 지급"))
}

// TestFacilityGetAll_ResponseDiffIsHarvestedDelta — the response item_diff must carry the
// DELTA harvested by THIS action (so the reward popup shows "+N"), NOT the post-state stack
// total. This guards the online↔localbackend parity break the code review caught: a player who
// already holds a prior stack of the product must still see only the freshly-harvested
// amount in item_diff, while the authoritative DB total is prior+harvested. Seeds a prior
// stack so post-state != delta (a fresh-bot fixture would pass spuriously).
func TestFacilityGetAll_ResponseDiffIsHarvestedDelta(t *testing.T) {
	recipe := requireCropGoodsRecipe(t)
	cropRow := requireBuyableProductionFacility(t, cropFacilityNo)
	productNo := recipe.ProductItemNosRows[0].No

	k, crewNo := prepareProductionBot(t) // MAX-level storage → ample headroom.
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// Seed a PRIOR stack of the product (direct DB insert + reload; load does not validate),
	// so the granted DELTA (3) differs from the post-state total (prior+3).
	const prior = int64(100)
	seedItemRow(t, k.UserId(), productNo, prior)
	k = reloadFromDb(t, k)

	facA := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
	const cycles = int32(3)
	accrueCropCycles(t, k, facA, recipe, crewNo, cycles)

	k.ReqFacilityGetAllProducedItems()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("getAllProducedItems failed: %v"), k.GetLastErr())
	}

	resp, ok := k.LastL2cPacket().(*l2c.FFacilityGetAllProducedItems)
	if !ok || resp == nil {
		t.Fatal(color.Red("last packet is not FFacilityGetAllProducedItems"))
	}
	found := false
	for _, it := range resp.ItemDiff {
		if it.No != productNo {
			continue
		}
		found = true
		if int64(it.Amount) != int64(cycles) {
			t.Fatalf(color.Red("response item_diff amount = %d, want %d (DELTA, not post-state %d)"),
				int64(it.Amount), cycles, prior+int64(cycles))
		}
	}
	if !found {
		t.Fatalf(color.Red("product %d missing from response item_diff"), productNo)
	}
	// The authoritative DB total IS prior + harvested.
	if got := authoritativeCount(t, k, productNo); got != int(prior)+int(cycles) {
		t.Fatalf(color.Red("authoritative count = %d, want %d"), got, int(prior)+int(cycles))
	}
	t.Log(color.Green("✓ 응답 item_diff 는 이번 수확 델타(누적 재고 아님)"))
}

// TestFacilityGetAll_Frontier_PartialFill — combined output exceeds a constrained Goods
// headroom. The lower-facility_id facility fills fully; the frontier facility is granted
// only the whole cycles that fit and keeps the EXACT integer remainder; total granted ==
// headroom; a third (highest-id) facility past the frontier is left untouched.
func TestFacilityGetAll_Frontier_PartialFill(t *testing.T) {
	recipe := requireCropGoodsRecipe(t)
	cropRow := requireBuyableProductionFacility(t, cropFacilityNo)
	productNo := recipe.ProductItemNosRows[0].No

	k, crewNo := prepareProductionBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// A fresh bot holds no Goods, so headroom == capacity(level 1).
	capacity := storageLevel1Capacity(t, k)
	if capacity < 3 {
		t.Skipf("StorageLevel 1 capacity %d too small to exercise a mid-frontier split", capacity)
	}

	// Three facilities, bought in ascending-id order (A < B < C). Choose cycles so:
	//   A = capacity-1   → fills fully, 1 unit of room left
	//   B = 3            → frontier: 1 of its 3 cycles fits, remainder 2
	//   C = 2            → past the frontier, untouched
	cyclesA := int32(capacity - 1)
	const cyclesB = int32(3)
	const cyclesC = int32(2)

	facA := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
	facB := buyAndPlaceProductionFacility(t, k, cropRow, 11, 11)
	facC := buyAndPlaceProductionFacility(t, k, cropRow, 12, 12)
	accrueCropCycles(t, k, facA, recipe, crewNo, cyclesA)
	accrueCropCycles(t, k, facB, recipe, crewNo, cyclesB)
	accrueCropCycles(t, k, facC, recipe, crewNo, cyclesC)

	productBefore := authoritativeCount(t, k, productNo)

	k.ReqFacilityGetAllProducedItems()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("getAllProducedItems failed: %v"), k.GetLastErr())
	}

	// A fully collected.
	if got := facilityField(t, k, facA).ProducedCount; got != 0 {
		t.Fatalf(color.Red("facA (fills fully) produced_count = %d, want 0"), got)
	}
	// B frontier: only (capacity - cyclesA) == 1 cycle fit, exact integer remainder.
	wantBRemainder := cyclesB - int32(capacity-int64(cyclesA))
	if got := facilityField(t, k, facB).ProducedCount; got != wantBRemainder {
		t.Fatalf(color.Red("facB (frontier) produced_count = %d, want %d"), got, wantBRemainder)
	}
	// C untouched (room already exhausted before it).
	if got := facilityField(t, k, facC).ProducedCount; got != cyclesC {
		t.Fatalf(color.Red("facC (past frontier) produced_count = %d, want %d (untouched)"), got, cyclesC)
	}
	// Total granted == capacity (every fittable Goods unit, no more).
	wantProduct := productBefore + int(capacity)
	if got := authoritativeCount(t, k, productNo); got != wantProduct {
		t.Fatalf(color.Red("granted product = %d, want %d (== headroom)"), got, wantProduct)
	}
	assertNoProductionInvariantViolation(t, k, facB, "after frontier harvest (B)")
	t.Log(color.Green("✓ 프론티어 부분 수확: A 전량, B 일부(정수 잔여), C 미수확, 지급=용량"))
}

// TestFacilityGetAll_ZeroFit — storage filled to capacity (headroom 0) with a facility
// holding produced output → harvest grants nothing → CodeStorageCapacityExceeded, and
// the facility's produced_count is unchanged (no state mutation on reject).
func TestFacilityGetAll_ZeroFit(t *testing.T) {
	recipe := requireCropGoodsRecipe(t)
	cropRow := requireBuyableProductionFacility(t, cropFacilityNo)
	productNo := recipe.ProductItemNosRows[0].No

	k, crewNo := prepareProductionBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	capacity := storageLevel1Capacity(t, k)

	// Accrue 1 cycle of produced output BEFORE filling storage.
	facA := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
	accrueCropCycles(t, k, facA, recipe, crewNo, 1)

	// Fill Goods inventory to capacity via a direct DB seed + reload (the load path does
	// not validate, reproducing a loaded at-capacity state). Headroom is then 0.
	if capacity > 0 {
		seedItemRow(t, k.UserId(), productNo, capacity)
	}
	k = reloadFromDb(t, k)

	if used := witem.UsedCapacity(k.GetInven()); used < capacity {
		t.Skipf("could not reach at-capacity state (used=%d cap=%d)", used, capacity)
	}

	k.ReqFacilityGetAllProducedItems()
	if k.GetLastSerr() != serr.CodeStorageCapacityExceeded {
		t.Fatalf(color.Red("want StorageCapacityExceeded, got %v"), k.GetLastSerr())
	}
	if got := facilityField(t, k, facA).ProducedCount; got != 1 {
		t.Fatalf(color.Red("produced_count must be unchanged on zero-fit reject, got %d"), got)
	}
	t.Log(color.Green("✓ 저장소 가득 → StorageCapacityExceeded, produced_count 불변"))
}

// TestGetAll_FacilityExpAggregation is the END-TO-END proof that the harvest-ALL handler
// (getAllProducedItems) actually GRANTS the summed user-exp across multiple facilities, not
// just that the aggregation arithmetic is correct. Two crop facilities accrue different cycle
// counts (5 and 3); a MAX-level storage (prepareProductionBot) means every product fits, so the
// storage-clamped cyclesToGrant equals the full cycle count on each facility and the exp is granted
// in full. Exp is granted at COLLECT time, so expBefore is snapshotted after both accrues and
// before the harvest-all call. Expected = expPerCycle×5 + expPerCycle×3 (== expPerCycle×8 for the
// same recipe duration). facilityExpPerCycle is unexported in package facility, so the formula is
// mirrored here: expPerCycle = floor(durationSec × UserExpPerProductionSec).
func TestGetAll_FacilityExpAggregation(t *testing.T) {
	if cms.UserExpPerProductionSec <= 0 {
		t.Skip("UserExpPerProductionSec <= 0 — no production exp in CMS")
	}
	if cms.ExpItemNo.IsInvalid() {
		t.Skip("no exp item in CMS (ExpItemNo invalid)")
	}

	recipe := requireCropGoodsRecipe(t)
	cropRow := requireBuyableProductionFacility(t, cropFacilityNo)

	expPerCycle := int64(float64(recipe.DurationSec) * float64(cms.UserExpPerProductionSec))
	if expPerCycle <= 0 {
		t.Skipf("recipe %d duration %d yields zero exp/cycle — cannot prove aggregation", cropRecipe1No, recipe.DurationSec)
	}

	k, crewNo := prepareProductionBot(t) // MAX-level storage → every product fits, exp granted in full.
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	facA := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
	facB := buyAndPlaceProductionFacility(t, k, cropRow, 11, 11)

	const cyclesA = int32(5)
	const cyclesB = int32(3)
	accrueCropCycles(t, k, facA, recipe, crewNo, cyclesA)
	accrueCropCycles(t, k, facB, recipe, crewNo, cyclesB)

	// Exp is granted at COLLECT time — snapshot after both accrues, before harvest-all.
	expBefore := authoritativeCount(t, k, cms.ExpItemNo)

	k.ReqFacilityGetAllProducedItems()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("getAllProducedItems failed: %v"), k.GetLastErr())
	}

	wantExp := expBefore + int(expPerCycle*int64(cyclesA)+expPerCycle*int64(cyclesB))
	if got := authoritativeCount(t, k, cms.ExpItemNo); got != wantExp {
		t.Fatalf(color.Red("exp after harvest-all = %d, want %d (before %d + %d/cycle × (%d+%d) cycles)"),
			got, wantExp, expBefore, expPerCycle, cyclesA, cyclesB)
	}
	t.Log(color.Green("✓ 전량 수확 경험치 합산: getAllProducedItems 가 두 시설의 expPerCycle×cycles 합을 실제 지급"))
}
