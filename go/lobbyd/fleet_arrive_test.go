package main

import (
	"fs1/cms"
	"fs1/common/color"
	"fs1/lobbyd/route/fleet"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/proto/l2c"
	"fs1/serr"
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

	f := k.GetFleet()
	if f == nil || f.Count() == 0 {
		t.Skip("no fleet rows seeded — DefaultFleetArr is empty")
	}

	var targetIdx cms.FDefaultFleetNo
	for idx := range f.MapByIdx {
		targetIdx = idx
		break
	}

	// Seed a target so we have a non-trivial (PosXY != TargetXY) state to
	// exercise the arrive snap.
	const targetX, targetY int32 = 42, 73
	k.ReqFleetTarget(targetIdx, targetX, targetY)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/target setup failed: %v"), k.GetLastErr())
	}

	// Advance the server clock far enough that the anti-hack elapsed check passes
	// (elapsed >> path_length / speed). Fleet speed is now per-fleet (avg member
	// Knot × FleetSpeedPerKnot ≈ 0.1875 tiles/sec for the default single-ship
	// fleet), so a ~800-tile path needs ~4300s — a 1-hour advance no longer clears
	// it. 24h dominates any path on this map at that speed; arriving "late" is fine
	// (there is no upper bound on elapsed). The server reads nowFn; mutating
	// kaiju's client-side mirror has no effect on the server session.
	t1 := time.Now().Add(24 * time.Hour)
	fleet.SetNowFn(func() time.Time { return t1 })
	defer fleet.RestoreNowFn()

	k.ReqFleetArrive(targetIdx)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/arrive failed: %v"), k.GetLastErr())
	}

	// Memory check (kaiju mirror updated by onFleetArrive): pos should snap.
	item := f.MapByIdx[targetIdx]
	if item.PosX != targetX || item.PosY != targetY {
		t.Fatalf(color.Red("memory pos should snap to target: got (%d,%d), want (%d,%d)"),
			item.PosX, item.PosY, targetX, targetY)
	}
	if item.TargetPosX != targetX || item.TargetPosY != targetY {
		t.Fatalf(color.Red("memory target_pos must not change on arrive: got (%d,%d), want (%d,%d)"),
			item.TargetPosX, item.TargetPosY, targetX, targetY)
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
	// MoveStartUnixSec is 0 for stationary fleets (toProtoFleet short-circuit).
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

// TestFleetArriveTooEarly verifies that the server rejects an arrive that
// comes immediately after /fleet/target (elapsed time << path length / speed).
// The rejection must use Handle.None (HTTP 200 + CodeArriveTooEarly) so the
// client does not quit — it should instead re-animate and retry.
func TestFleetArriveTooEarly(t *testing.T) {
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

	f := k.GetFleet()
	if f == nil || f.Count() == 0 {
		t.Skip("no fleet rows seeded — DefaultFleetArr is empty")
	}

	var targetIdx cms.FDefaultFleetNo
	for idx := range f.MapByIdx {
		targetIdx = idx
		break
	}

	// Target a distant tile. Do NOT advance the clock — elapsed ≈ 0s which is
	// far less than path_length / speed, so the server rejects with TooEarly.
	const targetX, targetY int32 = 42, 73
	k.ReqFleetTarget(targetIdx, targetX, targetY)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/target setup failed: %v"), k.GetLastErr())
	}

	// Arrive immediately — elapsed ≈ 0s, path requires several seconds.
	k.ReqFleetArrive(targetIdx)

	// Handle.None: HTTP 200, no quit (GetLastErr == nil), error code set.
	if k.GetLastStatusCode() != 200 {
		t.Fatalf(color.Red("expected HTTP 200 for HandleNone, got %d"), k.GetLastStatusCode())
	}
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("HandleNone must not set quit error; got %v"), k.GetLastErr())
	}
	if k.GetLastSerr() != serr.CodeArriveTooEarly {
		t.Fatalf(color.Red("expected CodeArriveTooEarly, got %v"), k.GetLastSerr())
	}
	if k.GetLastSerrHandle() != serr.HandleNone {
		t.Fatalf(color.Red("expected HandleNone, got %v"), k.GetLastSerrHandle())
	}

	// In-memory fleet item (kaiju mirror) must not have snapped to target.
	item := f.MapByIdx[targetIdx]
	if item.PosX == targetX && item.PosY == targetY {
		t.Fatal(color.Red("pos should NOT have snapped to target on too-early reject"))
	}
}

// TestFleetArrivePathUnreachableUnrepairable verifies the terminal branch of
// handleArrive: when the fleet's stored position lands on a tile that
// (a) FindPath cannot route from, AND (b) TrySnapToNavigable(radius=50) also
// cannot recover, the server MUST reject with CodePathUnreachable + Handle.None
// (HTTP 200, no client quit) instead of falling through to CodeInvalidState
// (which would close the client). The recoverable error code is what lets the
// client surface a "path unreachable" toast and call /fleet/path for a fresh
// route, rather than terminating the session.
//
// Coordinate selection: (1200, 300) probed via TrySnapToNavigable(50) returns
// ok=false on the current production bytemap — a deep Eurasian interior tile
// with no sea within the snap budget. If a future bytemap edit collapses this
// pocket the test will start hitting the repaired branch instead; in that
// case re-probe and pick a new coordinate via the same scan logic used at
// authoring time (see commit message). On a no-longer-unreachable fixture
// drift, the test fails loud (AssertEqual on the error code).
func TestFleetArrivePathUnreachableUnrepairable(t *testing.T) {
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

	if k.GetFleet() == nil || k.GetFleet().Count() == 0 {
		t.Skip("no fleet rows seeded — DefaultFleetArr is empty")
	}

	var targetIdx cms.FDefaultFleetNo
	for idx := range k.GetFleet().MapByIdx {
		targetIdx = idx
		break
	}

	// (1200, 300) is a deep Eurasian land tile with no navigable sea within
	// radius 50. Verified via ad-hoc probe at authoring time. The arrival
	// handler will (1) fail FindPath because the seed is on land, (2) fail
	// TrySnapToNavigable(50) because the budget can't reach the nearest
	// coast, and (3) MUST therefore reject with CodePathUnreachable.
	//
	// move_start_dt is backdated 1 hour so that if the repair branch ever
	// did run, the subsequent elapsed-vs-pathlen check would also pass —
	// guaranteeing the failure surfaces as PathUnreachable, never as
	// ArriveTooEarly. The target value is irrelevant because FindPath
	// fails at the start side.
	backdated := time.Now().Add(-time.Hour)
	const landX, landY int32 = 1200, 300
	const targetX, targetY int32 = 42, 73
	if err := wdb.SetFleetTarget(k.UserId(), targetIdx,
		landX, landY, targetX, targetY, backdated); err != nil {
		t.Fatalf(color.Red("wdb.SetFleetTarget (unrepairable land setup) failed: %v"), err)
	}

	// CRITICAL: the server holds TWO sticky caches against a direct DB
	// rewrite — the live FSession's Store().Fleet field AND the global
	// per-AccountId FStore cache (gCache). To force a fresh DB load we
	// must (a) log out the original session so its FStore is checked back
	// into gCache, (b) evict the gCache entry so the next login hydrates
	// from `genv.NewStore` (Fleet=nil), then (c) open a fresh session via
	// prepareDevCloneToPlay so handleStatus re-reads from DB and picks up
	// our (1200, 300) seed. Skipping any of the three steps lets the
	// pre-rewrite fleet data leak into the next session.
	k.Logout()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("logout failed: %v"), k.GetLastErr())
	}
	session.RemoveCache(k.AccountId())

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("clone login failed: %v"), err)
	}

	// Sanity: confirm the clone's mirror reflects the unrepairable seed —
	// failing this assertion means handleStatus did not pick up our DB
	// rewrite (likely a clone-login regression), not the path code.
	item := k2.GetFleet().MapByIdx[targetIdx]
	if item.PosX != landX || item.PosY != landY {
		t.Fatalf(color.Red("clone did not load DB seed: got (%d,%d), want (%d,%d)"),
			item.PosX, item.PosY, landX, landY)
	}

	k2.ReqFleetArrive(targetIdx)

	// CodePathUnreachable carries Handle.None — server returns HTTP 200,
	// no client-quit, and the recoverable error surfaces via GetLastSerr.
	if k2.GetLastStatusCode() != 200 {
		t.Fatalf(color.Red("expected HTTP 200 for HandleNone, got %d"), k2.GetLastStatusCode())
	}
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("HandleNone must not set quit error; got %v"), k2.GetLastErr())
	}
	if k2.GetLastSerr() != serr.CodePathUnreachable {
		t.Fatalf(color.Red("expected CodePathUnreachable, got %v (CodeInvalidState=Handle.Close would close the client)"),
			k2.GetLastSerr())
	}
	if k2.GetLastSerrHandle() != serr.HandleNone {
		t.Fatalf(color.Red("expected HandleNone, got %v"), k2.GetLastSerrHandle())
	}

	// In-memory state must NOT have snapped — the rejection is read-only;
	// the row stays on the corrupted tile so a future repair attempt can
	// still try.
	if item.PosX != landX || item.PosY != landY {
		t.Fatalf(color.Red("unrepairable reject must not mutate pos: got (%d,%d), want (%d,%d)"),
			item.PosX, item.PosY, landX, landY)
	}
}

// TestFleetArrivePathUnreachableRepaired verifies the self-repair branch: when
// the fleet's stored position is on a tile the pathfinder can no longer reach,
// the server snaps it to the nearest navigable sea tile and returns success
// (HTTP 200 + FFleetArrive) rather than a hard error.
func TestFleetArrivePathUnreachableRepaired(t *testing.T) {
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

	f := k.GetFleet()
	if f == nil || f.Count() == 0 {
		t.Skip("no fleet rows seeded — DefaultFleetArr is empty")
	}

	var targetIdx cms.FDefaultFleetNo
	for idx := range f.MapByIdx {
		targetIdx = idx
		break
	}

	// Directly write an unreachable land position into the DB. (10, 500) is the
	// isolated inland pond that buildOceanReachability marks as land — FindPath
	// returns nil from here, triggering the repair branch. TrySnapToNavigable
	// with radius 50 can still find an adjacent sea tile on the real tilemap,
	// so this exercises the repair path (not the unrepairable path).
	// move_start_dt is backdated 1 hour so the elapsed check passes after repair.
	backdated := time.Now().Add(-time.Hour)
	const landX, landY int32 = 10, 500
	const targetX, targetY int32 = 42, 73
	if err := wdb.SetFleetTarget(k.UserId(), targetIdx,
		landX, landY, targetX, targetY, backdated); err != nil {
		t.Fatalf(color.Red("wdb.SetFleetTarget (land setup) failed: %v"), err)
	}

	// Reload the server session so it picks up the new DB state (PosX=10, PosY=500).
	k.ReqFleetStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/status reload failed: %v"), k.GetLastErr())
	}

	// Advance the server clock by 1 hour so the elapsed check (which runs after
	// the path check) passes if the code ever reaches it.
	t1 := time.Now().Add(time.Hour)
	fleet.SetNowFn(func() time.Time { return t1 })
	defer fleet.RestoreNowFn()

	k.ReqFleetArrive(targetIdx)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/arrive (repaired) failed: %v"), k.GetLastErr())
	}

	// Should succeed with a valid FFleetArrive containing the repaired position.
	resp, ok := k.LastL2cPacket().(*l2c.FFleetArrive)
	if !ok || resp == nil {
		t.Fatal(color.Red("last packet is not FFleetArrive after repair"))
	}
	if resp.Fleet.No != targetIdx {
		t.Fatalf(color.Red("response fleet idx mismatch: got %d, want %d"), resp.Fleet.No, targetIdx)
	}
	// The repaired position must not be the original corrupted land tile.
	if resp.Fleet.PosX == landX && resp.Fleet.PosY == landY {
		t.Fatal(color.Red("repair did not move fleet away from land tile"))
	}
	// After repair the fleet is stationary (PosXY == TargetXY), so toProtoFleet
	// short-circuits and MoveStartUnixSec == 0 in the wire response — that is correct.
}
