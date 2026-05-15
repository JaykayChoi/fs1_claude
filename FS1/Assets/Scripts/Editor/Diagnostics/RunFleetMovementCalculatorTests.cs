using System;
using FS1.Cms;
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
