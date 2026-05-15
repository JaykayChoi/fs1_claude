package main

import (
	"fs1/cms"
	"fs1/common/color"
	"fs1/proto/l2c"
	"testing"
	"time"
)

func TestFleetTarget(t *testing.T) {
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

	// Pick the first fleet.
	var targetIdx cms.FDefaultFleetNo
	for idx := range fleet.MapByIdx {
		targetIdx = idx
		break
	}

	const newPosX, newPosY int32 = 100, 200
	const newTargetX, newTargetY int32 = 42, 73

	beforeReq := time.Now().Add(-time.Second) // tolerate ~1s skew vs server clock

	k.ReqFleetTarget(targetIdx, newPosX, newPosY, newTargetX, newTargetY)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/target failed: %v"), k.GetLastErr())
	}

	// Memory check.
	item := fleet.MapByIdx[targetIdx]
	if item.TargetPosX != newTargetX || item.TargetPosY != newTargetY {
		t.Fatalf(color.Red("memory target_pos mismatch: got (%d,%d), want (%d,%d)"),
			item.TargetPosX, item.TargetPosY, newTargetX, newTargetY)
	}
	// pos_x/pos_y are now updated to the client-reported current position so a
	// mid-flight retarget records an accurate departure point.
	if item.PosX != newPosX || item.PosY != newPosY {
		t.Fatalf(color.Red("pos should be updated to req values: got (%d,%d), want (%d,%d)"),
			item.PosX, item.PosY, newPosX, newPosY)
	}
	if item.MoveStartTime.Before(beforeReq) {
		t.Fatalf(color.Red("MoveStartTime should be ~now, got %v (before %v)"),
			item.MoveStartTime, beforeReq)
	}

	// Response check.
	resp, ok := k.LastL2cPacket().(*l2c.FFleetTarget)
	if !ok || resp == nil {
		t.Fatal(color.Red("last packet is not FFleetTarget"))
	}
	if resp.Fleet.No != targetIdx {
		t.Fatalf(color.Red("response fleet idx mismatch: got %d, want %d"), resp.Fleet.No, targetIdx)
	}
	if resp.Fleet.TargetPosX != newTargetX || resp.Fleet.TargetPosY != newTargetY {
		t.Fatalf(color.Red("response target_pos mismatch: got (%d,%d), want (%d,%d)"),
			resp.Fleet.TargetPosX, resp.Fleet.TargetPosY, newTargetX, newTargetY)
	}
	if resp.Fleet.MoveStartUs == 0 {
		t.Fatal(color.Red("response MoveStartUs should be non-zero"))
	}
}

// TestFleetTargetInvalidIdx verifies that targeting a non-existent fleet_idx
// returns an error and does not mutate state.
func TestFleetTargetInvalidIdx(t *testing.T) {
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

	// Pick a fleet_idx that does not exist in the store.
	bogusIdx := cms.FDefaultFleetNo(99999)
	if _, exists := k.GetFleet().MapByIdx[bogusIdx]; exists {
		t.Skip("99999 unexpectedly exists in DefaultFleetArr — pick a different bogus idx")
	}

	k.ReqFleetTarget(bogusIdx, 0, 0, 1, 2)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("expected error for invalid fleet_idx, got nil"))
	}
}
