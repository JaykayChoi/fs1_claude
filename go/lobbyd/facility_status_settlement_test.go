package main

import (
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/timeop"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/proto/l2c"
	"fs1/serr"
	"slices"
	"testing"
	"time"
)

// facility/status BATCH-SETTLEMENT integration suite. handleStatus is now a WRITE path:
// it settles elapsed production for EVERY placed, production-capable facility in ONE pass,
// consuming shared materials CUMULATIVELY in facility_id ASCENDING order (no double-spend),
// persisting atomically, and returning the cumulative consumed-material ItemDiff on the
// FFacilityStatus response.
//
// This file mirrors the harness style of facility_production_test.go EXACTLY:
//   - prepareProductionBot / buyAndPlaceProductionFacility / cheatMaterials / authoritativeCount /
//     facilityField / assertNoProductionInvariantViolation fixtures are reused verbatim.
//   - The Mill (123) recipe 30 (material 3000 x1 -> product 3029 x1) is the contested-material
//     vehicle: two mills share the single wheat (3000) stack.
//
// SETTLEMENT-DRIVING PATTERN: ReqStatus() (run at login by prepareDevToPlay/prepareDevCloneToPlay)
// already calls ReqFacilityStatus(), which is the settling pass. To drive a CONTROLLED settle and
// capture its response ItemDiff, the tests set up DB+memory state on the SAME logged-in bot `k`
// (its Inven+Crew+Facility stores are loaded) and then call k.ReqFacilityStatus() directly — that
// call IS the batch settlement. Consumed-material assertions read through authoritativeCount
// (item/status from DB) so they are exact regardless of the bot's lossy item mirror.

// statusItemDiffNetByItemNo sums the net delta for itemNo across the FFacilityStatus response
// ItemDiff (consumed materials are negative). Returns 0 when the item is absent from the diff.
func statusItemDiffNetByItemNo(t *testing.T, k *kaiju.FKaiju, itemNo cms.FItemNo) int64 {
	t.Helper()
	pkt, ok := k.LastL2cPacket().(*l2c.FFacilityStatus)
	if !ok {
		t.Fatalf(color.Red("last packet is not FFacilityStatus (got %T)"), k.LastL2cPacket())
	}
	var net int64
	for i := range pkt.ItemDiff {
		if pkt.ItemDiff[i].No == itemNo {
			net += int64(pkt.ItemDiff[i].Amount)
		}
	}
	return net
}

// statusItemDiffLen returns the number of entries in the last FFacilityStatus response ItemDiff.
func statusItemDiffLen(t *testing.T, k *kaiju.FKaiju) int {
	t.Helper()
	pkt, ok := k.LastL2cPacket().(*l2c.FFacilityStatus)
	if !ok {
		t.Fatalf(color.Red("last packet is not FFacilityStatus (got %T)"), k.LastL2cPacket())
	}
	return len(pkt.ItemDiff)
}

// ---------------------------------------------------------------------------
// AC-3 CONTESTED MATERIAL — two mills sharing one wheat stack, settled in one pass.
// No double-spend: total consumed <= owned; the LOWER facility_id settles first and takes
// its full affordable share; the response ItemDiff carries the net decrement.
// ---------------------------------------------------------------------------

func TestFacilityStatusSettlement_ContestedMaterial_NoDoubleSpend(t *testing.T) {
	recipe30 := requireProductionRecipe(t, millRecipe30No, millFacilityNo)
	millRow := requireBuyableProductionFacility(t, millFacilityNo)
	if len(recipe30.MaterialItemNos) == 0 {
		t.Skip("expected material recipe 30")
	}
	matNo := recipe30.MaterialItemNos[0]
	matAmount := int32(1)
	if len(recipe30.MaterialItemAmounts) > 0 && recipe30.MaterialItemAmounts[0] > 0 {
		matAmount = recipe30.MaterialItemAmounts[0]
	}
	if matAmount != 1 {
		t.Skipf("contested test assumes 1 material/cycle; recipe 30 uses %d (CMS drift)", matAmount)
	}

	// Both mills have >= 10 elapsed cycles so TIME is never the binding constraint — only the
	// shared 10 wheat is. The lower facility_id settles first and should drain all 10.
	const wheat = int32(10)
	k, lo, hi, netWheat := settleTwoContestedMills(t, recipe30, millRow, matNo, wheat, 12, 12)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// No double-spend: total wheat consumed across both mills == exactly 10 (not 20).
	wheatAfter := authoritativeCount(t, k, matNo)
	totalConsumed := int(wheat) - wheatAfter
	if totalConsumed > int(wheat) {
		t.Fatalf(color.Red("DOUBLE-SPEND: consumed %d > owned %d"), totalConsumed, wheat)
	}
	if totalConsumed != int(wheat) {
		t.Fatalf(color.Red("expected all %d wheat consumed (time-unbounded both), got %d"), wheat, totalConsumed)
	}

	// Response ItemDiff shows the NET wheat decrement (= -10), folded into one entry.
	if netWheat != int64(-totalConsumed) {
		t.Fatalf(color.Red("response ItemDiff net wheat = %d, want %d"), netWheat, -totalConsumed)
	}

	// The LOWER facility_id settled first and took its FULL affordable share. With 12 elapsed
	// cycles available and 10 wheat, the low mill consumes 10 (produced_count 10) and the high
	// mill sees 0 wheat left → settled=false (skipped, produced_count 0).
	loSnap := facilityField(t, k, lo)
	hiSnap := facilityField(t, k, hi)
	if int(loSnap.ProducedCount) != int(wheat) {
		t.Fatalf(color.Red("lower facility_id %d should consume its full share %d, got produced_count=%d"),
			lo, wheat, loSnap.ProducedCount)
	}
	if hiSnap.ProducedCount != 0 {
		t.Fatalf(color.Red("higher facility_id %d should get 0 (lower drained wheat), got produced_count=%d"),
			hi, hiSnap.ProducedCount)
	}
	// Sum of produced across both == total consumed (1 wheat/cycle): consistent with affordability.
	if int(loSnap.ProducedCount+hiSnap.ProducedCount) != totalConsumed {
		t.Fatalf(color.Red("produced sum %d != consumed %d"), loSnap.ProducedCount+hiSnap.ProducedCount, totalConsumed)
	}
	assertNoProductionInvariantViolation(t, k, lo, "contested lower")
	assertNoProductionInvariantViolation(t, k, hi, "contested higher")

	t.Log(color.Green("✓ 경합 재료(밀x10, 두 제분소): 이중지출 없음, 낮은 id 우선 전량소비, ItemDiff 순감소"))
}

// AC-3 variant: lower mill has only 9 elapsed cycles while wheat=10. The lower mill is
// TIME-limited to 9 (consumes 9), leaving 1 wheat; the higher mill (>=1 elapsed cycle) consumes
// the leftover 1 → total 10, no double-spend.
func TestFacilityStatusSettlement_ContestedMaterial_NineCycleSplit(t *testing.T) {
	recipe30 := requireProductionRecipe(t, millRecipe30No, millFacilityNo)
	millRow := requireBuyableProductionFacility(t, millFacilityNo)
	if len(recipe30.MaterialItemNos) == 0 {
		t.Skip("expected material recipe 30")
	}
	matNo := recipe30.MaterialItemNos[0]
	matAmount := int32(1)
	if len(recipe30.MaterialItemAmounts) > 0 && recipe30.MaterialItemAmounts[0] > 0 {
		matAmount = recipe30.MaterialItemAmounts[0]
	}
	if matAmount != 1 {
		t.Skipf("split test assumes 1 material/cycle; recipe 30 uses %d (CMS drift)", matAmount)
	}

	// Lower facility_id: 9 elapsed cycles (time-limited to 9). Higher: 12 elapsed cycles.
	const wheat = int32(10)
	const loCycles = int32(9)
	const hiCycles = int32(12)
	k, lo, hi, netWheat := settleTwoContestedMills(t, recipe30, millRow, matNo, wheat, loCycles, hiCycles)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// Lower consumes 9 (time-limited), higher consumes the leftover 1 → total 10.
	if got := int(wheat) - authoritativeCount(t, k, matNo); got != int(wheat) {
		t.Fatalf(color.Red("total wheat consumed = %d, want %d (no double-spend)"), got, wheat)
	}
	loSnap := facilityField(t, k, lo)
	hiSnap := facilityField(t, k, hi)
	if loSnap.ProducedCount != loCycles {
		t.Fatalf(color.Red("lower (9 elapsed) should produce 9, got %d"), loSnap.ProducedCount)
	}
	if hiSnap.ProducedCount != int32(1) {
		t.Fatalf(color.Red("higher should produce leftover 1 (10-9), got %d"), hiSnap.ProducedCount)
	}
	if netWheat != int64(-wheat) {
		t.Fatalf(color.Red("response ItemDiff net wheat = %d, want %d"), netWheat, -wheat)
	}
	assertNoProductionInvariantViolation(t, k, lo, "split lower")
	assertNoProductionInvariantViolation(t, k, hi, "split higher")

	t.Log(color.Green("✓ 경합 재료 9사이클 분할: 낮은 id 9소비, 높은 id 잔여 1소비, 합계 10"))
}

// ---------------------------------------------------------------------------
// AC-12 IDEMPOTENCY — a second facility/status right after the first settles nothing
// (empty/zero ItemDiff, produced_count unchanged).
// ---------------------------------------------------------------------------

func TestFacilityStatusSettlement_Idempotent(t *testing.T) {
	recipe30 := requireProductionRecipe(t, millRecipe30No, millFacilityNo)
	millRow := requireBuyableProductionFacility(t, millFacilityNo)
	if len(recipe30.MaterialItemNos) == 0 {
		t.Skip("expected material recipe 30")
	}
	matNo := recipe30.MaterialItemNos[0]

	k, crewNo := prepareProductionBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	if authoritativeCount(t, k, matNo) != 0 {
		t.Skipf("bot already owns material %d", matNo)
	}

	facilityId := buyAndPlaceProductionFacility(t, k, millRow, 12, 12)
	k.ReqFacilityAssignCrew(facilityId, crewNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("assignCrew failed: %v"), k.GetLastErr())
	}
	k.ReqFacilityChangeProduction(facilityId, millRecipe30No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("changeProduction failed: %v"), k.GetLastErr())
	}

	const cycles = int32(4)
	cheatMaterials(t, k, recipe30, int(cycles)) // ample materials so time is the limit (clock advances)
	k.ReqCheatFacilityProducingStart(facilityId, cycles*recipe30.DurationSec)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat elapsed failed: %v"), k.GetLastErr())
	}

	// First pass settles cycles copies and consumes cycles materials.
	k.ReqFacilityStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("first facility/status failed: %v"), k.GetLastErr())
	}
	firstSnap := facilityField(t, k, facilityId)
	if firstSnap.ProducedCount != cycles {
		t.Fatalf(color.Red("first pass produced_count = %d, want %d"), firstSnap.ProducedCount, cycles)
	}
	matAfterFirst := authoritativeCount(t, k, matNo)

	// Second pass right after — nothing left to settle (timeCount<1 on the time-limited branch).
	k.ReqFacilityStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("second facility/status failed: %v"), k.GetLastErr())
	}
	if l := statusItemDiffLen(t, k); l != 0 {
		t.Fatalf(color.Red("second pass must produce an EMPTY ItemDiff, got %d entries"), l)
	}
	secondSnap := facilityField(t, k, facilityId)
	if secondSnap.ProducedCount != firstSnap.ProducedCount {
		t.Fatalf(color.Red("second pass changed produced_count: %d -> %d"), firstSnap.ProducedCount, secondSnap.ProducedCount)
	}
	if got := authoritativeCount(t, k, matNo); got != matAfterFirst {
		t.Fatalf(color.Red("second pass consumed materials: %d -> %d"), matAfterFirst, got)
	}
	assertNoProductionInvariantViolation(t, k, facilityId, "idempotent second pass")

	t.Log(color.Green("✓ 멱등성: 2회 연속 facility/status 의 2번째는 소비 없음(빈 ItemDiff), produced_count 불변"))
}

// ---------------------------------------------------------------------------
// AC-4 SKIP-MIXED — a settleable facility alongside non-settleable ones (no crew /
// no recipe / no elapsed time). The pass settles the one and silently skips the rest.
// ---------------------------------------------------------------------------

func TestFacilityStatusSettlement_SkipsNonSettleable(t *testing.T) {
	recipe1 := requireProductionRecipe(t, cropRecipe1No, cropFacilityNo)
	cropRow := requireBuyableProductionFacility(t, cropFacilityNo)
	if len(recipe1.MaterialItemNos) != 0 {
		t.Skip("expected material-free recipe 1")
	}
	if len(recipe1.ProductItemNosRows) == 0 {
		t.Skip("recipe has no product")
	}

	k, crewNo := prepareProductionBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// (1) SETTLEABLE: crew + recipe + elapsed time (material-free → unbounded materials).
	settleable := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
	k.ReqFacilityAssignCrew(settleable, crewNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("assignCrew failed: %v"), k.GetLastErr())
	}
	k.ReqFacilityChangeProduction(settleable, cropRecipe1No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("changeProduction failed: %v"), k.GetLastErr())
	}
	const cycles = int32(3)
	k.ReqCheatFacilityProducingStart(settleable, cycles*recipe1.DurationSec)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat elapsed failed: %v"), k.GetLastErr())
	}

	// (2) NO RECIPE: placed, but production_no == 0.
	noRecipe := buyAndPlaceProductionFacility(t, k, cropRow, 14, 14)

	// (3) NO CREW: recipe set without a crew (clock NULL → timeCount 0).
	noCrew := buyAndPlaceProductionFacility(t, k, cropRow, 15, 15)
	k.ReqFacilityChangeProduction(noCrew, cropRecipe2No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("changeProduction (no-crew facility) failed: %v"), k.GetLastErr())
	}

	// One pass — must settle (1) and silently skip (2) and (3) with NO error.
	k.ReqFacilityStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/status must not error on mixed set: %v"), k.GetLastErr())
	}

	if got := facilityField(t, k, settleable).ProducedCount; got != cycles {
		t.Fatalf(color.Red("settleable facility produced_count = %d, want %d"), got, cycles)
	}
	if got := facilityField(t, k, noRecipe).ProducedCount; got != 0 {
		t.Fatalf(color.Red("no-recipe facility must be skipped (produced_count 0), got %d"), got)
	}
	if got := facilityField(t, k, noCrew).ProducedCount; got != 0 {
		t.Fatalf(color.Red("no-crew facility must be skipped (produced_count 0), got %d"), got)
	}
	assertNoProductionInvariantViolation(t, k, settleable, "skip-mixed settleable")
	assertNoProductionInvariantViolation(t, k, noRecipe, "skip-mixed no-recipe")
	assertNoProductionInvariantViolation(t, k, noCrew, "skip-mixed no-crew")

	t.Log(color.Green("✓ 혼합: 생산가능 1개만 정산, 나머지(레시피없음/크루없음) 무에러 스킵"))
}

// ---------------------------------------------------------------------------
// AC-13 CodeInsufficientItem REGRESSION — the single-facility handleAddProducedCount still
// returns serr.CodeInsufficientItem when a promised material stack is absent/insufficient.
// (Guards the toast path the batch settlement intentionally does NOT share — the batch silently
// skips, the single-facility path errors.)
// ---------------------------------------------------------------------------

func TestFacilityStatusSettlement_AddProducedCountInsufficientItemRegression(t *testing.T) {
	recipe30 := requireProductionRecipe(t, millRecipe30No, millFacilityNo)
	millRow := requireBuyableProductionFacility(t, millFacilityNo)
	if len(recipe30.MaterialItemNos) == 0 {
		t.Skip("expected material recipe 30")
	}
	matNo := recipe30.MaterialItemNos[0]

	k, crewNo := prepareProductionBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	facilityId := buyAndPlaceProductionFacility(t, k, millRow, 12, 12)
	k.ReqFacilityAssignCrew(facilityId, crewNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("assignCrew failed: %v"), k.GetLastErr())
	}
	k.ReqFacilityChangeProduction(facilityId, millRecipe30No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("changeProduction failed: %v"), k.GetLastErr())
	}
	// Grant NO materials — a fresh bot owns none of the recipe-30 material.
	if authoritativeCount(t, k, matNo) != 0 {
		t.Skipf("bot already owns material %d — cannot pin zero-material case", matNo)
	}
	// Elapse >= 1 cycle so timeCount >= 1 but materialCount < 1.
	k.ReqCheatFacilityProducingStart(facilityId, 3*recipe30.DurationSec)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat elapsed failed: %v"), k.GetLastErr())
	}

	k.ReqFacilityAddProducedCount(facilityId)
	if k.GetLastSerr() != serr.CodeInsufficientItem {
		t.Fatalf(color.Red("single-facility addProducedCount with no materials: want InsufficientItem, got %v"), k.GetLastSerr())
	}
	t.Log(color.Green("✓ AC-13: 단일 addProducedCount 재료부족 시 InsufficientItem 유지"))
}

// ---------------------------------------------------------------------------
// STOP MODEL (material-limited) end-to-end — when materials run out before time, the batch
// settle produces materialCount, sets production_no = 0 (STOP), leaves produced_production_no
// STICKY, and PRESERVES producing_start (not advanced, NOT nulled). This asserts the full
// pipeline (DB persist → memory mirror → response) carries the stop fields, complementing the
// deterministic buildFacilitySettlement/settleFacilityOnce unit tests.
// ---------------------------------------------------------------------------

func TestFacilityStatusSettlement_MaterialLimitedStop(t *testing.T) {
	recipe30 := requireProductionRecipe(t, millRecipe30No, millFacilityNo)
	millRow := requireBuyableProductionFacility(t, millFacilityNo)
	if len(recipe30.MaterialItemNos) == 0 {
		t.Skip("expected material recipe 30")
	}
	matNo := recipe30.MaterialItemNos[0]

	k, crewNo := prepareProductionBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	if authoritativeCount(t, k, matNo) != 0 {
		t.Skipf("bot already owns material %d", matNo)
	}

	facilityId := buyAndPlaceProductionFacility(t, k, millRow, 12, 12)
	k.ReqFacilityAssignCrew(facilityId, crewNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("assignCrew failed: %v"), k.GetLastErr())
	}
	k.ReqFacilityChangeProduction(facilityId, millRecipe30No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("changeProduction failed: %v"), k.GetLastErr())
	}

	// Grant only 2 material but elapse 5 cycles → materialCount(2) < timeCount(5): material-limited.
	const grantedCycles = 2
	const elapsedCycles = int32(5)
	cheatMaterials(t, k, recipe30, grantedCycles)
	k.ReqCheatFacilityProducingStart(facilityId, elapsedCycles*recipe30.DurationSec)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat elapsed failed: %v"), k.GetLastErr())
	}

	k.ReqFacilityStatus() // the batch settlement
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/status failed: %v"), k.GetLastErr())
	}
	netMat := statusItemDiffNetByItemNo(t, k, matNo) // capture BEFORE authoritativeCount overwrites the packet

	snap := facilityField(t, k, facilityId)
	if snap.ProducedCount != int32(grantedCycles) {
		t.Fatalf(color.Red("material-limited produced_count = %d, want %d (materialCount)"), snap.ProducedCount, grantedCycles)
	}
	if snap.ProductionNo != 0 {
		t.Fatalf(color.Red("material-limited must STOP (production_no 0), got %d"), snap.ProductionNo)
	}
	if snap.ProducedProductionNo != millRecipe30No {
		t.Fatalf(color.Red("produced_production_no must stay STICKY (=%d), got %d"), millRecipe30No, snap.ProducedProductionNo)
	}
	if snap.ProducingStartZ {
		t.Fatal(color.Red("material-limited must PRESERVE producing_start (not NULL it)"))
	}
	if got := int(grantedCycles) - authoritativeCount(t, k, matNo); got != grantedCycles {
		t.Fatalf(color.Red("consumed material = %d, want %d"), got, grantedCycles)
	}
	if netMat != int64(-grantedCycles) {
		t.Fatalf(color.Red("response ItemDiff net = %d, want %d"), netMat, -grantedCycles)
	}
	assertNoProductionInvariantViolation(t, k, facilityId, "material-limited stop")

	t.Log(color.Green("✓ 재료한정 정지: produced=materialCount, production_no→0, produced_production_no 유지, 클럭 보존, 재료 소비 일치"))
}

// ---------------------------------------------------------------------------
// CARRY (time-limited) end-to-end — when materials cover every elapsed cycle, the batch settle
// produces timeCount, KEEPS production_no, and ADVANCES producing_start, so the facility keeps
// running: a later settle (after more time elapses) produces MORE. Proves the time-limited branch
// does not stop or stall the recipe.
// ---------------------------------------------------------------------------

func TestFacilityStatusSettlement_TimeLimitedCarry(t *testing.T) {
	recipe30 := requireProductionRecipe(t, millRecipe30No, millFacilityNo)
	millRow := requireBuyableProductionFacility(t, millFacilityNo)
	if len(recipe30.MaterialItemNos) == 0 {
		t.Skip("expected material recipe 30")
	}
	matNo := recipe30.MaterialItemNos[0]

	k, crewNo := prepareProductionBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	if authoritativeCount(t, k, matNo) != 0 {
		t.Skipf("bot already owns material %d", matNo)
	}

	facilityId := buyAndPlaceProductionFacility(t, k, millRow, 12, 12)
	k.ReqFacilityAssignCrew(facilityId, crewNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("assignCrew failed: %v"), k.GetLastErr())
	}
	k.ReqFacilityChangeProduction(facilityId, millRecipe30No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("changeProduction failed: %v"), k.GetLastErr())
	}

	// Ample materials (covers both rounds) so TIME is always the binding constraint.
	const firstCycles = int32(3)
	const secondCycles = int32(2)
	cheatMaterials(t, k, recipe30, int(firstCycles+secondCycles))

	// Round 1: elapse 3 cycles → time-limited produce 3, recipe KEPT.
	k.ReqCheatFacilityProducingStart(facilityId, firstCycles*recipe30.DurationSec)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat elapsed (round 1) failed: %v"), k.GetLastErr())
	}
	k.ReqFacilityStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/status round 1 failed: %v"), k.GetLastErr())
	}
	snap1 := facilityField(t, k, facilityId)
	if snap1.ProducedCount != firstCycles {
		t.Fatalf(color.Red("round 1 produced_count = %d, want %d"), snap1.ProducedCount, firstCycles)
	}
	if snap1.ProductionNo != millRecipe30No {
		t.Fatalf(color.Red("time-limited must KEEP recipe (=%d), got %d"), millRecipe30No, snap1.ProductionNo)
	}
	if snap1.ProducingStartZ {
		t.Fatal(color.Red("time-limited must keep a live (non-NULL) producing clock"))
	}

	// Round 2: elapse 2 more cycles and settle again → recipe still running, produces 2 MORE
	// (the carry proof: a stopped/stalled recipe would produce nothing here).
	k.ReqCheatFacilityProducingStart(facilityId, secondCycles*recipe30.DurationSec)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat elapsed (round 2) failed: %v"), k.GetLastErr())
	}
	k.ReqFacilityStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/status round 2 failed: %v"), k.GetLastErr())
	}
	snap2 := facilityField(t, k, facilityId)
	if snap2.ProducedCount != firstCycles+secondCycles {
		t.Fatalf(color.Red("round 2 produced_count = %d, want %d (carry kept producing)"),
			snap2.ProducedCount, firstCycles+secondCycles)
	}
	if snap2.ProductionNo != millRecipe30No {
		t.Fatalf(color.Red("recipe must still be running after round 2, got %d"), snap2.ProductionNo)
	}
	assertNoProductionInvariantViolation(t, k, facilityId, "time-limited carry")

	t.Log(color.Green("✓ 시간한정 이월: 레시피 유지+클럭 전진, 추가 경과 후 재정산 시 추가 생산"))
}

// settleTwoContestedMills builds and SETTLES the shared contested-material fixture, then returns the
// settled session and (lowerFacilityId, higherFacilityId).
//
// It seeds the WHOLE scenario at the DB level — two placed, crewed, recipe-30 Mills with backdated
// producing clocks and a single shared wheat stack — then logs a FRESH session in and drives
// item/status -> crew/status -> facility/status. That last facility/status IS the batch settlement
// (handleStatus is now a write path), and it is captured as the session's LastL2cPacket so the test
// can assert on the response ItemDiff.
//
// WHY DB-LEVEL SEED (not the assignCrew/changeProduction APIs): the dev bot only owns ONE facility-type
// crew from the default seed, and cheat-granting a second crew item does not create a crews row. To crew
// TWO mills simultaneously the helper writes the crews rows directly (the load path does not validate —
// the same grandfathered-state technique seedItemRow/buyStorage use). DeriveAssignedCrew at crew/status
// then rebuilds each facility's AssignedCrewNo from those rows, so the settlement sees both as crewed.
//
// loCycles/hiCycles set each mill's elapsed full cycles (producing_start_dt = now - cycles*duration).
// Facility ids are monotonic (wfacility.GenId), so the first-bought mill gets the lower id; the helper
// sorts and applies loCycles to the LOWER id and hiCycles to the HIGHER id. wheat is the single shared
// material stack seeded once. Skips when the bot already owns the contested material (ceiling would be
// inexact). The caller defers removeKaijuFromDb on the returned session (shares the account with k0).
func settleTwoContestedMills(t *testing.T, recipe30 *cms.FProductionRow, millRow *cms.FFacilityRow,
	matNo cms.FItemNo, wheat, loCycles, hiCycles int32) (*kaiju.FKaiju, cms.FFacilityId, cms.FFacilityId, int64) {
	t.Helper()

	k0, crew1 := prepareProductionBot(t)

	// A fresh bot must own none of the contested material so the seeded ceiling is exact.
	if authoritativeCount(t, k0, matNo) != 0 {
		removeKaijuFromDb(k0)
		t.Skipf("bot already owns material %d — cannot pin contested ceiling", matNo)
	}

	// Buy + place both mills via the API (DB writes). Ids are monotonic → first is lower.
	millFirst := buyAndPlaceProductionFacility(t, k0, millRow, 12, 12)
	millSecond := buyAndPlaceProductionFacility(t, k0, millRow, 13, 13)
	lo, hi := millFirst, millSecond
	if hi < lo {
		lo, hi = hi, lo
	}

	// Seed the single shared wheat stack directly (load path does not validate capacity).
	seedItemRow(t, k0.UserId(), matNo, int64(wheat))

	// Backdate each mill's producing clock and stamp recipe 30 directly. producing_start_dt =
	// now - cycles*duration so computeTimeCount yields exactly `cycles` elapsed full cycles.
	now := timeop.UnixSecNow()
	loStart := now.Add(-time.Duration(loCycles) * time.Duration(recipe30.DurationSec) * time.Second)
	hiStart := now.Add(-time.Duration(hiCycles) * time.Duration(recipe30.DurationSec) * time.Second)
	seedFacilityProducing(t, k0.UserId(), lo, millRecipe30No, loStart)
	seedFacilityProducing(t, k0.UserId(), hi, millRecipe30No, hiStart)

	// Crew both mills via direct crews rows: crew1 → lo, and a SECOND facility-type crew → hi.
	crew2No := pickSecondFacilityCrew(t, crew1)
	seedCrewAssignment(t, k0.UserId(), crew1, lo)
	seedCrewAssignment(t, k0.UserId(), crew2No, hi)

	// Drop k0's cached server session so the next login re-LOADS all stores from DB (which now hold
	// the seeded recipe/clock/crew/wheat). Without this the clone reuses k0's stale, pre-seed facility
	// store (mirrors reloadFromDb's logout + RemoveCache). Then login WITHOUT the auto status-sweep and
	// drive the loads in order so facility/status is OUR settling call (captured as LastL2cPacket).
	// item + crew must precede it (the settlement needs Inven to consume and the derived AssignedCrewNo
	// from the loaded crews).
	acc := k0.AccountId()
	k0.Logout()
	session.RemoveCache(acc)

	k, err := newRawDevClone(k0)
	if err != nil {
		removeKaijuFromDb(k0)
		t.Fatalf(color.Red("raw clone failed: %v"), err)
	}
	k.ItemStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("item/status failed: %v"), k.GetLastErr())
	}
	k.ReqCrewStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("crew/status failed: %v"), k.GetLastErr())
	}
	k.ReqFacilityStatus() // the batch settlement
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/status (settle) failed: %v"), k.GetLastErr())
	}

	// Capture the settle response's net wheat delta NOW, before any later item/status call
	// overwrites LastL2cPacket.
	netWheat := statusItemDiffNetByItemNo(t, k, matNo)

	return k, lo, hi, netWheat
}

// pickSecondFacilityCrew returns a facility-type crew No distinct from firstCrewNo that may work the
// Mill (empty assignable_facilities = wildcard). Skips when CMS has none.
func pickSecondFacilityCrew(t *testing.T, firstCrewNo cms.FCrewNo) cms.FCrewNo {
	t.Helper()
	for _, row := range cms.CrewArr {
		if row.CrewAssignType != cms.CrewAssignTypeFacility || row.No == firstCrewNo {
			continue
		}
		if len(row.AssignableFacilities) > 0 && !slices.Contains(row.AssignableFacilities, millFacilityNo) {
			continue
		}
		return row.No
	}
	t.Skip("need a SECOND facility-type crew to crew two mills simultaneously")
	return 0
}

// seedFacilityProducing directly stamps a placed facility's recipe + backdated producing clock, so a
// fresh login loads it as a mid-run producing facility (the load path does not validate). produced_count
// stays 0; produced_production_no is set to the same recipe (changeProduction's invariant).
func seedFacilityProducing(t *testing.T, userId cms.FUserId, facilityId cms.FFacilityId,
	productionNo cms.FProductionNo, producingStart time.Time) {
	t.Helper()
	if _, err := wdb.GetDbe().Modify(
		`UPDATE facilities SET production_no = ?, produced_production_no = ?, producing_start_dt = ?
		 WHERE user_id = ? AND facility_id = ?`,
		productionNo, productionNo, producingStart, userId, facilityId,
	); err != nil {
		t.Fatalf(color.Red("seedFacilityProducing(facility=%d) failed: %v"), facilityId, err)
	}
}

// seedCrewAssignment INSERTs (or updates) a crews row assigning crewNo to facilityId. The crew row may
// already exist (default-seeded), so it is an upsert on assigned_id. crews.assigned_id is the single
// persisted truth; DeriveAssignedCrew rebuilds the facility-side AssignedCrewNo from it at crew/status.
func seedCrewAssignment(t *testing.T, userId cms.FUserId, crewNo cms.FCrewNo, facilityId cms.FFacilityId) {
	t.Helper()
	if _, err := wdb.GetDbe().Modify(
		`INSERT INTO crews(user_id, crew_no, assigned_id) VALUES (?, ?, ?)
		 ON DUPLICATE KEY UPDATE assigned_id = VALUES(assigned_id)`,
		userId, crewNo, int64(facilityId),
	); err != nil {
		t.Fatalf(color.Red("seedCrewAssignment(crew=%d facility=%d) failed: %v"), crewNo, facilityId, err)
	}
}
