using FS1.Core.Ocean;
using UnityEngine;
using UnityEngine.UI;

namespace FS1.Game.Ocean.Rendering
{
    /// <summary>
    /// Reference-parity renderer: ports canvas drawImage() tile-by-tile approach.
    /// Uses Graphics.CopyTexture for each visible tile. O(viewW*viewH) calls per frame.
    /// Best used in editor/desktop; ShaderRenderer is preferred for mobile.
    /// </summary>
    public sealed class CopyTextureRenderer : MonoBehaviour, IWorldRenderer
    {
        [SerializeField]
        private RawImage display;

        private WorldTilemapData tilemap;
        private Texture2D tileset;
        private Texture2D renderTex;
        private int lastViewW;
        private int lastViewH;

        public void Init(WorldTilemapData tilemapData, Texture2D tilesetTex)
        {
            tilemap = tilemapData;
            tileset = tilesetTex;
        }

        public void Render(Vector2 camTilePos, Vector2 subPixelOffset, int viewW, int viewH, float zoom)
        {
            EnsureTexture(viewW, viewH);

            int camX = Mathf.FloorToInt(camTilePos.x);
            int camY = Mathf.FloorToInt(camTilePos.y);
            int ts = OceanCoordConverter.TileSize;
            int tilesPerRow = tileset.width / ts;           // 64

            // Reference (map.ts drawImage): tileset row = time-of-day offset.
            // Columns 0..tilesPerRow-1 = tile types. tilesetOffset=0 selects daytime (top of PNG).
            const int tilesetOffset = 0;
            int srcY = tileset.height - (tilesetOffset + 1) * ts;

            for (int row = 0; row < viewH; row++)
            {
                for (int col = 0; col < viewW; col++)
                {
                    int worldX = ((camX + col) % WorldTilemapData.Columns + WorldTilemapData.Columns)
                               % WorldTilemapData.Columns;
                    int worldY = camY + row;

                    byte raw = tilemap.GetTile(worldX, worldY);
                    int tileIdx = OceanTileRemap.ToVisual(raw);
                    if (tileIdx >= tilesPerRow) continue;

                    int srcX = tileIdx * ts;
                    int dstX = col * ts;
                    int dstY = renderTex.height - (row + 1) * ts;

                    if (srcY >= 0 && dstY >= 0)
                    {
                        Graphics.CopyTexture(tileset, 0, 0, srcX, srcY, ts, ts,
                            renderTex, 0, 0, dstX, dstY);
                    }
                }
            }

            var rt = display.rectTransform;
            float texW = renderTex.width * zoom;
            float texH = renderTex.height * zoom;
            float parentH = (rt.parent as RectTransform)?.rect.height ?? Screen.height;
            rt.sizeDelta = new Vector2(texW, texH);
            // Display covers screen with extra padding hidden off-screen:
            //   top extends subPixelOffset above screen top, bottom = parentH - texH + subOffset
            rt.anchoredPosition = new Vector2(
                -subPixelOffset.x * zoom,
                parentH - texH + subPixelOffset.y * zoom);
        }

        private void EnsureTexture(int viewW, int viewH)
        {
            if (renderTex != null && lastViewW == viewW && lastViewH == viewH) return;

            if (renderTex != null) Destroy(renderTex);

            renderTex = new Texture2D(
                viewW * OceanCoordConverter.TileSize,
                viewH * OceanCoordConverter.TileSize,
                TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point
            };

            display.texture = renderTex;

            lastViewW = viewW;
            lastViewH = viewH;
        }

        private void OnDestroy()
        {
            if (renderTex != null) Destroy(renderTex);
        }
    }
}
