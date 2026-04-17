using UnityEngine;
using FS1.Core.Config;

namespace FS1.Game.World
{
    /// <summary>
    /// Runtime counterpart to the editor PlayModeGridSwitcher. Attached to the
    /// Grid GameObject in MainScene so the scene works correctly when loaded
    /// from BootstrapScene (where the editor hook never touches MainScene's
    /// Grid) and in standalone builds.
    ///
    /// Awake runs before any Start methods, so IslandTilemapBuilder sees the
    /// correct cellLayout/cellSize when it builds the world.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class RuntimeGridSwitcher : MonoBehaviour
    {
        private const string ConfigResourcePath = "Config/GameConfig";

        private void Awake()
        {
            var grid = GetComponent<Grid>();
            if (grid == null)
            {
                Debug.LogWarning(
                    "[RuntimeGridSwitcher] No Grid component on this GameObject");
                return;
            }

            var config = Resources.Load<GameConfig>(ConfigResourcePath);
            if (config == null)
            {
                Debug.LogWarning(
                    "[RuntimeGridSwitcher] GameConfig not found at Resources/"
                    + ConfigResourcePath);
                return;
            }

            if (config.viewMode == ViewMode.QuarterView)
            {
                grid.cellLayout = GridLayout.CellLayout.Isometric;
                grid.cellSize = new Vector3(1f, 0.5f, 0f);
            }
            else
            {
                grid.cellLayout = GridLayout.CellLayout.Rectangle;
                grid.cellSize = new Vector3(1f, 1f, 0f);
            }

            Debug.Log($"[FS1] Runtime Grid → {config.viewMode}");
        }
    }
}
