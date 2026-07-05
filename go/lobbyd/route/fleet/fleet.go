// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFleetBackend.cs#LocalFleetBackend — change both sides
package fleet

import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wcrew"
	"fs1/lobbyd/world/wfleet"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"math"
	"net/http"
	"slices"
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
	secure.POST("/fleet/assignCrew", handleAssignCrew)
	secure.POST("/fleet/buildShip", handleBuildShip)
	secure.POST("/fleet/getShip", handleGetShip)
}

// handleStatus is a READ endpoint: load-from-DB → cache-in-memory → respond.
// Mirrors facility.handleStatus. Adds zapper.Info timing instrumentation
// per AC #28.5 so login-burst latency surfaces in the daily review.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFleetBackend.cs#LoadAndPublishAsync — change both sides
// (the localbackend twin mirrors this handler's repairStuckPositionsIfNeeded on-load snap+persist).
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
			rtutil.JsonSerrWithError(c, serr.CodeFleetLoadFailed, err)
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

	// Ships ride the fleet status surface (no standalone /ship/status). Lazy-
	// load like the fleet store, then derive each ship's roster from the crew
	// store loaded earlier in the sweep (crew → facility → fleet). nil-guarded —
	// a never-loaded crew store yields empty rosters.
	if fleet.Ships == nil {
		loadedShips, err := wdb.LoadShips(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeFleetLoadFailed, err)
			return
		}
		fleet.Ships = loadedShips
	}
	wfleet.DeriveShipRosters(s.Store().Fleet, s.Store().Crew)

	// Shipyard rides the fleet-status surface (no standalone /shipyard/status). Lazy-
	// load like the fleet store; a user with no shipyards row gets the {level:1} default.
	if s.Store().Shipyard == nil {
		loadedSy, err := wdb.LoadShipyard(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeFleetLoadFailed, err)
			return
		}
		s.Store().Shipyard = loadedSy
	}

	out := &l2c.FFleetStatus{
		Fleets:   wfleet.ToProtoFleets(fleet, nowFn()),
		Ships:    wfleet.ToProtoShips(fleet.Ships),
		Shipyard: wfleet.ToProtoShipyard(s.Store().Shipyard),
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
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFleetBackend.cs#TargetAsync — change both sides
func handleTarget(c *gin.Context) {
	packet := &c2l.FFleetTarget{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	fleet := s.Store().Fleet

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
		rtutil.JsonSerrWithError(c, serr.CodeFleetSaveFailed, err)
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

	c.JSON(http.StatusOK, &l2c.FFleetTarget{Fleet: wfleet.ToProtoFleet(item, nowFn())})
}

// handleArrive validates that the client really has had enough time to
// walk the full A* path before applying the arrival. The reject paths
// MUST use CodeArriveTooEarly / CodePathUnreachable (Handle.None — no
// client quit) and never CodeInvalidState (Handle.Close) for these
// anti-hack failures.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFleetBackend.cs#ArriveAsync — change both sides
func handleArrive(c *gin.Context) {
	packet := &c2l.FFleetArrive{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	fleet := s.Store().Fleet

	item, ok := fleet.MapByIdx[packet.FleetIdx]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	tilemap := genv.GOceanTilemap

	path := genv.OceanPathfinder.FindPath(item.PosX, item.PosY, item.TargetPosX, item.TargetPosY, tilemap, genv.NavigableTileSnapToOceanSearchRadius)
	if path == nil {
		// Self-repair branch: path could not resolve. Snap to the nearest
		// navigable sea tile using the WIDER repair radius (normal pathfinding
		// uses NavigableTileSnapToOceanSearchRadius; the repair caller uses the
		// wider one because the seed position is in a known-bad pocket — per AC #15.6).
		snappedX, snappedY, snapOK := genv.OceanPathfinder.TrySnapToNavigable(item.PosX, item.PosY, genv.NavigableTileSnapSearchRadiusForRepair, tilemap)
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
				rtutil.JsonSerrWithError(c, serr.CodeFleetSaveFailed, err)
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

			c.JSON(http.StatusOK, &l2c.FFleetArrive{Fleet: wfleet.ToProtoFleet(item, nowFn())})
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

	// MQ3/7 fast-travel: those tutorial legs sail at the client's faster
	// MainQuestNos.FastTravelFleetSpeed (3) while the server keeps Speed at the normal
	// OceanFleetSpeed (1) for eta purposes. The fleet therefore arrives sooner than
	// `elapsed*speed >= pathLen - tol` would allow, so the too-early gate must be SKIPPED for
	// these quests — otherwise the legitimate faster arrival is rejected as CodeArriveTooEarly.
	// Only THIS time check is skipped: the position/distance + path-resolution + self-repair
	// checks above (the actual anti-teleport guards) still apply, so a fast-travel arrival is
	// still bounded to a reachable position. The localbackend LocalFleetBackend mirrors this skip.
	//
	// MainQuest / Row can be nil for a lazy (rowless) user — read the active quest No
	// defensively; a nil row yields 0, which IsFastTravelQuest treats as non-fast-travel.
	var mainQuestNo cms.FMainQuestNo
	if track := s.Store().Track; track != nil && track.MainQuest != nil && track.MainQuest.Row != nil {
		mainQuestNo = track.MainQuest.Row.No
	}
	if !wtrack.IsFastTravelQuest(mainQuestNo) {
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
	}

	now := nowFn()
	arrivedX := item.TargetPosX
	arrivedY := item.TargetPosY

	if err := wdb.SetFleetArrive(s.UserId(), packet.FleetIdx,
		arrivedX, arrivedY, now); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFleetSaveFailed, err)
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

	c.JSON(http.StatusOK, &l2c.FFleetArrive{Fleet: wfleet.ToProtoFleet(item, nowFn())})
}

// handleFleetPath returns the server-authoritative waypoint list for a
// fleet's active leg. Client calls this when its local A* eta diverges
// from the server's eta_arrival_unix_sec or when handleArrive rejected with
// CodeArriveTooEarly — the client then re-animates along the server
// path and re-fires ReqFleetArrive once it completes. Stationary fleets
// or unreachable paths return empty PathX/PathY arrays.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFleetBackend.cs#PathAsync — change both sides
func handleFleetPath(c *gin.Context) {
	packet := &c2l.FFleetPath{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	fleet := s.Store().Fleet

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

// handleAssignCrew implements POST /fleet/assignCrew {ship_id, crew_nos[]}.
//
// crew_nos is the ship's NEW FULL ROSTER, order preserved: crew_nos[i] is
// written with ship_cabin_idx = i+1 (cabins are 1-BASED; cabin 1 = the
// captain's cabin). Declarative last-write-wins: roster members absent from
// the list reset to (0,0); crews currently on ANOTHER ship are pulled off it
// automatically (CrewAssignType partition — a ship crew can only ever sit on
// ships); an empty array clears the whole roster.
//
// All row UPDATEs commit in ONE batch (wdb.SaveCrewAssignments) — a
// cross-ship move touches several rows that must never half-commit.
//
// Response carries every affected ship (target + ships that lost crews) and
// every crew whose assignment changed.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFleetBackend.cs#AssignCrewAsync — change both sides
func handleAssignCrew(c *gin.Context) {
	packet := &c2l.FFleetAssignCrew{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// Duplicate crew_no in the roster is a malformed request.
	seen := make(map[cms.FCrewNo]struct{}, len(packet.CrewNos))
	for _, no := range packet.CrewNos {
		if _, dup := seen[no]; dup {
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return
		}
		seen[no] = struct{}{}
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	// Ships live under the fleet domain (store.Fleet.Ships), so lazy-load the
	// ships — assignCrew works without a prior /fleet/status call.
	fleet := s.Store().Fleet
	if fleet.Ships == nil {
		loadedShips, err := wdb.LoadShips(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeFleetLoadFailed, err)
			return
		}
		fleet.Ships = loadedShips
	}
	// The crew store is loaded and every ship's derived roster is current
	// (filled at crew/status, gated here by ValidateStoreComplete). The
	// change-set below diffs against the target's CURRENT roster — no
	// pre-write force-load needed; the POST-write rebuild below refreshes
	// the derived view for the response.
	crew := s.Store().Crew
	ship := fleet.Ships

	target, ok := ship.MapById[packet.ShipId]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	shipRow, ok := cms.Ship[target.No]
	if !ok || len(packet.CrewNos) > int(shipRow.MaxAssignableCrew) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// Validate every roster member BEFORE building any change (all-or-nothing).
	for _, no := range packet.CrewNos {
		if _, ok := crew.Map[no]; !ok {
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return
		}
		crewRow, ok := cms.Crew[no]
		if !ok || crewRow.CrewAssignType != cms.CrewAssignTypeShip {
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return
		}
	}

	var changes []wdb.FCrewAssignChange
	affectedShips := []*genv.FShipItem{target}
	var affectedCrews []*genv.FCrewItem

	// Old roster members absent from the new list → fully unassigned (0,0).
	for _, oldNo := range target.AssignedCrewNos {
		if _, kept := seen[oldNo]; kept {
			continue
		}
		changes = append(changes, wdb.FCrewAssignChange{No: oldNo})
		if item, ok := crew.Map[oldNo]; ok {
			affectedCrews = append(affectedCrews, item)
		}
	}

	// New roster: crew_nos[i] → cabin i+1 (1-BASED; [0] = captain). Crews
	// arriving from another ship pull that ship into the affected set so its
	// shrunken roster is re-emitted.
	for i, no := range packet.CrewNos {
		item := crew.Map[no]
		if oldShipId := cms.FShipId(item.AssignedId); oldShipId != 0 && oldShipId != target.Id {
			if otherShip, ok := ship.MapById[oldShipId]; ok &&
				!slices.Contains(affectedShips, otherShip) {
				affectedShips = append(affectedShips, otherShip)
			}
		}
		changes = append(changes, wdb.FCrewAssignChange{
			No:           no,
			AssignedId:   cms.FUi64Id(target.Id),
			ShipCabinIdx: int8(i + 1),
		})
		affectedCrews = append(affectedCrews, item)
	}

	if err := wdb.SaveCrewAssignments(s.UserId(), changes); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeCrewSaveFailed, err)
		return
	}

	// Memory mirror + re-derive every ship roster from the mutated crew store
	// (already loaded — pure in-memory derive) for the response.
	for _, ch := range changes {
		if item, ok := crew.Map[ch.No]; ok {
			item.AssignedId = ch.AssignedId
			item.ShipCabinIdx = ch.ShipCabinIdx
		}
	}
	wfleet.DeriveShipRosters(s.Store().Fleet, s.Store().Crew)

	out := &l2c.FFleetAssignCrew{
		Ships: make([]co.FShip, 0, len(affectedShips)),
		Crews: make([]co.FCrew, 0, len(affectedCrews)),
	}
	for _, item := range affectedShips {
		out.Ships = append(out.Ships, wfleet.ToProtoShip(item))
	}
	for _, item := range affectedCrews {
		out.Crews = append(out.Crews, wcrew.ToProtoCrew(item))
	}

	c.JSON(http.StatusOK, out)
}
