package fleet

import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"math"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

// nowFn is an indirection over time.Now so tests can backdate the clock
// without mutating the row directly. Production callers leave this at
// time.Now; tests assign a stub (e.g. for handleArrive too-early checks).
// Precedent: go/common/wredis/last_known_good.go's lkgNowFn.
var nowFn = time.Now

// SetNowFn replaces the clock source. Only for tests — call RestoreNowFn in
// a defer immediately after SetNowFn.
func SetNowFn(fn func() time.Time) { nowFn = fn }

// RestoreNowFn resets the clock to the real time.Now.
func RestoreNowFn() { nowFn = time.Now }

func Route(secure *gin.RouterGroup) {
	secure.POST("/fleet/status", handleStatus)
	secure.POST("/fleet/target", handleTarget)
	secure.POST("/fleet/arrive", handleArrive)
	secure.POST("/fleet/path", handleFleetPath)
}

// handleStatus is a READ endpoint: load-from-DB → cache-in-memory → respond.
// Mirrors facility.handleStatus. Adds zapper.Info timing instrumentation
// per AC #28.5 so login-burst latency surfaces in the daily review.
func handleStatus(c *gin.Context) {
	start := time.Now()
	s := session.Default(c)

	defer func() {
		zapper.Info("FleetStatus",
			"UserId", int64(s.UserId()),
			"ElapsedMs", time.Since(start).Milliseconds())
	}()

	fleet := s.Store().Fleet
	if fleet == nil {
		loaded, err := wdb.LoadFleet(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		s.Store().Fleet = loaded
		fleet = loaded
	}

	// Defense-in-depth: any fleet whose stored PosX/Y is on land (CMS-seed
	// drift, tilemap update, legacy migration, etc.) gets snapped onto sea
	// + persisted before we respond. Mirrors the two TrySnapToNavigable
	// calls inside FleetMovementCalculator.Calculate — the stationary
	// fallback's displayPos snap and the stale-land-start snap that runs
	// before FindPath — but writes back to DB so the corruption is fixed
	// once instead of papered over every read. Idempotent: re-running on
	// a clean fleet is a single IsLand probe.
	repairStuckPositionsIfNeeded(fleet, s.UserId(), nowFn())

	out := &l2c.FFleetStatus{
		Fleets: toProtoFleets(fleet),
	}

	c.JSON(http.StatusOK, out)
}

// repairStuckPositionsIfNeeded iterates every fleet in the user's store
// and, for any whose recorded PosX/Y is on land, snaps it onto the
// nearest navigable sea tile (radius=20) and writes back to DB + memory.
// The repaired fleet becomes stationary at the snapped position
// (Pos=Target=snap, MoveStartTime=now) — same outcome as handleArrive's
// path_unreachable_repaired branch, so the user just sees "fleet sitting
// at a slightly-adjusted sea tile" and can retarget normally.
//
// When the snap budget exhausts (a fleet planted in a deep land pocket,
// pathological case indicating tilemap corruption), this logs an
// unrepairable warning and leaves the row unchanged. The eventual
// handleArrive (radius=50) is the last-resort wider escape; until then
// the client will see the stale land position and surface the divergence
// via its own defensive snap (display-only).
//
// This is the authoritative side of the client's defensive snap pattern.
// The user's intent: client engineers fixed stuck-fleet bugs the hard way
// — the server must preserve that fix, not silently regress it.
func repairStuckPositionsIfNeeded(fleet *genv.FFleet, userId cms.FUserId, now time.Time) {
	tilemap := genv.GOceanTilemap
	for _, item := range fleet.MapByIdx {
		sx, sy, repaired := genv.MaybeRepairStuckPosition(item, tilemap)
		if !repaired {
			// Already on sea (the common case) OR snap budget exhausted.
			// Distinguish the two via a final IsLand probe — we only log
			// the unrepairable case.
			if tilemap.IsLand(item.PosX, item.PosY) {
				zapper.Error("FleetStuckPosUnrepairable",
					"UserId", int64(userId),
					"FleetIdx", int(item.Idx),
					"PosX", int(item.PosX),
					"PosY", int(item.PosY))
			}
			continue
		}
		// Persist authoritative repair: snap pos becomes new (Pos == Target),
		// stationary, MoveStartTime=now. SetFleetStationary writes pos AND
		// target as one atomic UPDATE — using SetFleetArrive here would
		// leave target_pos_x/y at the original leg's target, diverging from
		// the in-memory mirror and silently re-launching the fleet on the
		// next session boundary (the C1 issue surfaced by review).
		if err := wdb.SetFleetStationary(userId, item.Idx, sx, sy, now); err != nil {
			zapper.Error("FleetStuckPosRepairWriteFailed",
				"UserId", int64(userId),
				"FleetIdx", int(item.Idx),
				"Err", err.Error())
			continue
		}
		zapper.Warn("FleetStuckPosRepaired",
			"UserId", int64(userId),
			"FleetIdx", int(item.Idx),
			"OrigPosX", int(item.PosX),
			"OrigPosY", int(item.PosY),
			"SnappedPosX", int(sx),
			"SnappedPosY", int(sy))
		// Mirror in memory only after the DB write succeeds. Invalidate
		// the cached A* result so the next reader recomputes from the
		// snap, not the prior leg.
		item.PosX = sx
		item.PosY = sy
		item.TargetPosX = sx
		item.TargetPosY = sy
		item.MoveStartTime = now
		item.InvalidatePathCache()
	}
}

// handleTarget records a new target for a fleet using the SERVER-derived
// previous-leg expected_pos as the new leg's start. The client packet
// carries only (FleetIdx, TargetPosX, TargetPosY) — no client-shipped
// position — so retarget mid-flight is rooted in the server's own
// ExpectedPosition arithmetic. Land or unreachable targets are rejected
// upfront to close the anti-hack vector that would let a client
// teleport by claiming an out-of-bounds destination.
func handleTarget(c *gin.Context) {
	packet := &c2l.FFleetTarget{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	// fleet == nil is session corruption (status was never called) —
	// CodeInvalidState is correct here (Handle.Close → client quit),
	// matching the existing semantics for fleet-not-found.
	fleet := s.Store().Fleet
	if fleet == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	item, ok := fleet.MapByIdx[packet.FleetIdx]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	tilemap := genv.GOceanTilemap
	reach := genv.GOceanReachability
	now := nowFn()

	// Validate target: must be a navigable sea tile that sits on the
	// main reachable ocean component. Either condition fails ⇒ the
	// client either clicked land or tried to push an unreachable
	// pocket; emit zapper.Warn and reject with CodeInvalidParam (the
	// schema-level guarantees, NOT the close-the-game CodeInvalidState).
	if tilemap.IsLand(packet.TargetPosX, packet.TargetPosY) {
		zapper.Warn("FleetTarget reject",
			"UserId", int64(s.UserId()),
			"FleetIdx", int(packet.FleetIdx),
			"Reason", "target_is_land",
			"TargetPosX", int(packet.TargetPosX),
			"TargetPosY", int(packet.TargetPosY))
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}
	if !reach.IsReachableMainSea(packet.TargetPosX, packet.TargetPosY) {
		zapper.Warn("FleetTarget reject",
			"UserId", int64(s.UserId()),
			"FleetIdx", int(packet.FleetIdx),
			"Reason", "target_unreachable",
			"TargetPosX", int(packet.TargetPosX),
			"TargetPosY", int(packet.TargetPosY))
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// Server-derived start for the new leg: the live leg's expected
	// position at `now` (or the existing PosXY if stationary). The
	// math.Round is required by AC #5.5 — bare truncate would accumulate
	// ~0.5 tile/retarget of inward drift.
	expectedX, expectedY, _ := genv.ExpectedPosition(item, now, item.Speed(), tilemap)
	startX := int32(math.Round(expectedX))
	startY := int32(math.Round(expectedY))

	if err := wdb.SetFleetTarget(s.UserId(), packet.FleetIdx,
		startX, startY, packet.TargetPosX, packet.TargetPosY, now); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// Mirror in memory using the same rounded values so subsequent
	// build-changes in this session don't drift from the DB row.
	// InvalidatePathCache is required: PosX/Y and TargetPosX/Y both moved,
	// so any cached A* result describes the prior leg and must be dropped
	// before toProtoFleet's WaypointCount read sees it.
	item.PosX = startX
	item.PosY = startY
	item.TargetPosX = packet.TargetPosX
	item.TargetPosY = packet.TargetPosY
	item.MoveStartTime = now
	item.InvalidatePathCache()

	rtutil.Log(c,
		zapper.Int("FleetIdx", int(packet.FleetIdx)),
		zapper.Int("StartX", int(startX)), zapper.Int("StartY", int(startY)),
		zapper.Int("TargetPosX", int(packet.TargetPosX)), zapper.Int("TargetPosY", int(packet.TargetPosY)))

	c.JSON(http.StatusOK, &l2c.FFleetTarget{Fleet: toProtoFleet(item)})
}

// handleArrive validates that the client really has had enough time to
// walk the full A* path before applying the arrival. The reject paths
// MUST use CodeArriveTooEarly / CodePathUnreachable (Handle.None — no
// client quit) and never CodeInvalidState (Handle.Close) for these
// anti-hack failures. The existing CodeInvalidState guards for
// session-corruption cases (fleet == nil) remain unchanged.
func handleArrive(c *gin.Context) {
	packet := &c2l.FFleetArrive{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	fleet := s.Store().Fleet
	if fleet == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	item, ok := fleet.MapByIdx[packet.FleetIdx]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	tilemap := genv.GOceanTilemap

	path := genv.OceanPathfinder.FindPath(item.PosX, item.PosY, item.TargetPosX, item.TargetPosY, tilemap, 20)
	if path == nil {
		// Self-repair branch: path could not resolve. Snap to the
		// nearest navigable sea tile within radius 50 (the client's
		// port-click default is 20; the server caller uses 50 because
		// the seed position is in a known-bad pocket — per AC #15.6).
		snappedX, snappedY, snapOK := genv.OceanPathfinder.TrySnapToNavigable(item.PosX, item.PosY, 50, tilemap)
		if snapOK {
			now := nowFn()
			// Capture orig pos BEFORE the memory mirror overwrites it —
			// the log line below needs the pre-repair coordinates.
			origPosX, origPosY := item.PosX, item.PosY
			// SetFleetStationary writes pos AND target as one atomic
			// UPDATE. SetFleetArrive would leave target_pos_x/y at the
			// original leg's (unreachable) target, diverging from the
			// in-memory mirror and silently re-launching the fleet on
			// the next session boundary — the C1 issue surfaced by review.
			if err := wdb.SetFleetStationary(s.UserId(), packet.FleetIdx,
				snappedX, snappedY, now); err != nil {
				rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
				return
			}
			// Memory mirror: fleet is now stationary at the repaired
			// position. Setting TargetXY to the snapped tile keeps the
			// stationary invariant (PosXY == TargetXY) intact.
			// InvalidatePathCache is required: PosX/Y, TargetPosX/Y all
			// changed, so the cached A* result (the one that just failed)
			// must be dropped before any subsequent read.
			item.PosX = snappedX
			item.PosY = snappedY
			item.TargetPosX = snappedX
			item.TargetPosY = snappedY
			item.MoveStartTime = now
			item.InvalidatePathCache()

			zapper.Warn("FleetArrive path_unreachable_repaired",
				"UserId", int64(s.UserId()),
				"FleetIdx", int(packet.FleetIdx),
				"OrigPosX", int(origPosX), "OrigPosY", int(origPosY),
				"RepairedPosX", int(snappedX), "RepairedPosY", int(snappedY))

			c.JSON(http.StatusOK, &l2c.FFleetArrive{Fleet: toProtoFleet(item)})
			return
		}

		// Snap exhausted — no sea tile within radius 50. Pathologically
		// rare (tilemap corruption signal). Reject with the recoverable
		// PathUnreachable code (Handle.None) and surface via zapper.Error.
		zapper.Error("FleetArrive path_unreachable_unrepairable",
			"UserId", int64(s.UserId()),
			"FleetIdx", int(packet.FleetIdx),
			"PosX", int(item.PosX), "PosY", int(item.PosY))
		rtutil.JsonSerr(c, serr.CodePathUnreachable)
		return
	}

	// Anti-hack arrival check: distance walked must be within tolerance
	// of the A* path length. Without this an attacker could send arrive
	// immediately after target and teleport to the destination.
	pathLen := genv.OceanPathfinder.PathLength(path)
	elapsedSec := nowFn().Sub(item.MoveStartTime).Seconds()
	if elapsedSec < 0 {
		elapsedSec = 0
	}
	speed := item.Speed()
	tol := math.Max(2.0, 0.5*speed)

	if elapsedSec*speed < pathLen-tol {
		zapper.Warn("FleetArrive arrived_too_early",
			"UserId", int64(s.UserId()),
			"FleetIdx", int(packet.FleetIdx),
			"Expected", elapsedSec*speed,
			"PathLen", pathLen,
			"Tolerance", tol)
		rtutil.JsonSerr(c, serr.CodeArriveTooEarly)
		return
	}

	now := nowFn()
	arrivedX := item.TargetPosX
	arrivedY := item.TargetPosY

	if err := wdb.SetFleetArrive(s.UserId(), packet.FleetIdx,
		arrivedX, arrivedY, now); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// PosX/Y just moved to TargetX/Y; the cached A* result was for the
	// prior leg and is now stale. Invalidate so toProtoFleet's downstream
	// WaypointCount read (and the stationary short-circuit's neighbours)
	// don't reuse the prior leg's waypoints.
	item.PosX = arrivedX
	item.PosY = arrivedY
	item.MoveStartTime = now
	item.InvalidatePathCache()

	rtutil.Log(c,
		zapper.Int("FleetIdx", int(packet.FleetIdx)),
		zapper.Int("ArrivedX", int(arrivedX)), zapper.Int("ArrivedY", int(arrivedY)))

	c.JSON(http.StatusOK, &l2c.FFleetArrive{Fleet: toProtoFleet(item)})
}

// handleFleetPath returns the server-authoritative waypoint list for a
// fleet's active leg. Client calls this when its local A* eta diverges
// from the server's eta_arrival_us or when handleArrive rejected with
// CodeArriveTooEarly — the client then re-animates along the server
// path and re-fires ReqFleetArrive once it completes. Stationary fleets
// or unreachable paths return empty PathX/PathY arrays.
func handleFleetPath(c *gin.Context) {
	packet := &c2l.FFleetPath{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	fleet := s.Store().Fleet
	if fleet == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	item, ok := fleet.MapByIdx[packet.FleetIdx]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// Stationary fleets never have a leg to enumerate. Moving fleets use
	// GetOrComputePath so this endpoint shares the same cached A* result
	// as toProtoFleet / ExpectedPosition / EtaArrivalUnix on the same leg
	// — the first call within a session pays the A* cost; subsequent ones
	// are a no-op cache lookup until a write invalidates.
	//
	// Discard the snapped start (`_, _`) because this endpoint is only
	// reachable after handleStatus has run, and handleStatus invokes
	// repairStuckPositionsIfNeeded — so item.PosX/Y is guaranteed to be
	// on a navigable tile and GetOrComputePath's start-snap is a no-op.
	// If a future write path lets an on-land Pos reach handleFleetPath,
	// the snapped start would have to be included on the wire (the
	// FleetWaypoints protocol currently carries only PathX/PathY and the
	// client walks from its own ship position to the first waypoint).
	var pathX, pathY []int32
	if item.PosX != item.TargetPosX || item.PosY != item.TargetPosY {
		_, _, path := item.GetOrComputePath(genv.GOceanTilemap)
		if len(path) > 0 {
			pathX = make([]int32, len(path))
			pathY = make([]int32, len(path))
			for i, p := range path {
				pathX[i] = int32(math.Round(p.X))
				pathY[i] = int32(math.Round(p.Y))
			}
		}
	}

	zapper.Info("FleetPath",
		"UserId", int64(s.UserId()),
		"FleetIdx", int(packet.FleetIdx),
		"PathLen", len(pathX))

	c.JSON(http.StatusOK, &l2c.FFleetPath{
		Path: co.FFleetWaypoints{
			No:    packet.FleetIdx,
			PathX: pathX,
			PathY: pathY,
		},
	})
}

func toProtoFleets(fleet *genv.FFleet) []co.FFleet {
	result := make([]co.FFleet, 0, fleet.Count())
	for _, item := range fleet.MapByIdx {
		result = append(result, toProtoFleet(item))
	}
	return result
}

// toProtoFleet serializes one fleet item for the wire. Stationary fleets
// short-circuit before any A* call (login-burst CPU spike defense per
// AC #17); moving fleets emit the leg-start position plus EtaArrivalUnix +
// WaypointCount. toProtoFleet is READ-ONLY — it never writes to the DB or
// mutates the in-memory item.
//
// PosX/PosY carry the LEG-START (the stored item.PosX/PosY), NOT the
// elapsed-interpolated "current" position. This is deliberate and is the
// contract the client's FleetMovementCalculator depends on: the client
// reconstructs the live position itself as
//   currentPos = legStart + (now - MoveStartUs) * speed   (walked along A*)
// so it MUST receive the leg-start paired with the leg-start MoveStartUs.
// Sending the interpolated current position while still sending the
// leg-start MoveStartUs is internally inconsistent — the client would apply
// the elapsed offset a second time and double-count the distance (the ship
// renders far ahead of its true position on any status snapshot consumed
// after a relogin / scene re-entry), and its A* from the current position
// yields a shorter waypoint list than this leg-origin WaypointCount, so the
// divergence check (ShouldFallback) false-fires every time. Emitting the
// leg-start keeps PosX, MoveStartUs and EtaArrivalUs all anchored to the
// same instant; the client (and the offline LocalFleetBackend, which
// already emits the leg-start) then derive an identical current position.
// EtaArrivalUnix and WaypointCount are themselves leg-origin quantities, so
// this also makes the whole wire snapshot self-consistent.
//
// The leg-start itself is seeded by handleTarget, which sets item.PosX/Y =
// round(ExpectedPosition(priorLeg)) — the PRIOR leg's interpolated current
// position becomes the NEW leg's fixed origin (committed to DB). So "emit the
// leg-start, never an interpolated value" is a property of this READ path;
// deriving a leg-start from interpolation at retarget time is correct and
// separate. The emitted item.PosX/Y is on-sea at every call site: handleStatus
// runs MaybeRepairStuckPosition before serializing, and the target/arrive
// paths set it to an already-snapped ExpectedPosition / arrival tile. Even a
// raw pre-snap value would be harmless — client and server both snap
// deterministically (TrySnapToNavigable, radius 20) before pathing.
//
// WaypointCount carries len(path) from the server's A* full leg result.
// Clients compare it against their local A* len(path) as a corridor-
// divergence signal — two paths with identical eta_arrival_us can still
// have different waypoint counts when the cardinal/diagonal step ratio
// differs (e.g., 100 cardinal steps vs 71 diagonal steps both produce
// ≈100 tiles of distance). Any mismatch triggers a client-side
// /fleet/path fetch for an authoritative override.
func toProtoFleet(f *genv.FFleetItem) co.FFleet {
	// Stationary short-circuit per AC #17. WaypointCount=0 because the
	// path is empty for a stationary fleet.
	if (f.PosX == f.TargetPosX && f.PosY == f.TargetPosY) || f.MoveStartTime.IsZero() {
		return co.FFleet{
			No:            f.Idx,
			PosX:          f.PosX,
			PosY:          f.PosY,
			TargetPosX:    f.TargetPosX,
			TargetPosY:    f.TargetPosY,
			MoveStartUs:   cms.FI64Id(0),
			EtaArrivalUs:  cms.FI64Id(0),
			Speed:         f.Speed(),
			WaypointCount: 0,
			Cargos:        toProtoFleetCargos(f.Cargo),
		}
	}

	tilemap := genv.GOceanTilemap
	now := nowFn()
	speed := f.Speed()

	etaUs := genv.EtaArrivalUnix(f, now, speed, tilemap)

	// Waypoint count for the cross-validation discrimination signal.
	// GetOrComputePath returns the same A* result EtaArrivalUnix just
	// consumed — no extra A* on this read path. A nil path (unreachable
	// goal) yields waypointCount=0, which is the same value the stationary
	// short-circuit emits; the client treats 0 as "no count to compare
	// against" so the eta-only check applies.
	_, _, path := f.GetOrComputePath(tilemap)
	waypointCount := int32(len(path))

	return co.FFleet{
		No: f.Idx,
		// Leg-start, NOT the interpolated current position — see the
		// function doc. The client derives the live position from this +
		// MoveStartUs + elapsed.
		PosX:          f.PosX,
		PosY:          f.PosY,
		TargetPosX:    f.TargetPosX,
		TargetPosY:    f.TargetPosY,
		MoveStartUs:   cms.FI64Id(f.MoveStartTime.Unix()),
		EtaArrivalUs:  cms.FI64Id(etaUs),
		Speed:         speed,
		WaypointCount: waypointCount,
		Cargos:        toProtoFleetCargos(f.Cargo),
	}
}

// toProtoFleetCargos maps genv cargo slots to their wire representation.
// An empty or nil slice returns nil (the proto field is omitted rather than
// sending an empty array, keeping packet size down for cargo-free fleets).
func toProtoFleetCargos(cargo []genv.FFleetCargo) []co.FFleetCargo {
	if len(cargo) == 0 {
		return nil
	}
	result := make([]co.FFleetCargo, len(cargo))
	for i, c := range cargo {
		result[i] = co.FFleetCargo{
			ItemNo:      c.ItemNo,
			Amount:      c.Amount,
			AverageCost: c.AverageCost,
		}
	}
	return result
}
