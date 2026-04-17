using UnityEditor;
using UnityEngine;
using FS1.Core.Config;

namespace FS1.Editor
{
    [InitializeOnLoad]
    public static class PlayModeGridSwitcher
    {
        static PlayModeGridSwitcher()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.ExitingEditMode)
            {
                return;
            }

            var config = AssetDatabase.LoadAssetAtPath<GameConfig>(
                "Assets/Resources/Config/GameConfig.asset");
            if (config == null)
            {
                return;
            }

            var grid = Object.FindAnyObjectByType<Grid>();
            if (grid == null)
            {
                return;
            }

            var so = new SerializedObject(grid);
            var layoutProp = so.FindProperty("m_CellLayout");
            var cellSizeProp = so.FindProperty("m_CellSize");

            if (config.viewMode == ViewMode.QuarterView)
            {
                layoutProp.enumValueIndex = 2; // Isometric
                cellSizeProp.vector3Value = new Vector3(1f, 0.5f, 0f);
            }
            else
            {
                layoutProp.enumValueIndex = 0; // Rectangle
                cellSizeProp.vector3Value = new Vector3(1f, 1f, 0f);
            }

            so.ApplyModifiedProperties();
            Debug.Log($"[FS1] Grid → {config.viewMode}");
        }
    }
}
