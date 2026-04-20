// =============================================================================
// ARCHIVED — QuarterView (isometric, 2:1 diamond grid) variant.
//
// This file is the QV counterpart of PlayModeGridSwitcher.cs. It is preserved
// only as a frozen fallback for the legacy isometric scene (MainSceneQV.unity).
//
// DO NOT extend, refactor, or add features here. All new development happens
// on the TopDown variant. If you find a shared-logic bug that exists in both,
// patch the TopDown file and port the minimal fix here — keep this path quiet.
//
// Attached via [System.Obsolete] + #pragma warning disable 618 at the class.
// See .omc/plans/topdown-restoration-plan.md and .claude/memory/tile_grid_system.md.
// =============================================================================

#pragma warning disable 618
using UnityEditor;
using UnityEngine;
using FS1.Core.Config;

namespace FS1.Editor
{
    [InitializeOnLoad]
    [System.Obsolete("QuarterView is archived — do not extend. Modify the TopDown counterpart instead.", error: false)]
    public static class PlayModeGridSwitcherQV
    {
        static PlayModeGridSwitcherQV()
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

            layoutProp.enumValueIndex = 2; // Isometric
            cellSizeProp.vector3Value = new Vector3(1f, 0.5f, 0f);

            so.ApplyModifiedProperties();
            Debug.Log("[FS1] Grid QV → Isometric");
        }
    }
}
