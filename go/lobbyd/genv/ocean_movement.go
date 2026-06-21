package genv

import (
	"math"
	"time"
)

// ExpectedPosition derives the path-aware current position of a fleet
// at time `now`, given the server-stored snapshot and the fleet's
// movement speed. The four edge cases mirror FleetMovementCalculator.cs
// (the client uses the same logic for instant display); keeping them in
// sync lets the server reject anti-hack arrives without diverging from
// what the client predicts the player will see.
//
// Edge cases:
//  1. Stationary fallback — PosXY == TargetXY or MoveStartTime.IsZero —
//     returns (PosX, PosY, false). Also runs a defensive snap so a stale
//     row that put a stationary fleet on land snaps onto a navigable
//     tile (matches the displayPos snap inside FleetMovementCalculator.Calculate's
//     stationary-fallback branch).
//  2. Stale land start — defensively call TrySnapToNavigable on the
//     start before pathing, so a row written by an earlier broken code
//     path doesn't make FindPath fail outright.
//  3. FindPath returns nil — unreachable goal, transcontinental budget
//     exhausted, or no snap. Returns (start, false, isArrived=false).
//     Callers MUST treat isArrived=false as "do not snap the fleet to
//     target" — otherwise an unreachable target would teleport the ship.
//  4. Path fully walked — elapsed × speed ≥ path length — returns the
//     last waypoint with isArrived=true. The arrival position is the
//     pathfinder-snapped goal, NOT raw target_pos — otherwise the row
//     would settle on land.
//
// Speed is in tiles/sec. Elapsed time clamps at 0 to defend against a
// nowFn that runs slightly behind MoveStartTime.
func ExpectedPosition(
	item *FFleetItem,
	now time.Time,
	speed float64,
	tilemap *FOceanTilemap,
) (x, y float64, isArrived bool) {
	// Stationary fallback — server reports the fleet at its target OR
	// MoveStartTime is zero (legacy row or fresh seed).
	serverAtRest := item.PosX == item.TargetPosX && item.PosY == item.TargetPosY
	if serverAtRest || item.MoveStartTime.IsZero() {
		// Defensive snap — a stale row may have left Pos on land. Snap
		// onto sea so toProtoFleet doesn't echo a land position.
		if sx, sy, ok := OceanPathfinder.TrySnapToNavigable(item.PosX, item.PosY, NavigableTileSnapToOceanSearchRadius, tilemap); ok {
			return float64(sx), float64(sy), false
		}
		return float64(item.PosX), float64(item.PosY), false
	}

	// Snapped start + cached A* result. GetOrComputePath runs FindPath
	// only on cache miss; on subsequent reads of the same leg (until a
	// write invalidates the cache) it's a no-op cache lookup. The snap
	// is recomputed each call because TrySnapToNavigable is cheap on
	// sea starts and caching it isn't worth the extra invalidation work.
	startX, startY, waypoints := item.GetOrComputePath(tilemap)

	if len(waypoints) == 0 {
		// Pathfinder couldn't route to the goal. Stay at the recorded
		// (possibly snapped) start. isArrived=false so callers MUST NOT
		// apply arrival semantics — that would let the server snap
		// PosXY to TargetXY and teleport the ship.
		return float64(startX), float64(startY), false
	}

	elapsedSec := now.Sub(item.MoveStartTime).Seconds()
	if elapsedSec < 0 {
		elapsedSec = 0
	}
	distance := elapsedSec * speed

	cursorX, cursorY := float64(startX), float64(startY)
	remaining := distance
	for _, next := range waypoints {
		legLen := wrapDistance(FVec2{X: cursorX, Y: cursorY}, FVec2{X: next.X, Y: next.Y})
		if remaining < legLen {
			t := 0.0
			if legLen > 0 {
				t = remaining / legLen
			}
			px, py := wrapLerp(cursorX, cursorY, next.X, next.Y, t)
			return px, py, false
		}
		remaining -= legLen
		cursorX, cursorY = next.X, next.Y
	}

	// Distance covers the entire path. Arrival position is the path's
	// last waypoint (the pathfinder-snapped goal), NOT raw target —
	// otherwise the ship would arrive on land.
	last := waypoints[len(waypoints)-1]
	return last.X, last.Y, true
}

// EtaArrivalUnix returns the Unix-seconds timestamp at which the fleet
// is predicted to reach its target. Returns 0 when stationary, when
// MoveStartTime is zero, or when the path is unreachable — callers
// (toProtoFleet) treat 0 as "no eta to report" so the client knows to
// skip the eta-diff fallback check.
//
// Formula: move_start.Unix() + ceil(path_length / speed). Matches the
// client's localEta calculation in FleetMovementCalculator + the eta
// arithmetic in OceanSceneManager.ApplyFleetMovement (AC #22).
func EtaArrivalUnix(
	item *FFleetItem,
	now time.Time,
	speed float64,
	tilemap *FOceanTilemap,
) int64 {
	if item.PosX == item.TargetPosX && item.PosY == item.TargetPosY {
		return 0
	}
	if item.MoveStartTime.IsZero() {
		return 0
	}
	if speed <= 0 {
		return 0
	}

	// Cached A* result — shared with ExpectedPosition / toProtoFleet on
	// the same leg, so this is a no-op cache lookup after the first
	// compute.
	startX, startY, waypoints := item.GetOrComputePath(tilemap)
	if len(waypoints) == 0 {
		return 0
	}

	// PathLength includes the start→first-waypoint leg only when the
	// start tile sits at waypoints[0]. To mirror the client's full-leg
	// quantity we prepend start before measuring.
	full := make([]FVec2, 0, len(waypoints)+1)
	full = append(full, FVec2{X: float64(startX), Y: float64(startY)})
	full = append(full, waypoints...)
	pathLen := OceanPathfinder.PathLength(full)

	return item.MoveStartTime.Unix() + int64(math.Ceil(pathLen/speed))
}

// MaybeRepairStuckPosition probes the fleet's stored PosX/Y. If the
// tile is land, attempts a TrySnapToNavigable(radius=20) to find the
// nearest navigable sea tile. The caller — typically handleStatus or
// any other read endpoint that observes the fleet — is responsible for
// writing the repaired position back to DB + memory if `repaired` is
// true. Returns (item.PosX, item.PosY, false) when the position is
// already on sea OR when the snap budget is exhausted (deep land
// pocket); in the latter case the caller should log an unrepairable
// warning so ops can investigate.
//
// This is the authoritative counterpart to the informational snap
// inside ExpectedPosition. The client side (the two TrySnapToNavigable
// calls inside FleetMovementCalculator.Calculate — the stationary
// fallback's displayPos snap, and the stale-land-start snap that runs
// before FindPath) is display-only — it has no write authority. The
// server, being authoritative, can persist the fix on first read so a
// fleet stuck in a corrupt-DB state recovers without user intervention.
//
// Radius 20 matches the client's port-click default and ExpectedPosition's
// defensive snap. The more aggressive radius=50 lives in handleArrive's
// path_unreachable_repaired branch where the failure has already been
// proven and a wider escape budget is justified.
func MaybeRepairStuckPosition(item *FFleetItem, tilemap *FOceanTilemap) (snappedX, snappedY int32, repaired bool) {
	if !tilemap.IsLand(item.PosX, item.PosY) {
		return item.PosX, item.PosY, false
	}
	sx, sy, ok := OceanPathfinder.TrySnapToNavigable(item.PosX, item.PosY, NavigableTileSnapToOceanSearchRadius, tilemap)
	if !ok {
		return item.PosX, item.PosY, false
	}
	return sx, sy, true
}

// wrapLerp interpolates between (ax, ay) and (bx, by) along the
// shorter signed Δx (cylinder world), wrapping the result back into
// [0, Columns). Mirrors FleetMovementCalculator.WrapLerp.
func wrapLerp(ax, ay, bx, by, t float64) (float64, float64) {
	cols := float64(OceanTilemapCols)
	half := cols / 2
	dx := bx - ax
	if dx > half {
		dx -= cols
	} else if dx < -half {
		dx += cols
	}
	dy := by - ay
	x := ax + dx*t
	x = math.Mod(math.Mod(x, cols)+cols, cols)
	return x, ay + dy*t
}
