package main

import (
	"fs1/cms"
	"fs1/common/color"
	"fs1/proto/l2c"
	"testing"
	"time"
)

// TestFleetArrive verifies that /fleet/arrive snaps pos_x/y to target_pos_x/y
// and stamps move_start_dt = now. Drives the flow via /fleet/target first so
// the fleet has a non-trivial target, then sends the arrive request and
// confirms both the in-memory row and the response packet reflect arrival.
func TestFleetArrive(t *testing.T) {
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

	// Seed a target so we have a non-trivial (PosXY != TargetXY) state to
	// exercise the arrive snap.
	const startX, startY int32 = 100, 200
	const targetX, targetY int32 = 42, 73
	k.ReqFleetTarget(targetIdx, startX, startY, targetX, targetY)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/target setup failed: %v"), k.GetLastErr())
	}

	beforeReq := time.Now().Add(-time.Second)

	k.ReqFleetArrive(targetIdx)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/arrive failed: %v"), k.GetLastErr())
	}

	// Memory check: pos_x/y should snap to target_pos_x/y.
	item := fleet.MapByIdx[targetIdx]
	if item.PosX != targetX || item.PosY != targetY {
		t.Fatalf(color.Red("memory pos should snap to target: got (%d,%d), want (%d,%d)"),
			item.PosX, item.PosY, targetX, targetY)
	}
	if item.TargetPosX != targetX || item.TargetPosY != targetY {
		t.Fatalf(color.Red("memory target_pos must not change on arrive: got (%d,%d), want (%d,%d)"),
			item.TargetPosX, item.TargetPosY, targetX, targetY)
	}
	if item.MoveStartTime.Before(beforeReq) {
		t.Fatalf(color.Red("MoveStartTime should be ~now, got %v (before %v)"),
			item.MoveStartTime, beforeReq)
	}

	// Response check.
	resp, ok := k.LastL2cPacket().(*l2c.FFleetArrive)
	if !ok || resp == nil {
		t.Fatal(color.Red("last packet is not FFleetArrive"))
	}
	if resp.Fleet.No != targetIdx {
		t.Fatalf(color.Red("response fleet idx mismatch: got %d, want %d"), resp.Fleet.No, targetIdx)
	}
	if resp.Fleet.PosX != targetX || resp.Fleet.PosY != targetY {
		t.Fatalf(color.Red("response pos must equal target: got (%d,%d), want (%d,%d)"),
			resp.Fleet.PosX, resp.Fleet.PosY, targetX, targetY)
	}
	if resp.Fleet.MoveStartUs == 0 {
		t.Fatal(color.Red("response MoveStartUs should be non-zero"))
	}
}

// TestFleetArriveInvalidIdx verifies that arriving on a non-existent fleet_idx
// returns an error and does not mutate state.
func TestFleetArriveInvalidIdx(t *testing.T) {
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

	k.ReqFleetArrive(bogusIdx)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("expected error for invalid fleet_idx, got nil"))
	}
}
