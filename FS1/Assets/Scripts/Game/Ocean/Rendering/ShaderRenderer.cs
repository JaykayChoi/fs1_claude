using FS1.Core.Ocean;
using UnityEngine;
using UnityEngine.UI;

namespace FS1.Game.Ocean.Rendering
{
    /// <summary>
    /// Screen-space tilemap renderer. Uploads the entire world as a binary land mask
    /// once to GPU; a fragment shader reverses each output pixel's UV back to a world
    /// tile and samples the mask. RenderTexture is not used — the material is assigned
    /// directly to the RawImage so the UI quad is shaded on-the-fly.
    ///
    /// Pros over the previous indexTex+Blit design:
    ///  - Fixed memory footprint (~2.3 MB R8 mask), independent of zoom.
    ///  - Zero CPU per-frame work (no index texture upload).
    ///  - Single draw call (no intermediate Blit).
    ///  - Sub-pixel scroll is inherent in fractional worldTile coordinates.
    /// </summary>
    public sealed class ShaderRenderer : MonoBehaviour, IWorldRenderer
    {
        [SerializeField]
        private RawImage display;

        [SerializeField]
        [Tooltip("Material using Shaders/OceanTilemap.shader")]
        private Material tilemapMaterial;

        private Texture2D tileset;
        private Texture2D landMaskTex;

        private static readonly int PropMainTex        = Shader.PropertyToID("_MainTex");
        private static readonly int PropTileset        = Shader.PropertyToID("_TilesetTex");
        private static readonly int PropLandMask       = Shader.PropertyToID("_LandMaskTex");
        private static readonly int PropTilesetSize   = Shader.PropertyToID("_TilesetSizeInTiles");
        private static readonly int PropWorldSize      = Shader.PropertyToID("_WorldSize");
        private static readonly int PropCameraWorldPos = Shader.PropertyToID("_CameraWorldPos");
        private static readonly int PropViewTilesSize  = Shader.PropertyToID("_ViewTilesSize");
        private static readonly int PropTodOffset      = Shader.PropertyToID("_TodOffset");

        public void Init(WorldTilemapData tilemapData, Texture2D tilesetTex)
        {
            tileset = tilesetTex;
            landMaskTex = BuildBinaryLandMask(tilemapData);

            if (tilemapMaterial == null)
            {
                Debug.LogError("[ShaderRenderer] Material not assigned. Map will not render.");
                return;
            }

            float tilesetCols = tileset.width / (float)OceanCoordConverter.TileSize;
            float tilesetRows = tileset.height / (float)OceanCoordConverter.TileSize;

            tilemapMaterial.SetTexture(PropTileset, tileset);
            tilemapMaterial.SetTexture(PropLandMask, landMaskTex);
            tilemapMaterial.SetVector(PropTilesetSize, new Vector4(tilesetCols, tilesetRows, 0f, 0f));
            tilemapMaterial.SetVector(PropWorldSize,
                new Vector4(WorldTilemapData.Columns, WorldTilemapData.Rows, 0f, 0f));
            tilemapMaterial.SetFloat(PropTodOffset, 0f);

            // UGUI auto-binds display.texture to the material's _MainTex slot. We set
            // tileset as a placeholder so RawImage has a non-null texture (required to
            // draw); the shader's _MainTex is declared but unused.
            tilemapMaterial.SetTexture(PropMainTex, tileset);

            // RawImage stretches to fill its parent canvas.
            var rt = display.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = Vector2.zero;
            rt.anchoredPosition = Vector2.zero;

            display.material = tilemapMaterial;
            display.texture = tileset;   // placeholder; see _MainTex note above
        }

        public void Render(Vector2 camTilePos, Vector2 subPixelOffset, int viewW, int viewH, float zoom)
        {
            // viewW, viewH, subPixelOffset are legacy parameters kept for IWorldRenderer
            // compatibility. The screen-space shader reconstructs everything from
            // camTilePos + zoom + the live Screen dimensions.
            _ = subPixelOffset; _ = viewW; _ = viewH;

            if (tilemapMaterial == null) return;

            float ts = OceanCoordConverter.TileSize;
            tilemapMaterial.SetVector(PropCameraWorldPos,
                new Vector4(camTilePos.x, camTilePos.y, 0f, 0f));
            tilemapMaterial.SetVector(PropViewTilesSize, new Vector4(
                Screen.width / (ts * zoom),
                Screen.height / (ts * zoom), 0f, 0f));
        }

        /// <summary>
        /// Builds a full-world R8 mask: 255 for land, 0 for ocean. Y is flipped at
        /// upload (texY = rows-1-worldY) so the texture reads right-side-up in Frame
        /// Debugger. X uses Repeat for longitude wrap-around; Y uses Clamp so the
        /// poles don't stitch to each other.
        /// </summary>
        private static Texture2D BuildBinaryLandMask(WorldTilemapData data)
        {
            int cols = WorldTilemapData.Columns;
            int rows = WorldTilemapData.Rows;

            var tex = new Texture2D(cols, rows, TextureFormat.R8, false, true)
            {
                filterMode = FilterMode.Bilinear,
                wrapModeU = TextureWrapMode.Repeat,
                wrapModeV = TextureWrapMode.Clamp
            };

            var px = tex.GetRawTextureData<byte>();
            for (int y = 0; y < rows; y++)
            {
                int texY = rows - 1 - y;
                int texBase = texY * cols;
                for (int x = 0; x < cols; x++)
                {
                    byte raw = data.GetTile(x, y);
                    px[texBase + x] = raw >= WorldTilemapData.LandByteThreshold ? (byte)255 : (byte)0;
                }
            }
            tex.Apply(false);
            return tex;
        }

        private void OnDestroy()
        {
            if (landMaskTex != null)
            {
                Destroy(landMaskTex);
                landMaskTex = null;
            }
        }
    }
}
