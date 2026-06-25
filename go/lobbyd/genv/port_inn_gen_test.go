package genv

import (
	"slices"
	"testing"

	"fs1/cms"
)

// These tests exercise the inn-generation algorithm directly on FPort, with
// cms.Port populated in-memory (no CSV / DB). They cover the 3-step filter
// (random pick → remove owned → remove other-valid-port crews), the empty
// result, the <3-region case, the expiry boundary, self-exclusion, and the
// purity of PeekInnCrews.

const (
	testPortA cms.FPortNo = 9001
	testPortB cms.FPortNo = 9002
	testRegion cms.FRegionNo = 9000
)

// setRegionCrews wires cms.Port[portNo] to a region whose CrewNoRows are the
// given crew_nos. Multiple ports may share one region row. Returns a cleanup.
func setRegionCrews(t *testing.T, region *cms.FRegionRow, portNos ...cms.FPortNo) func() {
	t.Helper()
	for _, p := range portNos {
		cms.Port[p] = &cms.FPortRow{No: p, RegionNo: region.No, RegionNoRow: region}
	}
	return func() {
		for _, p := range portNos {
			delete(cms.Port, p)
		}
	}
}

func newRegion(crewNos ...cms.FCrewNo) *cms.FRegionRow {
	rows := make([]*cms.FCrewRow, 0, len(crewNos))
	for _, n := range crewNos {
		rows = append(rows, &cms.FCrewRow{No: n})
	}
	return &cms.FRegionRow{No: testRegion, CrewNoRows: rows}
}

func noneOwned(cms.FCrewNo) bool { return false }

func subsetOf(crews []cms.FCrewNo, allowed map[cms.FCrewNo]bool) bool {
	for _, c := range crews {
		if !allowed[c] {
			return false
		}
	}
	return true
}

// 3-random-pick: a 5-crew region with nothing owned and no other ports yields
// exactly 3 distinct crews, all drawn from the region.
func TestRefreshInnCrews_PicksThreeDistinctFromRegion(t *testing.T) {
	region := newRegion(11, 12, 13, 14, 15)
	defer setRegionCrews(t, region, testPortA)()

	p := NewPort()
	data, dirty, ok := p.RefreshInnCrews(testPortA, 1000, noneOwned)
	if !ok {
		t.Fatal("expected ok for a valid CMS port")
	}
	if dirty != PortDirtyInsert {
		t.Fatalf("expected PortDirtyInsert on first refresh, got %v", dirty)
	}
	if len(data.InnCrews) != 3 {
		t.Fatalf("expected 3 inn crews, got %d (%v)", len(data.InnCrews), data.InnCrews)
	}
	allowed := map[cms.FCrewNo]bool{11: true, 12: true, 13: true, 14: true, 15: true}
	if !subsetOf(data.InnCrews, allowed) {
		t.Fatalf("inn crews %v not all from region", data.InnCrews)
	}
	seen := map[cms.FCrewNo]bool{}
	for _, c := range data.InnCrews {
		if seen[c] {
			t.Fatalf("duplicate crew %d in inn %v", c, data.InnCrews)
		}
		seen[c] = true
	}
	if data.InnUpdatedSec != 1000 {
		t.Fatalf("expected InnUpdatedSec=1000, got %d", data.InnUpdatedSec)
	}
}

// Owned crews are filtered out of the inn.
func TestCreatePortInn_RemovesOwned(t *testing.T) {
	region := newRegion(21, 22, 23) // exactly 3 → all picked deterministically
	defer setRegionCrews(t, region, testPortA)()

	p := NewPort()
	owned := func(no cms.FCrewNo) bool { return no == 22 }
	data, _, _ := p.RefreshInnCrews(testPortA, 1000, owned)
	if slices.Contains(data.InnCrews, 22) {
		t.Fatalf("owned crew 22 must be filtered out, got %v", data.InnCrews)
	}
	if len(data.InnCrews) != 2 {
		t.Fatalf("expected 2 remaining, got %v", data.InnCrews)
	}
}

// All candidates owned → empty inn (intended).
func TestCreatePortInn_EmptyWhenAllOwned(t *testing.T) {
	region := newRegion(31, 32, 33)
	defer setRegionCrews(t, region, testPortA)()

	p := NewPort()
	allOwned := func(cms.FCrewNo) bool { return true }
	data, _, _ := p.RefreshInnCrews(testPortA, 1000, allOwned)
	if len(data.InnCrews) != 0 {
		t.Fatalf("expected empty inn when all owned, got %v", data.InnCrews)
	}
}

// A region with fewer than 3 crews yields at most that many.
func TestCreatePortInn_RegionFewerThanThree(t *testing.T) {
	region := newRegion(41, 42)
	defer setRegionCrews(t, region, testPortA)()

	p := NewPort()
	data, _, _ := p.RefreshInnCrews(testPortA, 1000, noneOwned)
	if len(data.InnCrews) != 2 {
		t.Fatalf("expected 2 (region size), got %v", data.InnCrews)
	}
}

// Cross-port dedup: a crew shown at another STILL-VALID port is excluded; a crew
// at an EXPIRED other port is NOT excluded; and the port being refreshed does not
// dedup against its own (self-exclusion).
func TestCreatePortInn_CrossPortDedupAndSelfExclusion(t *testing.T) {
	region := newRegion(51, 52, 53) // exactly 3 → deterministic pick of all three
	defer setRegionCrews(t, region, testPortA, testPortB)()

	p := NewPort()
	const reset = int64(2) * 3600 // CrewPortResetCycleHours = 2

	// Port A holds a valid inn {51,52,53} at t=1000.
	p.Set(testPortA, &FPortData{InnUpdatedSec: 1000, InnCrews: []cms.FCrewNo{51, 52, 53}})

	// Refresh B at t=1000 (A still valid) → all of B's picks {51,52,53} are at A → empty.
	dataB, _, _ := p.RefreshInnCrews(testPortB, 1000, noneOwned)
	if len(dataB.InnCrews) != 0 {
		t.Fatalf("expected empty B (all crews at valid port A), got %v", dataB.InnCrews)
	}

	// Now expire A and refresh A itself: self-exclusion means A does NOT dedup
	// against its own stale {51,52,53}; B is empty/expired → A regenerates full.
	nowExpired := int64(1000) + reset // now >= updated+reset ⇒ A expired
	dataA, dirty, _ := p.RefreshInnCrews(testPortA, nowExpired, noneOwned)
	if dirty != PortDirtyUpdate {
		t.Fatalf("expected PortDirtyUpdate on expired refresh, got %v", dirty)
	}
	if len(dataA.InnCrews) != 3 {
		t.Fatalf("self-exclusion failed: expected A to regenerate 3 crews, got %v", dataA.InnCrews)
	}
}

// Expiry boundary: now == InnUpdatedSec + reset is already expired (strict <).
func TestRefreshInnCrews_ExpiryBoundary(t *testing.T) {
	region := newRegion(61, 62, 63)
	defer setRegionCrews(t, region, testPortA)()

	p := NewPort()
	const reset = int64(2) * 3600
	p.Set(testPortA, &FPortData{InnUpdatedSec: 1000, InnCrews: []cms.FCrewNo{61}})

	// One second before the boundary → still valid → no change.
	_, dirty, _ := p.RefreshInnCrews(testPortA, 1000+reset-1, noneOwned)
	if dirty != PortDirtyNone {
		t.Fatalf("expected PortDirtyNone just before boundary, got %v", dirty)
	}
	// Exactly at the boundary → expired → regenerate.
	_, dirty, _ = p.RefreshInnCrews(testPortA, 1000+reset, noneOwned)
	if dirty != PortDirtyUpdate {
		t.Fatalf("expected PortDirtyUpdate at boundary, got %v", dirty)
	}
}

// PeekInnCrews never mutates and reports validity correctly.
func TestPeekInnCrews_PureAndValidity(t *testing.T) {
	region := newRegion(71, 72, 73)
	defer setRegionCrews(t, region, testPortA)()

	p := NewPort()
	const reset = int64(2) * 3600
	p.Set(testPortA, &FPortData{InnUpdatedSec: 1000, InnCrews: []cms.FCrewNo{71, 72}})

	crews, sec, valid := p.PeekInnCrews(testPortA, 1000+reset-1)
	if !valid || sec != 1000 || len(crews) != 2 {
		t.Fatalf("expected valid peek (2 crews, sec 1000), got valid=%v sec=%d crews=%v", valid, sec, crews)
	}
	// Expired peek → valid=false, but still NO mutation.
	_, _, valid = p.PeekInnCrews(testPortA, 1000+reset)
	if valid {
		t.Fatal("expected expired peek to report valid=false")
	}
	if got := p.Get(testPortA); got.InnUpdatedSec != 1000 || len(got.InnCrews) != 2 {
		t.Fatalf("PeekInnCrews mutated state: %+v", got)
	}

	// A missing port peeks as invalid.
	if _, _, valid := p.PeekInnCrews(testPortB, 1000); valid {
		t.Fatal("expected missing port to peek invalid")
	}
}

// HiredFlags: MarkCrewConsumed sets only the target slot's bit, IsCrewConsumed reads
// it back, and a regeneration (expiry) resets the mask to 0.
func TestHiredFlags_MarkConsumeAndReset(t *testing.T) {
	region := newRegion(81, 82, 83) // exactly 3 → deterministic InnCrews
	defer setRegionCrews(t, region, testPortA)()

	p := NewPort()
	const reset = int64(2) * 3600
	data, _, _ := p.RefreshInnCrews(testPortA, 1000, noneOwned)
	if data.HiredFlags != 0 {
		t.Fatalf("a fresh inn must have HiredFlags=0, got %d", data.HiredFlags)
	}
	if len(data.InnCrews) != 3 {
		t.Fatalf("expected 3 inn crews, got %v", data.InnCrews)
	}

	target := data.InnCrews[1]
	data.MarkCrewConsumed(target)
	if !data.IsCrewConsumed(target) {
		t.Fatalf("MarkCrewConsumed(%d) not reflected by IsCrewConsumed", target)
	}
	// Only the target slot is flagged.
	if data.IsCrewConsumed(data.InnCrews[0]) || data.IsCrewConsumed(data.InnCrews[2]) {
		t.Fatalf("only the target slot should be consumed, mask=%d", data.HiredFlags)
	}
	// A crew not in the inn is never consumed.
	if data.IsCrewConsumed(cms.FCrewNo(999)) {
		t.Fatal("a crew not in the inn must not be consumed")
	}

	// Regenerate (expired) → the mask resets.
	data2, dirty, _ := p.RefreshInnCrews(testPortA, 1000+reset, noneOwned)
	if dirty != PortDirtyUpdate || data2.HiredFlags != 0 {
		t.Fatalf("regen must reset HiredFlags to 0 (dirty=%v flags=%d)", dirty, data2.HiredFlags)
	}
}

// ForceTutorialInn forces [CrewNoTutorial] with a zeroed timestamp + cleared flags, is a no-op on
// re-force, and overwrites a populated inn (resetting its crews/timestamp/flags). The localbackend
// LocalPortModel.ForceTutorialInn mirrors this (RunLocalPortTests.ForceTutorialInnForcesAndResets).
func TestForceTutorialInn(t *testing.T) {
	region := newRegion(81, 82, 83)
	defer setRegionCrews(t, region, testPortB)()

	p := NewPort()

	// New port → insert the forced tutorial inn.
	data, dirty := p.ForceTutorialInn(testPortA)
	if dirty != PortDirtyInsert {
		t.Fatalf("first force: want PortDirtyInsert, got %v", dirty)
	}
	if len(data.InnCrews) != 1 || data.InnCrews[0] != cms.CrewNoTutorial ||
		data.InnUpdatedSec != 0 || data.HiredFlags != 0 {
		t.Fatalf("forced inn must be [CrewNoTutorial=%d] sec=0 flags=0, got crews=%v sec=%d flags=%d",
			cms.CrewNoTutorial, data.InnCrews, data.InnUpdatedSec, data.HiredFlags)
	}

	// Re-force is a no-op (already the tutorial inn).
	if _, dirty2 := p.ForceTutorialInn(testPortA); dirty2 != PortDirtyNone {
		t.Fatalf("re-force: want PortDirtyNone, got %v", dirty2)
	}

	// Force over a populated inn (with a failed-hire flag) overwrites → Update + resets everything.
	populated, _, _ := p.RefreshInnCrews(testPortB, 1000, noneOwned)
	if len(populated.InnCrews) == 0 {
		t.Fatal("populated inn unexpectedly empty")
	}
	populated.MarkCrewConsumed(populated.InnCrews[0])
	data3, dirty3 := p.ForceTutorialInn(testPortB)
	if dirty3 != PortDirtyUpdate {
		t.Fatalf("force over populated inn: want PortDirtyUpdate, got %v", dirty3)
	}
	if len(data3.InnCrews) != 1 || data3.InnCrews[0] != cms.CrewNoTutorial ||
		data3.InnUpdatedSec != 0 || data3.HiredFlags != 0 {
		t.Fatalf("overwrite must reset to [CrewNoTutorial] sec=0 flags=0, got crews=%v sec=%d flags=%d",
			data3.InnCrews, data3.InnUpdatedSec, data3.HiredFlags)
	}
}

// An unknown / non-CMS port_no is rejected (ok=false), never panics.
func TestRefreshInnCrews_UnknownPort(t *testing.T) {
	p := NewPort()
	if _, _, ok := p.RefreshInnCrews(cms.FPortNo(12345), 1000, noneOwned); ok {
		t.Fatal("expected ok=false for an unknown port_no")
	}
}
