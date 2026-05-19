using FS1.Models;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // Permanent contract guard for FleetStore constants. The Ocean
    // server-authority pipeline pins client + server fleet speed to
    // genv.OceanFleetSpeed (= 5.0). FleetStore.OceanFleetSpeedDefault
    // is the corresponding client-side initial value passed to
    // ShipController.Init before the first server FleetStatus arrives;
    // a drift between client default and server const would make the
    // first frame of motion visibly mismatch the server's eta math.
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

            Run("OceanFleetSpeedDefault matches server OceanFleetSpeed (5.0)",
                TestOceanFleetSpeedDefaultIsFive, ref passed, ref failed);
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

        private static void TestOceanFleetSpeedDefaultIsFive()
        {
            if (!Mathf.Approximately(FleetStore.OceanFleetSpeedDefault, 5f))
            {
                throw new System.InvalidOperationException(
                    $"expected 5f, got {FleetStore.OceanFleetSpeedDefault}");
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
