package main

import (
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/proto/l2c"
	"fs1/serr"
	"testing"
)

// Facility production-settlement integration suite (go-side of the production
// test pass). It exercises the full lifecycle of the three production APIs plus
// the dev cheat that fast-forwards the producing clock:
//
//	changeProduction → cheatFacilityProducingStart → addProducedCount → getProducedItems
//
// and every edge the plan enumerates (changeProduction / addProducedCount /
// getProducedItems / assignCrew clock side-effects), with the cross-cutting
// invariant asserted after every mutating step:
//
//	AC-INV: NEVER (production_no == 0 && produced_count > 0).
//
// ---------------------------------------------------------------------------
// CMS data this suite pins (asserted at runtime via the find* helpers, not blindly
// hardcoded — a t.Skip fires if the data drifts):
//
//	Material-FREE recipe family — FacilityNo 101 (Facility_Cropland, ItemNo 1100,
//	  Production, UnlockLevel 1, buy material = Gold x100). Recipes 1..19 have NO
//	  materials and each produces one Goods product. Recipe 1 = product 3000 x1,
//	  DurationSec 120. Recipe 2 = product 3001 x1, 180s (used for same-No / valid
//	  re-target edges).
//	Material recipe — FacilityNo 123 (Facility_Mill, ItemNo 1122, Production,
//	  UnlockLevel 1, buy material = Gold x10000). Recipe 30 = material 3000 x1 →
//	  product 3029 x1, 168s. Recipe 31 = materials 3001 x1 + 3002 x1 → product
//	  3030 x1, 108s (multi-material).
//
// Both production facilities buy with GOLD (Money type, never capacity-gated), so
// CheatItem(gold) funds the buy without a storage. But recipe products AND recipe
// 30/31 materials are GOODS (capacity-gated), so every test first buys + places a
// storage and cheats it to a high level for headroom.
// ---------------------------------------------------------------------------

const (
	cropFacilityNo = cms.FFacilityNo(101)  // Facility_Cropland — material-free recipes
	millFacilityNo = cms.FFacilityNo(123)  // Facility_Mill — material recipes
	cropRecipe1No  = cms.FProductionNo(1)  // 3000 x1, 120s, no materials
	cropRecipe2No  = cms.FProductionNo(2)  // 3001 x1, 180s, no materials
	millRecipe30No = cms.FProductionNo(30) // mat 3000 x1 → 3029 x1, 168s
	millRecipe31No = cms.FProductionNo(31) // mats 3001+3002 → 3030 x1, 108s
)

// ---------------------------------------------------------------------------
// Shared production-test fixtures
// ---------------------------------------------------------------------------

// assertNoProductionInvariantViolation enforces the production-pointer invariant on
// a facility item. In the produced_production_no stop model, production_no (the
// ACTIVE recipe) MAY legitimately be 0 while produced_count > 0 (a material-exhaust
// stop leaves output waiting to be collected after the active recipe stopped). The
// load-bearing invariant is instead on produced_production_no (the STICKY recipe the
// output belongs to): whenever produced_count > 0, produced_production_no must be a
// valid non-zero recipe so getProducedItems can still grant the right products.
// Called after every mutating step in every test.
func assertNoProductionInvariantViolation(t *testing.T, k *kaiju.FKaiju, facilityId cms.FFacilityId, where string) {
	t.Helper()
	f := k.GetFacility().MapByFacilityId[facilityId]
	if f == nil {
		t.Fatalf(color.Red("AC-INV check %q: facility %d missing from store"), where, facilityId)
	}
	if f.ProducedCount > 0 && f.ProducedProductionNo == 0 {
		t.Fatalf(color.Red("AC-INV VIOLATION at %q: produced_production_no==0 while produced_count=%d (output uncollectable)"),
			where, f.ProducedCount)
	}
}

// requireProductionRecipe fetches a CMS Production row, skipping the test if the
// data drifted away from the pinned recipe (keeps the suite honest about its data).
func requireProductionRecipe(t *testing.T, no cms.FProductionNo, wantFacilityNo cms.FFacilityNo) *cms.FProductionRow {
	t.Helper()
	row, ok := cms.Production[no]
	if !ok {
		t.Skipf("Production recipe %d absent in CMS", no)
	}
	if row.FacilityNo != wantFacilityNo {
		t.Skipf("Production recipe %d FacilityNo=%d, expected %d (CMS drift)", no, row.FacilityNo, wantFacilityNo)
	}
	return row
}

// requireBuyableProductionFacility fetches a CMS Facility row and asserts it is a
// buyable Production facility (has a backing ItemNoRow). Skips otherwise.
func requireBuyableProductionFacility(t *testing.T, no cms.FFacilityNo) *cms.FFacilityRow {
	t.Helper()
	row, ok := cms.Facility[no]
	if !ok {
		t.Skipf("Facility %d absent in CMS", no)
	}
	if row.ItemNoRow == nil {
		t.Skipf("Facility %d is not buyable (no backing item)", no)
	}
	if row.FacilityType != cms.FacilityTypeProduction {
		t.Skipf("Facility %d is not a Production facility (type=%v)", no, row.FacilityType)
	}
	return row
}

// prepareProductionBot logs a fresh dev bot in, buys + places a storage and
// cheats it to a high level so capacity-gated Goods (recipe products/materials)
// fit, grants + clones the facility crew, and returns the play-ready bot. The
// returned crewNo is the facility-type crew available for assignment.
//
// Returns (bot, crewNo). The caller is responsible for the defer removeKaijuFromDb.
func prepareProductionBot(t *testing.T) (*kaiju.FKaiju, cms.FCrewNo) {
	t.Helper()

	facilityCrew := findCrewByAssignType(cms.CrewAssignTypeFacility)
	if facilityCrew == nil {
		t.Skip("no facility-type crew in CMS")
	}

	k0, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	// Grant the facility crew (DB-only via the item pipeline) then clone so the
	// fresh session's crew store contains it.
	if err := grantCrew(k0, facilityCrew); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	k, err := prepareDevCloneToPlay(k0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	// Buy + place storage, then cheat it to the max level for capacity headroom —
	// recipe products and materials are Goods (capacity-gated).
	k, storageId := buyStorage(t, k)
	placeFacility(t, k, storageId, 1, 1)
	maxLv := maxStorageLevel(t)
	k.ReqCheatStorageLevel(maxLv)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat storage to max level failed: %v"), k.GetLastErr())
	}

	// Re-clone-safety: removeKaijuFromDb keys on accountId/userId which the clone
	// shares with k0, so a single defer on the returned bot cleans everything.
	_ = k0
	return k, facilityCrew.No
}

// buyAndPlaceProductionFacility funds the buy with Gold (Money, never gated),
// buys the given production facility, places it, and returns its facility id.
func buyAndPlaceProductionFacility(t *testing.T, k *kaiju.FKaiju, facilityRow *cms.FFacilityRow, posX, posY int32) cms.FFacilityId {
	t.Helper()

	// Fund the buy with the facility's material (Gold for 101/123). Gold is Money
	// (not capacity-gated), so the cheat always succeeds.
	for i, matItemNo := range facilityRow.MaterialItemNos {
		amount := 1
		if i < len(facilityRow.MaterialItemAmounts) {
			amount = int(facilityRow.MaterialItemAmounts[i])
		}
		if amount <= 0 {
			continue
		}
		k.CheatItem(matItemNo, amount)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("fund buy material %d failed: %v"), matItemNo, k.GetLastErr())
		}
	}

	k.ReqFacilityBuy(facilityRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/buy %d failed: %v"), facilityRow.No, k.GetLastErr())
	}
	facilityId := k.LastL2cPacket().(*l2c.FFacilityBuy).Facility.Id
	placeFacility(t, k, facilityId, posX, posY)
	return facilityId
}

// cheatMaterials grants the recipe's materials, multiplied by `times`, by cheat.
// Recipe materials are Goods (capacity-gated) — a high-level storage must already
// be placed (prepareProductionBot does this).
func cheatMaterials(t *testing.T, k *kaiju.FKaiju, prod *cms.FProductionRow, times int) {
	t.Helper()
	for i, matItemNo := range prod.MaterialItemNos {
		amount := 1
		if i < len(prod.MaterialItemAmounts) && prod.MaterialItemAmounts[i] > 0 {
			amount = int(prod.MaterialItemAmounts[i])
		}
		total := amount * times
		if total <= 0 {
			continue
		}
		k.CheatItem(matItemNo, total)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("cheat material %d x%d failed: %v"), matItemNo, total, k.GetLastErr())
		}
	}
}

// authoritativeCount returns the bot's item count read straight from the DB via
// /item/status. The bot's facilityApplyItemDiff mirror is lossy for items it does
// not already hold a stack for (a newly-granted product has no pre-existing stack,
// so the positive delta is dropped on the mirror). Reading through ItemStatus
// rebuilds the inventory from DB rows, so product-grant and material-consume
// assertions are exact. NOTE: this re-fetch does not disturb the facility store.
func authoritativeCount(t *testing.T, k *kaiju.FKaiju, itemNo cms.FItemNo) int {
	t.Helper()
	k.ItemStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("item/status failed: %v"), k.GetLastErr())
	}
	return k.CountItem(itemNo)
}

// facilityField reloads the facility from the in-memory store and returns it,
// fataling if absent.
func facilityField(t *testing.T, k *kaiju.FKaiju, facilityId cms.FFacilityId) *kaijuFacilitySnapshot {
	t.Helper()
	f := k.GetFacility().MapByFacilityId[facilityId]
	if f == nil {
		t.Fatalf(color.Red("facility %d missing from store"), facilityId)
	}
	return &kaijuFacilitySnapshot{
		ProductionNo:         f.ProductionNo,
		ProducedProductionNo: f.ProducedProductionNo,
		ProducedCount:        f.ProducedCount,
		ProducingStartZ:      f.ProducingStartTime.IsZero(),
		ProducingStartU:      f.ProducingStartTime.Unix(),
		AssignedCrewNo:       f.AssignedCrewNo,
	}
}

type kaijuFacilitySnapshot struct {
	ProductionNo         cms.FProductionNo
	ProducedProductionNo cms.FProductionNo
	ProducedCount        int32
	ProducingStartZ      bool  // producing_start is NULL (zero time)
	ProducingStartU      int64 // unix seconds (0 when NULL)
	AssignedCrewNo       cms.FCrewNo
}

// ---------------------------------------------------------------------------
// HAPPY FULL FLOW — buy → place → changeProduction(+crew) → cheat elapsed →
//   addProducedCount → getProducedItems, asserting balances + fields at each step.
// ---------------------------------------------------------------------------

func TestProduction_HappyFullFlow_MaterialFree(t *testing.T) {
	recipe := requireProductionRecipe(t, cropRecipe1No, cropFacilityNo)
	cropRow := requireBuyableProductionFacility(t, cropFacilityNo)
	if len(recipe.MaterialItemNos) != 0 {
		t.Skip("expected material-free recipe; CMS drift")
	}
	if len(recipe.ProductItemNosRows) == 0 {
		t.Skip("recipe has no product")
	}

	k, crewNo := prepareProductionBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	facilityId := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
	assertNoProductionInvariantViolation(t, k, facilityId, "after place")

	// Assign the crew FIRST so changeProduction stamps producing_start = now.
	k.ReqFacilityAssignCrew(facilityId, crewNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("assignCrew failed: %v"), k.GetLastErr())
	}

	// changeProduction → producing_start set (crew present).
	k.ReqFacilityChangeProduction(facilityId, cropRecipe1No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("changeProduction failed: %v"), k.GetLastErr())
	}
	snap := facilityField(t, k, facilityId)
	if snap.ProductionNo != cropRecipe1No {
		t.Fatalf(color.Red("production_no = %d, want %d"), snap.ProductionNo, cropRecipe1No)
	}
	// changeProduction sets BOTH production_no AND produced_production_no to the new recipe.
	if snap.ProducedProductionNo != cropRecipe1No {
		t.Fatalf(color.Red("produced_production_no = %d, want %d (changeProduction sets both)"), snap.ProducedProductionNo, cropRecipe1No)
	}
	if snap.ProducingStartZ {
		t.Fatal(color.Red("producing_start must be set when a crew is assigned"))
	}
	assertNoProductionInvariantViolation(t, k, facilityId, "after changeProduction")

	const k3 = int32(3) // produce 3 cycles
	productNo := recipe.ProductItemNosRows[0].No
	productAmount := int32(1)
	if len(recipe.ProductAmounts) > 0 {
		productAmount = recipe.ProductAmounts[0]
	}

	// Fast-forward the clock by 3*duration.
	startBefore := facilityField(t, k, facilityId).ProducingStartU
	k.ReqCheatFacilityProducingStart(facilityId, k3*recipe.DurationSec)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheatFacilityProducingStart failed: %v"), k.GetLastErr())
	}
	cheatSnap := facilityField(t, k, facilityId)
	if cheatSnap.ProducingStartU >= startBefore {
		t.Fatalf(color.Red("producing_start should be backdated: before=%d after=%d"), startBefore, cheatSnap.ProducingStartU)
	}
	assertNoProductionInvariantViolation(t, k, facilityId, "after cheat elapsed")

	// addProducedCount → produced_count += 3 (material-free), clock advanced by
	// 3*duration, recipe unchanged.
	clockBeforeAdd := facilityField(t, k, facilityId).ProducingStartU
	k.ReqFacilityAddProducedCount(facilityId)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("addProducedCount failed: %v"), k.GetLastErr())
	}
	addSnap := facilityField(t, k, facilityId)
	if addSnap.ProducedCount != k3 {
		t.Fatalf(color.Red("produced_count = %d, want %d"), addSnap.ProducedCount, k3)
	}
	if addSnap.ProductionNo != cropRecipe1No {
		t.Fatalf(color.Red("recipe must be preserved across addProducedCount, got %d"), addSnap.ProductionNo)
	}
	if addSnap.ProducingStartZ {
		t.Fatal(color.Red("material-free addProducedCount must advance clock, not NULL it"))
	}
	wantClock := clockBeforeAdd + int64(k3*recipe.DurationSec)
	if addSnap.ProducingStartU != wantClock {
		t.Fatalf(color.Red("clock should advance by 3*duration: got %d, want %d"), addSnap.ProducingStartU, wantClock)
	}
	assertNoProductionInvariantViolation(t, k, facilityId, "after addProducedCount")

	// getProducedItems → grants productAmount*3, produced_count → 0, recipe + clock
	// preserved.
	productBefore := authoritativeCount(t, k, productNo)
	clockBeforeGet := facilityField(t, k, facilityId).ProducingStartU
	k.ReqFacilityGetProducedItems(facilityId)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("getProducedItems failed: %v"), k.GetLastErr())
	}
	getSnap := facilityField(t, k, facilityId)
	if getSnap.ProducedCount != 0 {
		t.Fatalf(color.Red("produced_count should be 0 after collect, got %d"), getSnap.ProducedCount)
	}
	if getSnap.ProductionNo != cropRecipe1No {
		t.Fatalf(color.Red("recipe must be preserved across getProducedItems, got %d"), getSnap.ProductionNo)
	}
	if getSnap.ProducingStartU != clockBeforeGet {
		t.Fatalf(color.Red("clock must be preserved across getProducedItems: got %d, want %d"), getSnap.ProducingStartU, clockBeforeGet)
	}
	wantProduct := productBefore + int(productAmount*k3)
	if got := authoritativeCount(t, k, productNo); got != wantProduct {
		t.Fatalf(color.Red("product %d after collect = %d, want %d"), productNo, got, wantProduct)
	}
	assertNoProductionInvariantViolation(t, k, facilityId, "after getProducedItems")

	t.Log(color.Green("✓ 무재료 레시피 전체 플로우 (구매→배치→레시피→경과치트→생산→수령) 검증 완료"))
}

// TestProduction_FacilityExpGrant_SingleHarvest is the END-TO-END proof that the
// getProducedItems handler actually GRANTS user-exp (the ExpItemNo vault item), not
// just that the arithmetic helper computes the right number. It drives a real crop
// facility through the full produce→collect flow and reads the exp balance straight
// from the DB (authoritativeCount) before and after the collect.
//
// Exp is granted only at COLLECT time (getProducedItems), not at addProducedCount, so
// expBefore is snapshotted AFTER addProducedCount and BEFORE getProducedItems. The
// expected grant mirrors get_produced_items.go's fold (facilityExpPerCycle is unexported
// in package facility, so the formula is mirrored here):
//
//	expPerCycle = floor(durationSec × UserExpPerProductionSec); grant = expPerCycle × cycles
func TestProduction_FacilityExpGrant_SingleHarvest(t *testing.T) {
	if cms.UserExpPerProductionSec <= 0 {
		t.Skip("UserExpPerProductionSec <= 0 — no production exp in CMS")
	}
	if cms.ExpItemNo.IsInvalid() {
		t.Skip("no exp item in CMS (ExpItemNo invalid)")
	}

	recipe := requireProductionRecipe(t, cropRecipe1No, cropFacilityNo)
	cropRow := requireBuyableProductionFacility(t, cropFacilityNo)
	if len(recipe.MaterialItemNos) != 0 {
		t.Skip("expected material-free recipe; CMS drift")
	}

	// expPerCycle mirrors facilityExpPerCycle (unexported in package facility): floor once.
	expPerCycle := int64(float64(recipe.DurationSec) * float64(cms.UserExpPerProductionSec))
	if expPerCycle <= 0 {
		t.Skipf("recipe %d duration %d yields zero exp/cycle — cannot prove the grant", cropRecipe1No, recipe.DurationSec)
	}

	k, crewNo := prepareProductionBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	facilityId := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
	k.ReqFacilityAssignCrew(facilityId, crewNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("assignCrew failed: %v"), k.GetLastErr())
	}
	k.ReqFacilityChangeProduction(facilityId, cropRecipe1No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("changeProduction failed: %v"), k.GetLastErr())
	}

	const cycles = int32(3)
	k.ReqCheatFacilityProducingStart(facilityId, cycles*recipe.DurationSec)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheatFacilityProducingStart failed: %v"), k.GetLastErr())
	}
	k.ReqFacilityAddProducedCount(facilityId)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("addProducedCount failed: %v"), k.GetLastErr())
	}
	if got := facilityField(t, k, facilityId).ProducedCount; got != cycles {
		t.Fatalf(color.Red("setup: produced_count = %d, want %d"), got, cycles)
	}

	// Exp is granted at COLLECT time — snapshot AFTER addProducedCount, BEFORE collect.
	expBefore := authoritativeCount(t, k, cms.ExpItemNo)
	k.ReqFacilityGetProducedItems(facilityId)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("getProducedItems failed: %v"), k.GetLastErr())
	}

	wantExp := expBefore + int(expPerCycle*int64(cycles))
	if got := authoritativeCount(t, k, cms.ExpItemNo); got != wantExp {
		t.Fatalf(color.Red("exp after single harvest = %d, want %d (before %d + %d/cycle × %d cycles)"),
			got, wantExp, expBefore, expPerCycle, cycles)
	}
	t.Log(color.Green("✓ 단일 수확 경험치 지급: getProducedItems 가 ExpItemNo 를 expPerCycle×cycles 만큼 실제 지급"))
}

func TestProduction_HappyFullFlow_MaterialRecipe(t *testing.T) {
	recipe := requireProductionRecipe(t, millRecipe30No, millFacilityNo)
	millRow := requireBuyableProductionFacility(t, millFacilityNo)
	if len(recipe.MaterialItemNos) == 0 {
		t.Skip("expected material recipe; CMS drift")
	}
	if len(recipe.ProductItemNosRows) == 0 {
		t.Skip("recipe has no product")
	}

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
	assertNoProductionInvariantViolation(t, k, facilityId, "after changeProduction")

	const k2 = int32(2)
	// Grant materials sufficient for exactly 2 cycles.
	matNo := recipe.MaterialItemNos[0]
	matAmount := int32(1)
	if len(recipe.MaterialItemAmounts) > 0 && recipe.MaterialItemAmounts[0] > 0 {
		matAmount = recipe.MaterialItemAmounts[0]
	}
	cheatMaterials(t, k, recipe, int(k2))
	matBefore := authoritativeCount(t, k, matNo)

	productNo := recipe.ProductItemNosRows[0].No
	productAmount := int32(1)
	if len(recipe.ProductAmounts) > 0 {
		productAmount = recipe.ProductAmounts[0]
	}

	// Fast-forward by exactly 2 cycles, then settle.
	k.ReqCheatFacilityProducingStart(facilityId, k2*recipe.DurationSec)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheatFacilityProducingStart failed: %v"), k.GetLastErr())
	}
	clockBeforeAdd := facilityField(t, k, facilityId).ProducingStartU
	k.ReqFacilityAddProducedCount(facilityId)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("addProducedCount failed: %v"), k.GetLastErr())
	}
	addSnap := facilityField(t, k, facilityId)
	if addSnap.ProducedCount != k2 {
		t.Fatalf(color.Red("produced_count = %d, want %d"), addSnap.ProducedCount, k2)
	}
	// Materials consumed by k2 * matAmount.
	wantMat := int(matBefore) - int(k2*matAmount)
	if got := authoritativeCount(t, k, matNo); got != wantMat {
		t.Fatalf(color.Red("material %d after add = %d, want %d"), matNo, got, wantMat)
	}
	// Clock advanced (materials were sufficient → time-limited branch).
	if addSnap.ProducingStartZ {
		t.Fatal(color.Red("material-sufficient settlement should advance the clock, not NULL it"))
	}
	if addSnap.ProducingStartU != clockBeforeAdd+int64(k2*recipe.DurationSec) {
		t.Fatalf(color.Red("clock should advance by 2*duration: got %d"), addSnap.ProducingStartU)
	}
	assertNoProductionInvariantViolation(t, k, facilityId, "after addProducedCount")

	// Collect.
	productBefore := authoritativeCount(t, k, productNo)
	k.ReqFacilityGetProducedItems(facilityId)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("getProducedItems failed: %v"), k.GetLastErr())
	}
	getSnap := facilityField(t, k, facilityId)
	if getSnap.ProducedCount != 0 {
		t.Fatalf(color.Red("produced_count should be 0 after collect, got %d"), getSnap.ProducedCount)
	}
	if getSnap.ProductionNo != millRecipe30No {
		t.Fatalf(color.Red("recipe must be preserved, got %d"), getSnap.ProductionNo)
	}
	if got := authoritativeCount(t, k, productNo); got != productBefore+int(productAmount*k2) {
		t.Fatalf(color.Red("product %d after collect = %d, want %d"), productNo, got, productBefore+int(productAmount*k2))
	}
	assertNoProductionInvariantViolation(t, k, facilityId, "after getProducedItems")

	t.Log(color.Green("✓ 재료 레시피 전체 플로우 (재료소비 2사이클) 검증 완료"))
}

// ---------------------------------------------------------------------------
// changeProduction EDGES
// ---------------------------------------------------------------------------

func TestProduction_ChangeProductionEdges(t *testing.T) {
	requireProductionRecipe(t, cropRecipe1No, cropFacilityNo)
	requireProductionRecipe(t, cropRecipe2No, cropFacilityNo)
	cropRow := requireBuyableProductionFacility(t, cropFacilityNo)
	recipe1 := cms.Production[cropRecipe1No]

	// --- with crew → producing_start = now; same production_no → error ---
	t.Run("with crew sets clock; same recipe rejected", func(t *testing.T) {
		k, crewNo := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
		k.ReqFacilityAssignCrew(facilityId, crewNo)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("assignCrew failed: %v"), k.GetLastErr())
		}
		k.ReqFacilityChangeProduction(facilityId, cropRecipe1No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("changeProduction failed: %v"), k.GetLastErr())
		}
		if facilityField(t, k, facilityId).ProducingStartZ {
			t.Fatal(color.Red("producing_start must be set with a crew"))
		}
		// Same production_no (already producing it) → CodeFacilityAlreadyProducing.
		kr, err := prepareDevCloneToPlay(k)
		if err != nil {
			t.Fatalf(color.Red("clone failed: %v"), err)
		}
		kr.ReqFacilityStatus()
		kr.ReqFacilityChangeProduction(facilityId, cropRecipe1No)
		if kr.GetLastSerr() != serr.CodeFacilityAlreadyProducing {
			t.Fatalf(color.Red("same recipe: want FacilityAlreadyProducing, got %v"), kr.GetLastSerr())
		}
		t.Log(color.Green("✓ 크루 있을 때 클럭 설정 + 동일 레시피 거부"))
	})

	// --- without crew → producing_start NULL ---
	t.Run("without crew leaves clock NULL", func(t *testing.T) {
		k, _ := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
		k.ReqFacilityChangeProduction(facilityId, cropRecipe1No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("changeProduction failed: %v"), k.GetLastErr())
		}
		snap := facilityField(t, k, facilityId)
		if snap.ProductionNo != cropRecipe1No {
			t.Fatalf(color.Red("production_no = %d, want %d"), snap.ProductionNo, cropRecipe1No)
		}
		if !snap.ProducingStartZ {
			t.Fatal(color.Red("crewless facility must have NULL producing_start"))
		}
		assertNoProductionInvariantViolation(t, k, facilityId, "crewless changeProduction")
		t.Log(color.Green("✓ 크루 없을 때 클럭 NULL"))
	})

	// --- invalid production_no → error; FacilityNo mismatch → error ---
	t.Run("invalid and mismatched recipe rejected", func(t *testing.T) {
		k, _ := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)

		// Non-existent recipe.
		kr, err := prepareDevCloneToPlay(k)
		if err != nil {
			t.Fatalf(color.Red("clone failed: %v"), err)
		}
		kr.ReqFacilityStatus()
		kr.ReqFacilityChangeProduction(facilityId, cms.FProductionNo(999999))
		if kr.GetLastSerr() != serr.CodeInvalidParam {
			t.Fatalf(color.Red("invalid recipe: want InvalidParam, got %v"), kr.GetLastSerr())
		}

		// A recipe whose FacilityNo != facility.No (recipe 30 belongs to Mill 123,
		// not Cropland 101).
		if _, ok := cms.Production[millRecipe30No]; ok {
			kr2, err := prepareDevCloneToPlay(k)
			if err != nil {
				t.Fatalf(color.Red("clone failed: %v"), err)
			}
			kr2.ReqFacilityStatus()
			kr2.ReqFacilityChangeProduction(facilityId, millRecipe30No)
			if kr2.GetLastSerr() != serr.CodeInvalidParam {
				t.Fatalf(color.Red("mismatched recipe: want InvalidParam, got %v"), kr2.GetLastSerr())
			}
		}
		t.Log(color.Green("✓ 존재하지 않는/시설불일치 레시피 거부"))
	})

	// --- blocked when produced_count > 0 ---
	t.Run("blocked when produced_count > 0", func(t *testing.T) {
		if len(recipe1.MaterialItemNos) != 0 {
			t.Skip("expected material-free recipe 1")
		}
		k, crewNo := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
		k.ReqFacilityAssignCrew(facilityId, crewNo)
		k.ReqFacilityChangeProduction(facilityId, cropRecipe1No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("setup changeProduction failed: %v"), k.GetLastErr())
		}
		// Accrue 1 produced_count.
		k.ReqCheatFacilityProducingStart(facilityId, recipe1.DurationSec)
		k.ReqFacilityAddProducedCount(facilityId)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("addProducedCount failed: %v"), k.GetLastErr())
		}
		if facilityField(t, k, facilityId).ProducedCount == 0 {
			t.Fatal(color.Red("expected produced_count > 0 for this edge"))
		}
		assertNoProductionInvariantViolation(t, k, facilityId, "after add (produced>0)")

		// Now changeProduction to recipe 2 must be rejected.
		kr, err := prepareDevCloneToPlay(k)
		if err != nil {
			t.Fatalf(color.Red("clone failed: %v"), err)
		}
		kr.ReqFacilityStatus()
		kr.ReqFacilityChangeProduction(facilityId, cropRecipe2No)
		if kr.GetLastSerr() != serr.CodeFacilityOutputUncollected {
			t.Fatalf(color.Red("change blocked by produced_count: want FacilityOutputUncollected, got %v"), kr.GetLastSerr())
		}
		t.Log(color.Green("✓ produced_count>0 일 때 레시피 변경 차단"))
	})

	// --- blocked when ≥1 collectable cycle accrued (backdated, before add) ---
	t.Run("blocked when collectable cycle accrued", func(t *testing.T) {
		if len(recipe1.MaterialItemNos) != 0 {
			t.Skip("expected material-free recipe 1")
		}
		k, crewNo := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
		k.ReqFacilityAssignCrew(facilityId, crewNo)
		k.ReqFacilityChangeProduction(facilityId, cropRecipe1No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("setup changeProduction failed: %v"), k.GetLastErr())
		}
		// Backdate so ≥1 cycle elapsed but DO NOT addProducedCount.
		k.ReqCheatFacilityProducingStart(facilityId, recipe1.DurationSec)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("cheat elapsed failed: %v"), k.GetLastErr())
		}
		kr, err := prepareDevCloneToPlay(k)
		if err != nil {
			t.Fatalf(color.Red("clone failed: %v"), err)
		}
		kr.ReqFacilityStatus()
		kr.ReqFacilityChangeProduction(facilityId, cropRecipe2No)
		if kr.GetLastSerr() != serr.CodeFacilityOutputUncollected {
			t.Fatalf(color.Red("change blocked by collectable cycle: want FacilityOutputUncollected, got %v"), kr.GetLastSerr())
		}
		t.Log(color.Green("✓ 수령 가능(크루+재료+시간) 시 레시피 변경 차단"))
	})

	// --- NOT blocked: elapsed time but NO materials (3-condition predicate).
	//     The pending-production gate is min(timeCount, materialCount) >= 1, NOT a
	//     time-only check — a Mill with elapsed cycles but zero materials cannot
	//     actually produce, so changeProduction must be ALLOWED. ---
	t.Run("not blocked when elapsed time but no materials", func(t *testing.T) {
		recipe30 := requireProductionRecipe(t, millRecipe30No, millFacilityNo)
		millRow := requireBuyableProductionFacility(t, millFacilityNo)
		if len(recipe30.MaterialItemNos) == 0 {
			t.Skip("expected material recipe 30")
		}
		k, crewNo := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, millRow, 12, 12)
		k.ReqFacilityAssignCrew(facilityId, crewNo)
		k.ReqFacilityChangeProduction(facilityId, millRecipe30No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("setup changeProduction failed: %v"), k.GetLastErr())
		}
		// A fresh bot owns no recipe-30 material → materialCount == 0.
		if authoritativeCount(t, k, recipe30.MaterialItemNos[0]) != 0 {
			t.Skipf("bot already owns material %d — cannot pin zero-material case", recipe30.MaterialItemNos[0])
		}
		// Elapse >= 1 cycle but DO NOT grant materials.
		k.ReqCheatFacilityProducingStart(facilityId, 3*recipe30.DurationSec)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("cheat elapsed failed: %v"), k.GetLastErr())
		}
		// changeProduction to recipe 31 (same Mill) must be ALLOWED — no materials
		// means the predicate is false despite elapsed time.
		kr, err := prepareDevCloneToPlay(k)
		if err != nil {
			t.Fatalf(color.Red("clone failed: %v"), err)
		}
		kr.ReqFacilityStatus()
		kr.ReqFacilityChangeProduction(facilityId, millRecipe31No)
		if kr.GetLastErr() != nil {
			t.Fatalf(color.Red("changeProduction with no materials must be allowed, got %v"), kr.GetLastErr())
		}
		if facilityField(t, kr, facilityId).ProductionNo != millRecipe31No {
			t.Fatal(color.Red("recipe should have changed to 31"))
		}
		t.Log(color.Green("✓ 시간 경과+재료 없음: 레시피 변경 허용(3조건 술어)"))
	})

	// --- NOT blocked: elapsed time but NO crew. A crewless facility cannot produce
	//     (the predicate is false: crew == 0), so changeProduction must be ALLOWED
	//     even though a NULL clock means no elapsed cycle anyway. ---
	t.Run("not blocked when crewless", func(t *testing.T) {
		k, _ := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
		// Set recipe WITHOUT a crew → clock NULL, predicate false.
		k.ReqFacilityChangeProduction(facilityId, cropRecipe1No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("setup changeProduction failed: %v"), k.GetLastErr())
		}
		// Re-target to recipe 2 must be ALLOWED (no crew → not pending).
		kr, err := prepareDevCloneToPlay(k)
		if err != nil {
			t.Fatalf(color.Red("clone failed: %v"), err)
		}
		kr.ReqFacilityStatus()
		kr.ReqFacilityChangeProduction(facilityId, cropRecipe2No)
		if kr.GetLastErr() != nil {
			t.Fatalf(color.Red("changeProduction on crewless facility must be allowed, got %v"), kr.GetLastErr())
		}
		if facilityField(t, kr, facilityId).ProductionNo != cropRecipe2No {
			t.Fatal(color.Red("recipe should have changed to 2"))
		}
		t.Log(color.Green("✓ 크루 없음: 레시피 변경 허용(3조건 술어)"))
	})

	// --- facility not Placed → error ---
	t.Run("not placed rejected", func(t *testing.T) {
		k, _ := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		// Buy WITHOUT placing (stays Inventory).
		for i, matItemNo := range cropRow.MaterialItemNos {
			amount := 1
			if i < len(cropRow.MaterialItemAmounts) {
				amount = int(cropRow.MaterialItemAmounts[i])
			}
			if amount > 0 {
				k.CheatItem(matItemNo, amount)
			}
		}
		k.ReqFacilityBuy(cropRow.No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("buy failed: %v"), k.GetLastErr())
		}
		invFacilityId := k.LastL2cPacket().(*l2c.FFacilityBuy).Facility.Id

		kr, err := prepareDevCloneToPlay(k)
		if err != nil {
			t.Fatalf(color.Red("clone failed: %v"), err)
		}
		kr.ReqFacilityStatus()
		kr.ReqFacilityChangeProduction(invFacilityId, cropRecipe1No)
		if kr.GetLastSerr() != serr.CodeFacilityNotPlaced {
			t.Fatalf(color.Red("not placed: want FacilityNotPlaced, got %v"), kr.GetLastSerr())
		}
		t.Log(color.Green("✓ 미배치 시설 레시피 변경 거부"))
	})

	// --- unknown facility id → error ---
	t.Run("unknown facility id rejected", func(t *testing.T) {
		k, _ := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		k.ReqFacilityStatus()
		k.ReqFacilityChangeProduction(cms.FFacilityId(987654321), cropRecipe1No)
		if k.GetLastSerr() != serr.CodeInvalidParam {
			t.Fatalf(color.Red("unknown facility: want InvalidParam, got %v"), k.GetLastSerr())
		}
		t.Log(color.Green("✓ 알 수 없는 시설 id 거부"))
	})
}

// ---------------------------------------------------------------------------
// addProducedCount EDGES
// ---------------------------------------------------------------------------

func TestProduction_AddProducedCountEdges(t *testing.T) {
	recipe1 := requireProductionRecipe(t, cropRecipe1No, cropFacilityNo)
	cropRow := requireBuyableProductionFacility(t, cropFacilityNo)
	if len(recipe1.MaterialItemNos) != 0 {
		t.Skip("expected material-free recipe 1")
	}

	// --- production_no == 0 → error ---
	t.Run("no recipe rejected", func(t *testing.T) {
		k, _ := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
		// No changeProduction → production_no == 0.
		k.ReqFacilityAddProducedCount(facilityId)
		if k.GetLastSerr() != serr.CodeFacilityNoRecipe {
			t.Fatalf(color.Red("no recipe: want FacilityNoRecipe, got %v"), k.GetLastSerr())
		}
		t.Log(color.Green("✓ production_no==0 거부"))
	})

	// --- no crew (assigned_crew == 0) → error ---
	t.Run("no crew rejected", func(t *testing.T) {
		k, _ := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
		// Set a recipe WITHOUT a crew (clock stays NULL).
		k.ReqFacilityChangeProduction(facilityId, cropRecipe1No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("changeProduction failed: %v"), k.GetLastErr())
		}
		k.ReqFacilityAddProducedCount(facilityId)
		if k.GetLastSerr() != serr.CodeFacilityNoCrew {
			t.Fatalf(color.Red("no crew: want FacilityNoCrew, got %v"), k.GetLastSerr())
		}
		t.Log(color.Green("✓ 크루 미할당 거부"))
	})

	// --- < 1 duration elapsed → error ---
	t.Run("sub-cycle elapsed rejected", func(t *testing.T) {
		k, crewNo := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
		k.ReqFacilityAssignCrew(facilityId, crewNo)
		k.ReqFacilityChangeProduction(facilityId, cropRecipe1No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("setup failed: %v"), k.GetLastErr())
		}
		// Clock just started (now) → < 1 cycle elapsed.
		k.ReqFacilityAddProducedCount(facilityId)
		if k.GetLastSerr() != serr.CodeFacilityNotReady {
			t.Fatalf(color.Red("sub-cycle: want FacilityNotReady, got %v"), k.GetLastSerr())
		}
		t.Log(color.Green("✓ 1사이클 미만 경과 거부"))
	})

	// --- empty-materials recipe → produced = timeCount, no consumption ---
	t.Run("empty materials produces timeCount no consume", func(t *testing.T) {
		k, crewNo := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
		k.ReqFacilityAssignCrew(facilityId, crewNo)
		k.ReqFacilityChangeProduction(facilityId, cropRecipe1No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("setup failed: %v"), k.GetLastErr())
		}
		const tc = int32(5)
		k.ReqCheatFacilityProducingStart(facilityId, tc*recipe1.DurationSec)
		k.ReqFacilityAddProducedCount(facilityId)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("addProducedCount failed: %v"), k.GetLastErr())
		}
		snap := facilityField(t, k, facilityId)
		if snap.ProducedCount != tc {
			t.Fatalf(color.Red("produced_count = %d, want %d (timeCount)"), snap.ProducedCount, tc)
		}
		if snap.ProducingStartZ {
			t.Fatal(color.Red("empty-materials settlement must advance clock, not NULL it"))
		}
		assertNoProductionInvariantViolation(t, k, facilityId, "empty-materials add")
		t.Log(color.Green("✓ 무재료 레시피: produced=timeCount, 소비 없음"))
	})
}

// TestProduction_AddProducedCount_MaterialBranches exercises the material-limited
// and multi-material branches on the Mill (123).
func TestProduction_AddProducedCount_MaterialBranches(t *testing.T) {
	recipe30 := requireProductionRecipe(t, millRecipe30No, millFacilityNo)
	millRow := requireBuyableProductionFacility(t, millFacilityNo)
	if len(recipe30.MaterialItemNos) == 0 {
		t.Skip("expected material recipe 30")
	}

	// --- material-SUFFICIENT (time=3, materials ample) → produced=3, clock advanced ---
	t.Run("material sufficient produces timeCount", func(t *testing.T) {
		k, crewNo := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, millRow, 12, 12)
		k.ReqFacilityAssignCrew(facilityId, crewNo)
		k.ReqFacilityChangeProduction(facilityId, millRecipe30No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("setup failed: %v"), k.GetLastErr())
		}
		const tc = int32(3)
		cheatMaterials(t, k, recipe30, 10) // ample (10 > 3 cycles)
		matNo := recipe30.MaterialItemNos[0]
		matBefore := authoritativeCount(t, k, matNo)
		matAmount := int32(1)
		if len(recipe30.MaterialItemAmounts) > 0 && recipe30.MaterialItemAmounts[0] > 0 {
			matAmount = recipe30.MaterialItemAmounts[0]
		}

		k.ReqCheatFacilityProducingStart(facilityId, tc*recipe30.DurationSec)
		k.ReqFacilityAddProducedCount(facilityId)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("addProducedCount failed: %v"), k.GetLastErr())
		}
		snap := facilityField(t, k, facilityId)
		if snap.ProducedCount != tc {
			t.Fatalf(color.Red("produced_count = %d, want %d"), snap.ProducedCount, tc)
		}
		if snap.ProductionNo != millRecipe30No {
			t.Fatalf(color.Red("recipe must be unchanged, got %d"), snap.ProductionNo)
		}
		if snap.ProducingStartZ {
			t.Fatal(color.Red("material-sufficient must advance clock"))
		}
		if got := authoritativeCount(t, k, matNo); got != int(matBefore)-int(tc*matAmount) {
			t.Fatalf(color.Red("material %d consumed wrong: got %d, want %d"), matNo, got, int(matBefore)-int(tc*matAmount))
		}
		assertNoProductionInvariantViolation(t, k, facilityId, "material-sufficient add")
		t.Log(color.Green("✓ 재료 충분(time=3): produced=3, 클럭 전진, 레시피 유지"))
	})

	// --- material-LIMITED (time=5, materials for 2) → produced=2, production_no=0
	//     (the stop signal), produced_production_no PRESERVED (= recipe 30),
	//     producing_start UNCHANGED (NOT advanced, NOT NULLed), crew STILL ASSIGNED,
	//     response has NO Crews. New produced_production_no stop model. ---
	t.Run("material limited stops production preserves produced recipe and clock", func(t *testing.T) {
		k, crewNo := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, millRow, 12, 12)
		k.ReqFacilityAssignCrew(facilityId, crewNo)
		k.ReqFacilityChangeProduction(facilityId, millRecipe30No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("setup failed: %v"), k.GetLastErr())
		}
		const tc = int32(5)
		const matFor = int(2)
		matNo := recipe30.MaterialItemNos[0]
		// The bot must own NONE of this material so the grant of exactly matFor
		// cycles' worth is the true material ceiling (else materialCount > 2 and the
		// branch would not be material-limited). A fresh bot owns no recipe-30 mat.
		if authoritativeCount(t, k, matNo) != 0 {
			t.Skipf("bot already owns material %d — cannot pin material-limited ceiling", matNo)
		}
		cheatMaterials(t, k, recipe30, matFor) // grant only enough for 2 cycles

		k.ReqCheatFacilityProducingStart(facilityId, tc*recipe30.DurationSec)
		clockBefore := facilityField(t, k, facilityId).ProducingStartU
		k.ReqFacilityAddProducedCount(facilityId)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("addProducedCount failed: %v"), k.GetLastErr())
		}
		snap := facilityField(t, k, facilityId)
		if snap.ProducedCount != int32(matFor) {
			t.Fatalf(color.Red("produced_count = %d, want %d (material-limited)"), snap.ProducedCount, matFor)
		}
		// production_no CLEARED to 0 — the new stop signal (was: unassign crew).
		if snap.ProductionNo != 0 {
			t.Fatalf(color.Red("material-limited must clear production_no to 0, got %d"), snap.ProductionNo)
		}
		// produced_production_no PRESERVED at the recipe the output belongs to, so the
		// pending produced_count is still collectable after the stop.
		if snap.ProducedProductionNo != millRecipe30No {
			t.Fatalf(color.Red("produced_production_no MUST be preserved (=%d), got %d"), millRecipe30No, snap.ProducedProductionNo)
		}
		// producing_start UNCHANGED — material-limited neither advances nor NULLs it.
		if snap.ProducingStartZ {
			t.Fatal(color.Red("material-limited must NOT NULL the clock (new stop model)"))
		}
		if snap.ProducingStartU != clockBefore {
			t.Fatalf(color.Red("producing_start must be unchanged: got %d, want %d"), snap.ProducingStartU, clockBefore)
		}
		// The crew is STILL ASSIGNED — the stop is signalled by production_no=0, NOT by
		// unassigning the crew.
		if snap.AssignedCrewNo != crewNo {
			t.Fatalf(color.Red("material-limited must KEEP the crew assigned, got assigned_crew_no=%d"), snap.AssignedCrewNo)
		}
		// The L2C response carries NO Crews field at all (struct only has Facility +
		// ItemDiff now); the bot's crew mirror still shows the crew assigned.
		if cw, ok := k.GetCrew().Map[crewNo]; !ok || cw.AssignedId != cms.FUi64Id(facilityId) {
			t.Fatalf(color.Red("crew %d mirror must stay assigned to facility %d after material-limited stop"), crewNo, facilityId)
		}
		// We granted exactly matFor*amount and produced matFor cycles → all consumed.
		if got := authoritativeCount(t, k, matNo); got != 0 {
			t.Fatalf(color.Red("material %d should be fully consumed (got %d)"), matNo, got)
		}
		assertNoProductionInvariantViolation(t, k, facilityId, "material-limited add")
		t.Log(color.Green("✓ 재료 부족(time=5,재료=2): produced=2, production_no=0, produced_production_no 보존, 클럭 유지, 크루 유지"))
	})

	// --- zero materials + elapsed time → addProducedCount rejects CodeInsufficientItem.
	//     The new stop model errors (materialCount < 1) instead of settling 0. ---
	t.Run("zero materials with elapsed time rejected", func(t *testing.T) {
		k, crewNo := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, millRow, 12, 12)
		k.ReqFacilityAssignCrew(facilityId, crewNo)
		k.ReqFacilityChangeProduction(facilityId, millRecipe30No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("setup failed: %v"), k.GetLastErr())
		}
		matNo := recipe30.MaterialItemNos[0]
		// Grant NO materials — a fresh bot owns none of the recipe-30 material.
		if authoritativeCount(t, k, matNo) != 0 {
			t.Skipf("bot already owns material %d — cannot pin zero-material case", matNo)
		}
		// Elapse time so timeCount >= 1 but materials cannot pay even one cycle.
		k.ReqCheatFacilityProducingStart(facilityId, 3*recipe30.DurationSec)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("cheat elapsed failed: %v"), k.GetLastErr())
		}
		k.ReqFacilityAddProducedCount(facilityId)
		if k.GetLastSerr() != serr.CodeInsufficientItem {
			t.Fatalf(color.Red("zero materials: want InsufficientItem, got %v"), k.GetLastSerr())
		}
		t.Log(color.Green("✓ 재료 0 + 시간 경과: addProducedCount 거부(InsufficientItem)"))
	})

	// --- multi-material recipe consumes ALL materials correctly ---
	t.Run("multi-material consumes all", func(t *testing.T) {
		recipe31 := requireProductionRecipe(t, millRecipe31No, millFacilityNo)
		if len(recipe31.MaterialItemNos) < 2 {
			t.Skip("recipe 31 is not multi-material (CMS drift)")
		}
		k, crewNo := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, millRow, 12, 12)
		k.ReqFacilityAssignCrew(facilityId, crewNo)
		k.ReqFacilityChangeProduction(facilityId, millRecipe31No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("setup failed: %v"), k.GetLastErr())
		}
		const tc = int32(2)
		cheatMaterials(t, k, recipe31, int(tc))
		// Snapshot each material.
		type matState struct {
			no     cms.FItemNo
			before int
			amount int
		}
		mats := make([]matState, 0, len(recipe31.MaterialItemNos))
		for i, no := range recipe31.MaterialItemNos {
			amount := 1
			if i < len(recipe31.MaterialItemAmounts) && recipe31.MaterialItemAmounts[i] > 0 {
				amount = int(recipe31.MaterialItemAmounts[i])
			}
			mats = append(mats, matState{no: no, before: authoritativeCount(t, k, no), amount: amount})
		}

		k.ReqCheatFacilityProducingStart(facilityId, tc*recipe31.DurationSec)
		k.ReqFacilityAddProducedCount(facilityId)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("addProducedCount failed: %v"), k.GetLastErr())
		}
		if facilityField(t, k, facilityId).ProducedCount != tc {
			t.Fatalf(color.Red("produced_count = %d, want %d"), facilityField(t, k, facilityId).ProducedCount, tc)
		}
		for _, m := range mats {
			want := m.before - m.amount*int(tc)
			if got := authoritativeCount(t, k, m.no); got != want {
				t.Fatalf(color.Red("multi-material %d consumed wrong: got %d, want %d"), m.no, got, want)
			}
		}
		assertNoProductionInvariantViolation(t, k, facilityId, "multi-material add")
		t.Log(color.Green("✓ 다중 재료 레시피: 모든 재료 정확히 소비"))
	})
}

// ---------------------------------------------------------------------------
// produced_production_no STOP-MODEL FLOW — the headline of Stage 1: a
// material-exhaust stops the active recipe (production_no → 0) but the accumulated
// produced_count remains collectable because produced_production_no stickily holds
// the recipe it belongs to. getProducedItems must still grant the right products
// AFTER production_no == 0.
// ---------------------------------------------------------------------------

func TestProduction_MaterialExhaustStopThenCollectFlow(t *testing.T) {
	recipe30 := requireProductionRecipe(t, millRecipe30No, millFacilityNo)
	millRow := requireBuyableProductionFacility(t, millFacilityNo)
	if len(recipe30.MaterialItemNos) == 0 {
		t.Skip("expected material recipe 30")
	}
	if len(recipe30.ProductItemNosRows) == 0 {
		t.Skip("recipe has no product")
	}

	k, crewNo := prepareProductionBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	facilityId := buyAndPlaceProductionFacility(t, k, millRow, 12, 12)
	k.ReqFacilityAssignCrew(facilityId, crewNo)

	// changeProduction → both production_no and produced_production_no = recipe 30.
	k.ReqFacilityChangeProduction(facilityId, millRecipe30No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("changeProduction failed: %v"), k.GetLastErr())
	}
	if facilityField(t, k, facilityId).ProducedProductionNo != millRecipe30No {
		t.Fatalf(color.Red("changeProduction must set produced_production_no=%d"), millRecipe30No)
	}

	const tc = int32(5)
	const matFor = int(2)
	matNo := recipe30.MaterialItemNos[0]
	if authoritativeCount(t, k, matNo) != 0 {
		t.Skipf("bot already owns material %d — cannot pin material-limited ceiling", matNo)
	}
	cheatMaterials(t, k, recipe30, matFor) // only enough for 2 cycles

	productNo := recipe30.ProductItemNosRows[0].No
	productAmount := int32(1)
	if len(recipe30.ProductAmounts) > 0 {
		productAmount = recipe30.ProductAmounts[0]
	}

	// addProducedCount with time for 5 but materials for 2 → material-limited stop:
	// produced_count = 2, production_no → 0, produced_production_no preserved = 30.
	k.ReqCheatFacilityProducingStart(facilityId, tc*recipe30.DurationSec)
	k.ReqFacilityAddProducedCount(facilityId)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("addProducedCount failed: %v"), k.GetLastErr())
	}
	addSnap := facilityField(t, k, facilityId)
	if addSnap.ProducedCount != int32(matFor) {
		t.Fatalf(color.Red("produced_count = %d, want %d"), addSnap.ProducedCount, matFor)
	}
	if addSnap.ProductionNo != 0 {
		t.Fatalf(color.Red("material-exhaust must clear production_no, got %d"), addSnap.ProductionNo)
	}
	if addSnap.ProducedProductionNo != millRecipe30No {
		t.Fatalf(color.Red("produced_production_no must survive the stop (=%d), got %d"), millRecipe30No, addSnap.ProducedProductionNo)
	}
	assertNoProductionInvariantViolation(t, k, facilityId, "after material-exhaust stop")

	// getProducedItems must STILL grant recipe 30's products from produced_production_no
	// even though production_no == 0.
	productBefore := authoritativeCount(t, k, productNo)
	k.ReqFacilityGetProducedItems(facilityId)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("getProducedItems after stop failed: %v"), k.GetLastErr())
	}
	getSnap := facilityField(t, k, facilityId)
	if getSnap.ProducedCount != 0 {
		t.Fatalf(color.Red("produced_count must be 0 after collect, got %d"), getSnap.ProducedCount)
	}
	// production_no is still 0 (stopped), so the resync clears produced_production_no to 0.
	if getSnap.ProductionNo != 0 {
		t.Fatalf(color.Red("production_no must stay 0 after collect, got %d"), getSnap.ProductionNo)
	}
	if getSnap.ProducedProductionNo != 0 {
		t.Fatalf(color.Red("produced_production_no must resync to 0 (production stopped), got %d"), getSnap.ProducedProductionNo)
	}
	wantProduct := productBefore + int(productAmount*int32(matFor))
	if got := authoritativeCount(t, k, productNo); got != wantProduct {
		t.Fatalf(color.Red("product %d after collect = %d, want %d (granted from produced_production_no)"), productNo, got, wantProduct)
	}
	assertNoProductionInvariantViolation(t, k, facilityId, "after collect post-stop")

	t.Log(color.Green("✓ 재료소진 정지(production_no=0) 후에도 produced_production_no로 수령 성공"))
}

// ---------------------------------------------------------------------------
// changeProduction same-recipe RESUME (D2) — re-selecting the recipe the pending
// output belongs to (production_no == 0 after a material-exhaust stop, but
// produced_production_no still holds it and produced_count > 0) is ALLOWED: it
// resumes that recipe and restamps the clock without stranding the uncollected
// output. Only switching to a DIFFERENT recipe while output is pending is blocked
// (CodeFacilityOutputUncollected). This pins the AC-CP2 same-recipe exception.
// ---------------------------------------------------------------------------

func TestProduction_ChangeProductionSameRecipeResume(t *testing.T) {
	recipe30 := requireProductionRecipe(t, millRecipe30No, millFacilityNo)
	millRow := requireBuyableProductionFacility(t, millFacilityNo)
	if len(recipe30.MaterialItemNos) == 0 {
		t.Skip("expected material recipe 30")
	}

	k, crewNo := prepareProductionBot(t)
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	facilityId := buyAndPlaceProductionFacility(t, k, millRow, 12, 12)
	k.ReqFacilityAssignCrew(facilityId, crewNo)

	// changeProduction → both production_no and produced_production_no = recipe 30.
	k.ReqFacilityChangeProduction(facilityId, millRecipe30No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("changeProduction failed: %v"), k.GetLastErr())
	}

	// Drive a material-exhaust stop: materials for 2 cycles but time for 5 →
	// produced_count = 2, production_no → 0, produced_production_no sticks at 30.
	const tc = int32(5)
	const matFor = int(2)
	matNo := recipe30.MaterialItemNos[0]
	if authoritativeCount(t, k, matNo) != 0 {
		t.Skipf("bot already owns material %d — cannot pin material-limited ceiling", matNo)
	}
	cheatMaterials(t, k, recipe30, matFor)
	k.ReqCheatFacilityProducingStart(facilityId, tc*recipe30.DurationSec)
	k.ReqFacilityAddProducedCount(facilityId)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("addProducedCount failed: %v"), k.GetLastErr())
	}
	stopSnap := facilityField(t, k, facilityId)
	if stopSnap.ProductionNo != 0 || stopSnap.ProducedProductionNo != millRecipe30No || stopSnap.ProducedCount != int32(matFor) {
		t.Fatalf(color.Red("precondition: want production_no=0, produced_production_no=%d, produced_count=%d; got %d/%d/%d"),
			millRecipe30No, matFor, stopSnap.ProductionNo, stopSnap.ProducedProductionNo, stopSnap.ProducedCount)
	}

	// D2: re-select the SAME recipe (== produced_production_no) with pending output.
	// Must be ALLOWED — it resumes recipe 30 and restamps the clock; the pending
	// produced_count stays collectable (produced_production_no unchanged).
	kr, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("clone failed: %v"), err)
	}
	kr.ReqFacilityStatus()
	kr.ReqFacilityChangeProduction(facilityId, millRecipe30No)
	if kr.GetLastErr() != nil {
		t.Fatalf(color.Red("same-recipe resume must be allowed, got %v"), kr.GetLastErr())
	}
	resumeSnap := facilityField(t, kr, facilityId)
	if resumeSnap.ProductionNo != millRecipe30No {
		t.Fatalf(color.Red("resume must set production_no=%d, got %d"), millRecipe30No, resumeSnap.ProductionNo)
	}
	if resumeSnap.ProducedProductionNo != millRecipe30No {
		t.Fatalf(color.Red("resume must keep produced_production_no=%d, got %d"), millRecipe30No, resumeSnap.ProducedProductionNo)
	}
	if resumeSnap.ProducedCount != int32(matFor) {
		t.Fatalf(color.Red("resume must preserve produced_count=%d (output not stranded), got %d"), matFor, resumeSnap.ProducedCount)
	}
	assertNoProductionInvariantViolation(t, kr, facilityId, "after same-recipe resume")
	t.Log(color.Green("✓ 재료소진 정지 후 동일 레시피 재선택 허용(출력 보존)"))
}

// ---------------------------------------------------------------------------
// changeProduction STOP (production_no = 0) — the 생산 중단 path the production popup's
// 생산 중 / 생산 대기 button sends. Clears the active recipe + clock, keeps
// produced_production_no sticky, never touches the crew, and is allowed with pending output.
// ---------------------------------------------------------------------------

func TestProduction_ChangeProductionStop(t *testing.T) {
	recipe1 := requireProductionRecipe(t, cropRecipe1No, cropFacilityNo)
	cropRow := requireBuyableProductionFacility(t, cropFacilityNo)

	// --- stop a producing facility: production_no → 0, clock NULL, produced_production_no
	//     sticky, crew left assigned. ---
	t.Run("stop clears recipe keeps sticky pointer and crew", func(t *testing.T) {
		k, crewNo := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
		k.ReqFacilityAssignCrew(facilityId, crewNo)
		k.ReqFacilityChangeProduction(facilityId, cropRecipe1No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("setup failed: %v"), k.GetLastErr())
		}
		before := facilityField(t, k, facilityId)
		if before.ProductionNo != cropRecipe1No || before.ProducingStartZ {
			t.Fatal(color.Red("facility must be producing before stop"))
		}

		// Stop: changeProduction(0).
		k.ReqFacilityChangeProduction(facilityId, cms.FProductionNo(0))
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("stop changeProduction(0) failed: %v"), k.GetLastErr())
		}
		snap := facilityField(t, k, facilityId)
		if snap.ProductionNo != 0 {
			t.Fatalf(color.Red("stop must clear production_no, got %d"), snap.ProductionNo)
		}
		if !snap.ProducingStartZ {
			t.Fatal(color.Red("stop must NULL the producing clock"))
		}
		if snap.ProducedProductionNo != cropRecipe1No {
			t.Fatalf(color.Red("stop must keep produced_production_no sticky (=%d), got %d"), cropRecipe1No, snap.ProducedProductionNo)
		}
		if snap.AssignedCrewNo != crewNo {
			t.Fatalf(color.Red("stop must NOT touch the crew, got assigned_crew_no=%d"), snap.AssignedCrewNo)
		}
		assertNoProductionInvariantViolation(t, k, facilityId, "stop clears recipe")
		t.Log(color.Green("✓ 생산 중단: production_no=0, 클럭 NULL, produced_production_no 보존, 크루 유지"))
	})

	// --- stop is ALLOWED with pending output, and preserves produced_count +
	//     produced_production_no so the output stays collectable. ---
	t.Run("stop allowed with pending output", func(t *testing.T) {
		k, crewNo := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
		k.ReqFacilityAssignCrew(facilityId, crewNo)
		k.ReqFacilityChangeProduction(facilityId, cropRecipe1No)
		// Accrue produced_count > 0 (material-free recipe → time-limited, clock advances).
		k.ReqCheatFacilityProducingStart(facilityId, 2*recipe1.DurationSec)
		k.ReqFacilityAddProducedCount(facilityId)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("setup (accrue) failed: %v"), k.GetLastErr())
		}
		before := facilityField(t, k, facilityId)
		if before.ProducedCount == 0 {
			t.Fatal(color.Red("expected produced_count > 0"))
		}

		// Stop while output pending — must be ALLOWED (not OutputUncollected-rejected).
		k.ReqFacilityChangeProduction(facilityId, cms.FProductionNo(0))
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("stop with pending output must be allowed: %v"), k.GetLastErr())
		}
		snap := facilityField(t, k, facilityId)
		if snap.ProductionNo != 0 {
			t.Fatalf(color.Red("stop must clear production_no, got %d"), snap.ProductionNo)
		}
		if snap.ProducedProductionNo != cropRecipe1No {
			t.Fatalf(color.Red("produced_production_no MUST survive stop (=%d), got %d"), cropRecipe1No, snap.ProducedProductionNo)
		}
		if snap.ProducedCount != before.ProducedCount {
			t.Fatalf(color.Red("produced_count must be preserved across stop: got %d, want %d"), snap.ProducedCount, before.ProducedCount)
		}
		assertNoProductionInvariantViolation(t, k, facilityId, "stop with pending output")
		t.Log(color.Green("✓ 미수령 있어도 생산 중단 허용: produced_production_no/produced_count 보존"))
	})
}

// ---------------------------------------------------------------------------
// getProducedItems EDGES
// ---------------------------------------------------------------------------

func TestProduction_GetProducedItemsEdges(t *testing.T) {
	recipe1 := requireProductionRecipe(t, cropRecipe1No, cropFacilityNo)
	cropRow := requireBuyableProductionFacility(t, cropFacilityNo)
	if len(recipe1.MaterialItemNos) != 0 {
		t.Skip("expected material-free recipe 1")
	}
	if len(recipe1.ProductItemNosRows) == 0 {
		t.Skip("recipe has no product")
	}

	// --- produced_count == 0 → error ---
	t.Run("nothing to collect rejected", func(t *testing.T) {
		k, crewNo := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
		k.ReqFacilityAssignCrew(facilityId, crewNo)
		k.ReqFacilityChangeProduction(facilityId, cropRecipe1No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("setup failed: %v"), k.GetLastErr())
		}
		// produced_count is 0 (never settled).
		k.ReqFacilityGetProducedItems(facilityId)
		if k.GetLastSerr() != serr.CodeFacilityNothingToCollect {
			t.Fatalf(color.Red("nothing to collect: want FacilityNothingToCollect, got %v"), k.GetLastSerr())
		}
		t.Log(color.Green("✓ produced_count==0 수령 거부"))
	})

	// --- grants exactly amount*count, count→0, recipe+clock preserved ---
	t.Run("grants exact amount preserves recipe and clock", func(t *testing.T) {
		k, crewNo := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
		k.ReqFacilityAssignCrew(facilityId, crewNo)
		k.ReqFacilityChangeProduction(facilityId, cropRecipe1No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("setup failed: %v"), k.GetLastErr())
		}
		const cnt = int32(4)
		k.ReqCheatFacilityProducingStart(facilityId, cnt*recipe1.DurationSec)
		k.ReqFacilityAddProducedCount(facilityId)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("addProducedCount failed: %v"), k.GetLastErr())
		}

		productNo := recipe1.ProductItemNosRows[0].No
		productAmount := int32(1)
		if len(recipe1.ProductAmounts) > 0 {
			productAmount = recipe1.ProductAmounts[0]
		}
		before := authoritativeCount(t, k, productNo)
		clockBefore := facilityField(t, k, facilityId).ProducingStartU

		k.ReqFacilityGetProducedItems(facilityId)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("getProducedItems failed: %v"), k.GetLastErr())
		}
		snap := facilityField(t, k, facilityId)
		if snap.ProducedCount != 0 {
			t.Fatalf(color.Red("produced_count must be 0 after collect, got %d"), snap.ProducedCount)
		}
		if snap.ProductionNo != cropRecipe1No {
			t.Fatalf(color.Red("recipe must be preserved, got %d"), snap.ProductionNo)
		}
		if snap.ProducingStartU != clockBefore {
			t.Fatalf(color.Red("clock must be preserved: got %d, want %d"), snap.ProducingStartU, clockBefore)
		}
		if got := authoritativeCount(t, k, productNo); got != before+int(productAmount*cnt) {
			t.Fatalf(color.Red("product %d granted wrong: got %d, want %d"), productNo, got, before+int(productAmount*cnt))
		}
		assertNoProductionInvariantViolation(t, k, facilityId, "after getProducedItems")
		t.Log(color.Green("✓ 정확히 amount*count 지급, count→0, 레시피+클럭 보존"))
	})
}

// ---------------------------------------------------------------------------
// assignCrew CLOCK EDGES
// ---------------------------------------------------------------------------

func TestProduction_AssignCrewClockEdges(t *testing.T) {
	recipe1 := requireProductionRecipe(t, cropRecipe1No, cropFacilityNo)
	cropRow := requireBuyableProductionFacility(t, cropFacilityNo)
	if len(recipe1.MaterialItemNos) != 0 {
		t.Skip("expected material-free recipe 1")
	}

	// --- assign crew to crewless facility w/ valid production_no → start = now ---
	t.Run("assign starts clock", func(t *testing.T) {
		k, crewNo := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
		// Recipe set WITHOUT crew → clock NULL.
		k.ReqFacilityChangeProduction(facilityId, cropRecipe1No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("changeProduction failed: %v"), k.GetLastErr())
		}
		if !facilityField(t, k, facilityId).ProducingStartZ {
			t.Fatal(color.Red("clock should be NULL before crew"))
		}
		// Assign crew → clock starts now.
		k.ReqFacilityAssignCrew(facilityId, crewNo)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("assignCrew failed: %v"), k.GetLastErr())
		}
		snap := facilityField(t, k, facilityId)
		if snap.ProducingStartZ {
			t.Fatal(color.Red("assigning a crew to a recipe'd facility must start the clock"))
		}
		if snap.ProductionNo != cropRecipe1No {
			t.Fatalf(color.Red("recipe must be unchanged, got %d"), snap.ProductionNo)
		}
		assertNoProductionInvariantViolation(t, k, facilityId, "assign starts clock")
		t.Log(color.Green("✓ 크루 할당 시 클럭 시작(now)"))
	})

	// --- unassign from a producing facility KEEPS its recipe SELECTED (생산 대기):
	//     production_no UNCHANGED, producing_start UNCHANGED, crew removed. "Producing" is
	//     the production_no AND assigned_crew_no 2-AND, so a crewless facility does not
	//     produce even with a recipe set; re-assigning a crew resumes it. ---
	t.Run("unassign keeps recipe selected (생산 대기)", func(t *testing.T) {
		k, crewNo := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
		k.ReqFacilityAssignCrew(facilityId, crewNo)
		k.ReqFacilityChangeProduction(facilityId, cropRecipe1No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("setup failed: %v"), k.GetLastErr())
		}
		before := facilityField(t, k, facilityId)
		if before.ProducingStartZ {
			t.Fatal(color.Red("clock should be running before unassign"))
		}
		// Unassign (crew_no 0). The facility is NOT written — production_no and
		// producing_start are left exactly as they were; only the crew is removed.
		k.ReqFacilityAssignCrew(facilityId, 0)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("unassign failed: %v"), k.GetLastErr())
		}
		snap := facilityField(t, k, facilityId)
		if snap.AssignedCrewNo != 0 {
			t.Fatalf(color.Red("unassign must remove the crew, got assigned_crew_no=%d"), snap.AssignedCrewNo)
		}
		if snap.ProductionNo != cropRecipe1No {
			t.Fatalf(color.Red("unassign must KEEP the recipe (생산 대기), got production_no=%d, want %d"), snap.ProductionNo, cropRecipe1No)
		}
		if snap.ProducingStartU != before.ProducingStartU {
			t.Fatalf(color.Red("unassign must LEAVE producing_start unchanged: got %d, want %d"), snap.ProducingStartU, before.ProducingStartU)
		}
		assertNoProductionInvariantViolation(t, k, facilityId, "unassign keeps recipe")
		t.Log(color.Green("✓ 크루 해제: production_no 유지(생산 대기), producing_start 불변, 크루 제거"))
	})

	// --- unassign while producing with produced_count > 0 → production_no KEPT (생산 대기)
	//     and produced_production_no PRESERVED (output still collectable), clock unchanged. ---
	t.Run("unassign with pending output keeps recipe", func(t *testing.T) {
		k, crewNo := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
		k.ReqFacilityAssignCrew(facilityId, crewNo)
		k.ReqFacilityChangeProduction(facilityId, cropRecipe1No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("setup failed: %v"), k.GetLastErr())
		}
		// Accrue produced_count > 0 (material-free recipe → time-limited, clock advances).
		k.ReqCheatFacilityProducingStart(facilityId, 2*recipe1.DurationSec)
		k.ReqFacilityAddProducedCount(facilityId)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("addProducedCount failed: %v"), k.GetLastErr())
		}
		before := facilityField(t, k, facilityId)
		if before.ProducedCount == 0 {
			t.Fatal(color.Red("expected produced_count > 0"))
		}
		assertNoProductionInvariantViolation(t, k, facilityId, "before unassign (pending)")

		// Unassign → production_no KEPT (생산 대기), produced_production_no preserved, clock unchanged.
		k.ReqFacilityAssignCrew(facilityId, 0)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("unassign failed: %v"), k.GetLastErr())
		}
		snap := facilityField(t, k, facilityId)
		if snap.AssignedCrewNo != 0 {
			t.Fatalf(color.Red("unassign must remove the crew, got assigned_crew_no=%d"), snap.AssignedCrewNo)
		}
		if snap.ProductionNo != cropRecipe1No {
			t.Fatalf(color.Red("unassign must KEEP the recipe (생산 대기), got production_no=%d, want %d"), snap.ProductionNo, cropRecipe1No)
		}
		if snap.ProducedProductionNo != cropRecipe1No {
			t.Fatalf(color.Red("produced_production_no MUST be preserved (=%d), got %d"), cropRecipe1No, snap.ProducedProductionNo)
		}
		if snap.ProducingStartZ {
			t.Fatal(color.Red("unassign must NOT NULL the clock"))
		}
		if snap.ProducingStartU != before.ProducingStartU {
			t.Fatalf(color.Red("producing_start must be unchanged: got %d, want %d"), snap.ProducingStartU, before.ProducingStartU)
		}
		assertNoProductionInvariantViolation(t, k, facilityId, "unassign with pending output keeps recipe")
		t.Log(color.Green("✓ 미수령 있을 때 크루 해제: production_no 유지(생산 대기), produced_production_no 보존, 클럭 불변"))
	})

	// --- AUTO-MOVE: reassigning a producing facility's crew to ANOTHER facility leaves the
	//     pulled-from facility in 생산 대기 — production_no KEPT, producing_start UNCHANGED,
	//     crew removed. It no longer produces (the 2-AND fails on crew), but the recipe stays
	//     selected so a returning crew resumes it. The client (crop overlay + 생산 중 popup)
	//     keys on the same 2-AND, so the field stops animating the instant its crew leaves. ---
	t.Run("auto-move leaves pulled-from in 생산 대기", func(t *testing.T) {
		millRow := requireBuyableProductionFacility(t, millFacilityNo)
		k, crewNo := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		// Facility A (cropland): set producing with the crew.
		facilityA := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
		k.ReqFacilityAssignCrew(facilityA, crewNo)
		k.ReqFacilityChangeProduction(facilityA, cropRecipe1No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("setup A failed: %v"), k.GetLastErr())
		}
		beforeA := facilityField(t, k, facilityA)
		if beforeA.ProductionNo != cropRecipe1No || beforeA.ProducingStartZ {
			t.Fatal(color.Red("facility A must be producing before the move"))
		}
		// Facility B (mill): a separate crew target, no recipe set on it.
		facilityB := buyAndPlaceProductionFacility(t, k, millRow, 12, 12)

		// Move the crew A → B. A loses its crew but KEEPS its recipe (생산 대기).
		k.ReqFacilityAssignCrew(facilityB, crewNo)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("auto-move assignCrew failed: %v"), k.GetLastErr())
		}
		snapA := facilityField(t, k, facilityA)
		if snapA.AssignedCrewNo != 0 {
			t.Fatalf(color.Red("facility A must lose its crew, got assigned_crew_no=%d"), snapA.AssignedCrewNo)
		}
		if snapA.ProductionNo != cropRecipe1No {
			t.Fatalf(color.Red("auto-move must KEEP pulled-from recipe (생산 대기), got production_no=%d, want %d"), snapA.ProductionNo, cropRecipe1No)
		}
		// producing_start left exactly as it was (the pulled-from facility is not written).
		if snapA.ProducingStartZ || snapA.ProducingStartU != beforeA.ProducingStartU {
			t.Fatalf(color.Red("producing_start must be left unchanged: got %d (zero=%v), want %d"),
				snapA.ProducingStartU, snapA.ProducingStartZ, beforeA.ProducingStartU)
		}
		snapB := facilityField(t, k, facilityB)
		if snapB.AssignedCrewNo != crewNo {
			t.Fatalf(color.Red("facility B must hold the moved crew, got %d"), snapB.AssignedCrewNo)
		}
		assertNoProductionInvariantViolation(t, k, facilityA, "auto-move leaves A in 생산 대기")
		assertNoProductionInvariantViolation(t, k, facilityB, "auto-move target B")
		t.Log(color.Green("✓ 크루 이동: 출발 시설 생산 대기(production_no 유지, 크루 제거), producing_start 불변"))
	})
}

// ---------------------------------------------------------------------------
// handleKeep production-gate edges — the same shared hasPendingProduction
// predicate that gates changeProduction also gates Keep (taking a producible
// facility off-map would strand its output). Three conditions: a genuinely
// producible facility (crew + materials + elapsed time, even with
// produced_count == 0) is BLOCKED; a facility with elapsed time but no materials
// is NOT blocked (the predicate is min(timeCount, materialCount) >= 1, not
// time-only).
// ---------------------------------------------------------------------------

func TestProduction_KeepProductionGateEdges(t *testing.T) {
	cropRow := requireBuyableProductionFacility(t, cropFacilityNo)
	if !cropRow.IsKeepable {
		t.Skip("Cropland 101 is not keepable (CMS drift)")
	}

	// --- producible (crew + materials + elapsed time, produced_count == 0) → Keep BLOCKED.
	//     Material-free recipe 1 has unbounded materials, so crew + elapsed cycle is
	//     enough to make the predicate true even before addProducedCount. ---
	t.Run("blocked when producible cycle pending", func(t *testing.T) {
		recipe1 := requireProductionRecipe(t, cropRecipe1No, cropFacilityNo)
		if len(recipe1.MaterialItemNos) != 0 {
			t.Skip("expected material-free recipe 1")
		}
		k, crewNo := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
		k.ReqFacilityAssignCrew(facilityId, crewNo)
		k.ReqFacilityChangeProduction(facilityId, cropRecipe1No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("setup failed: %v"), k.GetLastErr())
		}
		// Backdate so >= 1 cycle elapsed but DO NOT settle (produced_count stays 0).
		k.ReqCheatFacilityProducingStart(facilityId, recipe1.DurationSec)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("cheat elapsed failed: %v"), k.GetLastErr())
		}
		if facilityField(t, k, facilityId).ProducedCount != 0 {
			t.Fatal(color.Red("produced_count must still be 0 for this edge"))
		}
		kr, err := prepareDevCloneToPlay(k)
		if err != nil {
			t.Fatalf(color.Red("clone failed: %v"), err)
		}
		kr.ReqFacilityStatus()
		kr.ReqFacilityKeep(facilityId)
		if kr.GetLastSerr() != serr.CodeFacilityOutputUncollected {
			t.Fatalf(color.Red("keep blocked by producible cycle: want FacilityOutputUncollected, got %v"), kr.GetLastSerr())
		}
		t.Log(color.Green("✓ 생산 가능(크루+재료+시간, produced_count==0) 시 Keep 차단"))
	})

	// --- elapsed time but NO materials → Keep ALLOWED (predicate false). ---
	t.Run("not blocked when elapsed time but no materials", func(t *testing.T) {
		recipe30 := requireProductionRecipe(t, millRecipe30No, millFacilityNo)
		millRow := requireBuyableProductionFacility(t, millFacilityNo)
		if !millRow.IsKeepable {
			t.Skip("Mill 123 is not keepable (CMS drift)")
		}
		if len(recipe30.MaterialItemNos) == 0 {
			t.Skip("expected material recipe 30")
		}
		k, crewNo := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, millRow, 12, 12)
		k.ReqFacilityAssignCrew(facilityId, crewNo)
		k.ReqFacilityChangeProduction(facilityId, millRecipe30No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("setup failed: %v"), k.GetLastErr())
		}
		// A fresh bot owns no recipe-30 material → materialCount == 0.
		if authoritativeCount(t, k, recipe30.MaterialItemNos[0]) != 0 {
			t.Skipf("bot already owns material %d — cannot pin zero-material case", recipe30.MaterialItemNos[0])
		}
		// Elapse >= 1 cycle but grant NO materials.
		k.ReqCheatFacilityProducingStart(facilityId, 3*recipe30.DurationSec)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("cheat elapsed failed: %v"), k.GetLastErr())
		}
		kr, err := prepareDevCloneToPlay(k)
		if err != nil {
			t.Fatalf(color.Red("clone failed: %v"), err)
		}
		kr.ReqFacilityStatus()
		kr.ReqFacilityKeep(facilityId)
		if kr.GetLastErr() != nil {
			t.Fatalf(color.Red("keep with no materials must be allowed, got %v"), kr.GetLastErr())
		}
		snap := facilityField(t, kr, facilityId)
		if snap.ProductionNo != 0 {
			t.Fatalf(color.Red("Keep must clear production_no, got %d"), snap.ProductionNo)
		}
		// Keep also clears the sticky produced_production_no (a kept facility holds no
		// pending output — the gate guarantees produced_count == 0).
		if snap.ProducedProductionNo != 0 {
			t.Fatalf(color.Red("Keep must clear produced_production_no, got %d"), snap.ProducedProductionNo)
		}
		t.Log(color.Green("✓ 시간 경과+재료 없음: Keep 허용(3조건 술어)"))
	})
}

// ---------------------------------------------------------------------------
// cheatFacilityProducingStart guard edges (dev cheat preconditions)
// ---------------------------------------------------------------------------

func TestProduction_CheatProducingStartGuards(t *testing.T) {
	recipe1 := requireProductionRecipe(t, cropRecipe1No, cropFacilityNo)
	cropRow := requireBuyableProductionFacility(t, cropFacilityNo)

	// --- idle facility (no recipe / NULL clock) → CodeFacilityNoRecipe ---
	t.Run("idle facility rejected", func(t *testing.T) {
		k, _ := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		facilityId := buyAndPlaceProductionFacility(t, k, cropRow, 10, 10)
		k.ReqCheatFacilityProducingStart(facilityId, recipe1.DurationSec)
		if k.GetLastSerr() != serr.CodeFacilityNoRecipe {
			t.Fatalf(color.Red("idle facility: want FacilityNoRecipe, got %v"), k.GetLastSerr())
		}
		t.Log(color.Green("✓ 비생산(idle) 시설 치트 거부"))
	})

	// --- unknown facility id → CodeInvalidParam ---
	t.Run("unknown facility rejected", func(t *testing.T) {
		k, _ := prepareProductionBot(t)
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
		k.ReqFacilityStatus()
		k.ReqCheatFacilityProducingStart(cms.FFacilityId(192837465), recipe1.DurationSec)
		if k.GetLastSerr() != serr.CodeInvalidParam {
			t.Fatalf(color.Red("unknown facility: want InvalidParam, got %v"), k.GetLastSerr())
		}
		t.Log(color.Green("✓ 알 수 없는 시설 치트 거부"))
	})
}
