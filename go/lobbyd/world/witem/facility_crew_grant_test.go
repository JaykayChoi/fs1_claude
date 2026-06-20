package witem

// facility_crew_grant_test.go — DB-free unit tests for the facility/crew/exp
// grant pipeline (US-009 Test Plan T1 U1–U16 + T9 strengthenings G-1/G-9/G-12).
//
// Like storage_test.go / item_avgcost_test.go this is fully DB-free: cms.Item /
// cms.Facility are mutable package maps, so the tests register just the rows they
// need (no CSV load) and a t.Cleanup restores the maps. The grant is driven through
// the REAL path (IncItemGroupToDiff → finalizeFacilityOrCrewActionInc) wherever an
// end-to-end assertion is possible; the apply layer (applyFacilityInc/applyCrewInc)
// and the proto extractors (DiffToProtoStatus / DiffToProtoDiffWithoutState /
// FacilitiesFromDiff / CrewsFromDiff) are exercised directly. CMS globals are
// mutated, so no t.Parallel.

import (
	"fs1/cms"
	"fs1/common/sqflake"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/world/wfacility"
	"fs1/proto/co"
	"testing"
)

// Test fixture CMS numbers (arbitrary, do not have to match real CMS).
const (
	tFacItemNo      cms.FItemNo     = 92001 // Facility-type item → maps to tFacNoA (storage, MaxAmount default unlimited here unless overridden per-test)
	tFacItemMultiNo cms.FItemNo     = 92002 // Facility-type item mapping to [tFacNoA, tFacNoB] (U6)
	tFacItemCapNo   cms.FItemNo     = 92003 // Facility-type item with MaxAmount=N (U5 cap)
	tCrewItemNo     cms.FItemNo     = 92004 // Crew-type item → maps to tCrewNo
	tExpGrantItemNo      cms.FItemNo     = 92005 // Exp-type (vault) item (U14)
	tFacItemEmptyNo cms.FItemNo     = 92006 // Facility-type item with empty FacilityNo slice (U16/G-12)
	tFacNoA         cms.FFacilityNo = 92010 // storage-typed facility (InitialOpt → level 1)
	tFacNoB         cms.FFacilityNo = 92011 // second storage-typed facility (multi-FacilityNo target)
	tCrewNo         cms.FCrewNo     = 92020 // crew no granted by tCrewItemNo
	tCapMax         int64           = 3     // MaxAmount for the cap-test facility item
)

// gWfacilityInited guards a one-time wfacility.Init() across the per-test fixture installs.
var gWfacilityInited bool

// installFacilityCrewCmsFixtures registers the CMS rows used by these tests and
// returns a cleanup (via t.Cleanup) that removes them so the global maps are left
// as found. Also lazily inits the package sqflake generators (witem.gIdGen for the
// vault/exp path; wfacility's generator is inited via finalize through GenId()).
func installFacilityCrewCmsFixtures(t *testing.T) {
	t.Helper()

	// finalizeFacilityOrCrewActionInc mints facility_ids via wfacility.GenId(), and
	// the exp/vault path mints item ids via witem.GenId(); both need their package
	// sqflake generator inited (normally done by witem.Init / wfacility.Init at boot).
	if gIdGen == nil {
		gIdGen = sqflake.NewGen(0)
	}
	// wfacility.GenId() (called by finalizeFacilityOrCrewActionInc to mint facility_ids)
	// needs wfacility's package sqflake generator inited. Idempotent for tests; sqflake
	// embeds a timestamp so re-init never collides within a run.
	if !gWfacilityInited {
		wfacility.Init()
		gWfacilityInited = true
	}

	cms.Facility[tFacNoA] = &cms.FFacilityRow{No: tFacNoA, FacilityType: cms.FacilityTypeStorage}
	cms.Facility[tFacNoB] = &cms.FFacilityRow{No: tFacNoB, FacilityType: cms.FacilityTypeStorage}

	// Facility-type items. MaxAmount 0 → unlimited (so U1/U2/U3 can mint >1 without
	// hitting the cap); the cap-test item carries an explicit MaxAmount.
	cms.Item[tFacItemNo] = &cms.FItemRow{
		No: tFacItemNo, ItemType: cms.ItemTypeFacility, FacilityNo: []cms.FFacilityNo{tFacNoA},
	}
	cms.Item[tFacItemMultiNo] = &cms.FItemRow{
		No: tFacItemMultiNo, ItemType: cms.ItemTypeFacility,
		FacilityNo: []cms.FFacilityNo{tFacNoA, tFacNoB},
	}
	cms.Item[tFacItemCapNo] = &cms.FItemRow{
		No: tFacItemCapNo, ItemType: cms.ItemTypeFacility, MaxAmount: tCapMax,
		FacilityNo: []cms.FFacilityNo{tFacNoA},
	}
	cms.Item[tFacItemEmptyNo] = &cms.FItemRow{
		No: tFacItemEmptyNo, ItemType: cms.ItemTypeFacility, FacilityNo: []cms.FFacilityNo{},
	}
	cms.Item[tCrewItemNo] = &cms.FItemRow{
		No: tCrewItemNo, ItemType: cms.ItemTypeCrew, CrewNo: []cms.FCrewNo{tCrewNo},
	}
	cms.Item[tExpGrantItemNo] = &cms.FItemRow{No: tExpGrantItemNo, ItemType: cms.ItemTypeExp}

	t.Cleanup(func() {
		delete(cms.Facility, tFacNoA)
		delete(cms.Facility, tFacNoB)
		delete(cms.Item, tFacItemNo)
		delete(cms.Item, tFacItemMultiNo)
		delete(cms.Item, tFacItemCapNo)
		delete(cms.Item, tFacItemEmptyNo)
		delete(cms.Item, tCrewItemNo)
		delete(cms.Item, tExpGrantItemNo)
	})
}

// fakeFacilityCrewSession implements only the genv.ISession methods the
// finalize/apply paths touch (Store() and CanLogItemDiff()), mirroring
// fakeAvgSession in item_avgcost_test.go. Any other call panics via the nil
// embedded interface, surfacing accidental dependencies.
type fakeFacilityCrewSession struct {
	genv.ISession
	store *genv.FStore
}

func (this *fakeFacilityCrewSession) Store() *genv.FStore  { return this.store }
func (this *fakeFacilityCrewSession) CanLogItemDiff() bool { return false }

// newFacilityCrewSession builds a session whose store has a loaded Inven, Facility
// and Crew (the post-status state every grant runs against). Replicates the
// storage_test newStorageStore wiring plus a loaded Inven (item_avgcost_test) and a
// loaded Crew.
func newFacilityCrewSession() *fakeFacilityCrewSession {
	store := genv.NewStore()
	store.Inven = genv.NewInventory()
	store.Facility = genv.NewFacility()
	store.Crew = genv.NewCrew()
	return &fakeFacilityCrewSession{store: store}
}

// grantFacilityCrewToDiff drives one grant of (itemNo, amount) with an optional
// chosen facility no through the real IncItemGroupToDiff path and returns the
// produced IncStack action (post-finalize). chosenFacilityNo 0 means "unset" (fall
// back to row.FacilityNo[0]).
func grantFacilityCrewToDiff(t *testing.T, s genv.ISession, itemNo cms.FItemNo, amount int,
	chosenFacilityNo cms.FFacilityNo, diff *genv.FItemDiff) *genv.FItemActionIncStack {
	t.Helper()
	row := cms.Item[itemNo]
	if row == nil {
		t.Fatalf("test fixture missing cms.Item[%d]", itemNo)
	}
	IncItemGroupToDiff(s, &genv.FItem{
		Row:        row,
		Amount:     amount,
		FacilityNo: chosenFacilityNo,
	}, diff)
	for _, action := range diff.Actions {
		if ia, ok := action.(*genv.FItemActionIncStack); ok && ia.No() == itemNo {
			return ia
		}
	}
	return nil
}

// U1/U2 — facility grant amount 1 / 3: len(FacilityIds) == amount, all non-zero & distinct.
func TestFacilityCrewGrant_FacilityIdsMintedPerAmount(t *testing.T) {
	installFacilityCrewCmsFixtures(t)

	for _, amount := range []int{1, 3} {
		t.Run("amount="+itoa(amount), func(t *testing.T) {
			s := newFacilityCrewSession()
			diff := genv.NewItemDiff()
			ia := grantFacilityCrewToDiff(t, s, tFacItemNo, amount, 0, diff)
			if ia == nil {
				t.Fatalf("no IncStack action produced")
			}
			if ia.Err() != nil {
				t.Fatalf("unexpected error: %v", ia.Err())
			}
			if len(ia.FacilityIds) != amount {
				t.Fatalf("len(FacilityIds) = %d, want %d", len(ia.FacilityIds), amount)
			}
			seen := make(map[cms.FFacilityId]bool)
			for i, id := range ia.FacilityIds {
				if id == 0 {
					t.Errorf("FacilityIds[%d] == 0 (must be non-zero)", i)
				}
				if seen[id] {
					t.Errorf("FacilityIds[%d] = %d is a duplicate (must be distinct)", i, id)
				}
				seen[id] = true
			}
		})
	}
}

// U3 (R9) — calling finalize twice on the same action mints ids ONCE (re-entrancy guard).
func TestFacilityCrewGrant_FinalizeIsReentrant(t *testing.T) {
	installFacilityCrewCmsFixtures(t)

	s := newFacilityCrewSession()
	diff := genv.NewItemDiff()
	ia := grantFacilityCrewToDiff(t, s, tFacItemNo, 3, 0, diff)
	if ia == nil || len(ia.FacilityIds) != 3 {
		t.Fatalf("first finalize: want 3 ids, got %v", ia)
	}
	firstIds := append([]cms.FFacilityId(nil), ia.FacilityIds...)

	// Second finalize on the SAME action must NOT mint a second batch.
	finalizeItemActionInc(s, ia, diff)
	if len(ia.FacilityIds) != 3 {
		t.Fatalf("re-finalize doubled FacilityIds: len = %d, want 3 (minted once)", len(ia.FacilityIds))
	}
	for i := range firstIds {
		if ia.FacilityIds[i] != firstIds[i] {
			t.Errorf("FacilityIds[%d] changed on re-finalize: %d -> %d", i, firstIds[i], ia.FacilityIds[i])
		}
	}
}

// U4 — Store().Facility == nil (and Crew == nil): owned-count treated 0, no panic.
func TestFacilityCrewGrant_NilStoreNoPanic(t *testing.T) {
	installFacilityCrewCmsFixtures(t)

	t.Run("nil facility store", func(t *testing.T) {
		s := newFacilityCrewSession()
		s.store.Facility = nil // owned-count must be treated as 0, no nil-deref
		diff := genv.NewItemDiff()
		ia := grantFacilityCrewToDiff(t, s, tFacItemNo, 2, 0, diff)
		if ia == nil || ia.Err() != nil {
			t.Fatalf("facility grant with nil Facility store failed: %v", ia)
		}
		if len(ia.FacilityIds) != 2 {
			t.Fatalf("len(FacilityIds) = %d, want 2", len(ia.FacilityIds))
		}
	})

	t.Run("nil crew store", func(t *testing.T) {
		s := newFacilityCrewSession()
		s.store.Crew = nil // owned-count must be treated as 0, no nil-deref
		diff := genv.NewItemDiff()
		ia := grantFacilityCrewToDiff(t, s, tCrewItemNo, 1, 0, diff)
		if ia == nil || ia.Err() != nil {
			t.Fatalf("crew grant with nil Crew store failed: %v", ia)
		}
	})
}

// U5 (cap) — seed owned == max-1 in MapByFacilityNo, grant 2 → OverflowItems set;
// owned+amount == max passes.
func TestFacilityCrewGrant_CapOverflow(t *testing.T) {
	installFacilityCrewCmsFixtures(t)

	// Seed (max-1) owned facilities of tFacNoA so that one more passes but two overflow.
	seedOwned := func(s *fakeFacilityCrewSession, n int) {
		for i := 0; i < n; i++ {
			s.store.Facility.Add(&genv.FFacilityItem{Id: wfacility.GenId(), No: tFacNoA})
		}
	}

	t.Run("owned max-1 + grant 2 overflows", func(t *testing.T) {
		s := newFacilityCrewSession()
		seedOwned(s, int(tCapMax)-1) // owned == 2, max == 3
		diff := genv.NewItemDiff()
		ia := grantFacilityCrewToDiff(t, s, tFacItemCapNo, 2, 0, diff)
		if ia == nil {
			t.Fatalf("no action produced")
		}
		if ia.Err() == nil {
			t.Errorf("expected cap overflow error, got nil")
		}
		if len(diff.OverflowItems) == 0 {
			t.Errorf("expected diff.OverflowItems set, got empty")
		}
		if len(ia.FacilityIds) != 0 {
			t.Errorf("overflow must mint no ids, got %d", len(ia.FacilityIds))
		}
	})

	t.Run("owned max-1 + grant 1 (owned+amount == max) passes", func(t *testing.T) {
		s := newFacilityCrewSession()
		seedOwned(s, int(tCapMax)-1) // owned == 2, max == 3
		diff := genv.NewItemDiff()
		ia := grantFacilityCrewToDiff(t, s, tFacItemCapNo, 1, 0, diff)
		if ia == nil || ia.Err() != nil {
			t.Fatalf("owned+amount == max should pass, got %v", ia)
		}
		if len(diff.OverflowItems) != 0 {
			t.Errorf("no overflow expected, got %v", diff.OverflowItems)
		}
		if len(ia.FacilityIds) != 1 {
			t.Errorf("len(FacilityIds) = %d, want 1", len(ia.FacilityIds))
		}
	})
}

// U6 — multi-FacilityNo item with chosen FacilityNo=B: the resolution lands on B.
// saveFacilitiesBatch needs a DB, so we assert FacilityNo resolution at the
// apply/finalize layer (ia.FacilityNo == B and the created FFacilityItem.No == B).
func TestFacilityCrewGrant_MultiFacilityNoUsesChosen(t *testing.T) {
	installFacilityCrewCmsFixtures(t)

	s := newFacilityCrewSession()
	diff := genv.NewItemDiff()
	ia := grantFacilityCrewToDiff(t, s, tFacItemMultiNo, 1, tFacNoB, diff)
	if ia == nil || ia.Err() != nil {
		t.Fatalf("multi-facility grant failed: %v", ia)
	}
	if ia.FacilityNo != tFacNoB {
		t.Fatalf("ia.FacilityNo = %d, want %d (chosen B, not FacilityNo[0])", ia.FacilityNo, tFacNoB)
	}
	// Apply and confirm the created facility carries No == B (the chosen no).
	markDiffApplied(diff)
	applyFacilityInc(s, ia)
	if len(ia.AppliedFacilities) != 1 {
		t.Fatalf("len(AppliedFacilities) = %d, want 1", len(ia.AppliedFacilities))
	}
	if ia.AppliedFacilities[0].No != tFacNoB {
		t.Errorf("created facility No = %d, want %d", ia.AppliedFacilities[0].No, tFacNoB)
	}
}

// U7 — applyFacilityInc: Store().Facility holds the minted id(s); Store().Inven has
// NO row for the facility item no; created facility opt → storageLevel == 1.
func TestFacilityCrewGrant_ApplyFacilityInc(t *testing.T) {
	installFacilityCrewCmsFixtures(t)

	s := newFacilityCrewSession()
	diff := genv.NewItemDiff()
	ia := grantFacilityCrewToDiff(t, s, tFacItemNo, 2, 0, diff)
	if ia == nil || ia.Err() != nil {
		t.Fatalf("facility grant failed: %v", ia)
	}
	applyFacilityInc(s, ia)

	// Store().Facility holds the minted ids.
	for _, id := range ia.FacilityIds {
		f := s.store.Facility.MapByFacilityId[id]
		if f == nil {
			t.Fatalf("minted facility id %d not in Store().Facility", id)
		}
		if f.No != tFacNoA {
			t.Errorf("facility No = %d, want %d", f.No, tFacNoA)
		}
		// Storage facility InitialOpt → level 1 (via SetOpt → storageLevel cache).
		if f.StorageLevel() != 1 {
			t.Errorf("storageLevel = %d, want 1 (storage InitialOpt)", f.StorageLevel())
		}
	}
	// No inven row for the facility item no.
	if _, ok := s.store.Inven.MapByItemNo[tFacItemNo]; ok {
		t.Errorf("facility grant must NOT create an inven row for item no %d", tFacItemNo)
	}
}

// U8 — applyFacilityDec removes by id (Stage-1 has no live producer; construct minimally).
func TestFacilityCrewGrant_ApplyFacilityDec(t *testing.T) {
	installFacilityCrewCmsFixtures(t)

	s := newFacilityCrewSession()
	// Seed a facility we will remove via a Dec action keyed on its facility_id.
	id := wfacility.GenId()
	s.store.Facility.Add(&genv.FFacilityItem{Id: id, No: tFacNoA})
	if s.store.Facility.MapByFacilityId[id] == nil {
		t.Fatalf("seed facility not present")
	}

	// NewItemActionDecStack derives action.Id from the stack item's Id. applyFacilityDec
	// converts action.Id → cms.FFacilityId and removes that instance.
	dec := genv.NewItemActionDecStack(&genv.FStackItem{
		Id:  cms.FItemId(id),
		Row: cms.Item[tFacItemNo],
	}, 1)
	applyFacilityDec(s, dec)

	if s.store.Facility.MapByFacilityId[id] != nil {
		t.Errorf("applyFacilityDec did not remove facility id %d", id)
	}
}

// U9/U10 — applyCrewInc: Store().Crew keyed by crew_no, no inven row; crew owned-count
// caps at 1 (already-owned crew re-grant).
func TestFacilityCrewGrant_Crew(t *testing.T) {
	installFacilityCrewCmsFixtures(t)

	// U9 — applyCrewInc stores by crew_no, no inven row.
	t.Run("applyCrewInc keyed by crew_no, no inven row", func(t *testing.T) {
		s := newFacilityCrewSession()
		diff := genv.NewItemDiff()
		ia := grantFacilityCrewToDiff(t, s, tCrewItemNo, 1, 0, diff)
		if ia == nil || ia.Err() != nil {
			t.Fatalf("crew grant failed: %v", ia)
		}
		// Crew mints no per-instance id.
		if len(ia.FacilityIds) != 0 {
			t.Errorf("crew grant must mint no FacilityIds, got %d", len(ia.FacilityIds))
		}
		applyCrewInc(s, ia)
		if s.store.Crew.Map[tCrewNo] == nil {
			t.Errorf("crew not stored under crew_no %d", tCrewNo)
		}
		if _, ok := s.store.Inven.MapByItemNo[tCrewItemNo]; ok {
			t.Errorf("crew grant must NOT create an inven row for item no %d", tCrewItemNo)
		}
	})

	// U10 — already-owned crew → owned-count caps at 1 (crew is MaxAmount-1 generic).
	// With an already-present crew_no, the cap base is 1; a grant of 1 → owned+amount
	// 2 > max 1 → overflow.
	t.Run("already-owned crew owned-count == 1", func(t *testing.T) {
		s := newFacilityCrewSession()
		s.store.Crew.Add(&genv.FCrewItem{No: tCrewNo}) // owned == 1
		// MaxAmount for tCrewItemNo defaults 0 → unlimited, so to observe the
		// owned-count==1 cap we set a MaxAmount=1 on the row for this sub-test.
		row := cms.Item[tCrewItemNo]
		oldMax := row.MaxAmount
		row.MaxAmount = 1
		defer func() { row.MaxAmount = oldMax }()

		diff := genv.NewItemDiff()
		ia := grantFacilityCrewToDiff(t, s, tCrewItemNo, 1, 0, diff)
		if ia == nil {
			t.Fatalf("no action produced")
		}
		if ia.Err() == nil {
			t.Errorf("expected cap overflow (owned 1 + 1 > max 1), got nil")
		}
		if len(diff.OverflowItems) == 0 {
			t.Errorf("expected diff.OverflowItems set")
		}
	})
}

// U11 (G-1) — DiffToProtoStatus on a diff containing facility + crew + a normal stack
// action, wrapped in a recover()-guard: returns the stack item but NOT facility/crew.
func TestFacilityCrewGrant_DiffToProtoStatusExcludesFacilityCrew(t *testing.T) {
	installFacilityCrewCmsFixtures(t)
	// A normal Goods stack item to be the one emitted as co.FItem.
	const tGoodsNo cms.FItemNo = 92099
	cms.Item[tGoodsNo] = &cms.FItemRow{No: tGoodsNo, ItemType: cms.ItemTypeGoods}
	t.Cleanup(func() { delete(cms.Item, tGoodsNo) })

	defer func() {
		if r := recover(); r != nil {
			t.Fatalf("DiffToProtoStatus panicked on a facility/crew diff: %v", r)
		}
	}()

	s := newFacilityCrewSession()
	diff := genv.NewItemDiff()
	facIa := grantFacilityCrewToDiff(t, s, tFacItemNo, 1, 0, diff)
	crewIa := grantFacilityCrewToDiff(t, s, tCrewItemNo, 1, 0, diff)
	stackIa := grantFacilityCrewToDiff(t, s, tGoodsNo, 5, 0, diff)
	if facIa == nil || crewIa == nil || stackIa == nil {
		t.Fatalf("setup: facility/crew/stack action missing")
	}
	// Apply the goods stack so its AppliedGroup is bound (DiffToProtoStatus reads it).
	applyItemActionIncStack(s, stackIa)

	// DiffToProtoStatus requires state == Applied (else it logs via s.UserId() and bails).
	markDiffApplied(diff)

	// DiffToProtoStatus only touches *session.FSession on the state-mismatch log path,
	// which we avoid by setting Applied above; a zero-value session is therefore safe.
	got := DiffToProtoStatus(&session.FSession{}, diff, s.store.Inven)

	assertContainsItemNo(t, got, tGoodsNo)
	assertExcludesItemNo(t, got, tFacItemNo)
	assertExcludesItemNo(t, got, tCrewItemNo)
}

// U12 — DiffToProtoDiffWithoutState / ItemDiffToProtoItems likewise exclude facility/crew.
func TestFacilityCrewGrant_DiffToProtoDiffExcludesFacilityCrew(t *testing.T) {
	installFacilityCrewCmsFixtures(t)
	const tGoodsNo cms.FItemNo = 92098
	cms.Item[tGoodsNo] = &cms.FItemRow{No: tGoodsNo, ItemType: cms.ItemTypeGoods}
	t.Cleanup(func() { delete(cms.Item, tGoodsNo) })

	s := newFacilityCrewSession()
	diff := genv.NewItemDiff()
	grantFacilityCrewToDiff(t, s, tFacItemNo, 1, 0, diff)
	grantFacilityCrewToDiff(t, s, tCrewItemNo, 1, 0, diff)
	grantFacilityCrewToDiff(t, s, tGoodsNo, 5, 0, diff)

	t.Run("DiffToProtoDiffWithoutState", func(t *testing.T) {
		got := DiffToProtoDiffWithoutState(diff)
		assertContainsItemNo(t, got, tGoodsNo)
		assertExcludesItemNo(t, got, tFacItemNo)
		assertExcludesItemNo(t, got, tCrewItemNo)
	})

	t.Run("ItemDiffToProtoItems", func(t *testing.T) {
		markDiffApplied(diff) // ItemDiffToProtoItems requires state == Applied
		got := ItemDiffToProtoItems(&session.FSession{}, diff)
		assertContainsItemNo(t, got, tGoodsNo)
		assertExcludesItemNo(t, got, tFacItemNo)
		assertExcludesItemNo(t, got, tCrewItemNo)
	})
}

// U13 — FacilitiesFromDiff / CrewsFromDiff return exactly the created entities.
func TestFacilityCrewGrant_FromDiffExtractors(t *testing.T) {
	installFacilityCrewCmsFixtures(t)

	s := newFacilityCrewSession()
	diff := genv.NewItemDiff()
	facIa := grantFacilityCrewToDiff(t, s, tFacItemNo, 2, 0, diff)
	crewIa := grantFacilityCrewToDiff(t, s, tCrewItemNo, 1, 0, diff)
	if facIa == nil || crewIa == nil {
		t.Fatalf("setup actions missing")
	}
	applyFacilityInc(s, facIa)
	applyCrewInc(s, crewIa)

	facs := FacilitiesFromDiff(diff)
	if len(facs) != 2 {
		t.Errorf("FacilitiesFromDiff len = %d, want 2", len(facs))
	}
	for _, f := range facs {
		if f.No != tFacNoA {
			t.Errorf("facility No = %d, want %d", f.No, tFacNoA)
		}
	}
	crews := CrewsFromDiff(diff)
	if len(crews) != 1 {
		t.Errorf("CrewsFromDiff len = %d, want 1", len(crews))
	}
	if len(crews) == 1 && crews[0].No != tCrewNo {
		t.Errorf("crew No = %d, want %d", crews[0].No, tCrewNo)
	}
}

// U14 — exp grant routed to inven vault stack (Store().Inven.MapByItemNo[expNo]),
// NOT Store().Facility / Crew.
func TestFacilityCrewGrant_ExpRoutedToInven(t *testing.T) {
	installFacilityCrewCmsFixtures(t)

	s := newFacilityCrewSession()
	diff := genv.NewItemDiff()
	ia := grantFacilityCrewToDiff(t, s, tExpGrantItemNo, 100, 0, diff)
	if ia == nil || ia.Err() != nil {
		t.Fatalf("exp grant failed: %v", ia)
	}
	markDiffApplied(diff)
	applyItemActionIncStack(s, ia)

	if s.store.Inven.MapByItemNo[tExpGrantItemNo] == nil {
		t.Errorf("exp grant must land in Store().Inven under item no %d", tExpGrantItemNo)
	}
	if got := s.store.Inven.MapByItemNo[tExpGrantItemNo]; got != nil && got.GetAmount() != 100 {
		t.Errorf("exp inven amount = %d, want 100", got.GetAmount())
	}
	if s.store.Facility.Count() != 0 {
		t.Errorf("exp grant must NOT touch Store().Facility, count = %d", s.store.Facility.Count())
	}
	if s.store.Crew.Count() != 0 {
		t.Errorf("exp grant must NOT touch Store().Crew, count = %d", s.store.Crew.Count())
	}
}

// U15 (G-9) — finalize facility action Amount=0: len(FacilityIds)==0, no overflow, no panic.
func TestFacilityCrewGrant_ZeroAmount(t *testing.T) {
	installFacilityCrewCmsFixtures(t)

	defer func() {
		if r := recover(); r != nil {
			t.Fatalf("zero-amount facility grant panicked: %v", r)
		}
	}()

	s := newFacilityCrewSession()
	diff := genv.NewItemDiff()
	// Build the IncStack action directly with Amount 0 and finalize it (the public
	// grant entry, IncItemGroupToDiff, also tolerates 0 — assert via the action).
	row := cms.Item[tFacItemNo]
	ia := genv.NewItemActionIncStack(row, 0, 0)
	ia.FacilityNo = tFacNoA
	diff.Actions = append(diff.Actions, ia)

	if !finalizeItemActionInc(s, ia, diff) {
		t.Fatalf("zero-amount finalize returned false (want no-op success)")
	}
	if len(ia.FacilityIds) != 0 {
		t.Errorf("zero-amount must mint no ids, got %d", len(ia.FacilityIds))
	}
	if ia.Err() != nil {
		t.Errorf("zero-amount must not error, got %v", ia.Err())
	}
	if len(diff.OverflowItems) != 0 {
		t.Errorf("zero-amount must not set OverflowItems, got %v", diff.OverflowItems)
	}
}

// U16 (G-12) — facility item with FacilityNo:[] (empty): no panic, no ids minted,
// FacilitiesFromDiff empty.
func TestFacilityCrewGrant_EmptyFacilityNo(t *testing.T) {
	installFacilityCrewCmsFixtures(t)

	defer func() {
		if r := recover(); r != nil {
			t.Fatalf("empty-FacilityNo grant panicked: %v", r)
		}
	}()

	s := newFacilityCrewSession()
	diff := genv.NewItemDiff()
	ia := grantFacilityCrewToDiff(t, s, tFacItemEmptyNo, 1, 0, diff)
	if ia == nil {
		t.Fatalf("no action produced")
	}
	// Empty FacilityNo slice → ia.FacilityNo stays 0 (no facility no can be resolved).
	if ia.FacilityNo != 0 {
		t.Errorf("empty FacilityNo slice should leave ia.FacilityNo 0, got %d", ia.FacilityNo)
	}
	// G-12: finalize gates the mint on a resolved FacilityNo, so an empty FacilityNo slice
	// mints NO ids (no wasted placeholder facility_id for an item that creates nothing).
	if len(ia.FacilityIds) != 0 {
		t.Errorf("empty FacilityNo slice must mint no ids, got %d", len(ia.FacilityIds))
	}
	// apply is a no-op (no panic, no facilities).
	markDiffApplied(diff)
	applyFacilityInc(s, ia)
	if len(FacilitiesFromDiff(diff)) != 0 {
		t.Errorf("FacilitiesFromDiff must be empty for an empty-FacilityNo grant")
	}
	if s.store.Facility.Count() != 0 {
		t.Errorf("empty-FacilityNo grant created %d facilities, want 0", s.store.Facility.Count())
	}
}

// --- test helpers (local to this file) ---

// markDiffApplied advances a freshly-built diff to the Applied state so the proto
// extractors (DiffToProtoStatus / ItemDiffToProtoItems) accept it. The real pipeline
// walks Created→Saved→Applied via ApplyToInventory; these DB-free tests skip the DB
// save, so the state is set directly.
func markDiffApplied(diff *genv.FItemDiff) {
	diff.State = genv.ItemDiffStateApplied
}

// assertContainsItemNo / assertExcludesItemNo check membership by item No in a proto
// item slice.
func assertContainsItemNo(t *testing.T, items []co.FItem, no cms.FItemNo) {
	t.Helper()
	if FindItemByNo(items, no) == nil {
		t.Errorf("expected proto items to contain item no %d, got %v", no, items)
	}
}

func assertExcludesItemNo(t *testing.T, items []co.FItem, no cms.FItemNo) {
	t.Helper()
	if FindItemByNo(items, no) != nil {
		t.Errorf("expected proto items to EXCLUDE item no %d, got %v", no, items)
	}
}
