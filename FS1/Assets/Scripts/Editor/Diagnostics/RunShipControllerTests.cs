using System;
using System.Collections.Generic;
using System.Reflection;
using FS1.Core.Ocean;
using FS1.Game.Ocean;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // Editor-only test runner for ShipController. Mirrors the pattern in
    // RunFleetMovementCalculatorTests / RunOceanPathfinderTests (static class,
    // [MenuItem] entry, AssertTrue helper, ✗ via LogError so
    // `unity-cli console --type error` reflects test failures).
    //
    // Coverage target: the hadWaypoints re-arm contract that closes the
    // AC #22.5 server-authoritative path-override loop. The contract:
    //   - SetPath(empty) followed by SetPath(non-empty) must arm the
    //     hadWaypoints latch so PathCompleted fires when the new path is
    //     consumed.
    //
    // Run via menu "FS1/Test/Run ShipController Tests" or:
    //   unity-cli exec "FS1.Editor.Diagnostics.RunShipControllerTests.RunAllTests();"
    public static class RunShipControllerTests
    {
        // ShipController.Update is private. Edit-mode tests cannot use Unity's
        // update loop, so we drive Update() directly via reflection. The
        // alternative — making Update public — would leak runtime surface for
        // testability only. Reflection is the lighter-weight choice.
        private static readonly MethodInfo UpdateMethod =
            typeof(ShipController).GetMethod(
                "Update", BindingFlags.Instance | BindingFlags.NonPublic);

        [MenuItem("FS1/Test/Run ShipController Tests")]
        public static void RunAllTests()
        {
            Debug.Log("=== ShipController 테스트 시작 ===");

            if (UpdateMethod == null)
            {
                Debug.LogError("✗ reflection setup failed — ShipController.Update is missing");
                return;
            }

            int passed = 0;
            int failed = 0;

            Run("SetPath(empty) → SetPath(non-empty) re-arms PathCompleted",
                TestHadWaypointsReArm, ref passed, ref failed);
            Run("SetPath(null) does NOT fire PathCompleted (cancellation, not completion)",
                TestSetPathNullDoesNotFire, ref passed, ref failed);

            Debug.Log($"=== ShipController 테스트 완료: {passed} passed, {failed} failed ===");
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

        // Drives the AC #22.5 path-override recovery contract: a server-side
        // ArriveTooEarly rejection triggers a /fleet/path fetch whose reply
        // calls SetPath(serverWaypoints). For the ship to actually fire
        // PathCompleted at the end of the new walk, the internal hadWaypoints
        // latch must re-arm on the non-empty SetPath even when the previous
        // SetPath cleared it. This is exactly the failure mode that the
        // production fix at ShipController.SetPath addresses — assigning
        // `hadWaypoints = (path != null && path.Count > 0)` rather than only
        // setting hadWaypoints when the prior state was true.
        private static void TestHadWaypointsReArm()
        {
            ShipController ship = CreateShipController(out var go);
            try
            {
                int pathCompletedCount = 0;
                ship.PathCompleted += () => pathCompletedCount++;

                // Phase 1: arm-and-clear sequence. SetPath(empty) leaves
                // hadWaypoints=false; the subsequent Update would normally
                // be a no-op that never fires.
                ship.SetPath(new List<Vector2>());
                InvokeUpdate(ship);
                AssertTrue(pathCompletedCount == 0,
                    $"PathCompleted must NOT fire on empty SetPath; got {pathCompletedCount}");

                // Phase 2: server override arrives. SetPath(non-empty) must
                // re-arm hadWaypoints. The waypoint is the ship's current
                // position so a single Update consumes it instantly (heading
                // computation returns heading8=-1 for near-zero deltas, which
                // increments waypointIdx without moving).
                var oneTileAway = new List<Vector2> { Vector2.zero };
                ship.SetPath(oneTileAway);

                // Drive enough Update ticks to fully consume the path. In
                // edit mode Time.deltaTime is undefined; the first tick will
                // see heading8=-1 because dx/dy are below the 0.1 threshold,
                // increment waypointIdx past the array end, and the second
                // tick will hit the `waypointIdx >= waypoints.Count` branch
                // that fires PathCompleted exactly once. Three extra ticks
                // are a safety margin against future Update reordering.
                for (int i = 0; i < 5; i++)
                {
                    InvokeUpdate(ship);
                }

                AssertTrue(pathCompletedCount == 1,
                    $"PathCompleted must fire exactly once after re-arm; got {pathCompletedCount}");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // Regression guard for the cancellation branch. SetPath(null) must
        // reset hadWaypoints WITHOUT firing PathCompleted — otherwise a
        // FleetTarget mid-flight retarget would emit a false arrival ACK to
        // the server and teleport the ship.
        private static void TestSetPathNullDoesNotFire()
        {
            ShipController ship = CreateShipController(out var go);
            try
            {
                int pathCompletedCount = 0;
                ship.PathCompleted += () => pathCompletedCount++;

                ship.SetPath(new List<Vector2> { Vector2.zero });
                // Mid-flight cancellation: server FleetTarget reply replaces
                // the current path. The replacement may be empty (server
                // computed a no-op leg) — in either case PathCompleted must
                // NOT fire because the original path was never walked.
                ship.SetPath(null);
                for (int i = 0; i < 3; i++)
                {
                    InvokeUpdate(ship);
                }
                AssertTrue(pathCompletedCount == 0,
                    $"PathCompleted must NOT fire on SetPath(null) cancellation; got {pathCompletedCount}");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // Builds a temporary GameObject + ShipController under the Editor
        // scene root and initialises it. Caller MUST DestroyImmediate the
        // returned GameObject in a finally — leaking these clutters the
        // hierarchy across repeated test runs.
        //
        // The OceanCollision parameter on Init is non-null because Update()
        // guards on `collision == null` and returns early; passing null
        // would make every Update a no-op and the re-arm contract would
        // never be exercised. A 1×1 dummy tilemap is sufficient — Update no
        // longer queries collision per step (the pathfinder is the authority).
        private static ShipController CreateShipController(out GameObject go)
        {
            go = new GameObject("ShipControllerTest");
            // Hide so the test doesn't pollute the active scene hierarchy.
            go.hideFlags = HideFlags.HideAndDontSave;
            ShipController ship = go.AddComponent<ShipController>();
            byte[] zeros = new byte[WorldTilemapData.Columns * WorldTilemapData.Rows];
            var tilemap = new WorldTilemapData(zeros);
            var collision = new OceanCollision(tilemap);
            ship.Init(Vector2.zero, collision, initialSpeed: 5f);
            return ship;
        }

        private static void InvokeUpdate(ShipController ship)
        {
            UpdateMethod.Invoke(ship, null);
        }

        private static void AssertTrue(bool condition, string msg)
        {
            if (!condition)
            {
                throw new InvalidOperationException("assertion failed: " + msg);
            }
        }
    }
}
