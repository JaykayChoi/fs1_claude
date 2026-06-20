package main

import (
	"testing"

	"fs1/cms"
	"fs1/common/color"
	"fs1/proto/l2c"
	"fs1/serr"

	"fs1/botm/kaiju"
)

// crew_hire_pipeline_test.go — route-level tests for /secure/crew/hire and its inn
// snapshot dependency (/secure/crew/port_status). The hire rides the SAME unified
// item-grant pipeline as facility/buy: the hire cost (HireItemNo × HireItemAmount)
// is consumed and the crew-type ItemNo is granted (lands in the crews table), all
// in one transaction. These tests assert the happy path (crew row created, cost
// item_diff present, response carries the crew) and the two recoverable rejects
// (inn expired / crew not in inn).

// exitTutorialMode cheat-grants a crew so the owned count is 3+. A fresh account starts with
// 2 crews → TUTORIAL mode, where crew/port_status forces the inn to CrewNoTutorial. The
// normal-inn tests call this first so they exercise the region-based inn, not the override.
func exitTutorialMode(t *testing.T, k *kaiju.FKaiju) {
	t.Helper()
	itemRow, _ := findCrewTypeItem(t) // a non-default crew-type item → owned count 3
	k.CheatItem(itemRow.No, 1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("exitTutorialMode cheat failed: %v"), k.GetLastErr())
	}
}

// findNonEmptyInnPort refreshes ports until one yields a non-empty inn, returning
// the port_no and the first offered (un-owned, in-inn) crew_no. Skips if no port
// offers a hireable crew (CMS-data dependent — a fresh account already owns its
// region's default crews, which inn-gen filters out).
func findNonEmptyInnPort(t *testing.T, k *kaiju.FKaiju) (cms.FPortNo, cms.FCrewNo) {
	t.Helper()
	for _, p := range cms.PortArr {
		if p.RegionNoRow == nil || len(p.RegionNoRow.CrewNoRows) == 0 {
			continue
		}
		k.ReqCrewPortStatus(p.No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("crew/port_status failed for port %d: %v"), p.No, k.GetLastErr())
		}
		resp, ok := k.LastL2cPacket().(*l2c.FCrewPortStatus)
		if !ok {
			t.Fatalf(color.Red("expected *l2c.FCrewPortStatus, got %T"), k.LastL2cPacket())
		}
		if len(resp.CrewUnhired) > 0 {
			return p.No, resp.CrewUnhired[0].CrewNo
		}
	}
	t.Skip("no CMS port offers a hireable (non-default) crew in its inn — cannot exercise crew/hire")
	return 0, 0
}

// TestCrewHireViaPipeline: a crew offered by a port's inn is hired — the cost is
// consumed, the crew row is created, and the response carries the crew + item_diff.
func TestCrewHireViaPipeline(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	exitTutorialMode(t, k) // fresh account = 2 crews = tutorial; force NORMAL inn for this test

	portNo, crewNo := findNonEmptyInnPort(t, k)

	crewRow, ok := cms.Crew[crewNo]
	if !ok || crewRow.ItemNoRow == nil {
		t.Skipf("inn crew %d has no crew-type backing item — cannot grant via pipeline", crewNo)
	}

	// Afford the hire cost (cheat exactly the required amount) when the crew has one.
	hasCost := crewRow.HireItemNo != 0 && crewRow.HireItemAmount > 0
	if hasCost {
		k.CheatItem(crewRow.HireItemNo, int(crewRow.HireItemAmount))
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("cheat hire-cost item failed: %v"), k.GetLastErr())
		}
	}

	k.ReqCrewHire(portNo, crewNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("crew/hire failed: %v (serr=%d)"), k.GetLastErr(), k.GetLastSerr())
	}

	resp, ok := k.LastL2cPacket().(*l2c.FCrewHire)
	if !ok {
		t.Fatalf(color.Red("expected *l2c.FCrewHire, got %T"), k.LastL2cPacket())
	}
	if resp.Crew.No != crewNo {
		t.Fatalf(color.Red("response crew_no: want %d, got %d"), crewNo, resp.Crew.No)
	}
	// The crew row must exist in the crews table (granted via saveCrewsBatch).
	if got := dbCountCrews(t, k, crewNo); got != 1 {
		t.Fatalf(color.Red("crews rows: want 1, got %d"), got)
	}
	// When there was a cost, the response item_diff must carry the consume delta.
	if hasCost {
		found := false
		for _, it := range resp.ItemDiff {
			if it.No == crewRow.HireItemNo {
				found = true
				break
			}
		}
		if !found {
			t.Fatalf(color.Red("item_diff missing the hire-cost item %d"), crewRow.HireItemNo)
		}
	}
	// The store reflects the new crew.
	if _, owned := k.GetCrew().Map[crewNo]; !owned {
		t.Fatalf(color.Red("Store().Crew missing the hired crew_no=%d"), crewNo)
	}
	t.Log(color.Green("✓ crew/hire via pipeline: crews row, item_diff cost, response crew, store updated"))
}

// TestCrewHireRejectInnExpired: hiring on a port whose inn was never fetched (no
// crew/port_status) is rejected with CodeInnExpired — the snapshot is absent.
func TestCrewHireRejectInnExpired(t *testing.T) {
	_, crewNo := findCrewTypeItem(t)

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	exitTutorialMode(t, k) // fresh account = 2 crews = tutorial; force NORMAL inn for this test

	// A valid CMS port we deliberately never refresh → its inn snapshot is absent.
	var portNo cms.FPortNo
	for _, p := range cms.PortArr {
		if p.RegionNoRow != nil {
			portNo = p.No
			break
		}
	}
	if portNo == 0 {
		t.Skip("no CMS port with a region — cannot exercise inn-expired reject")
	}

	k.ReqCrewHire(portNo, crewNo)
	if k.GetLastSerr() != serr.CodeInnExpired {
		t.Fatalf(color.Red("want CodeInnExpired, got serr=%d err=%v"), k.GetLastSerr(), k.GetLastErr())
	}
	t.Log(color.Green("✓ crew/hire reject: un-fetched inn → CodeInnExpired"))
}

// TestCrewHireRejectNotInInn: after refreshing a port's inn, hiring a valid crew
// that is NOT in that inn is rejected with CodeCrewNotInInn.
func TestCrewHireRejectNotInInn(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	exitTutorialMode(t, k) // fresh account = 2 crews = tutorial; force NORMAL inn for this test

	portNo, innCrewNo := findNonEmptyInnPort(t, k)

	// Find a VALID crew_no that is NOT the one offered by this inn.
	var otherCrewNo cms.FCrewNo
	for no := range cms.Crew {
		if no != innCrewNo && no != 0 {
			otherCrewNo = no
			break
		}
	}
	if otherCrewNo == 0 {
		t.Skip("only one CMS crew — cannot exercise not-in-inn reject")
	}

	k.ReqCrewHire(portNo, otherCrewNo)
	// The inn holds at most 3 crews; otherCrewNo is overwhelmingly not among them.
	// If it happens to be in this inn (tiny region), accept that as a non-failure.
	if k.GetLastSerr() == serr.CodeNoError {
		t.Skipf("chosen crew %d happened to be in port %d's inn — skip", otherCrewNo, portNo)
	}
	if k.GetLastSerr() != serr.CodeCrewNotInInn {
		t.Fatalf(color.Red("want CodeCrewNotInInn, got serr=%d err=%v"), k.GetLastSerr(), k.GetLastErr())
	}
	t.Log(color.Green("✓ crew/hire reject: crew not in inn → CodeCrewNotInInn"))
}

// TestCrewHireRemovesFromInn: after a SUCCESSFUL hire, the crew is owned and is
// filtered OUT of a fresh crew/port_status for the same port (the owned-exclusion) —
// the "한 번만 시도, 성공하면 여관에서 사라짐" rule.
func TestCrewHireRemovesFromInn(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	exitTutorialMode(t, k) // fresh account = 2 crews = tutorial; force NORMAL inn for this test

	portNo, crewNo := findNonEmptyInnPort(t, k)
	crewRow, ok := cms.Crew[crewNo]
	if !ok || crewRow.ItemNoRow == nil {
		t.Skipf("inn crew %d has no crew-type backing item", crewNo)
	}
	if crewRow.HireItemNo != 0 && crewRow.HireItemAmount > 0 {
		k.CheatItem(crewRow.HireItemNo, int(crewRow.HireItemAmount))
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("cheat hire-cost item failed: %v"), k.GetLastErr())
		}
	}

	k.ReqCrewHire(portNo, crewNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("crew/hire failed: %v"), k.GetLastErr())
	}

	// The hire RESPONSE carries the post-hire inn (inn_crews), EXCLUDING the just-hired crew —
	// the client overwrites its cache from this without a port_status round-trip.
	hireResp, ok := k.LastL2cPacket().(*l2c.FCrewHire)
	if !ok {
		t.Fatalf(color.Red("expected *l2c.FCrewHire, got %T"), k.LastL2cPacket())
	}
	if hireResp.PortNo != portNo {
		t.Fatalf(color.Red("hire response port_no: want %d, got %d"), portNo, hireResp.PortNo)
	}
	for _, cu := range hireResp.InnCrews {
		if cu.CrewNo == crewNo {
			t.Fatalf(color.Red("hired crew %d still present in the hire-response inn_crews"), crewNo)
		}
	}

	// Re-fetch the inn — the hired (now-owned) crew must be gone.
	k.ReqCrewPortStatus(portNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("crew/port_status reload failed: %v"), k.GetLastErr())
	}
	resp, ok := k.LastL2cPacket().(*l2c.FCrewPortStatus)
	if !ok {
		t.Fatalf(color.Red("expected *l2c.FCrewPortStatus, got %T"), k.LastL2cPacket())
	}
	for _, cu := range resp.CrewUnhired {
		if cu.CrewNo == crewNo {
			t.Fatalf(color.Red("hired crew %d still appears in the inn after hire"), crewNo)
		}
	}
	t.Log(color.Green("✓ hired crew removed from inn (owned-filter) on re-fetch"))
}

// TestCrewHireTutorial: a fresh account (2 crews) is in TUTORIAL mode — crew/port_status
// forces the inn to ONLY CrewNoTutorial with inn_updated_sec == 0, and the tutorial crew is
// hireable. After hiring it (3 crews), the same port returns the NORMAL inn (real timestamp,
// no forced tutorial crew).
func TestCrewHireTutorial(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// Precondition: a fresh account owns exactly the default crews → tutorial state.
	if got, want := k.GetCrew().Count(), len(cms.DefaultCrewNos); got != want {
		t.Skipf("expected %d starting (default) crews for tutorial, got %d", want, got)
	}
	tutorialRow, ok := cms.Crew[cms.CrewNoTutorial]
	if !ok || tutorialRow.ItemNoRow == nil {
		t.Skipf("CrewNoTutorial=%d has no crew-type backing item", cms.CrewNoTutorial)
	}

	// Any valid CMS port with a region (the tutorial forces CrewNoTutorial regardless of region).
	var portNo cms.FPortNo
	for _, p := range cms.PortArr {
		if p.RegionNoRow != nil {
			portNo = p.No
			break
		}
	}
	if portNo == 0 {
		t.Skip("no CMS port with a region")
	}

	// Tutorial inn: exactly [CrewNoTutorial], inn_updated_sec == 0.
	k.ReqCrewPortStatus(portNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("crew/port_status failed: %v"), k.GetLastErr())
	}
	resp := k.LastL2cPacket().(*l2c.FCrewPortStatus)
	if len(resp.CrewUnhired) != 1 || resp.CrewUnhired[0].CrewNo != cms.CrewNoTutorial {
		t.Fatalf(color.Red("tutorial inn must be [CrewNoTutorial=%d], got %v"), cms.CrewNoTutorial, resp.CrewUnhired)
	}
	if resp.InnUpdatedSec != 0 {
		t.Fatalf(color.Red("tutorial inn_updated_sec must be 0, got %d"), resp.InnUpdatedSec)
	}

	// Tutorial-vs-normal distinction: in tutorial mode, ONLY CrewNoTutorial is hireable — any
	// other valid crew is rejected with CodeCrewNotInInn (the tutorial branch bypasses the inn).
	var otherCrewNo cms.FCrewNo
	for no := range cms.Crew {
		if no != cms.CrewNoTutorial && no != 0 {
			otherCrewNo = no
			break
		}
	}
	if otherCrewNo != 0 {
		k.ReqCrewHire(portNo, otherCrewNo)
		if k.GetLastSerr() != serr.CodeCrewNotInInn {
			t.Fatalf(color.Red("tutorial: hiring non-tutorial crew %d want CodeCrewNotInInn, got serr=%d err=%v"),
				otherCrewNo, k.GetLastSerr(), k.GetLastErr())
		}
	}

	// Hire the tutorial crew (afford its cost).
	if tutorialRow.HireItemNo != 0 && tutorialRow.HireItemAmount > 0 {
		k.CheatItem(tutorialRow.HireItemNo, int(tutorialRow.HireItemAmount))
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("cheat tutorial hire-cost failed: %v"), k.GetLastErr())
		}
	}
	k.ReqCrewHire(portNo, cms.CrewNoTutorial)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("tutorial crew/hire failed: %v (serr=%d)"), k.GetLastErr(), k.GetLastSerr())
	}
	if got := k.GetCrew().Count(); got != 3 {
		t.Fatalf(color.Red("after tutorial hire expected 3 crews, got %d"), got)
	}

	// The hire RESPONSE carries the post-hire inn: tutorial inn held only CrewNoTutorial, so it is
	// now EMPTY, with port_no set and inn_updated 0 (the client overwrites its cache from this).
	hireResp, ok := k.LastL2cPacket().(*l2c.FCrewHire)
	if !ok {
		t.Fatalf(color.Red("expected *l2c.FCrewHire, got %T"), k.LastL2cPacket())
	}
	if hireResp.PortNo != portNo {
		t.Fatalf(color.Red("tutorial hire response port_no: want %d, got %d"), portNo, hireResp.PortNo)
	}
	if len(hireResp.InnCrews) != 0 {
		t.Fatalf(color.Red("tutorial hire response inn must be empty (tutorial crew left), got %v"), hireResp.InnCrews)
	}
	if hireResp.InnUpdatedSec != 0 {
		t.Fatalf(color.Red("tutorial hire response inn_updated must be 0, got %d"), hireResp.InnUpdatedSec)
	}

	// Now NORMAL mode: re-fetch must NOT force the tutorial crew, and carries a real timestamp.
	k.ReqCrewPortStatus(portNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("post-tutorial crew/port_status failed: %v"), k.GetLastErr())
	}
	resp2 := k.LastL2cPacket().(*l2c.FCrewPortStatus)
	for _, cu := range resp2.CrewUnhired {
		if cu.CrewNo == cms.CrewNoTutorial {
			t.Fatalf(color.Red("tutorial crew %d still shown after exiting tutorial"), cms.CrewNoTutorial)
		}
	}
	if resp2.InnUpdatedSec == 0 {
		t.Fatal(color.Red("normal inn must carry a real inn_updated_sec, got 0"))
	}
	t.Log(color.Green("✓ tutorial inn forces CrewNoTutorial (inn_updated=0); after hire → normal inn"))
}
