// =============================================================================
// ARCHIVED — QuarterView (isometric, 2:1 diamond grid) variant.
//
// This file is the QV counterpart of IslandSectionRenderer.cs. It is preserved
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

namespace FS1.Game.World
{
    /// <summary>
    /// Loads pre-rendered section images as ground visuals.
    /// Supports both single-image and multi-section (4x4 grid) modes.
    /// </summary>
    [System.Obsolete("QuarterView is archived — do not extend. Modify the TopDown counterpart instead.", error: false)]
    public sealed class IslandSectionRendererQV : MonoBehaviour
    {
        [SerializeField]
        private int gridCols = 4;

        [SerializeField]
        private int gridRows = 4;

        /// <summary>
        /// Creates section sprite GameObjects covering the full map.
        /// Loads from Resources/Art/Sections/section_r{row}_c{col}.
        /// PPU is calculated so each section covers (mapWidth/gridCols) tiles.
        /// </summary>
        public void BuildSections(int mapWidth, int mapHeight)
        {
            ClearSections();

            int tilesPerCol = mapWidth / gridCols;
            int tilesPerRow = mapHeight / gridRows;
            int halfW = mapWidth / 2;
            int halfH = mapHeight / 2;

            for (int row = 0; row < gridRows; row++)
            {
                for (int col = 0; col < gridCols; col++)
                {
                    string path = $"Art/Sections/section_r{row}_c{col}";
                    Texture2D texture = Resources.Load<Texture2D>(path);

                    if (texture == null)
                    {
                        Debug.LogWarning(
                            $"Section texture not found: {path}");
                        continue;
                    }

                    float ppu = (float)texture.width / tilesPerCol;

                    var go = new GameObject($"Section_r{row}_c{col}");
                    go.transform.SetParent(transform, false);

                    Sprite sprite = Sprite.Create(
                        texture,
                        new Rect(0, 0, texture.width, texture.height),
                        Vector2.zero,
                        ppu);

                    var sr = go.AddComponent<SpriteRenderer>();
                    sr.sprite = sprite;
                    sr.sortingLayerName = "Default";
                    sr.sortingOrder = 0;

                    float worldX = col * tilesPerCol - halfW;
                    float worldY = row * tilesPerRow - halfH;
                    go.transform.position =
                        new Vector3(worldX, worldY, 0f);
                }
            }
        }

        /// <summary>
        /// Destroys all child GameObjects.
        /// </summary>
        public void ClearSections()
        {
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                Object.Destroy(transform.GetChild(i).gameObject);
            }
        }
    }
}
