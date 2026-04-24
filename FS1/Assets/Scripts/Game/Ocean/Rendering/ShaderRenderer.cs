using UnityEngine;
using UnityEngine.UI;

namespace FS1.Game.Ocean.Rendering
{
    /// <summary>
    /// Mobile-optimized renderer: encodes tile indices into a small Texture2D,
    /// then uses Graphics.Blit with OceanTilemap.shader for a single draw call.
    /// Shader decodes each R-channel byte as a tile index and samples the tileset
    /// (columns = tile type, rows = time-of-day variants).
    /// </summary>
    public sealed class ShaderRenderer : MonoBehaviour, IWorldRenderer
    {
        [SerializeField]
        private RawImage display;

        [SerializeField]
        [Tooltip("Material using Shaders/OceanTilemap.shader")]
        private Material tilemapMaterial;

        private WorldTilemapData tilemap;
        private Texture2D tileset;
        private Texture2D indexTex;
        private RenderTexture renderTarget;
        private int lastViewW;
        private int lastViewH;
        private int tilesPerRow;

        private static readonly int PropTileset = Shader.PropertyToID("_TilesetTex");
        private static readonly int PropIndexTex = Shader.PropertyToID("_IndexTex");
        private static readonly int PropTilesetSize = Shader.PropertyToID("_TilesetSizeInTiles");
        private static readonly int PropTilesInView = Shader.PropertyToID("_TilesInView");
        private static readonly int PropTodOffset = Shader.PropertyToID("_TodOffset");

        public void Init(WorldTilemapData tilemapData, Texture2D tilesetTex)
        {
            tilemap = tilemapData;
            tileset = tilesetTex;
            tilesPerRow = tileset.width / OceanCoordConverter.TileSize;
        }

        public void Render(Vector2 camTilePos, Vector2 subPixelOffset, int viewW, int viewH, float zoom)
        {
            if (tilemapMaterial == null)
            {
                Debug.LogWarning("[ShaderRenderer] Material not assigned. Skipping render.");
                return;
            }

            EnsureTextures(viewW, viewH);

            int camX = Mathf.FloorToInt(camTilePos.x);
            int camY = Mathf.FloorToInt(camTilePos.y);

            var pixels = indexTex.GetRawTextureData<Color32>();

            // Unity Texture2D Y=0 is at the BOTTOM; the render quad's UV.y=0 is also bottom.
            // World row 0 (worldY = camY) should render at the TOP of the screen.
            // So we fill the index texture with the bottom-most row first, writing world-top
            // rows at the highest Y of the texture.
            for (int row = 0; row < viewH; row++)
            {
                int texRow = viewH - 1 - row;
                int worldY = camY + row;
                int rowBase = texRow * viewW;

                for (int col = 0; col < viewW; col++)
                {
                    int worldX = ((camX + col) % WorldTilemapData.Columns + WorldTilemapData.Columns)
                               % WorldTilemapData.Columns;
                    byte raw = tilemap.GetTile(worldX, worldY);
                    byte idx = (byte)OceanTileRemap.ToVisual(raw);
                    if (idx >= tilesPerRow) idx = 0;
                    pixels[rowBase + col] = new Color32(idx, 0, 0, 255);
                }
            }
            indexTex.Apply(false);

            float tilesetCols = tileset.width / (float)OceanCoordConverter.TileSize;
            float tilesetRows = tileset.height / (float)OceanCoordConverter.TileSize;

            tilemapMaterial.SetTexture(PropTileset, tileset);
            tilemapMaterial.SetTexture(PropIndexTex, indexTex);
            tilemapMaterial.SetVector(PropTilesetSize, new Vector4(tilesetCols, tilesetRows, 0f, 0f));
            tilemapMaterial.SetVector(PropTilesInView, new Vector4(viewW, viewH, 0f, 0f));
            tilemapMaterial.SetFloat(PropTodOffset, 0f); // daytime; TOD variants are future work

            Graphics.Blit(null, renderTarget, tilemapMaterial);
            display.texture = renderTarget;

            var rt = display.rectTransform;
            float texW = renderTarget.width * zoom;
            float texH = renderTarget.height * zoom;
            float parentH = (rt.parent as RectTransform)?.rect.height ?? Screen.height;
            rt.sizeDelta = new Vector2(texW, texH);
            rt.anchoredPosition = new Vector2(
                -subPixelOffset.x * zoom,
                parentH - texH + subPixelOffset.y * zoom);
        }

        private void EnsureTextures(int viewW, int viewH)
        {
            if (indexTex != null && lastViewW == viewW && lastViewH == viewH) return;

            if (indexTex != null) Destroy(indexTex);
            if (renderTarget != null) renderTarget.Release();

            // linear=true: indexTex stores raw byte indices (data), not colors.
            // Bilinear filter: the shader reads a smoothed 0..1 "landness" from neighboring
            // cells, so coastlines fade from ocean to land instead of stepping at tile edges.
            indexTex = new Texture2D(viewW, viewH, TextureFormat.RGBA32, false, true)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            renderTarget = new RenderTexture(
                viewW * OceanCoordConverter.TileSize,
                viewH * OceanCoordConverter.TileSize, 0, RenderTextureFormat.ARGB32)
            {
                filterMode = FilterMode.Point
            };

            lastViewW = viewW;
            lastViewH = viewH;
        }

        private void OnDestroy()
        {
            if (indexTex != null) Destroy(indexTex);
            if (renderTarget != null) renderTarget.Release();
        }
    }
}
