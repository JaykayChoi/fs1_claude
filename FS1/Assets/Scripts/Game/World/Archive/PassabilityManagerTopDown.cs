using UnityEngine;
using UnityEngine.Tilemaps;

using FS1.Game.World.Homestead;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Archive
{
    /// <summary>
    /// Centralized manager for tile passability.
    /// Controls which tiles are blocked (water, objects, buildings)
    /// by placing/removing invisible tiles on the collider tilemap.
    /// </summary>
    [System.Obsolete("TopDown view is archived - do not extend.", error: false)]
    public sealed class PassabilityManagerTopDown : MonoBehaviour
    {
        /// <summary>
        /// GameObject name for the runtime-created collision Grid.
        /// Other code looking up the main game Grid should skip this one.
        /// </summary>
        public const string FlatCollisionGridName = "FlatCollisionGrid";

        [SerializeField]
        private Tilemap colliderTilemap;

        private Tile blockingTile;

        /// <summary>
        /// Singleton accessor. Set during Awake.
        /// </summary>
        public static PassabilityManagerTopDown Instance { get; private set; }

        /// <summary>
        /// Finds the main game Grid, skipping the runtime flat collision grid.
        /// Use this instead of FindAnyObjectByType&lt;Grid&gt;() everywhere in
        /// gameplay code, because two Grids exist in the scene.
        /// </summary>
        public static Grid FindMainGameGrid()
        {
            Grid[] grids = Object.FindObjectsByType<Grid>(FindObjectsSortMode.None);
            foreach (Grid g in grids)
            {
                if (g.gameObject.name != FlatCollisionGridName)
                {
                    return g;
                }
            }
            return null;
        }

        private void Awake()
        {
            Instance = this;
            SetupColliderTilemap();
            CreateBlockingTile();
        }

        private void SetupColliderTilemap()
        {
            if (colliderTilemap != null)
            {
                colliderTilemap.gameObject.SetActive(false);
            }

            var gridGo = new GameObject(FlatCollisionGridName);
            gridGo.AddComponent<Grid>();

            var tilemapGo = new GameObject("FlatCollisionTilemap");
            tilemapGo.transform.SetParent(gridGo.transform, false);

            colliderTilemap = tilemapGo.AddComponent<Tilemap>();

            // Order matters for Composite + Tilemap collider setup:
            // Rigidbody2D first (static), then Tilemap/TilemapCollider2D,
            // then CompositeCollider2D, then set usedByComposite.
            var rb = tilemapGo.AddComponent<Rigidbody2D>();
            rb.bodyType = RigidbodyType2D.Static;

            var tilemapCollider = tilemapGo.AddComponent<TilemapCollider2D>();

            var composite = tilemapGo.AddComponent<CompositeCollider2D>();
            composite.geometryType = CompositeCollider2D.GeometryType.Polygons;

            tilemapCollider.usedByComposite = true;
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
        /// Returns the cell bounds of all tiles currently blocked. Use this
        /// to iterate every blocked tile, including ones outside the nominal
        /// passability grid (e.g. facility footprints that spill past the
        /// island edges).
        /// </summary>
        public BoundsInt GetBlockedBounds()
        {
            colliderTilemap.CompressBounds();
            return colliderTilemap.cellBounds;
        }

        /// <summary>
        /// Blocks all impassable tiles during island build.
        /// Called by IslandTilemapBuilderTopDown after tile placement.
        /// </summary>
        public void BlockImpassableTiles(
            TileTypeTopDown[,] tileData, int width, int height, int halfW, int halfH)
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

        private static bool IsImpassableTile(TileTypeTopDown tileType)
        {
            return tileType == TileTypeTopDown.Water
                || tileType == TileTypeTopDown.DeepWater
                || tileType == TileTypeTopDown.Cliff;
        }

        private void CreateBlockingTile()
        {
            blockingTile = ScriptableObject.CreateInstance<Tile>();
            const int spriteW = 64;
            const int spriteH = 64;
            var tex = new Texture2D(spriteW, spriteH, TextureFormat.RGBA32, false);
            var clear = new Color32(0, 0, 0, 0);
            var pixels = new Color32[spriteW * spriteH];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = clear;
            }
            tex.SetPixels32(pixels);
            tex.Apply();
            blockingTile.sprite = Sprite.Create(
                tex, new Rect(0, 0, spriteW, spriteH),
                new Vector2(0.5f, 0.5f), 64f);
            blockingTile.colliderType = Tile.ColliderType.Grid;
        }
    }
}
