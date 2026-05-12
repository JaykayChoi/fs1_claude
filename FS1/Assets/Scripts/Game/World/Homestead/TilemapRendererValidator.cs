using UnityEngine;
using UnityEngine.Tilemaps;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// Runtime validator. Logs a warning if a Y-sorted Tilemap is left in
    /// TilemapRenderer.Mode.Chunk (must be Individual for per-tile Y-sort).
    /// Also asserts that all expected sorting layers exist.
    /// </summary>
    public sealed class TilemapRendererValidator : MonoBehaviour
    {
        private void Start()
        {
            CheckSortingLayers();
            CheckTilemapRenderers();
        }

        private static void CheckSortingLayers()
        {
            string[] expected =
            {
                SortingLayerUtil.Ground,
                SortingLayerUtil.GameplayYSort,
                SortingLayerUtil.Foreground,
                SortingLayerUtil.UI,
            };

            for (int i = 0; i < expected.Length; i++)
            {
                if (!SortingLayerUtil.Exists(expected[i]))
                {
                    Debug.LogWarning(
                        $"[TilemapRendererValidator] Sorting layer '{expected[i]}' not found in TagManager.");
                }
            }
        }

        private static void CheckTilemapRenderers()
        {
            TilemapRenderer[] renderers = FindObjectsByType<TilemapRenderer>(FindObjectsSortMode.None);
            for (int i = 0; i < renderers.Length; i++)
            {
                TilemapRenderer r = renderers[i];
                if (r.sortingLayerName == SortingLayerUtil.GameplayYSort
                    && r.mode != TilemapRenderer.Mode.Individual)
                {
                    Debug.LogWarning(
                        $"[TilemapRendererValidator] '{r.name}' on layer GameplayYSort must use Mode.Individual for per-tile Y-sort. Currently: {r.mode}.");
                }
            }
        }
    }
}
