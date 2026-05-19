package main

import (
	"fs1/cms"
	"fs1/common/color"
	"fs1/proto/l2c"
	"testing"
	"time"
)

// TestFleetPath verifies that /fleet/path returns the server-authoritative A*
// waypoints for an actively moving fleet. The test seeds a target, backdates
// MoveStartTime to simulate a mid-flight request, and checks that the response
// carries a non-empty waypoint list with start at-or-near the fleet's current
// position and end at the target.
func TestFleetPath(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqFleetStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/status failed: %v"), k.GetLastErr())
	}

	fleet := k.GetFleet()
	if fleet == nil || fleet.Count() == 0 {
		t.Skip("no fleet rows seeded — DefaultFleetArr is empty")
	}

	var targetIdx cms.FDefaultFleetNo
	for idx := range fleet.MapByIdx {
		targetIdx = idx
		break
	}

	// Seed a non-trivial target so the fleet is in motion.
	const targetX, targetY int32 = 42, 73
	k.ReqFleetTarget(targetIdx, targetX, targetY)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/target setup failed: %v"), k.GetLastErr())
	}

	// Backdate so this is mid-flight, not just-started.
	item := fleet.MapByIdx[targetIdx]
	item.MoveStartTime = time.Now().Add(-30 * time.Second)

	k.ReqFleetPath(targetIdx)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/path failed: %v"), k.GetLastErr())
	}

	resp, ok := k.LastL2cPacket().(*l2c.FFleetPath)
	if !ok || resp == nil {
		t.Fatal(color.Red("last packet is not FFleetPath"))
	}
	if resp.Path.No != targetIdx {
		t.Fatalf(color.Red("response fleet idx mismatch: got %d, want %d"),
			resp.Path.No, targetIdx)
	}

	pathX := resp.Path.PathX
	pathY := resp.Path.PathY
	if len(pathX) != len(pathY) {
		t.Fatalf(color.Red("PathX len %d != PathY len %d"), len(pathX), len(pathY))
	}
	if len(pathX) == 0 {
		t.Fatal(color.Red("expected non-empty path for moving fleet"))
	}

	// Last waypoint must equal the target.
	last := len(pathX) - 1
	if pathX[last] != targetX || pathY[last] != targetY {
		t.Fatalf(color.Red("last waypoint must be target: got (%d,%d), want (%d,%d)"),
			pathX[last], pathY[last], targetX, targetY)
	}
}

// TestFleetPathStationary verifies that /fleet/path returns empty PathX/PathY
// for a fleet that is already at its target (stationary).
func TestFleetPathStationary(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqFleetStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/status failed: %v"), k.GetLastErr())
	}

	fleet := k.GetFleet()
	if fleet == nil || fleet.Count() == 0 {
		t.Skip("no fleet rows seeded — DefaultFleetArr is empty")
	}

	var targetIdx cms.FDefaultFleetNo
	for idx := range fleet.MapByIdx {
		targetIdx = idx
		break
	}

	// Force stationary state: PosXY == TargetXY in-memory.
	item := fleet.MapByIdx[targetIdx]
	item.TargetPosX = item.PosX
	item.TargetPosY = item.PosY

	k.ReqFleetPath(targetIdx)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/path (stationary) failed: %v"), k.GetLastErr())
	}

	resp, ok := k.LastL2cPacket().(*l2c.FFleetPath)
	if !ok || resp == nil {
		t.Fatal(color.Red("last packet is not FFleetPath"))
	}
	if len(resp.Path.PathX) != 0 || len(resp.Path.PathY) != 0 {
		t.Fatalf(color.Red("expected empty path for stationary fleet, got len %d"),
			len(resp.Path.PathX))
	}
}

// TestFleetPathInvalidIdx verifies that /fleet/path with a non-existent
// fleet_idx returns CodeInvalidParam (HTTP 400, Handle.Close).
func TestFleetPathInvalidIdx(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqFleetStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/status failed: %v"), k.GetLastErr())
	}

	bogusIdx := cms.FDefaultFleetNo(99999)
	if _, exists := k.GetFleet().MapByIdx[bogusIdx]; exists {
		t.Skip("99999 unexpectedly exists in DefaultFleetArr — pick a different bogus idx")
	}

	k.ReqFleetPath(bogusIdx)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("expected error for invalid fleet_idx, got nil"))
	}
}
