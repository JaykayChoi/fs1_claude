using UnityEngine;

using FS1.Game.World.Homestead;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Archive
{
    /// <summary>
    /// Loads pre-rendered section images as ground visuals.
    /// Supports both single-image and multi-section (4x4 grid) modes.
    /// </summary>
    [System.Obsolete("TopDown view is archived - do not extend.", error: false)]
    public sealed class IslandSectionRendererTopDown : MonoBehaviour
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
