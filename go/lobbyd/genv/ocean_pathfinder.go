package genv

import (
	"math"
	"sync"
)

// FVec2 is the world-tile coordinate pair used by ocean pathfinding.
// Float fields mirror the client's Vector2 so PathLength's wrap-aware
// Δx arithmetic and ExpectedPosition's interpolation stay in float space.
type FVec2 struct {
	X float64
	Y float64
}

// pathfinderBuffers holds the per-call A* scratch space. We allocate one
// shared buffer per process and gate it with a Mutex — handlers run on
// gin's per-request goroutines, so two pathfinding calls could collide
// without serialization. The buffer matches OceanPathfinder.cs static
// reusables (preallocated capacity, cleared on entry) so an Asia/Seoul
// login burst pays zero GC for repeated FindPath calls.
//
// The lock is per-process and short (a single FindPath call). If we ever
// see contention we can swap in a sync.Pool, but a single A* in flight
// is the common case and the lock keeps the buffer contract identical
// to the C# main-thread-only model.
type pathfinderBuffers struct {
	mu sync.Mutex

	open     pathHeap
	gScore   map[int]float64
	cameFrom map[int]int
	closed   map[int]struct{}
	path     []FVec2

	snapHeap    pathHeap
	snapVisited map[int]struct{}
}

var gPathfinderBuffers = &pathfinderBuffers{
	open:        newPathHeap(8192),
	gScore:      make(map[int]float64, 8192),
	cameFrom:    make(map[int]int, 8192),
	closed:      make(map[int]struct{}, 8192),
	path:        make([]FVec2, 0, 256),
	snapHeap:    newPathHeap(256),
	snapVisited: make(map[int]struct{}, 1024),
}

// 8-direction neighbour offsets matching OceanPathfinder.cs (Dx/Dy).
// MoveCost mirrors the C# table: cardinals = 1, diagonals = sqrt(2)
// approximated as 1.414 (keep parity with the client to avoid heuristic
// drift on tied paths).
var (
	pathDx       = [8]int{0, 1, 1, 1, 0, -1, -1, -1}
	pathDy       = [8]int{-1, -1, 0, 1, 1, 1, 0, -1}
	pathMoveCost = [8]float64{1.0, 1.414, 1.0, 1.414, 1.0, 1.414, 1.0, 1.414}
)

// pathExpansionBudgets matches OceanPathfinder.ExpansionBudgets — short
// coastal routes resolve in <1M expansions, transcontinental routes
// need 1-2M, the geometric 2M→4M→8M cascade caps total work at ~14M in
// the unreachable case while the common case pays the same as one 2M
// call (each retry restarts A* with cleared buffers).
var pathExpansionBudgets = [3]int{2_000_000, 4_000_000, 8_000_000}

// Snap-to-navigable search radii (tiles). When a coordinate lands on a
// non-navigable (land) tile, the snap searches this many tiles outward for the
// nearest navigable ocean tile. Mirrored in the client OceanConstants.cs.
const (
	// NavigableTileSnapToOceanSearchRadius is the standard radius for goal /
	// endpoint snapping during normal pathfinding (FindPath default + the routine
	// pre-snaps). One value suffices for every port now that OceanReachability
	// collapses the world into a single navigable component.
	NavigableTileSnapToOceanSearchRadius = 20

	// NavigableTileSnapSearchRadiusForRepair is the WIDER radius used only when the
	// normal snap fails and a fleet's position must be recovered (the arrive
	// self-repair path) — a known-bad pocket needs a larger escape budget.
	NavigableTileSnapSearchRadiusForRepair = 50
)

// OceanPathfinder is the package-level facade matching the C# static
// class shape — methods are package-level functions that look like
// OceanPathfinder.FindPath etc. when called as genv.OceanPathfinder.X.
var OceanPathfinder oceanPathfinder

type oceanPathfinder struct{}

// FindPath runs progressive-budget A* on the cleaned ocean tilemap.
// startX/Y and goalX/Y are world-tile coordinates (X wraps). snapRadius
// caps the snap-to-navigable search when the goal lands on land (normally
// NavigableTileSnapToOceanSearchRadius; the wider repair radius for the arrive
// self-repair). Returns nil when no budget
// finds a route — callers MUST treat nil as "do not arrive" rather than
// "completed empty path". An empty (zero-length, non-nil) slice means
// start == goal.
func (oceanPathfinder) FindPath(
	startX, startY, goalX, goalY int32,
	tilemap *FOceanTilemap,
	snapRadius int,
) []FVec2 {
	for _, budget := range pathExpansionBudgets {
		if result := findPathAttempt(startX, startY, goalX, goalY, tilemap, budget, snapRadius); result != nil {
			return result
		}
	}
	// All budgets exhausted. With OceanReachability collapsing the world
	// to a single sea component this should only fire when one endpoint
	// is on land and the caller forgot to snap — in production we surface
	// it via the handler's zapper.Warn so QA catches reachability drift.
	return nil
}

// PathLength returns the wrap-aware Euclidean sum of leg distances. The
// world is a cylinder in X, so each leg's Δx is the shorter signed
// offset (matches OceanCoordConverter.GetWrapAround on the client). An
// empty path yields 0 — the start == goal case.
func (oceanPathfinder) PathLength(path []FVec2) float64 {
	if len(path) < 2 {
		return 0
	}
	total := 0.0
	for i := 1; i < len(path); i++ {
		total += wrapDistance(path[i-1], path[i])
	}
	return total
}

// TrySnapToNavigable returns the nearest navigable sea tile to (x, y)
// within the given radius. Callers pass radius explicitly: the client
// equivalent OceanPathfinder.TrySnapToNavigable defaults to 20 for
// port-click snap, but the server's handleArrive self-repair caller
// passes 50 because the repair seed lives in a known-bad pocket and
// needs a larger search budget (see AC #15.6).
func (oceanPathfinder) TrySnapToNavigable(
	x, y int32,
	radius int,
	tilemap *FOceanTilemap,
) (snappedX, snappedY int32, ok bool) {
	cx, cy := wrapTileX(int(x)), clampTileY(int(y))
	sx, sy, found := findNearestNavigable(tilemap, cx, cy, radius)
	if !found {
		return x, y, false
	}
	return int32(sx), int32(sy), true
}

// findPathAttempt is the inner A* loop. Public so the unit tests can
// verify the retry cascade really narrows on budget exhaustion (matches
// OceanPathfinder.FindPathAttempt). Production callers MUST go through
// FindPath to get the {2M, 4M, 8M} cascade.
func findPathAttempt(
	startX, startY, goalX, goalY int32,
	tilemap *FOceanTilemap,
	maxExpansions int,
	snapRadius int,
) []FVec2 {
	const cols = OceanTilemapCols

	sx := wrapTileX(roundInt(float64(startX)))
	sy := clampTileY(roundInt(float64(startY)))
	gx := wrapTileX(roundInt(float64(goalX)))
	gy := clampTileY(roundInt(float64(goalY)))

	// Goal on land: snap to the nearest navigable sea tile within
	// snapRadius. Keeps a clicked port-centre or coast tile from
	// failing pathfinding outright (mirrors the C# branch).
	if !isNavigableTile(tilemap, gx, gy) {
		sgx, sgy, ok := findNearestNavigable(tilemap, gx, gy, snapRadius)
		if !ok {
			return nil
		}
		gx, gy = sgx, sgy
	}

	startIdx := sy*cols + sx
	goalIdx := gy*cols + gx

	if startIdx == goalIdx {
		return []FVec2{}
	}

	b := gPathfinderBuffers
	b.mu.Lock()
	defer b.mu.Unlock()

	b.open.clear()
	clear(b.gScore)
	clear(b.cameFrom)
	clear(b.closed)

	b.gScore[startIdx] = 0
	b.open.push(heuristic(sx, sy, gx, gy), startIdx)

	expansions := 0
	for b.open.len() > 0 && expansions < maxExpansions {
		_, current := b.open.pop()

		if current == goalIdx {
			// Raw 1-tile-step path. Line-of-sight smoothing would
			// walk a different tile set than ShipController's
			// 8-direction stair-step traversal and produce stuck-
			// on-coast cases, so smoothing is intentionally absent.
			b.path = reconstructPath(b.cameFrom, current, b.path[:0])
			result := make([]FVec2, len(b.path))
			copy(result, b.path)
			return result
		}

		if _, alreadyClosed := b.closed[current]; alreadyClosed {
			continue
		}
		b.closed[current] = struct{}{}
		expansions++

		cx := current % cols
		cy := current / cols
		currentG := b.gScore[current]

		for d := 0; d < 8; d++ {
			nx := wrapTileX(cx + pathDx[d])
			ny := cy + pathDy[d]
			if ny < 0 || ny >= OceanTilemapRows {
				continue
			}

			nIdx := ny*cols + nx

			if !isNavigableTile(tilemap, nx, ny) {
				continue
			}

			// Lenient corner-cut: reject diagonals only when BOTH
			// adjacent cardinals are land (a true 1-tile corner
			// clip through which a continuous ship path cannot pass).
			if pathDx[d] != 0 && pathDy[d] != 0 {
				if tilemap.IsLand(int32(wrapTileX(cx+pathDx[d])), int32(cy)) &&
					tilemap.IsLand(int32(cx), int32(cy+pathDy[d])) {
					continue
				}
			}
			if _, closedHit := b.closed[nIdx]; closedHit {
				continue
			}

			tentativeG := currentG + pathMoveCost[d]
			existing, seen := b.gScore[nIdx]
			if !seen || tentativeG < existing {
				b.gScore[nIdx] = tentativeG
				b.cameFrom[nIdx] = current
				b.open.push(tentativeG+heuristic(nx, ny, gx, gy), nIdx)
			}
		}
	}

	return nil
}

// findNearestNavigable runs the same priority-queue BFS as
// OceanPathfinder.FindNearestNavigable — ordered by squared Euclidean
// distance from the seed so that ties at equal Chebyshev BFS distance
// break by true proximity (a directly-west tile beats a diagonal-SW one).
// Budget = radius² × 4 mirrors the C# constant.
func findNearestNavigable(
	tilemap *FOceanTilemap, cx, cy int, maxRadius int,
) (int, int, bool) {
	const cols = OceanTilemapCols
	const rows = OceanTilemapRows

	b := gPathfinderBuffers
	// Reuses the snap-specific buffer pair. findNearestNavigable can be
	// called both stand-alone (TrySnapToNavigable) and from inside
	// findPathAttempt under the same lock — the snap heap is separate
	// from the A* open list, so the two never collide.
	// We still hold the pathfinder lock for the duration so concurrent
	// FindPath callers serialize. TrySnapToNavigable takes the lock
	// itself before calling this helper.
	b.snapHeap.clear()
	clear(b.snapVisited)
	budget := maxRadius * maxRadius * 4
	halfCols := cols / 2

	seedIdx := cy*cols + cx
	b.snapHeap.push(0, seedIdx)
	b.snapVisited[seedIdx] = struct{}{}

	for b.snapHeap.len() > 0 {
		_, current := b.snapHeap.pop()
		x := current % cols
		y := current / cols

		if isNavigableTile(tilemap, x, y) {
			return x, y, true
		}
		if len(b.snapVisited) >= budget {
			break
		}

		for d := 0; d < 8; d++ {
			nx := wrapTileX(x + pathDx[d])
			ny := y + pathDy[d]
			if ny < 0 || ny >= rows {
				continue
			}
			nIdx := ny*cols + nx
			if _, seen := b.snapVisited[nIdx]; seen {
				continue
			}
			b.snapVisited[nIdx] = struct{}{}

			ddx := nx - cx
			if ddx < 0 {
				ddx = -ddx
			}
			if ddx > halfCols {
				ddx = cols - ddx
			}
			ddy := ny - cy
			b.snapHeap.push(float64(ddx*ddx+ddy*ddy), nIdx)
		}
	}
	return 0, 0, false
}

// isNavigableTile mirrors OceanPathfinder.IsNavigable: a single-tile sea
// check (not IsLand). The ship's logical footprint is one tile, so this
// matches OceanCollision.IsBlocked exactly. Out-of-bounds Y reads as
// land (tilemap.IsLand already enforces this).
func isNavigableTile(tilemap *FOceanTilemap, x, y int) bool {
	if y < 0 || y >= OceanTilemapRows {
		return false
	}
	return !tilemap.IsLand(int32(x), int32(y))
}

// heuristic is the wrap-aware Euclidean distance used by A* and matches
// OceanPathfinder.Heuristic — Δx is the shorter signed offset on the
// X-cylinder, Δy is the absolute difference.
func heuristic(x1, y1, x2, y2 int) float64 {
	dx := x2 - x1
	if dx < 0 {
		dx = -dx
	}
	if dx > OceanTilemapCols/2 {
		dx = OceanTilemapCols - dx
	}
	dy := y2 - y1
	if dy < 0 {
		dy = -dy
	}
	return math.Sqrt(float64(dx*dx + dy*dy))
}

// wrapDistance mirrors FleetMovementCalculator.WrapDistance — wrap-aware
// Euclidean distance between two world-tile points. PathLength sums
// these per-leg distances. Float input matches FVec2.
func wrapDistance(a, b FVec2) float64 {
	dx := b.X - a.X
	cols := float64(OceanTilemapCols)
	half := cols / 2
	if dx > half {
		dx -= cols
	} else if dx < -half {
		dx += cols
	}
	dy := b.Y - a.Y
	return math.Sqrt(dx*dx + dy*dy)
}

// reconstructPath walks cameFrom from goal back to start, appending tile
// centres to dest (which is pre-cleared via dest[:0]). The path is
// reversed in place so callers see start→goal order.
func reconstructPath(cameFrom map[int]int, goalIdx int, dest []FVec2) []FVec2 {
	const cols = OceanTilemapCols
	cur := goalIdx
	for {
		prev, ok := cameFrom[cur]
		if !ok {
			break
		}
		dest = append(dest, FVec2{
			X: float64(cur % cols),
			Y: float64(cur / cols),
		})
		cur = prev
	}
	// In-place reverse so callers iterate start→goal.
	for i, j := 0, len(dest)-1; i < j; i, j = i+1, j-1 {
		dest[i], dest[j] = dest[j], dest[i]
	}
	return dest
}

func wrapTileX(x int) int {
	x %= OceanTilemapCols
	if x < 0 {
		x += OceanTilemapCols
	}
	return x
}

func clampTileY(y int) int {
	if y < 0 {
		return 0
	}
	if y >= OceanTilemapRows {
		return OceanTilemapRows - 1
	}
	return y
}

// roundInt is math.Round + int cast. Used at A* entry to bucket float
// coordinates onto integer tiles the same way Mathf.RoundToInt does on
// the client. The float-to-int32 rounding invariant (#5.5) lives at the
// caller for wire/DB writes — A* itself only needs an integer tile index.
func roundInt(v float64) int {
	return int(math.Round(v))
}

// pathHeap is a binary min-heap on (priority, tile-index) entries. We
// implement it inline rather than via container/heap to keep the entry
// type a fixed-size struct (matches the C# MinHeap shape).
type pathHeapEntry struct {
	f   float64
	idx int
}

type pathHeap struct {
	data []pathHeapEntry
}

func newPathHeap(capacity int) pathHeap {
	return pathHeap{data: make([]pathHeapEntry, 0, capacity)}
}

func (h *pathHeap) len() int {
	return len(h.data)
}

func (h *pathHeap) clear() {
	h.data = h.data[:0]
}

func (h *pathHeap) push(f float64, idx int) {
	h.data = append(h.data, pathHeapEntry{f: f, idx: idx})
	h.siftUp(len(h.data) - 1)
}

func (h *pathHeap) pop() (float64, int) {
	top := h.data[0]
	last := len(h.data) - 1
	h.data[0] = h.data[last]
	h.data = h.data[:last]
	if len(h.data) > 0 {
		h.siftDown(0)
	}
	return top.f, top.idx
}

func (h *pathHeap) siftUp(i int) {
	for i > 0 {
		parent := (i - 1) >> 1
		if h.data[i].f < h.data[parent].f {
			h.data[i], h.data[parent] = h.data[parent], h.data[i]
			i = parent
		} else {
			break
		}
	}
}

func (h *pathHeap) siftDown(i int) {
	n := len(h.data)
	for {
		smallest := i
		l := (i << 1) + 1
		r := l + 1
		if l < n && h.data[l].f < h.data[smallest].f {
			smallest = l
		}
		if r < n && h.data[r].f < h.data[smallest].f {
			smallest = r
		}
		if smallest == i {
			break
		}
		h.data[i], h.data[smallest] = h.data[smallest], h.data[i]
		i = smallest
	}
}
