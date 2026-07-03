using FS1.Models;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // Permanent contract guard for FleetStore constants. The Ocean
    // server-authority pipeline pins client + go server fleet speed to the
    // same value. FleetStore.OceanFleetSpeedDefault is the corresponding
    // client-side initial value passed to ShipController.Init before the
    // first server FleetStatus arrives; a drift between client default and
    // go server const would make the first frame of motion visibly mismatch
    // the go server's eta math. The value is mirrored in three places (client
    // const, go/lobbyd/genv/fleet.go, this test) — change all three at once
    // with tools/set_ocean_fleet_speed.py <value>.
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

            Run("OceanFleetSpeedDefault matches server OceanFleetSpeed",
                TestOceanFleetSpeedDefaultMatchesServer, ref passed, ref failed);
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

        private static void TestOceanFleetSpeedDefaultMatchesServer()
        {
            // The expected literal below is kept in sync with the client/go server
            // const by tools/set_ocean_fleet_speed.py — do not hand-edit it alone.
            if (!Mathf.Approximately(FleetStore.OceanFleetSpeedDefault, 1f))
            {
                throw new System.InvalidOperationException(
                    $"OceanFleetSpeedDefault={FleetStore.OceanFleetSpeedDefault} does not match " +
                    "the pinned go server speed; update all three via tools/set_ocean_fleet_speed.py");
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
