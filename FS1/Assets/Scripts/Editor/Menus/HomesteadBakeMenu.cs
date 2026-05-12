using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using FS1.Game.World;
using FS1.Game.World.Homestead;
using FS1.Game.World.Coords;

namespace FS1.Editor
{
    public static class HomesteadBakeMenu
    {
        [MenuItem("FS1/Bake All")]
        public static void BakeAll()
        {
            var groundBuilder = Object.FindAnyObjectByType<SettlementRuleBasedTileMapBuilder>(FindObjectsInactive.Include);
            if (groundBuilder == null)
            {
                Debug.LogError("[FS1/Bake All] SettlementRuleBasedTileMapBuilder not found in scene.");
                return;
            }

            var cloudController = Object.FindAnyObjectByType<HomesteadCloudOverlayController>(FindObjectsInactive.Include);
            if (cloudController == null)
            {
                Debug.LogError("[FS1/Bake All] HomesteadCloudOverlayController not found in scene.");
                return;
            }

            groundBuilder.Build();
            cloudController.BakeStaticClouds();

            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            Debug.Log("[FS1/Bake All] Ground tiles and static clouds baked. Save the scene (Ctrl+S) to persist.");
        }
    }
}
