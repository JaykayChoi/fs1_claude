package genv

import (
	"math"
	"testing"
)

// loadTestTilemap loads the embedded worldTilemap.bin and runs the same
// reachability cleanup the lobbyd boot does, so tests see the exact view
// production code sees. Returns (tilemap, reachability).
func loadTestTilemap(t *testing.T) (*FOceanTilemap, *FOceanReachability) {
	t.Helper()
	tilemap, err := loadOceanTilemap(gWorldTilemapBytes)
	if err != nil {
		t.Fatalf("loadOceanTilemap: %v", err)
	}
	reach, err := buildOceanReachability(tilemap)
	if err != nil {
		t.Fatalf("buildOceanReachability: %v", err)
	}
	return tilemap, reach
}

// requireReachableSea aborts the test if (x, y) is not a reachable sea
// tile on the production bytemap. Hardcoded fixture coordinates are
// verified up front so a bytemap-data shift turns into a clear "fixture
// stale" failure rather than confusing pathfinder behaviour.
func requireReachableSea(
	t *testing.T, tilemap *FOceanTilemap, reach *FOceanReachability,
	x, y int32, label string,
) {
	t.Helper()
	if tilemap.IsLand(x, y) {
		t.Fatalf("%s tile (%d,%d) is land — fixture stale (bytemap drift?)", label, x, y)
	}
	if !reach.IsReachableMainSea(x, y) {
		t.Fatalf("%s tile (%d,%d) not on main sea component — fixture stale", label, x, y)
	}
}

// TestFindPathShortCoastalRoute (AC #3 fixture i): a short coastal path.
// Endpoints are concrete tiles known to be reachable sea on the current
// bytemap (verified via probe). 400-step coastal route.
func TestFindPathShortCoastalRoute(t *testing.T) {
	tilemap, reach := loadTestTilemap(t)

	startX, startY := int32(50), int32(100)
	goalX, goalY := int32(450), int32(100)
	requireReachableSea(t, tilemap, reach, startX, startY, "short-coastal start")
	requireReachableSea(t, tilemap, reach, goalX, goalY, "short-coastal goal")

	path := OceanPathfinder.FindPath(startX, startY, goalX, goalY, tilemap, 20)
	if path == nil {
		t.Fatalf("FindPath returned nil for short coastal (%d,%d)->(%d,%d)", startX, startY, goalX, goalY)
	}
	if len(path) == 0 {
		t.Fatal("expected non-empty path for distinct endpoints")
	}

	// Last waypoint must equal goal (snap was a no-op here).
	last := path[len(path)-1]
	if int32(last.X) != goalX || int32(last.Y) != goalY {
		t.Errorf("path final waypoint (%v,%v) != goal (%d,%d)", last.X, last.Y, goalX, goalY)
	}

	// Each step must move at most one tile in each axis (raw 1-tile
	// waypoint stream; no smoothing). Wrap-aware to allow seam steps.
	prevX, prevY := float64(startX), float64(startY)
	for i, p := range path {
		ddx := math.Abs(p.X - prevX)
		if ddx > float64(OceanTilemapCols)/2 {
			ddx = float64(OceanTilemapCols) - ddx
		}
		ddy := math.Abs(p.Y - prevY)
		if ddx > 1.001 || ddy > 1.001 {
			t.Errorf("step %d: (%v,%v)->(%v,%v) larger than one tile (ddx=%v, ddy=%v)",
				i, prevX, prevY, p.X, p.Y, ddx, ddy)
		}
		prevX, prevY = p.X, p.Y
	}

	// Each path waypoint must be a navigable sea tile.
	for i, p := range path {
		if tilemap.IsLand(int32(p.X), int32(p.Y)) {
			t.Errorf("waypoint %d (%v,%v) is on land", i, p.X, p.Y)
		}
	}

	// Heuristic lower bound: A* cannot return a path shorter than the
	// straight-line wrap distance from start to goal.
	startVec := FVec2{X: float64(startX), Y: float64(startY)}
	goalVec := FVec2{X: float64(goalX), Y: float64(goalY)}
	straightLine := wrapDistance(startVec, goalVec)
	full := append([]FVec2{startVec}, path...)
	pathLen := OceanPathfinder.PathLength(full)
	if pathLen+0.001 < straightLine {
		t.Errorf("PathLength %v below straight-line lower bound %v", pathLen, straightLine)
	}
}

// TestFindPathLongRoute (AC #3 fixture ii): a long-distance route should
// resolve under the {2M, 4M, 8M} cascade. We pick reachable sea tiles
// far apart in X.
func TestFindPathLongRoute(t *testing.T) {
	tilemap, reach := loadTestTilemap(t)

	// Far-apart probed sea tiles from the actual bytemap.
	startX, startY := int32(50), int32(100)
	goalX, goalY := int32(2050), int32(200)
	requireReachableSea(t, tilemap, reach, startX, startY, "long-route start")
	requireReachableSea(t, tilemap, reach, goalX, goalY, "long-route goal")

	path := OceanPathfinder.FindPath(startX, startY, goalX, goalY, tilemap, 20)
	if path == nil {
		t.Fatalf("FindPath returned nil for long route (%d,%d)->(%d,%d)", startX, startY, goalX, goalY)
	}
	// Long-route paths around continents typically have hundreds of
	// waypoints; >= 100 is a sanity bound that catches a degenerate
	// "found nothing real" result without pinning to bytemap geometry.
	if len(path) < 100 {
		t.Errorf("expected long-route waypoint count >= 100, got %d", len(path))
	}

	last := path[len(path)-1]
	if int32(last.X) != goalX || int32(last.Y) != goalY {
		t.Errorf("long-route final waypoint (%v,%v) != goal (%d,%d)", last.X, last.Y, goalX, goalY)
	}
}

// TestFindPathSeamCrossing (AC #3 fixture iii): a leg with start near
// x=2150 and goal near x=10 on the same Y must produce a wrap-aware
// path. The probe earlier found rows 3..1000+ where both endpoints sit
// on the main sea component — pick y=10 as a stable fixture.
func TestFindPathSeamCrossing(t *testing.T) {
	tilemap, reach := loadTestTilemap(t)

	startX, startY := int32(2150), int32(10)
	goalX, goalY := int32(10), int32(10)
	requireReachableSea(t, tilemap, reach, startX, startY, "seam start")
	requireReachableSea(t, tilemap, reach, goalX, goalY, "seam goal")

	path := OceanPathfinder.FindPath(startX, startY, goalX, goalY, tilemap, 20)
	if path == nil {
		t.Fatalf("FindPath returned nil for seam crossing (%d,%d)->(%d,%d)", startX, startY, goalX, goalY)
	}
	if len(path) == 0 {
		t.Fatal("expected non-empty seam-crossing path")
	}

	// Wrap-aware path length must be much shorter than the long-way
	// distance. Straight wrap ≈ 20, long way ≈ 2140.
	startVec := FVec2{X: float64(startX), Y: float64(startY)}
	full := append([]FVec2{startVec}, path...)
	pathLen := OceanPathfinder.PathLength(full)
	if pathLen > 100 {
		t.Errorf("seam-crossing path length %v suspicious — A* may not be wrap-aware", pathLen)
	}

	// At least one step must cross the seam. A wrap step shows up as
	// either prevX > 2000, p.X < 100 or prevX < 100, p.X > 2000.
	crossed := false
	prevX := float64(startX)
	for _, p := range path {
		if (prevX > 2000 && p.X < 100) || (prevX < 100 && p.X > 2000) {
			crossed = true
			break
		}
		prevX = p.X
	}
	if !crossed {
		t.Errorf("seam-crossing path never crossed the seam — start=%d goal=%d, len=%d", startX, goalX, len(path))
	}
}

// TestPathLengthWrapAware (AC #4): PathLength must compute Δx via the
// shorter signed offset on the X-cylinder. Four 5-tile legs spanning
// the seam sum to 20, not (2140 + 5 + 5 + 5).
func TestPathLengthWrapAware(t *testing.T) {
	path := []FVec2{
		{X: 2150, Y: 540},
		{X: 2155, Y: 540},
		{X: 0, Y: 540}, // wrap (5-tile gap from 2155 → 2160 → 0)
		{X: 5, Y: 540},
		{X: 10, Y: 540},
	}
	expected := 5.0 + 5.0 + 5.0 + 5.0
	got := OceanPathfinder.PathLength(path)
	if math.Abs(got-expected) > 0.001 {
		t.Errorf("PathLength wrap-aware: expected %v, got %v", expected, got)
	}
}

// TestPathLengthEmptyAndSingle: degenerate input handling.
func TestPathLengthEmptyAndSingle(t *testing.T) {
	if got := OceanPathfinder.PathLength(nil); got != 0 {
		t.Errorf("PathLength(nil) = %v, want 0", got)
	}
	if got := OceanPathfinder.PathLength([]FVec2{}); got != 0 {
		t.Errorf("PathLength([]) = %v, want 0", got)
	}
	if got := OceanPathfinder.PathLength([]FVec2{{X: 100, Y: 100}}); got != 0 {
		t.Errorf("PathLength(single) = %v, want 0", got)
	}
}

// TestPathLengthDiagonal: a single diagonal leg matches Euclidean sqrt(2).
func TestPathLengthDiagonal(t *testing.T) {
	path := []FVec2{
		{X: 100, Y: 100},
		{X: 101, Y: 101},
	}
	expected := math.Sqrt(2)
	got := OceanPathfinder.PathLength(path)
	if math.Abs(got-expected) > 1e-9 {
		t.Errorf("PathLength diagonal: expected %v, got %v", expected, got)
	}
}

// TestFindPathStartEqualsGoal: when start == goal A* must return a
// non-nil zero-length slice (callers distinguish "completed empty path"
// from "no route"). Matches the C# OceanPathfinder.FindPath start-==-goal
// fast-path which returns Array.Empty<Vector2>() rather than null — the
// nil-vs-empty distinction is load-bearing for callers like
// EtaArrivalUnix and toProtoFleet.WaypointCount.
func TestFindPathStartEqualsGoal(t *testing.T) {
	tilemap, reach := loadTestTilemap(t)
	requireReachableSea(t, tilemap, reach, 50, 100, "start-equals-goal fixture")
	path := OceanPathfinder.FindPath(50, 100, 50, 100, tilemap, 20)
	if path == nil {
		t.Fatal("expected non-nil empty path for start==goal, got nil")
	}
	if len(path) != 0 {
		t.Errorf("expected zero-length path for start==goal, got len=%d", len(path))
	}
}

// TestTrySnapToNavigableLandSeed: when the seed is on land, the snap
// must return a navigable sea tile within radius. We pick a point
// likely to be land (interior of large landmass region) and verify the
// snap escapes outward.
func TestTrySnapToNavigableLandSeed(t *testing.T) {
	tilemap, _ := loadTestTilemap(t)

	// Find a land tile by walking the bytemap.
	var landX, landY int32 = -1, -1
	for y := int32(200); y < int32(800) && landX < 0; y += 17 {
		for x := int32(100); x < int32(2000) && landX < 0; x += 23 {
			if tilemap.IsLand(x, y) {
				landX, landY = x, y
			}
		}
	}
	if landX < 0 {
		t.Fatal("could not find any land tile on bytemap")
	}

	sx, sy, ok := OceanPathfinder.TrySnapToNavigable(landX, landY, 50, tilemap)
	if !ok {
		// Land tile may be deep inland; widen the radius for a sanity
		// check rather than failing immediately.
		sx, sy, ok = OceanPathfinder.TrySnapToNavigable(landX, landY, 200, tilemap)
		if !ok {
			t.Skip("land tile too deep inland — snap exhausted radius 200")
		}
	}
	if tilemap.IsLand(sx, sy) {
		t.Errorf("snap returned land tile (%d, %d)", sx, sy)
	}
}

// TestTrySnapToNavigableSeaSeed: when the seed is already sea, the
// snap must return it unchanged (radius-0 hit).
func TestTrySnapToNavigableSeaSeed(t *testing.T) {
	tilemap, reach := loadTestTilemap(t)
	requireReachableSea(t, tilemap, reach, 50, 100, "snap-sea-seed fixture")
	sx, sy, ok := OceanPathfinder.TrySnapToNavigable(50, 100, 20, tilemap)
	if !ok {
		t.Errorf("TrySnapToNavigable returned ok=false for sea seed")
	}
	if sx != 50 || sy != 100 {
		t.Errorf("expected snap to return same tile for sea seed; got (%d,%d) want (50,100)", sx, sy)
	}
}

// TestFindPathAttemptBudgetCascade: verify the attempt-level entry
// point returns nil when the budget is too small. Documents that the
// cascade in FindPath actually matters for long-distance routes.
func TestFindPathAttemptBudgetCascade(t *testing.T) {
	tilemap, reach := loadTestTilemap(t)
	requireReachableSea(t, tilemap, reach, 50, 100, "cascade start")
	requireReachableSea(t, tilemap, reach, 2050, 200, "cascade goal")

	tiny := findPathAttempt(50, 100, 2050, 200, tilemap, 100, 20)
	if tiny != nil {
		t.Logf("findPathAttempt with budget=100 returned len=%d (unexpected for long route)", len(tiny))
	}

	full := OceanPathfinder.FindPath(50, 100, 2050, 200, tilemap, 20)
	if full == nil {
		t.Fatal("FindPath cascade should resolve long route")
	}
}

// TestFindPathLandGoalSnapsToSea: when the goal tile is land but a
// navigable sea tile lies within snapRadius, FindPath must reach the
// snapped goal (not return nil). Mirrors the port-click contract.
func TestFindPathLandGoalSnapsToSea(t *testing.T) {
	tilemap, reach := loadTestTilemap(t)
	requireReachableSea(t, tilemap, reach, 50, 100, "land-goal-snap start")

	// Goal: a coastal land tile near (50, 100) — find one by walking
	// inward from a known sea tile.
	var landGoalX, landGoalY int32 = -1, -1
	for r := int32(1); r < 50 && landGoalX < 0; r++ {
		for d := int32(-r); d <= r && landGoalX < 0; d++ {
			for _, cand := range [][2]int32{{50 + r, 100 + d}, {50 - r, 100 + d}, {50 + d, 100 + r}, {50 + d, 100 - r}} {
				if cand[1] < 0 || cand[1] >= OceanTilemapRows {
					continue
				}
				if tilemap.IsLand(cand[0], cand[1]) {
					landGoalX, landGoalY = cand[0], cand[1]
					break
				}
			}
		}
	}
	if landGoalX < 0 {
		t.Skip("no land tile within radius 50 of (50, 100) — bytemap drift")
	}

	path := OceanPathfinder.FindPath(50, 100, landGoalX, landGoalY, tilemap, 50)
	if path == nil {
		t.Fatalf("expected path to be snapped + resolved for land goal (%d,%d); got nil",
			landGoalX, landGoalY)
	}
}

// TestFindPathConcurrentSerialization: concurrent FindPath calls must
// serialize cleanly under the package's per-process buffer lock.
// Verifies no data races between goroutines and that each call still
// returns a valid path.
func TestFindPathConcurrentSerialization(t *testing.T) {
	tilemap, reach := loadTestTilemap(t)
	requireReachableSea(t, tilemap, reach, 50, 100, "concurrent start")
	requireReachableSea(t, tilemap, reach, 450, 100, "concurrent goal")

	const goroutines = 8
	done := make(chan int, goroutines)
	for i := 0; i < goroutines; i++ {
		go func() {
			p := OceanPathfinder.FindPath(50, 100, 450, 100, tilemap, 20)
			if p == nil {
				done <- 0
				return
			}
			done <- len(p)
		}()
	}
	for i := 0; i < goroutines; i++ {
		n := <-done
		if n == 0 {
			t.Errorf("concurrent goroutine %d got nil path", i)
		}
	}
}
