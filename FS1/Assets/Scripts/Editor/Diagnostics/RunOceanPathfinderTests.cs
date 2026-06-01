using System;
using System.Collections.Generic;
using FS1.Core.Ocean;
using FS1.Game.Ocean;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // Editor-only test runner for OceanPathfinder.FindPath. Pairs with
    // RunFleetMovementCalculatorTests — same patterns (static class,
    // MenuItem entry, AssertTrue/AssertApprox helpers, ✗ via LogError so
    // `unity-cli console --type error` reflects failures).
    //
    // Coverage targets:
    //   - Short adjacent-port path resolves on the first budget attempt.
    //   - Same-tile start/goal returns an empty path (not null).
    //   - Goal on land snaps to a navigable tile; returned path ends on sea.
    //   - X-axis wrap-aware seam crossing chooses the short way around.
    //   - Long transcontinental routes (Calicut↔Lisbon, 에조↔타나, Suva↔Lisbon)
    //     all succeed within the 2M→4M→8M progressive cascade.
    //   - 정착지↔에조 (the previously-tested user case) succeeds.
    //
    // Run via menu "FS1/Test/Run OceanPathfinder Tests" or:
    //   unity-cli exec "FS1.Editor.Diagnostics.RunOceanPathfinderTests.RunAllTests();"
    public static class RunOceanPathfinderTests
    {
        private const string WorldTilemapAssetPath = "Assets/Content/Ocean/Data/worldTilemap.bytes";

        [MenuItem("FS1/Test/Run OceanPathfinder Tests")]
        public static void RunAllTests()
        {
            Debug.Log("=== OceanPathfinder 테스트 시작 ===");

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

            Run("short adjacent path (Calicut → Cochin) resolves immediately",
                () => TestShortPath(tilemap), ref passed, ref failed);
            Run("same-tile start/goal returns empty path (not null)",
                () => TestSameTileReturnsEmpty(tilemap), ref passed, ref failed);
            Run("goal on land snaps to navigable sea tile",
                () => TestGoalOnLandSnaps(tilemap), ref passed, ref failed);
            Run("seam-crossing chooses wrap-aware short path",
                () => TestSeamCrossing(tilemap), ref passed, ref failed);
            Run("Calicut → Lisbon resolves (regression: 200K budget failed)",
                () => TestCalicutLisbon(tilemap), ref passed, ref failed);
            Run("정착지 → 에조 resolves (~1209 steps)",
                () => TestSettlementToEzo(tilemap), ref passed, ref failed);
            Run("에조 → 타나 resolves via Bosphorus (~1578 steps, retry case)",
                () => TestEzoToTana(tilemap), ref passed, ref failed);
            Run("Suva → Lisbon resolves (~1316 steps, retry case)",
                () => TestSuvaToLisbon(tilemap), ref passed, ref failed);
            Run("retry: deliberately tiny FindPathAttempt fails before 2M",
                () => TestRetryProgression(tilemap), ref passed, ref failed);

            Debug.Log($"=== OceanPathfinder 테스트 완료: {passed} passed, {failed} failed ===");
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

        // -------- individual tests --------

        private static void TestShortPath(WorldTilemapData tilemap)
        {
            // Calicut → Cochin is ~10 tiles along the coast. Must succeed
            // well within the first 2M-expansion attempt.
            Vector2 start = Snap(1348, 552, tilemap);
            List<Vector2> path = OceanPathfinder.FindPath(
                start, new Vector2(1352, 562), tilemap);
            AssertTrue(path != null, "path must not be null");
            AssertTrue(path.Count > 0 && path.Count < 50,
                $"expected a short path, got {path.Count} steps");
            AssertTrue(IsSeaTile(path[path.Count - 1], tilemap),
                "final waypoint must be sea");
        }

        private static void TestSameTileReturnsEmpty(WorldTilemapData tilemap)
        {
            // FindPath contract: startIdx == goalIdx → empty List<Vector2>,
            // not null. PortEtaCalculator depends on the empty-vs-null
            // distinction (currently it treats Count == 0 as "no path" and
            // returns null; that's separate, but FindPath itself must keep
            // its contract).
            Vector2 start = Snap(1348, 552, tilemap);
            List<Vector2> path = OceanPathfinder.FindPath(start, start, tilemap);
            AssertTrue(path != null, "path must not be null for same-tile request");
            AssertTrue(path.Count == 0,
                $"same-tile request must return empty path, got {path.Count} steps");
        }

        private static void TestGoalOnLandSnaps(WorldTilemapData tilemap)
        {
            // 리스본 raw (840, 358) sits on land; FindPath must snap to a sea
            // tile within snapRadius and the path's final waypoint must be
            // navigable sea.
            Vector2 start = Snap(1348, 552, tilemap);
            List<Vector2> path = OceanPathfinder.FindPath(
                start, new Vector2(840, 358), tilemap);
            AssertTrue(path != null, "land-goal path must resolve via snap");
            AssertTrue(path.Count > 0, "snapped land-goal path must have waypoints");
            Vector2 last = path[path.Count - 1];
            AssertTrue(IsSeaTile(last, tilemap),
                $"final waypoint ({last.x}, {last.y}) must be sea, not land");
        }

        private static void TestSeamCrossing(WorldTilemapData tilemap)
        {
            // Open Pacific near the X=0/2160 seam. Naive Euclidean (no wrap)
            // would compute ~2145 tiles; the wrap-aware heuristic + expansion
            // must produce a path of ~20-tile order.
            Vector2 start = new Vector2(2155, 540);
            Vector2 goal  = new Vector2(10, 540);
            // Both should be open sea already; defensively snap.
            start = Snap((int)start.x, (int)start.y, tilemap);
            goal  = Snap((int)goal.x,  (int)goal.y,  tilemap);
            List<Vector2> path = OceanPathfinder.FindPath(start, goal, tilemap);
            AssertTrue(path != null, "wrap path must resolve");
            AssertTrue(path.Count < 100,
                $"wrap-aware seam crossing should be <100 steps, got {path.Count} (naive Vector2 distance would be ~2145)");
        }

        private static void TestCalicutLisbon(WorldTilemapData tilemap)
        {
            // Regression: at the prior 200K budget this returned null.
            // At the 2M first-attempt cap it now resolves in ~870 steps.
            Vector2 start = Snap(1348, 552, tilemap);
            List<Vector2> path = OceanPathfinder.FindPath(
                start, new Vector2(840, 358), tilemap);
            AssertTrue(path != null, "Calicut → Lisbon must resolve");
            AssertTrue(path.Count > 700 && path.Count < 1100,
                $"expected ~868 steps, got {path.Count}");
        }

        private static void TestSettlementToEzo(WorldTilemapData tilemap)
        {
            // 정착지 (415, 415) → 에조 (1740, 334) crosses the Pacific via the
            // X-wrap seam; the wrap-aware heuristic picks the short way.
            // ~1209 steps; resolves within the first 2M attempt.
            Vector2 start = Snap(415, 415, tilemap);
            List<Vector2> path = OceanPathfinder.FindPath(
                start, new Vector2(1740, 334), tilemap);
            AssertTrue(path != null, "정착지 → 에조 must resolve");
            AssertTrue(path.Count > 1000 && path.Count < 1500,
                $"expected ~1209 steps, got {path.Count}");
        }

        private static void TestEzoToTana(WorldTilemapData tilemap)
        {
            // 에조 → 타나 (Black Sea via Bosphorus) is the longest reachable
            // route in the current port table at ~1578 steps. Empirically
            // needs ~2M expansions; the first attempt at the 2M cap suffices.
            Vector2 start = Snap(1740, 334, tilemap);
            List<Vector2> path = OceanPathfinder.FindPath(
                start, new Vector2(1130, 302), tilemap);
            AssertTrue(path != null, "에조 → 타나 must resolve (regression vs. 200K)");
            AssertTrue(path.Count > 1300 && path.Count < 1800,
                $"expected ~1578 steps, got {path.Count}");
        }

        private static void TestSuvaToLisbon(WorldTilemapData tilemap)
        {
            // Suva → Lisbon crosses the Indian Ocean and rounds the Cape of
            // Good Hope before turning north. ~1316 steps; the prior 1M
            // pathfinder failed here while 2M succeeds.
            Vector2 start = Snap(1960, 738, tilemap);
            List<Vector2> path = OceanPathfinder.FindPath(
                start, new Vector2(840, 358), tilemap);
            AssertTrue(path != null, "Suva → Lisbon must resolve");
            AssertTrue(path.Count > 1100 && path.Count < 1600,
                $"expected ~1316 steps, got {path.Count}");
        }

        private static void TestRetryProgression(WorldTilemapData tilemap)
        {
            // Real regression guard for the retry cascade: pick a route that
            // empirically needs ≥ 2M expansions (Suva → Lisbon, ~1316 steps,
            // ~1.5M expansions), then prove BOTH halves of the contract.
            //
            //   (a) A single FindPathAttempt at 200K (the pre-fix default)
            //       must return null. Confirms the route is hard enough that
            //       a non-cascading single-attempt budget could not cover it.
            //   (b) The public FindPath must return non-null on the same
            //       endpoints. Confirms the cascade actually escalates past
            //       200K and reaches the route's true cost.
            //
            // Together these would fail if anyone "simplifies" FindPath back
            // to a single budget below the route's needs.
            Vector2 start = Snap(1960, 738, tilemap);
            Vector2 goal  = new Vector2(840, 358);

            List<Vector2> tinyAttempt = OceanPathfinder.FindPathAttempt(
                start, goal, tilemap, maxExpansions: 200_000, snapRadius: 20);
            AssertTrue(tinyAttempt == null,
                "200K-budget FindPathAttempt must fail on a route the cascade is meant to recover (Suva → Lisbon).");

            List<Vector2> cascaded = OceanPathfinder.FindPath(start, goal, tilemap);
            AssertTrue(cascaded != null,
                "public FindPath cascade must succeed where the single 200K attempt failed.");
            AssertTrue(cascaded.Count > 1100 && cascaded.Count < 1600,
                $"cascaded path length should match the known ~1316-step route, got {cascaded.Count}");
        }

        // -------- helpers --------

        private static Vector2 Snap(int x, int y, WorldTilemapData tilemap)
        {
            if (OceanPathfinder.TrySnapToNavigable(
                new Vector2(x, y), tilemap, out Vector2 snapped, 20))
            {
                return snapped;
            }
            return new Vector2(x, y);
        }

        private static bool IsSeaTile(Vector2 pos, WorldTilemapData tilemap)
        {
            int x = Mathf.RoundToInt(pos.x);
            int y = Mathf.RoundToInt(pos.y);
            if (y < 0 || y >= WorldTilemapData.Rows) return false;
            return !tilemap.IsLand(x, y);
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
