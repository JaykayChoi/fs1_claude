using FS1.Models;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // Permanent contract guard for FleetStore constants.
    // FleetStore.OceanFleetSpeedDefault is a COSMETIC SEED — the speed passed to
    // ShipController.Init before the first FleetStatus arrives, then overridden by the
    // authority's real per-fleet speed on the first ApplyFleetMovement. There is no
    // server-side speed constant to match (the go server / localbackend compute speed
    // per fleet and carry it on the wire DTO); this guard only pins the seed's expected
    // literal so an accidental edit is caught.
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run FleetStore Tests" 또는
    //   unity-cli exec "FS1.Editor.Diagnostics.RunFleetStoreTests.RunAllTests();"
    public static class RunFleetStoreTests
    {
        [MenuItem("FS1/Test/Run FleetStore Tests")]
        public static void RunAllTests()
        {
            Debug.Log("=== FleetStore 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            Run("OceanFleetSpeedDefault seed is the expected 1f",
                TestOceanFleetSpeedDefaultSeedIsExpected, ref passed, ref failed);
            Run("FirstFleetIdx contract (= 1)",
                TestFirstFleetIdxIsOne, ref passed, ref failed);

            Debug.Log($"=== FleetStore 테스트 완료: {passed} passed, {failed} failed ===");
        }

        private static void Run(string name, System.Action body, ref int passed, ref int failed)
        {
            try
            {
                body();
                passed++;
                Debug.Log("✓ " + name);
            }
            catch (System.Exception e)
            {
                failed++;
                Debug.LogError("✗ " + name + " → " + e.Message);
            }
        }

        private static void TestOceanFleetSpeedDefaultSeedIsExpected()
        {
            // Pins the cosmetic pre-first-response seed. This is NOT a server mirror — real
            // fleet speed is per-fleet on the wire DTO; the guard only catches an accidental
            // edit of the seed literal.
            if (!Mathf.Approximately(FleetStore.OceanFleetSpeedDefault, 1f))
            {
                throw new System.InvalidOperationException(
                    $"OceanFleetSpeedDefault={FleetStore.OceanFleetSpeedDefault} is not the " +
                    "expected 1f seed");
            }
        }

        private static void TestFirstFleetIdxIsOne()
        {
            if (FleetStore.FirstFleetIdx != 1)
            {
                throw new System.InvalidOperationException(
                    $"expected 1, got {FleetStore.FirstFleetIdx}");
            }
        }
    }
}
