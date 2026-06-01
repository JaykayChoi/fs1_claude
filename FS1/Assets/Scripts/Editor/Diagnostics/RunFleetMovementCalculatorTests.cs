using System;
using FS1.Cms;
using FS1.Core.Ocean;
using FS1.Game.Ocean;
using FS1.Network;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // Editor-only test runner for FleetMovementCalculator. Lives under Editor/
    // so it joins Assembly-CSharp-Editor and can see Assembly-CSharp types
    // (Fleet, WorldTilemapData, OceanPathfinder) without needing an asmdef.
    // Run via menu "FS1/Test/Run FleetMovementCalculator Tests" or programmatically:
    //   unity-cli exec "FS1.Editor.Diagnostics.RunFleetMovementCalculatorTests.RunAllTests();"
    // Outcomes are emitted to the Unity console — ✗ entries are LogError so
    // `unity-cli console --type error` reflects test failures.
    public static class RunFleetMovementCalculatorTests
    {
        private const string WorldTilemapAssetPath = "Assets/Content/Ocean/Data/worldTilemap.bytes";
        private const float TestSpeed = 5f;

        [MenuItem("FS1/Test/Run FleetMovementCalculator Tests")]
        public static void RunAllTests()
        {
            Debug.Log("=== FleetMovementCalculator 테스트 시작 ===");

            WorldTilemapData tilemap;
            try
            {
                LoadContext(out tilemap);
            }
            catch (Exception e)
            {
                Debug.LogError("✗ context 로딩 실패: " + e.Message);
                return;
            }

            int passed = 0;
            int failed = 0;

            Run("stationary (PosXY==TargetXY)",
                () => TestStationary(tilemap), ref passed, ref failed);
            Run("MoveStartUs<=0 → stationary fallback",
                () => TestMoveStartUsZero(tilemap), ref passed, ref failed);
            Run("distance == 0 boundary (elapsed=0)",
                () => TestDistanceZeroBoundary(tilemap), ref passed, ref failed);
            Run("partial movement (mid-path)",
                () => TestPartialMovement(tilemap), ref passed, ref failed);
            Run("arrival at open-sea target (no snap)",
                () => TestArrivalOpenSea(tilemap), ref passed, ref failed);
            Run("arrival at land target snaps to navigable tile",
                () => TestArrivalLandTargetSnaps(tilemap), ref passed, ref failed);
            Run("seam-crossing leg (X wrap-aware)",
                () => TestSeamCrossing(tilemap), ref passed, ref failed);
            Run("FindPath null → stationary fallback at start",
                () => TestNullPath(tilemap), ref passed, ref failed);
            Run("PathLength field computed over full path (mid-flight)",
                () => TestPathLengthFieldComputedOverFullPath(tilemap), ref passed, ref failed);
            Run("FullPathWaypointCount field tracks A* path length",
                () => TestFullPathWaypointCountField(tilemap), ref passed, ref failed);
            Run("ShouldFallback divergence-detection logic",
                () => TestEtaDiffFallbackCountSignal(tilemap), ref passed, ref failed);

            Debug.Log($"=== FleetMovementCalculator 테스트 완료: {passed} passed, {failed} failed ===");
        }

        private static void LoadContext(out WorldTilemapData tilemap)
        {
            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(WorldTilemapAssetPath);
            if (asset == null)
            {
                throw new InvalidOperationException(
                    "worldTilemap.bytes not found at " + WorldTilemapAssetPath);
            }
            byte[] cleaned = OceanReachability.MarkInlandWaterAsLand(asset.bytes);
            tilemap = new WorldTilemapData(cleaned);
        }

        private static void Run(string name, Action body, ref int passed, ref int failed)
        {
            try
            {
                body();
                passed++;
                Debug.Log("✓ " + name);
            }
            catch (Exception e)
            {
                failed++;
                Debug.LogError("✗ " + name + " → " + e.Message);
            }
        }

        private static void TestStationary(WorldTilemapData tilemap)
        {
            Fleet fleet = MakeFleet(100, 100, 100, 100, moveStartSec: 1000);
            FleetMovementResult r = FleetMovementCalculator.Calculate(
                fleet, TestSpeed, tilemap, nowUnixSec: 9999);
            AssertTrue(!r.IsMoving, "IsMoving must be false");
            AssertTrue(!r.IsArrived, "IsArrived must be false for never-moved state");
            AssertTrue(r.RemainingWaypoints.Count == 0, "Waypoints empty");
        }

        private static void TestMoveStartUsZero(WorldTilemapData tilemap)
        {
            // PosXY != TargetXY, but MoveStartUs=0 must still produce stationary
            // (defensive against legacy/zero-time rows).
            Fleet fleet = MakeFleet(835, 358, 900, 400, moveStartSec: 0);
            FleetMovementResult r = FleetMovementCalculator.Calculate(
                fleet, TestSpeed, tilemap, nowUnixSec: 1_000_000);
            AssertTrue(!r.IsMoving, "IsMoving must be false despite PosXY!=TargetXY");
            AssertTrue(!r.IsArrived, "IsArrived must be false on MoveStartUs<=0 fallback");
            AssertApprox(r.CurrentPos.x, 835f, "CurrentPos.x stays at start", tolerance: 1.5f);
            AssertApprox(r.CurrentPos.y, 358f, "CurrentPos.y stays at start", tolerance: 1.5f);
            AssertTrue(r.RemainingWaypoints.Count == 0, "Waypoints empty");
        }

        private static void TestDistanceZeroBoundary(WorldTilemapData tilemap)
        {
            // PosXY != TargetXY, MoveStartUs == nowUnixSec → elapsed=0 → distance=0.
            // Expected: IsMoving=true (we just started), CurrentPos==start.
            Fleet fleet = MakeFleet(835, 358, 850, 358, moveStartSec: 1000);
            FleetMovementResult r = FleetMovementCalculator.Calculate(
                fleet, TestSpeed, tilemap, nowUnixSec: 1000);
            AssertTrue(r.IsMoving, "IsMoving must be true on first frame of movement");
            AssertTrue(!r.IsArrived, "IsArrived must be false mid-path");
            AssertApprox(r.CurrentPos.x, 835f, "CurrentPos at start.x", tolerance: 1.5f);
            AssertApprox(r.CurrentPos.y, 358f, "CurrentPos at start.y", tolerance: 1.5f);
            AssertTrue(r.RemainingWaypoints.Count > 0, "Waypoints non-empty when moving");
        }

        private static void TestPartialMovement(WorldTilemapData tilemap)
        {
            // Move WEST from offshore Lisbon into open Atlantic so the path is
            // long enough to remain mid-route after a small elapsed window.
            // distance = 1s * 5 tiles/s = 5 tiles; ~20-tile leg keeps us mid-path.
            Fleet fleet = MakeFleet(835, 358, 815, 358, moveStartSec: 1000);
            FleetMovementResult r = FleetMovementCalculator.Calculate(
                fleet, TestSpeed, tilemap, nowUnixSec: 1001);
            AssertTrue(r.IsMoving, "IsMoving must be true mid-path");
            AssertTrue(!r.IsArrived, "IsArrived must be false mid-path");
            AssertTrue(r.CurrentPos.x < 835f && r.CurrentPos.x > 815f,
                $"CurrentPos.x must be mid-path, got {r.CurrentPos.x}");
            AssertTrue(r.RemainingWaypoints.Count > 0, "Waypoints non-empty mid-path");
        }

        private static void TestArrivalOpenSea(WorldTilemapData tilemap)
        {
            // Huge elapsed forces arrival. Target (815, 358) is open Atlantic —
            // pathfinder should land exactly there (no snap displacement).
            Fleet fleet = MakeFleet(835, 358, 815, 358, moveStartSec: 1000);
            FleetMovementResult r = FleetMovementCalculator.Calculate(
                fleet, TestSpeed, tilemap, nowUnixSec: 10_000_000);
            AssertTrue(!r.IsMoving, "IsMoving must be false at arrival");
            AssertTrue(r.IsArrived, "IsArrived must be true after walking full path");
            AssertTrue(r.RemainingWaypoints.Count == 0, "Waypoints empty at arrival");
            AssertApprox(r.CurrentPos.x, 815f, "Arrival CurrentPos.x ≈ target.x", tolerance: 1.5f);
            AssertApprox(r.CurrentPos.y, 358f, "Arrival CurrentPos.y ≈ target.y", tolerance: 1.5f);
        }

        private static void TestArrivalLandTargetSnaps(WorldTilemapData tilemap)
        {
            // Target (850, 358) sits inland of the Iberian peninsula. The
            // pathfinder must snap to the nearest navigable sea tile, and the
            // calculator must return that snapped position (the path's final
            // waypoint) — NOT the raw target coordinates. Regression guard for
            // the "ship renders on land" bug.
            Fleet fleet = MakeFleet(835, 358, 850, 358, moveStartSec: 1000);
            FleetMovementResult r = FleetMovementCalculator.Calculate(
                fleet, TestSpeed, tilemap, nowUnixSec: 10_000_000);
            AssertTrue(!r.IsMoving, "IsMoving must be false at arrival");
            AssertTrue(r.IsArrived, "IsArrived must be true after walking full snapped path");
            AssertTrue(r.RemainingWaypoints.Count == 0, "Waypoints empty at arrival");
            // Raw target (850, 358) is land — arrival pos must differ.
            bool snapped =
                Mathf.Abs(r.CurrentPos.x - 850f) > 1f ||
                Mathf.Abs(r.CurrentPos.y - 358f) > 1f;
            AssertTrue(snapped,
                $"Arrival CurrentPos must differ from raw land target (850, 358); got ({r.CurrentPos.x}, {r.CurrentPos.y}).");
            // And the snapped tile must itself be navigable sea.
            int sx = Mathf.RoundToInt(r.CurrentPos.x);
            int sy = Mathf.RoundToInt(r.CurrentPos.y);
            AssertTrue(!tilemap.IsLand(sx, sy),
                $"Snapped arrival ({sx}, {sy}) must be sea, not land.");
        }

        private static void TestSeamCrossing(WorldTilemapData tilemap)
        {
            // Start just east of the X-wrap seam, target just west of it.
            // Wrap-aware distance is small (~15 tiles); naive Vector2.Distance
            // would compute ~2145 tiles. Use elapsed enough to cover wrap distance.
            int startX = 2155, startY = 540;
            int targetX = 10, targetY = 540;
            long moveStart = 1000;
            long now = moveStart + 60;
            Fleet fleet = MakeFleet(startX, startY, targetX, targetY, moveStart);
            FleetMovementResult r = FleetMovementCalculator.Calculate(
                fleet, TestSpeed, tilemap, now);
            AssertTrue(!r.IsMoving,
                "Ship must arrive — wrap-aware distance ≈ 15 tiles, naive Vector2.Distance ≈ 2145 (would fail).");
            AssertTrue(r.IsArrived,
                "IsArrived must be true once seam-aware path is fully consumed.");
        }

        private static void TestNullPath(WorldTilemapData tilemap)
        {
            // Force pathfinder to return null by targeting a tile deep inland
            // of a continent where snapRadius=20 cannot reach any sea. Asia
            // interior (1500, 500) is safely far from any coast. Calculator
            // must fall back to start position with IsMoving=false AND
            // IsArrived=false — regression guard for the "teleport on
            // unreachable target" bug: caller must NOT fire arrival ACK.
            Fleet fleet = MakeFleet(835, 358, 1500, 500, moveStartSec: 1000);
            FleetMovementResult r = FleetMovementCalculator.Calculate(
                fleet, TestSpeed, tilemap, nowUnixSec: 1100);
            AssertTrue(!r.IsMoving, "IsMoving must be false when no path exists");
            AssertTrue(!r.IsArrived,
                "IsArrived must be false on path failure — otherwise the arrival ACK fires and teleports the ship to TargetXY.");
            AssertTrue(r.RemainingWaypoints.Count == 0, "Waypoints empty on null path");
            AssertApprox(r.CurrentPos.x, 835f, "Fallback CurrentPos.x at start", tolerance: 1.5f);
            AssertApprox(r.CurrentPos.y, 358f, "Fallback CurrentPos.y at start", tolerance: 1.5f);
        }

        // Regression guard for the FleetMovementResult.PathLength field.
        // PathLength must equal the wrap-aware Euclidean sum over the FULL
        // A* result from leg-origin (server-derived start) to the
        // pathfinder-snapped goal, NOT just the remaining tail from the
        // current cursor. This is what makes the client's local eta
        // computation (`moveStartUs + ceil(PathLength / speed)`) match the
        // server's EtaArrivalUnix arithmetic apples-to-apples — the eta-
        // diff cross-check in OceanSceneManager depends on the two
        // quantities being defined identically.
        private static void TestPathLengthFieldComputedOverFullPath(WorldTilemapData tilemap)
        {
            // Mid-flight snapshot: 1s elapsed at 5 tiles/s = 5 tiles covered.
            // Open-Atlantic leg keeps the calculation focused on the
            // PathLength invariant rather than on snap displacement.
            Fleet movingFleet = MakeFleet(835, 358, 815, 358, moveStartSec: 1000);
            FleetMovementResult moving = FleetMovementCalculator.Calculate(
                movingFleet, TestSpeed, tilemap, nowUnixSec: 1001);
            AssertTrue(moving.IsMoving, "fixture precondition: moving fleet should be IsMoving");
            // 20-tile leg over open sea — PathLength should be ≈20 tiles.
            // Tolerance covers minor wrap-distance rounding.
            AssertTrue(moving.PathLength > 15f && moving.PathLength < 25f,
                $"PathLength expected ≈20 (full leg), got {moving.PathLength}");

            // Stationary fleet (PosXY==TargetXY): PathLength must be 0.
            Fleet stationaryFleet = MakeFleet(100, 100, 100, 100, moveStartSec: 1000);
            FleetMovementResult stationary = FleetMovementCalculator.Calculate(
                stationaryFleet, TestSpeed, tilemap, nowUnixSec: 9999);
            AssertTrue(!stationary.IsMoving, "fixture precondition: stationary fleet should be !IsMoving");
            AssertApprox(stationary.PathLength, 0f, "stationary PathLength == 0");
        }

        // Regression guard for FleetMovementResult.FullPathWaypointCount.
        // The field must equal len(A* result) from server-derived start to
        // pathfinder-snapped goal — the same quantity the server packs
        // into co.fleet.waypoint_count. At t=moveStart (elapsed=0), the
        // cursor hasn't advanced, so RemainingWaypoints.Count must equal
        // the full count.
        private static void TestFullPathWaypointCountField(WorldTilemapData tilemap)
        {
            // At elapsed=0 the cursor sits on `start`, no waypoint has
            // been consumed yet, so RemainingWaypoints.Count must equal the
            // full path length packed into FullPathWaypointCount.
            const long moveStart = 1000;
            Fleet movingFleet = MakeFleet(835, 358, 815, 358, moveStart);
            FleetMovementResult zeroElapsed = FleetMovementCalculator.Calculate(
                movingFleet, TestSpeed, tilemap, nowUnixSec: moveStart);
            AssertTrue(zeroElapsed.IsMoving, "fixture precondition: zero-elapsed fleet should be IsMoving");
            AssertTrue(zeroElapsed.FullPathWaypointCount > 0,
                $"FullPathWaypointCount must be >0 for moving fleet, got {zeroElapsed.FullPathWaypointCount}");
            AssertTrue(zeroElapsed.FullPathWaypointCount == zeroElapsed.RemainingWaypoints.Count,
                $"at elapsed=0, FullPathWaypointCount ({zeroElapsed.FullPathWaypointCount}) must equal RemainingWaypoints.Count ({zeroElapsed.RemainingWaypoints.Count})");

            // Stationary fleet: FullPathWaypointCount must be 0.
            Fleet stationaryFleet = MakeFleet(100, 100, 100, 100, moveStartSec: 1000);
            FleetMovementResult stationary = FleetMovementCalculator.Calculate(
                stationaryFleet, TestSpeed, tilemap, nowUnixSec: 9999);
            AssertTrue(stationary.FullPathWaypointCount == 0,
                $"stationary FullPathWaypointCount must be 0, got {stationary.FullPathWaypointCount}");
        }

        // Validates the divergence-detection fallback decision via the
        // extracted ShouldFallback pure function. Five cases:
        //   (1) eta matches + count matches → no fallback (baseline at leg-start).
        //   (2) eta drift > 5s → fallback (true A* corridor divergence).
        //   (3) eta matches but count differs → NO fallback. The count
        //       comparison was previously a signal but compares
        //       server-frozen-leg-origin count vs client-current-pos count,
        //       which is inherently asymmetric mid-leg; eta diff alone is
        //       the authoritative signal.
        //   (4) stationary (EtaArrivalUs == 0) → no fallback regardless of
        //       any other field (the server's eta math collapses to 0).
        //   (5) mid-leg with deterministic A* agreement → no fallback. The
        //       previous formula `moveStartUs + remaining/speed` produced
        //       etaDiff ≈ -elapsedSec; the corrected `nowUs +
        //       remaining/speed` cancels with serverEta = MoveStart +
        //       fullLeg/speed when both sides see the same path.
        private static void TestEtaDiffFallbackCountSignal(WorldTilemapData tilemap)
        {
            _ = tilemap; // pure logic test — tilemap parameter kept for signature parity

            // Hand-built fleet snapshots. EtaArrivalUs and WaypointCount are
            // the server-reported values; PathLength and FullPathWaypointCount
            // are the client-computed result. Speed is fixed at 5 tiles/s.
            const float speed = 5f;
            const long moveStartUs = 1000;
            // Choose PathLength such that at leg-start (nowUs == moveStartUs)
            // localEta = nowUs + ceil(PathLength/speed) = 1100 (PathLength = 500 tiles).
            const float pathLength = 500f;
            const long matchingEtaArrivalUs = 1100; // matches local at leg-start
            const int waypointCount = 354;          // matches local
            const long nowAtLegStart = moveStartUs; // elapsed = 0

            FleetMovementResult result = new FleetMovementResult(
                currentPos: new Vector2(0, 0),
                remainingWaypoints: Array.Empty<Vector2>(),
                isMoving: true, isArrived: false,
                pathLength: pathLength,
                fullPathWaypointCount: waypointCount);

            // (1) Baseline at leg-start: both signals agree → no fallback.
            Fleet baseline = new Fleet
            {
                No = new DefaultFleetNo(1),
                PosX = 100, PosY = 100,
                TargetPosX = 500, TargetPosY = 500,
                MoveStartUs = new I64Id(moveStartUs),
                EtaArrivalUs = new I64Id(matchingEtaArrivalUs),
                Speed = speed,
                WaypointCount = waypointCount,
            };
            AssertTrue(
                !OceanSceneManager.ShouldFallback(baseline, result, speed, nowAtLegStart,
                    out _, out _, out _, out _, out _),
                "baseline (eta matches at leg-start) must NOT trigger fallback");

            // (2) eta drift > 5s → fallback. Server eta 6s earlier.
            Fleet etaDrift = new Fleet
            {
                No = new DefaultFleetNo(1),
                PosX = 100, PosY = 100,
                TargetPosX = 500, TargetPosY = 500,
                MoveStartUs = new I64Id(moveStartUs),
                EtaArrivalUs = new I64Id(matchingEtaArrivalUs - 6),
                Speed = speed,
                WaypointCount = waypointCount,
            };
            AssertTrue(
                OceanSceneManager.ShouldFallback(etaDrift, result, speed, nowAtLegStart,
                    out _, out _, out _, out _, out _),
                "eta drift > 5s must trigger fallback");

            // (3) eta matches but waypoint count differs → NO fallback.
            // Count comparison is asymmetric (server frozen at leg origin,
            // client at current pos), so it is reported via the out-param
            // for diagnostics but not used in the decision.
            Fleet countDriftFleet = new Fleet
            {
                No = new DefaultFleetNo(1),
                PosX = 100, PosY = 100,
                TargetPosX = 500, TargetPosY = 500,
                MoveStartUs = new I64Id(moveStartUs),
                EtaArrivalUs = new I64Id(matchingEtaArrivalUs),
                Speed = speed,
                WaypointCount = waypointCount + 10,
            };
            AssertTrue(
                !OceanSceneManager.ShouldFallback(countDriftFleet, result, speed, nowAtLegStart,
                    out _, out _, out _, out _, out int countDiffOut),
                "count mismatch with matching eta must NOT trigger fallback (count is asymmetric)");
            AssertTrue(countDiffOut != 0,
                $"countDiff out-param must still reflect the mismatch for diagnostics, got {countDiffOut}");

            // (4) Stationary (EtaArrivalUs == 0) → no fallback regardless of
            // PathLength / WaypointCount mismatch.
            Fleet stationary = new Fleet
            {
                No = new DefaultFleetNo(1),
                PosX = 100, PosY = 100,
                TargetPosX = 100, TargetPosY = 100,
                MoveStartUs = new I64Id(0),
                EtaArrivalUs = new I64Id(0),
                Speed = speed,
                WaypointCount = 0,
            };
            AssertTrue(
                !OceanSceneManager.ShouldFallback(stationary, result, speed, nowAtLegStart,
                    out _, out _, out _, out _, out _),
                "stationary (EtaArrivalUs==0) must NOT trigger fallback regardless of PathLength/Count");

            // (5) Mid-leg with deterministic A* agreement → no fallback.
            // 15 seconds elapsed (now = 1015). Client recomputes path from
            // current expected_pos → PathLength shrinks to 425 (= 500 − 75
            // tiles already traversed). FullPathWaypointCount drops too.
            // Server's frozen EtaArrivalUs = 1100 is unchanged. localEta =
            // 1015 + ceil(425/5) = 1015 + 85 = 1100 → etaDiff = 0.
            const long nowMidLeg = moveStartUs + 15;
            const float midLegRemainingPath = 425f;
            const int midLegRemainingWaypoints = waypointCount - 75;
            FleetMovementResult midLegResult = new FleetMovementResult(
                currentPos: new Vector2(0, 0),
                remainingWaypoints: Array.Empty<Vector2>(),
                isMoving: true, isArrived: false,
                pathLength: midLegRemainingPath,
                fullPathWaypointCount: midLegRemainingWaypoints);
            Fleet midLeg = new Fleet
            {
                No = new DefaultFleetNo(1),
                PosX = 175, PosY = 175,
                TargetPosX = 500, TargetPosY = 500,
                MoveStartUs = new I64Id(moveStartUs),
                EtaArrivalUs = new I64Id(matchingEtaArrivalUs),
                Speed = speed,
                WaypointCount = waypointCount, // server frozen at leg-origin count
            };
            AssertTrue(
                !OceanSceneManager.ShouldFallback(midLeg, midLegResult, speed, nowMidLeg,
                    out long midLegLocalEta, out long midLegEtaDiff, out _, out _, out _),
                $"mid-leg with deterministic A* must NOT trigger fallback (localEta={midLegLocalEta}, etaDiff={midLegEtaDiff})");
            AssertTrue(midLegEtaDiff == 0,
                $"mid-leg etaDiff with deterministic A* must be 0, got {midLegEtaDiff}");

            // (6) Mid-leg with non-integer remaining/speed → ceil rounding
            // must apply consistently on both sides. Choose remaining=423
            // tiles with speed=5: ceil(423/5)=85. Server's fullLeg=498 with
            // ceil(498/5)=100 yields EtaArrivalUs=1100 — same value as case
            // (5). If Math.Ceiling were replaced by truncation (cast to
            // long), localEta would land at 1099 and etaDiff=-1, catching
            // the rounding-direction regression even though the 5s
            // tolerance would still absorb the actual fallback decision.
            const float midLegRemainingPathNonInt = 423f;
            FleetMovementResult midLegResultNonInt = new FleetMovementResult(
                currentPos: new Vector2(0, 0),
                remainingWaypoints: Array.Empty<Vector2>(),
                isMoving: true, isArrived: false,
                pathLength: midLegRemainingPathNonInt,
                fullPathWaypointCount: midLegRemainingWaypoints);
            AssertTrue(
                !OceanSceneManager.ShouldFallback(midLeg, midLegResultNonInt, speed, nowMidLeg,
                    out long nonIntLocalEta, out long nonIntEtaDiff, out _, out _, out _),
                $"non-integer remaining/speed must NOT trigger fallback (localEta={nonIntLocalEta}, etaDiff={nonIntEtaDiff})");
            AssertTrue(nonIntEtaDiff == 0,
                $"non-integer remaining/speed must round to etaDiff=0 via Math.Ceiling, got {nonIntEtaDiff} (regression: ceil→truncate would yield -1)");
        }

        private static Fleet MakeFleet(
            int posX, int posY, int targetX, int targetY, long moveStartSec)
        {
            return new Fleet
            {
                No = new DefaultFleetNo(1),
                PosX = posX,
                PosY = posY,
                TargetPosX = targetX,
                TargetPosY = targetY,
                MoveStartUs = new I64Id(moveStartSec),
            };
        }

        private static void AssertTrue(bool condition, string msg)
        {
            if (!condition)
            {
                throw new InvalidOperationException("assertion failed: " + msg);
            }
        }

        private static void AssertApprox(float actual, float expected, string label, float tolerance = 0.001f)
        {
            if (Mathf.Abs(actual - expected) > tolerance)
            {
                throw new InvalidOperationException(
                    $"assertion failed: {label} expected≈{expected}, got {actual} (tolerance {tolerance})");
            }
        }
    }
}
