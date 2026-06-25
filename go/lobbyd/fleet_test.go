package main

import (
	"fs1/cms"
	"fs1/common/color"
	"testing"
)

func TestFleetStatus(t *testing.T) {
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
	if fleet == nil {
		t.Fatal(color.Red("fleet store is nil after status"))
	}
	t.Logf("fleet count: %d", fleet.Count())
}

// TestFleetDefaultSeeded verifies that the new account seeded one fleet row
// per cms.DefaultFleetArr entry, with fleet_idx and pos_x/pos_y matching CMS.
func TestFleetDefaultSeeded(t *testing.T) {
	if len(cms.DefaultFleetArr) == 0 {
		t.Skip("cms.DefaultFleetArr is empty — nothing to seed")
	}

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
	if fleet == nil {
		t.Fatal(color.Red("fleet store is nil after status"))
	}

	if fleet.Count() != len(cms.DefaultFleetArr) {
		t.Fatalf(color.Red("seeded fleet count mismatch: got %d, want %d"),
			fleet.Count(), len(cms.DefaultFleetArr))
	}

	for _, df := range cms.DefaultFleetArr {
		got, ok := fleet.MapByIdx[df.No]
		if !ok {
			t.Fatalf(color.Red("DefaultFleet no=%d missing from store"), df.No)
		}
		if got.PosX != df.PosX || got.PosY != df.PosY {
			t.Fatalf(color.Red("DefaultFleet no=%d pos mismatch: got (%d,%d), want (%d,%d)"),
				df.No, got.PosX, got.PosY, df.PosX, df.PosY)
		}
		// target_pos_ must mirror pos_ at seed time.
		if got.TargetPosX != df.PosX || got.TargetPosY != df.PosY {
			t.Fatalf(color.Red("DefaultFleet no=%d target_pos mismatch: got (%d,%d), want (%d,%d)"),
				df.No, got.TargetPosX, got.TargetPosY, df.PosX, df.PosY)
		}
		// Seeded fleets are stationary (PosXY == TargetXY) and have not moved
		// yet, so MoveStartTime is zero — this is the AC #17 contract: stationary
		// fleets emit MoveStartUnixSec=0 in toProtoFleet responses.
		if !got.MoveStartTime.IsZero() {
			t.Fatalf(color.Red("DefaultFleet no=%d move_start_dt should be ZERO on fresh seed (stationary fleet); got %v"),
				df.No, got.MoveStartTime)
		}
	}
}
