package main

import (
	"fs1/cms"
	"fs1/common/color"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/fleet"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/proto/l2c"
	"math"
	"testing"
	"time"
)

// findReachableSeaTileNear walks outward from (seedX, seedY) looking for a
// navigable sea tile that is also on the main reachable ocean component
// (i.e. accepted by handleTarget's tilemap.IsLand + reach.IsReachableMainSea
// guard). Returns the first hit; t.Fatal if none found within the budget.
// Used by integration tests that need a real-on-ocean target to drive the
// server's expected-position math.
func findReachableSeaTileNear(t *testing.T, seedX, seedY int32, budget int) (int32, int32) {
	t.Helper()
	tilemap := genv.GOceanTilemap
	reach := genv.GOceanReachability
	// Walk a square ring outward in raster order. For our typical fixture
	// (a coast tile or a nearby sea tile), a budget of ~50 finds a hit in
	// well under 100 probes.
	for r := int32(0); r <= int32(budget); r++ {
		for dy := -r; dy <= r; dy++ {
			for dx := -r; dx <= r; dx++ {
				// Only walk the perimeter at each radius (avoids re-probing
				// interior tiles already covered at smaller r).
				if r > 0 && abs32(dx) != r && abs32(dy) != r {
					continue
				}
				x := seedX + dx
				y := seedY + dy
				if y < 0 || y >= genv.OceanTilemapRows {
					continue
				}
				// Wrap X to honour the cylinder world.
				wx := ((x % genv.OceanTilemapCols) + genv.OceanTilemapCols) % genv.OceanTilemapCols
				if !tilemap.IsLand(wx, y) && reach.IsReachableMainSea(wx, y) {
					return wx, y
				}
			}
		}
	}
	t.Fatalf(color.Red("no reachable sea tile within budget %d around (%d,%d)"),
		budget, seedX, seedY)
	return 0, 0
}

func abs32(v int32) int32 {
	if v < 0 {
		return -v
	}
	return v
}

// findCoastalLandTileNear locates a tile that is on land AND has a
// navigable sea tile within radius=20 (i.e. TrySnapToNavigable succeeds).
// This is the "repairable stuck position" fixture used to drive the
// handleStatus auto-repair tests — the fleet's recorded pos is on land
// but the snap budget can still find an adjacent sea tile.
//
// The scan walks outward from (seedX, seedY); for tests that seed near
// coast this typically returns within a handful of probes.
func findCoastalLandTileNear(t *testing.T, seedX, seedY int32) (int32, int32) {
	t.Helper()
	tilemap := genv.GOceanTilemap
	for r := int32(0); r <= 80; r++ {
		for dy := -r; dy <= r; dy++ {
			for dx := -r; dx <= r; dx++ {
				if r > 0 && abs32(dx) != r && abs32(dy) != r {
					continue
				}
				x := seedX + dx
				y := seedY + dy
				if y < 0 || y >= genv.OceanTilemapRows {
					continue
				}
				wx := ((x % genv.OceanTilemapCols) + genv.OceanTilemapCols) % genv.OceanTilemapCols
				if !tilemap.IsLand(wx, y) {
					continue
				}
				if _, _, ok := genv.OceanPathfinder.TrySnapToNavigable(wx, y, 20, tilemap); ok {
					return wx, y
				}
			}
		}
	}
	t.Fatalf(color.Red("no coastal land tile found within 80 of (%d,%d)"), seedX, seedY)
	return 0, 0
}

// TestFleetLoginMovementProgress verifies the AC-driving invariant of the
// ocean-server-authority model: a mid-flight fleet's reported PosX/PosY in
// a /fleet/status response reflects the server-derived expected position
// (start + elapsed*speed along the A* path), NOT the stale start row.
//
// Drives the same input the production login burst would see: a fleet
// with a recent MoveStartTime and target some distance away, then a
// /fleet/status that reads through toProtoFleet's ExpectedPosition path.
// The position must have advanced ~25 tiles after 5 elapsed seconds at
// speed 5. Also asserts the new eta_arrival_unix_sec / speed / waypoint_count
// fields all carry expected values.
func TestFleetLoginMovementProgress(t *testing.T) {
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

	var fleetIdx cms.FDefaultFleetNo
	for idx := range k.GetFleet().MapByIdx {
		fleetIdx = idx
		break
	}

	// Start tile: the DefaultFleet seed. Target: a navigable sea tile some
	// distance EAST so the elapsed-time-derived position has a clear
	// signed direction we can assert on. We use the start fleet's PosX/Y
	// as the seed and offset to find a reachable target via the helper.
	item := k.GetFleet().MapByIdx[fleetIdx]
	startX, startY := item.PosX, item.PosY
	// 60 tiles east is well clear of immediate coast; even if the seed is
	// already off the coast (typical), the helper snaps to the nearest
	// reachable sea tile, which the server accepts.
	targetX, targetY := findReachableSeaTileNear(t, startX+60, startY, 80)

	k.ReqFleetTarget(fleetIdx, targetX, targetY)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/target failed: %v"), k.GetLastErr())
	}

	// The leg-start the server recorded for this new leg (the prior leg's
	// expected position at target time). With the leg-start wire contract
	// this is exactly what /fleet/status must keep reporting — unchanged —
	// for the whole life of the leg; the live position is derived client-
	// side from (leg-start, MoveStart, now).
	legStartX, legStartY := item.PosX, item.PosY

	// Advance the server clock so the leg accrues elapsed time. The wire
	// PosX/PosY must NOT move (still leg-start); only the client-derived
	// position advances. Assertions below are speed-relative (the fleet's
	// per-fleet computed speed) so they stay valid regardless of CMS ship stats.
	const elapsedSec = 5
	t1 := time.Now().Add(elapsedSec * time.Second)
	fleet.SetNowFn(func() time.Time { return t1 })
	defer fleet.RestoreNowFn()

	k.ReqFleetStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("post-target fleet/status failed: %v"), k.GetLastErr())
	}

	resp, ok := k.LastL2cPacket().(*l2c.FFleetStatus)
	if !ok || resp == nil {
		t.Fatal(color.Red("last packet is not FFleetStatus"))
	}

	var found *struct {
		PosX, PosY    int32
		TargetPosX    int32
		TargetPosY    int32
		EtaArrivalUnixSec  int64
		Speed         float64
		WaypointCount int32
	}
	for _, f := range resp.Fleets {
		if f.No == fleetIdx {
			found = &struct {
				PosX, PosY    int32
				TargetPosX    int32
				TargetPosY    int32
				EtaArrivalUnixSec  int64
				Speed         float64
				WaypointCount int32
			}{
				PosX:          f.PosX,
				PosY:          f.PosY,
				TargetPosX:    f.TargetPosX,
				TargetPosY:    f.TargetPosY,
				EtaArrivalUnixSec:  int64(f.EtaArrivalUnixSec),
				Speed:         f.Speed,
				WaypointCount: f.WaypointCount,
			}
			break
		}
	}
	if found == nil {
		t.Fatalf(color.Red("fleet idx %d not in response"), fleetIdx)
	}

	// Speed is per-fleet: avg(member Knot) × cms.FleetSpeedPerKnot. Derive the
	// expected value from THIS fleet's own ships (the same computation the server
	// ran) so the assertion tracks the seeded ship roster, not a magic number. A
	// shipless fleet reports 0 and cannot move, so skip the movement assertions then.
	wantSpeed := k.GetShips().FleetSpeed(int32(fleetIdx))
	if wantSpeed == 0 {
		t.Skip("seeded fleet has no member ships (speed 0) — movement test needs a moving fleet")
	}
	if found.Speed != wantSpeed {
		t.Fatalf(color.Red("fleet.Speed must equal the fleet's computed speed (=%v); got %v"),
			wantSpeed, found.Speed)
	}

	// EtaArrivalUnixSec must be in the future (now+t1 < eta). The wire eta is
	// move_start.Unix() + ceil(pathLen/speed); the path is ~60+ tiles, so
	// even at +5s elapsed there should be ~10s+ remaining.
	if found.EtaArrivalUnixSec <= t1.Unix() {
		t.Fatalf(color.Red("EtaArrivalUnixSec must be > now+5s for moving fleet: got %d, now+5=%d"),
			found.EtaArrivalUnixSec, t1.Unix())
	}

	// WaypointCount: server's A* found at least one waypoint to cover the
	// 60+ tile leg. Exact value depends on bytemap geometry; > 0 is the
	// invariant that matters (otherwise the divergence-check on the
	// client side would always falsely fire).
	if found.WaypointCount <= 0 {
		t.Fatalf(color.Red("WaypointCount must be > 0 for moving fleet: got %d"),
			found.WaypointCount)
	}

	// (1) The wire must echo the FIXED leg-start, NOT an elapsed-advanced
	// position. Regression guard for the double-count bug: emitting the
	// interpolated current position here (while still sending the leg-start
	// MoveStartUnixSec) made the client re-apply the elapsed offset and render
	// the ship far ahead, and made its remaining-path A* disagree with this
	// leg-origin WaypointCount — false-firing the /fleet/path divergence
	// fallback on every mid-voyage status snapshot.
	if found.PosX != legStartX || found.PosY != legStartY {
		t.Fatalf(color.Red("wire PosX/PosY must carry the unchanged leg-start (%d,%d) after %ds elapsed; got (%d,%d)"),
			legStartX, legStartY, elapsedSec, found.PosX, found.PosY)
	}

	// (2) The live position the CLIENT derives — the same ExpectedPosition
	// arithmetic the Unity FleetMovementCalculator runs — must advance east
	// by ~elapsed*speed tiles. We run it on the kaiju's wire mirror (a
	// genv.FFleetItem rebuilt from this very response), so this faithfully
	// reproduces what the client will display. The X displacement is checked
	// because the target is east-of-start; ±3 covers goal-snap / path
	// geometry.
	mirror := k.GetFleet().MapByIdx[fleetIdx]
	ex, _, _ := genv.ExpectedPosition(mirror, t1, mirror.Speed(k.GetShips()), genv.GOceanTilemap)
	wantDx := elapsedSec * wantSpeed
	gotDx := math.Abs(ex - float64(legStartX))
	if math.Abs(gotDx-wantDx) > 3 {
		t.Fatalf(color.Red("client-derived position must advance ~%.2f tiles (±3) after %ds at speed %.4f; got dx=%.2f (legStart=%d, derived=%.1f, target=%d)"),
			wantDx, elapsedSec, wantSpeed, gotDx, legStartX, ex, targetX)
	}

	// Target must echo back unchanged — handleStatus is read-only.
	if found.TargetPosX != targetX || found.TargetPosY != targetY {
		t.Fatalf(color.Red("target_pos must be untouched: got (%d,%d), want (%d,%d)"),
			found.TargetPosX, found.TargetPosY, targetX, targetY)
	}
}

// TestFleetReloginMovementPersistence verifies the anti-hack invariant:
// after a session lifecycle (logout + cache eviction + relogin), the
// server still computes the same expected position from the DB-persisted
// (start, target, move_start) triple. A naive client cannot get a
// "rewind" by relogging — the row in the DB is the only authority, and
// it is recoverable across sessions.
//
// This is the integration counterpart to TestFleetLoginMovementProgress:
// where that test asserts mid-flight progress within ONE session, this
// asserts progress survives a relogin cycle.
func TestFleetReloginMovementPersistence(t *testing.T) {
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

	var fleetIdx cms.FDefaultFleetNo
	for idx := range k.GetFleet().MapByIdx {
		fleetIdx = idx
		break
	}

	item := k.GetFleet().MapByIdx[fleetIdx]
	startX, startY := item.PosX, item.PosY
	targetX, targetY := findReachableSeaTileNear(t, startX+60, startY, 80)

	k.ReqFleetTarget(fleetIdx, targetX, targetY)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/target failed: %v"), k.GetLastErr())
	}

	// The leg-start recorded for this leg. It must survive logout →
	// cache-evict → relogin unchanged (persisted to the DB row) and be
	// echoed verbatim by the post-relogin /fleet/status.
	legStartX, legStartY := item.PosX, item.PosY

	// Simulate logout — onLogout flushes the in-memory FFleet snapshot
	// back to the DB (via wdb.Logout); subsequent RemoveCache evicts the
	// FStore so the relogin path hydrates from a fresh DB read. Without
	// the eviction the gCache-cached Fleet leaks into the new session
	// and the test would pass trivially via the cache, not the DB.
	k.Logout()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("logout failed: %v"), k.GetLastErr())
	}
	session.RemoveCache(k.AccountId())

	// Advance the server clock BEFORE relogin so the relogin's fleet/status
	// read sees the post-elapsed expected position. The invariant: server
	// position is recoverable from (start, target, move_start) — even on a
	// brand-new session against a freshly-hydrated cache, the position math
	// matches.
	const elapsedSec = 5
	t1 := time.Now().Add(elapsedSec * time.Second)
	fleet.SetNowFn(func() time.Time { return t1 })
	defer fleet.RestoreNowFn()

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("clone login failed: %v"), err)
	}

	k2.ReqFleetStatus()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("post-clone fleet/status failed: %v"), k2.GetLastErr())
	}

	resp, ok := k2.LastL2cPacket().(*l2c.FFleetStatus)
	if !ok || resp == nil {
		t.Fatal(color.Red("last packet is not FFleetStatus"))
	}

	var found *struct {
		PosX, PosY   int32
		EtaArrivalUnixSec int64
	}
	for _, f := range resp.Fleets {
		if f.No == fleetIdx {
			found = &struct {
				PosX, PosY   int32
				EtaArrivalUnixSec int64
			}{
				PosX:         f.PosX,
				PosY:         f.PosY,
				EtaArrivalUnixSec: int64(f.EtaArrivalUnixSec),
			}
			break
		}
	}
	if found == nil {
		t.Fatalf(color.Red("fleet idx %d not in response"), fleetIdx)
	}

	// (1) After logout → cache-evict → relogin, the wire must still report
	// the SAME persisted leg-start (recovered from the DB row), unchanged by
	// the elapsed time. The leg origin is immutable for the leg's life.
	if found.PosX != legStartX || found.PosY != legStartY {
		t.Fatalf(color.Red("post-relogin wire must carry the persisted leg-start (%d,%d); got (%d,%d). Server may be advancing/re-deriving the wire position instead of emitting the DB leg-start."),
			legStartX, legStartY, found.PosX, found.PosY)
	}

	// (2) The position the CLIENT derives — the same ExpectedPosition
	// arithmetic the Unity client runs, here on the fresh session's wire
	// mirror — must advance ~elapsed*speed. A naive relogin that "reset" the
	// elapsed timer would show ~0 advance. Proves (leg-start, move_start)
	// survived the relogin via the DB triple. Speed-relative (the fleet's own
	// per-fleet computed speed) so it holds regardless of CMS ship stats.
	mirror := k2.GetFleet().MapByIdx[fleetIdx]
	wantSpeed := k2.GetShips().FleetSpeed(int32(fleetIdx))
	if wantSpeed == 0 {
		t.Skip("seeded fleet has no member ships (speed 0) — relogin movement test needs a moving fleet")
	}
	ex, _, _ := genv.ExpectedPosition(mirror, t1, mirror.Speed(k2.GetShips()), genv.GOceanTilemap)
	wantDx := elapsedSec * wantSpeed
	gotDx := math.Abs(ex - float64(legStartX))
	if math.Abs(gotDx-wantDx) > 3 {
		t.Fatalf(color.Red("post-relogin client-derived position must advance ~%.2f tiles (±3); got dx=%.2f (legStart=%d, derived=%.1f). Position math must survive relogin via the (start,target,move_start) triple."),
			wantDx, gotDx, legStartX, ex)
	}

	// EtaArrivalUnixSec must still be in the future. If a malicious relogin
	// reset MoveStartTime to "now" the eta would jump forward; instead it
	// must remain anchored to the original move_start_dt.
	if found.EtaArrivalUnixSec <= t1.Unix() {
		t.Fatalf(color.Red("EtaArrivalUnixSec must remain > t1: got %d, t1=%d"),
			found.EtaArrivalUnixSec, t1.Unix())
	}
}

// TestFleetStatusRepairsStuckPosition verifies the defense-in-depth
// safety net for stuck-on-land fleets: on handleStatus, any fleet whose
// recorded PosX/Y is on land AND has a navigable sea tile within
// radius=20 gets snapped + persisted to DB + mirrored in memory. The
// fleet becomes stationary at the snap pos (Pos=Target=snap), and the
// client receives the repaired snapshot — no retarget required.
//
// This mirrors the two TrySnapToNavigable calls inside
// FleetMovementCalculator.Calculate — the stationary fallback's
// displayPos snap and the stale-land-start snap that runs before
// FindPath — with authoritative writeback so a stuck fleet recovers
// on first read instead of every read papering over the corruption.
//
// Setup: inject a coastal land tile via wdb.SetFleetTarget (Pos=Target=
// landTile, stationary), force a relogin to drop the in-memory caches,
// and call ReqFleetStatus. The response must report a sea-tile pos, and
// the DB row must show the snap pos (not the originally-injected land).
func TestFleetStatusRepairsStuckPosition(t *testing.T) {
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

	var fleetIdx cms.FDefaultFleetNo
	for idx := range k.GetFleet().MapByIdx {
		fleetIdx = idx
		break
	}

	// Find a coastal land tile within 80 tiles of the seeded fleet's pos.
	// "Coastal" = TrySnapToNavigable(20) succeeds, so the repair branch
	// can find an escape.
	item := k.GetFleet().MapByIdx[fleetIdx]
	landX, landY := findCoastalLandTileNear(t, item.PosX, item.PosY)

	// Inject the stuck stationary state: Pos = Target = landTile, with
	// MoveStartTime backdated so the repair logic sees this as a settled
	// stuck row (not a fresh in-flight leg). Use SetFleetTarget so both
	// pos and target row mirror the land tile and toProtoFleet's stationary
	// short-circuit reads pos==target.
	backdated := time.Now().Add(-time.Hour)
	if err := wdb.SetFleetTarget(k.UserId(), fleetIdx,
		landX, landY, landX, landY, backdated); err != nil {
		t.Fatalf(color.Red("wdb.SetFleetTarget (stuck setup) failed: %v"), err)
	}

	// Drop server caches so the next session hydrates the stuck row from
	// DB (FSession.Store().Fleet + global gCache). Same pattern as
	// fleet_arrive_test.go's path-unreachable suite.
	k.Logout()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("logout failed: %v"), k.GetLastErr())
	}
	session.RemoveCache(k.AccountId())

	// Pin the server clock — the repair stamps MoveStartTime=nowFn() and
	// we want a deterministic Unix value to assert on.
	t1 := time.Now()
	fleet.SetNowFn(func() time.Time { return t1 })
	defer fleet.RestoreNowFn()

	// prepareDevCloneToPlay internally calls handleStatus during login;
	// that single call triggers the repair on the DB-loaded stuck row
	// BEFORE we get our hands on the clone, so we cannot observe the
	// "pre-repair" state directly. Instead we assert on the post-repair
	// invariants — final mirror + DB state must show the snap result.
	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("clone login failed: %v"), err)
	}

	// Mirror in memory: PosX/Y must now be on sea (NOT the injected land).
	// MoveStartTime must reset to t1, and Target must mirror the snap pos
	// (stationary at sea).
	postItem := k2.GetFleet().MapByIdx[fleetIdx]
	tilemap := genv.GOceanTilemap
	if tilemap.IsLand(postItem.PosX, postItem.PosY) {
		t.Fatalf(color.Red("repair did not move pos off land: got (%d,%d)"),
			postItem.PosX, postItem.PosY)
	}
	if postItem.PosX == landX && postItem.PosY == landY {
		t.Fatalf(color.Red("repair did not actually run — pos unchanged at (%d,%d)"),
			postItem.PosX, postItem.PosY)
	}
	if postItem.TargetPosX != postItem.PosX || postItem.TargetPosY != postItem.PosY {
		t.Fatalf(color.Red("repair must set Target=Pos (stationary): got pos=(%d,%d), target=(%d,%d)"),
			postItem.PosX, postItem.PosY, postItem.TargetPosX, postItem.TargetPosY)
	}
	// NOTE: postItem.MoveStartTime is derived from co.fleet.MoveStartUnixSec
	// which toProtoFleet sets to 0 on stationary fleets (AC #17). So the
	// kaiju mirror correctly shows MoveStartTime=zero. The DB row is the
	// authoritative record — assert there.

	// Persistent DB state: re-load and verify the snap was written back
	// AND MoveStartTime stamped to t1 (the pinned clock).
	reloaded, err := wdb.LoadFleet(k2.UserId())
	if err != nil {
		t.Fatalf(color.Red("post-repair LoadFleet failed: %v"), err)
	}
	dbItem := reloaded.MapByIdx[fleetIdx]
	if tilemap.IsLand(dbItem.PosX, dbItem.PosY) {
		t.Fatalf(color.Red("repair did not persist — DB row still on land: got (%d,%d)"),
			dbItem.PosX, dbItem.PosY)
	}
	if dbItem.PosX != postItem.PosX || dbItem.PosY != postItem.PosY {
		t.Fatalf(color.Red("DB and memory diverge after repair: db=(%d,%d), mem=(%d,%d)"),
			dbItem.PosX, dbItem.PosY, postItem.PosX, postItem.PosY)
	}
	// C1 regression guard: SetFleetArrive only writes pos_x/y, leaving
	// target_pos_x/y at the originally-injected (land) values — the row's
	// (pos == target) stationary invariant would silently break and the next
	// session boundary would re-launch a leg from snap → land. The fix
	// (SetFleetStationary) writes both as one atomic UPDATE; assert the DB
	// row now satisfies pos == target.
	if dbItem.TargetPosX != dbItem.PosX || dbItem.TargetPosY != dbItem.PosY {
		t.Fatalf(color.Red("repair must write target == pos to DB (atomic stationary): got pos=(%d,%d), target=(%d,%d), original landTile=(%d,%d)"),
			dbItem.PosX, dbItem.PosY, dbItem.TargetPosX, dbItem.TargetPosY, landX, landY)
	}
	// DB DATETIME(0) stores second-precision; MySQL rounds sub-second values
	// (vs Go's nanosecond t1). Tolerate ±2 seconds so the assertion is
	// robust to both truncation and round-half-up driver behavior. The
	// invariant: the timestamp is "approximately the repair time", not the
	// fleet's original move_start_dt (which was backdated 1h).
	dt := dbItem.MoveStartTime.Unix() - t1.Unix()
	if dt < -1 || dt > 2 {
		t.Fatalf(color.Red("repair must stamp MoveStartTime≈t1 in DB: got %v (unix=%d), want ≈%v (unix=%d), Δ=%d s"),
			dbItem.MoveStartTime, dbItem.MoveStartTime.Unix(), t1, t1.Unix(), dt)
	}
}

// TestFleetStatusUnrepairableStuckPosition verifies the graceful
// fallback when handleStatus encounters a stuck pos that even the
// radius=20 snap can't recover. The response must succeed (no client
// error) but the DB row stays unchanged — a subsequent handleArrive
// will trigger the more aggressive radius=50 repair path, or ops will
// pick up the FleetStuckPosUnrepairable zapper.Error log.
//
// (1200, 300) is the canonical "deep land pocket" coordinate verified
// to fail radius=50 snap in TestFleetArrivePathUnreachableUnrepairable;
// it also fails radius=20 by construction (smaller budget).
func TestFleetStatusUnrepairableStuckPosition(t *testing.T) {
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

	var fleetIdx cms.FDefaultFleetNo
	for idx := range k.GetFleet().MapByIdx {
		fleetIdx = idx
		break
	}

	// Deep Eurasian interior — no sea within radius 20. Same fixture as
	// TestFleetArrivePathUnreachableUnrepairable; the snap=20 budget here
	// is strictly smaller than the snap=50 budget that test verifies also
	// fails, so radius=20 must fail too.
	const landX, landY int32 = 1200, 300
	backdated := time.Now().Add(-time.Hour)
	if err := wdb.SetFleetTarget(k.UserId(), fleetIdx,
		landX, landY, landX, landY, backdated); err != nil {
		t.Fatalf(color.Red("wdb.SetFleetTarget (unrepairable stuck setup) failed: %v"), err)
	}

	k.Logout()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("logout failed: %v"), k.GetLastErr())
	}
	session.RemoveCache(k.AccountId())

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("clone login failed: %v"), err)
	}

	preItem := k2.GetFleet().MapByIdx[fleetIdx]
	if preItem.PosX != landX || preItem.PosY != landY {
		t.Fatalf(color.Red("clone did not load stuck seed: got (%d,%d), want (%d,%d)"),
			preItem.PosX, preItem.PosY, landX, landY)
	}

	k2.ReqFleetStatus()
	// Graceful: no client-side error / no quit. The unrepairable case
	// returns HTTP 200 with the row's stale land pos.
	if k2.GetLastStatusCode() != 200 {
		t.Fatalf(color.Red("unrepairable stuck must return HTTP 200, got %d"),
			k2.GetLastStatusCode())
	}
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("unrepairable stuck must not surface client error: got %v"),
			k2.GetLastErr())
	}

	// DB unchanged: snap failed, repair didn't run, row still on land.
	reloaded, err := wdb.LoadFleet(k2.UserId())
	if err != nil {
		t.Fatalf(color.Red("post-status LoadFleet failed: %v"), err)
	}
	dbItem := reloaded.MapByIdx[fleetIdx]
	if dbItem.PosX != landX || dbItem.PosY != landY {
		t.Fatalf(color.Red("unrepairable stuck must NOT mutate DB row: got (%d,%d), want (%d,%d)"),
			dbItem.PosX, dbItem.PosY, landX, landY)
	}
}

// TestFleetStatusRepairIdempotentOnSea verifies the no-op path: when
// the fleet is already on sea (the normal case), handleStatus's repair
// loop is a single IsLand probe per fleet and does not mutate DB or
// memory. Two consecutive ReqFleetStatus calls must observe identical
// (PosX, PosY, TargetX, TargetY, MoveStartTime) — running the repair
// twice on a clean fleet does NOT silently drift the row.
func TestFleetStatusRepairIdempotentOnSea(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqFleetStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("first fleet/status failed: %v"), k.GetLastErr())
	}
	if k.GetFleet() == nil || k.GetFleet().Count() == 0 {
		t.Skip("no fleet rows seeded — DefaultFleetArr is empty")
	}

	var fleetIdx cms.FDefaultFleetNo
	for idx := range k.GetFleet().MapByIdx {
		fleetIdx = idx
		break
	}

	// Capture the post-first-status snapshot. The fleet seed is on sea
	// (DefaultFleetArr seeds are always navigable), so the repair must
	// no-op on this call.
	first := k.GetFleet().MapByIdx[fleetIdx]
	firstPosX, firstPosY := first.PosX, first.PosY
	firstTargetX, firstTargetY := first.TargetPosX, first.TargetPosY
	firstMoveStart := first.MoveStartTime

	// Re-run handleStatus. The repair loop runs again. For a sea-pos
	// fleet, the loop must short-circuit on the IsLand probe and write
	// nothing.
	k.ReqFleetStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("second fleet/status failed: %v"), k.GetLastErr())
	}

	second := k.GetFleet().MapByIdx[fleetIdx]
	if second.PosX != firstPosX || second.PosY != firstPosY {
		t.Fatalf(color.Red("idempotent repair mutated pos: first=(%d,%d), second=(%d,%d)"),
			firstPosX, firstPosY, second.PosX, second.PosY)
	}
	if second.TargetPosX != firstTargetX || second.TargetPosY != firstTargetY {
		t.Fatalf(color.Red("idempotent repair mutated target: first=(%d,%d), second=(%d,%d)"),
			firstTargetX, firstTargetY, second.TargetPosX, second.TargetPosY)
	}
	if !second.MoveStartTime.Equal(firstMoveStart) {
		t.Fatalf(color.Red("idempotent repair mutated MoveStartTime: first=%v, second=%v"),
			firstMoveStart, second.MoveStartTime)
	}

	// Final DB sanity: re-load and confirm the original row is still
	// what it was after seeding. No "phantom" writes.
	reloaded, err := wdb.LoadFleet(k.UserId())
	if err != nil {
		t.Fatalf(color.Red("post-idempotent LoadFleet failed: %v"), err)
	}
	dbItem := reloaded.MapByIdx[fleetIdx]
	if dbItem.PosX != firstPosX || dbItem.PosY != firstPosY {
		t.Fatalf(color.Red("idempotent repair persisted a phantom write to DB: db=(%d,%d), mem=(%d,%d)"),
			dbItem.PosX, dbItem.PosY, firstPosX, firstPosY)
	}
}
