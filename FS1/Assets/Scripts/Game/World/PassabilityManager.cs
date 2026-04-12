using UnityEngine;
using UnityEngine.Tilemaps;

namespace FS1.Game.World
{
    /// <summary>
    /// Centralized manager for tile passability.
    /// Controls which tiles are blocked (water, objects, buildings)
    /// by placing/removing invisible tiles on the collider tilemap.
    /// </summary>
    public sealed class PassabilityManager : MonoBehaviour
    {
        [SerializeField]
        private Tilemap colliderTilemap;

        private Tile blockingTile;

        /// <summary>
        /// Singleton accessor. Set during Awake.
        /// </summary>
        public static PassabilityManager Instance { get; private set; }

        private void Awake()
        {
            Instance = this;
            CreateBlockingTile();
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        /// <summary>
        /// Marks a tile position as blocked (impassable).
        /// </summary>
        public void SetBlocked(int x, int y, string source = "")
        {
            var pos = new Vector3Int(x, y, 0);
            if (colliderTilemap.GetTile(pos) == null)
            {
                colliderTilemap.SetTile(pos, blockingTile);
            }
        }

        /// <summary>
        /// Marks a tile position as passable (removes blocking).
        /// </summary>
        public void SetPassable(int x, int y)
        {
            var pos = new Vector3Int(x, y, 0);
            colliderTilemap.SetTile(pos, null);
        }

        /// <summary>
        /// Returns true if the tile at (x, y) is blocked.
        /// </summary>
        public bool IsBlocked(int x, int y)
        {
            var pos = new Vector3Int(x, y, 0);
            return colliderTilemap.GetTile(pos) != null;
        }

        /// <summary>
        /// Blocks all impassable tiles during island build.
        /// Called by IslandTilemapBuilder after tile placement.
        /// </summary>
        public void BlockImpassableTiles(
            TileType[,] tileData, int width, int height, int halfW, int halfH)
        {
            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    if (IsImpassableTile(tileData[x, y]))
                    {
                        SetBlocked(x - halfW, y - halfH, "impassable");
                    }
                }
            }
        }

        private static bool IsImpassableTile(TileType tileType)
        {
            return tileType == TileType.Water
                || tileType == TileType.DeepWater
                || tileType == TileType.Cliff;
        }

        private void CreateBlockingTile()
        {
            blockingTile = ScriptableObject.CreateInstance<Tile>();
            var tex = new Texture2D(64, 64, TextureFormat.RGBA32, false);
            var clear = new Color32(0, 0, 0, 0);
            var pixels = new Color32[64 * 64];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = clear;
            }
            tex.SetPixels32(pixels);
            tex.Apply();
            blockingTile.sprite = Sprite.Create(
                tex, new Rect(0, 0, 64, 64),
                new Vector2(0.5f, 0.5f), 64f);
            blockingTile.colliderType = Tile.ColliderType.Grid;
        }
    }
}
