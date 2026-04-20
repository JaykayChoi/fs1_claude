// =============================================================================
// ARCHIVED — QuarterView (isometric, 2:1 diamond grid) variant.
//
// This file is the QV counterpart of RuntimeGridSwitcher.cs. It is preserved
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
using UnityEngine;
using FS1.Core.Config;

namespace FS1.Game.World
{
    /// <summary>
    /// Runtime counterpart to the editor PlayModeGridSwitcherQV. Attached to the
    /// Grid GameObject in MainSceneQV so the scene works correctly when loaded
    /// from BootstrapScene (where the editor hook never touches MainSceneQV's
    /// Grid) and in standalone builds.
    ///
    /// Awake runs before any Start methods, so IslandTilemapBuilderQV sees the
    /// correct cellLayout/cellSize when it builds the world.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    [System.Obsolete("QuarterView is archived — do not extend. Modify the TopDown counterpart instead.", error: false)]
    public sealed class RuntimeGridSwitcherQV : MonoBehaviour
    {
        private const string ConfigResourcePath = "Config/GameConfig";

        private void Awake()
        {
            var grid = GetComponent<Grid>();
            if (grid == null)
            {
                Debug.LogWarning(
                    "[RuntimeGridSwitcherQV] No Grid component on this GameObject");
                return;
            }

            var config = Resources.Load<GameConfig>(ConfigResourcePath);
            if (config == null)
            {
                Debug.LogWarning(
                    "[RuntimeGridSwitcherQV] GameConfig not found at Resources/"
                    + ConfigResourcePath);
                return;
            }

            grid.cellLayout = GridLayout.CellLayout.Isometric;
            grid.cellSize = new Vector3(1f, 0.5f, 0f);

            Debug.Log("[FS1] Runtime Grid QV → Isometric");
        }
    }
}
