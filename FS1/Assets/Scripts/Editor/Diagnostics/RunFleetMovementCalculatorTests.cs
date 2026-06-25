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
            Run("MoveStartUnixSec<=0 → stationary fallback",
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
            // PosXY != TargetXY, but MoveStartUnixSec=0 must still produce stationary
            // (defensive against legacy/zero-time rows).
            Fleet fleet = MakeFleet(835, 358, 900, 400, moveStartSec: 0);
            FleetMovementResult r = FleetMovementCalculator.Calculate(
                fleet, TestSpeed, tilemap, nowUnixSec: 1_000_000);
            AssertTrue(!r.IsMoving, "IsMoving must be false despite PosXY!=TargetXY");
            AssertTrue(!r.IsArrived, "IsArrived must be false on MoveStartUnixSec<=0 fallback");
            AssertApprox(r.CurrentPos.x, 835f, "CurrentPos.x stays at start", tolerance: 1.5f);
            AssertApprox(r.CurrentPos.y, 358f, "CurrentPos.y stays at start", tolerance: 1.5f);
            AssertTrue(r.RemainingWaypoints.Count == 0, "Waypoints empty");
        }

        private static void TestDistanceZeroBoundary(WorldTilemapData tilemap)
        {
            // PosXY != TargetXY, MoveStartUnixSec == nowUnixSec → elapsed=0 → distance=0.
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
        // computation (`moveStartUnixSec + ceil(PathLength / speed)`) match the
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
        // extracted ShouldFallback pure function. localEta is anchored to
        // MoveStartUnixSec (NOT a `now` clock): localEta = MoveStartUnixSec +
        // ceil(PathLength/speed), the SAME formula and inputs the server uses
        // for EtaArrivalUnix. r.PathLength is the FULL leg length (see
        // TestPathLengthFieldComputedOverFullPath), so etaDiff is a pure
        // comparison of the two A* full-path lengths — independent of how long
        // the leg has been in flight or whether the client clock is aligned.
        // Six cases:
        //   (1) eta matches → no fallback.
        //   (2) eta drift > 5s → fallback (true A* corridor divergence).
        //   (3) eta matches but count differs → NO fallback. The count
        //       comparison is asymmetric (server frozen at leg origin vs
        //       client at current pos) so it is reported via the out-param
        //       for diagnostics but not used in the decision.
        //   (4) stationary (EtaArrivalUnixSec == 0) → no fallback regardless of
        //       any other field (the server's eta math collapses to 0).
        //   (5) leg long in flight → no fallback. Regression guard for the
        //       reported bug: a /fleet/target snapshot re-seeded on Ocean
        //       re-entry many seconds later. Because localEta anchors to
        //       MoveStartUnixSec, etaDiff stays 0 regardless of elapsed time. The
        //       previous `nowUnixSec + PathLength/speed` formula yielded
        //       etaDiff = elapsedSec here (≈57s in the field repro), false-
        //       firing /fleet/path on every mid-voyage Ocean re-entry.
        //   (6) non-integer fullLeg/speed → ceil rounding regression guard.
        private static void TestEtaDiffFallbackCountSignal(WorldTilemapData tilemap)
        {
            _ = tilemap; // pure logic test — tilemap parameter kept for signature parity

            // Hand-built fleet snapshots. EtaArrivalUnixSec and WaypointCount are
            // the server-reported values; PathLength and FullPathWaypointCount
            // are the client-computed result over the FULL leg. Speed is fixed
            // at 5 tiles/s.
            const float speed = 5f;
            const long moveStartUnixSec = 1000;
            // FULL-leg PathLength — the quantity FleetMovementCalculator
            // actually produces (path from the frozen leg-start to the goal).
            // localEta = MoveStartUnixSec + ceil(500/5) = 1000 + 100 = 1100, which
            // mirrors the server's EtaArrivalUnix for the same leg.
            const float fullLegPathLength = 500f;
            const long matchingEtaArrivalUnixSec = moveStartUnixSec + 100; // = 1100
            const int waypointCount = 354;

            FleetMovementResult result = new FleetMovementResult(
                currentPos: new Vector2(0, 0),
                remainingWaypoints: Array.Empty<Vector2>(),
                isMoving: true, isArrived: false,
                pathLength: fullLegPathLength,
                fullPathWaypointCount: waypointCount);

            // (1) eta matches → no fallback.
            Fleet baseline = new Fleet
            {
                No = new DefaultFleetNo(1),
                PosX = 100, PosY = 100,
                TargetPosX = 500, TargetPosY = 500,
                MoveStartUnixSec = new I64Id(moveStartUnixSec),
                EtaArrivalUnixSec = new I64Id(matchingEtaArrivalUnixSec),
                Speed = speed,
                WaypointCount = waypointCount,
            };
            AssertTrue(
                !OceanSceneManager.ShouldFallback(baseline, result, speed,
                    out _, out _, out _, out _, out _),
                "baseline (eta matches) must NOT trigger fallback");

            // (2) eta drift > 5s → fallback. Server eta 6s earlier.
            Fleet etaDrift = new Fleet
            {
                No = new DefaultFleetNo(1),
                PosX = 100, PosY = 100,
                TargetPosX = 500, TargetPosY = 500,
                MoveStartUnixSec = new I64Id(moveStartUnixSec),
                EtaArrivalUnixSec = new I64Id(matchingEtaArrivalUnixSec - 6),
                Speed = speed,
                WaypointCount = waypointCount,
            };
            AssertTrue(
                OceanSceneManager.ShouldFallback(etaDrift, result, speed,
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
                MoveStartUnixSec = new I64Id(moveStartUnixSec),
                EtaArrivalUnixSec = new I64Id(matchingEtaArrivalUnixSec),
                Speed = speed,
                WaypointCount = waypointCount + 10,
            };
            AssertTrue(
                !OceanSceneManager.ShouldFallback(countDriftFleet, result, speed,
                    out _, out _, out _, out _, out int countDiffOut),
                "count mismatch with matching eta must NOT trigger fallback (count is asymmetric)");
            AssertTrue(countDiffOut != 0,
                $"countDiff out-param must still reflect the mismatch for diagnostics, got {countDiffOut}");

            // (4) Stationary (EtaArrivalUnixSec == 0) → no fallback regardless of
            // PathLength / WaypointCount mismatch.
            Fleet stationary = new Fleet
            {
                No = new DefaultFleetNo(1),
                PosX = 100, PosY = 100,
                TargetPosX = 100, TargetPosY = 100,
                MoveStartUnixSec = new I64Id(0),
                EtaArrivalUnixSec = new I64Id(0),
                Speed = speed,
                WaypointCount = 0,
            };
            AssertTrue(
                !OceanSceneManager.ShouldFallback(stationary, result, speed,
                    out _, out _, out _, out _, out _),
                "stationary (EtaArrivalUnixSec==0) must NOT trigger fallback regardless of PathLength/Count");

            // (5) Leg long in flight → no fallback. This is the reported-bug
            // regression guard. The snapshot is a /fleet/target reply re-seeded
            // on Ocean re-entry long after the leg began: the calculator paths
            // from the frozen leg-start, so r.PathLength is the FULL leg (500)
            // and the client recomputes the same WaypointCount the server
            // froze. Because localEta = MoveStartUnixSec + ceil(fullLeg/speed) has
            // no `now` term, etaDiff is 0 no matter how many seconds elapsed.
            // The old `nowUnixSec + PathLength/speed` formula produced
            // etaDiff = elapsedSec here and false-fired the fallback.
            //
            // This case validates the DECISION FORMULA (the MoveStart anchor),
            // reusing the full-leg `result` above — ShouldFallback reads only
            // MoveStartUnixSec/EtaArrivalUnixSec/WaypointCount/Speed/PathLength, not
            // fleet.PosX/Y, so longInFlight's distinct coordinates are cosmetic
            // (a realistic mid-voyage snapshot). That r.PathLength is the FULL
            // leg (not the remaining tail) is the separate invariant guarded by
            // TestPathLengthFieldComputedOverFullPath above.
            Fleet longInFlight = new Fleet
            {
                No = new DefaultFleetNo(1),
                PosX = 415, PosY = 416,
                TargetPosX = 839, TargetPosY = 358,
                MoveStartUnixSec = new I64Id(moveStartUnixSec),
                EtaArrivalUnixSec = new I64Id(matchingEtaArrivalUnixSec),
                Speed = speed,
                WaypointCount = waypointCount,
            };
            AssertTrue(
                !OceanSceneManager.ShouldFallback(longInFlight, result, speed,
                    out long longLocalEta, out long longEtaDiff, out _, out _, out _),
                $"a leg long in flight must NOT trigger fallback (localEta={longLocalEta}, etaDiff={longEtaDiff})");
            AssertTrue(longEtaDiff == 0,
                $"etaDiff must be 0 for a deterministic full-leg match regardless of elapsed, got {longEtaDiff}");

            // (6) Non-integer fullLeg/speed → ceil rounding must apply. Choose
            // fullLeg=498, speed=5: ceil(498/5)=ceil(99.6)=100 → localEta=1000
            // +100=1100=EtaArrivalUnixSec → etaDiff=0. Truncation (cast to long)
            // would give 99 → localEta=1099, etaDiff=-1, catching a
            // rounding-direction regression.
            const float fullLegNonInt = 498f;
            FleetMovementResult nonIntResult = new FleetMovementResult(
                currentPos: new Vector2(0, 0),
                remainingWaypoints: Array.Empty<Vector2>(),
                isMoving: true, isArrived: false,
                pathLength: fullLegNonInt,
                fullPathWaypointCount: waypointCount);
            AssertTrue(
                !OceanSceneManager.ShouldFallback(baseline, nonIntResult, speed,
                    out long nonIntLocalEta, out long nonIntEtaDiff, out _, out _, out _),
                $"non-integer fullLeg/speed must NOT trigger fallback (localEta={nonIntLocalEta}, etaDiff={nonIntEtaDiff})");
            AssertTrue(nonIntEtaDiff == 0,
                $"non-integer fullLeg/speed must round to etaDiff=0 via Math.Ceiling, got {nonIntEtaDiff} (regression: ceil→truncate would yield -1)");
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
                MoveStartUnixSec = new I64Id(moveStartSec),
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
