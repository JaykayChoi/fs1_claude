// =============================================================================
// ARCHIVED — QuarterView (isometric, 2:1 diamond grid) variant.
//
// This file is the QV counterpart of PassabilityManager.cs. It is preserved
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
using UnityEngine.Tilemaps;

namespace FS1.Game.World
{
    /// <summary>
    /// Centralized manager for tile passability.
    /// Controls which tiles are blocked (water, objects, buildings)
    /// by placing/removing invisible tiles on the collider tilemap.
    /// </summary>
    [System.Obsolete("QuarterView is archived — do not extend. Modify the TopDown counterpart instead.", error: false)]
    public sealed class PassabilityManagerQV : MonoBehaviour
    {
        /// <summary>
        /// GameObject name for the runtime-created collision Grid.
        /// Other code looking up the main game Grid should skip this one.
        /// </summary>
        public const string FlatCollisionGridName = "IsoCollisionGrid";

        [SerializeField]
        private Tilemap colliderTilemap;

        private Tile blockingTile;

        /// <summary>
        /// Singleton accessor. Set during Awake.
        /// </summary>
        public static PassabilityManagerQV Instance { get; private set; }

        /// <summary>
        /// Finds the main game Grid (the isometric/rectangle game grid set up
        /// by RuntimeGridSwitcherQV), skipping the runtime flat collision grid.
        /// Use this instead of FindAnyObjectByType&lt;Grid&gt;() everywhere in
        /// gameplay code, because two Grids now exist in the scene.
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
            SetupIsoColliderTilemap();
            CreateBlockingTile();
        }

        /// <summary>
        /// Replaces the scene's colliderTilemap with a runtime-created
        /// Isometric-layout tilemap. Placing a blocking tile at grid cell
        /// (x, y) produces a diamond collider at the iso world position
        /// matching the game's iso grid (the same grid the character moves
        /// along). CompositeCollider2D is used to merge adjacent diamonds
        /// into a single smooth shape, avoiding the corner-snag artefacts
        /// that TilemapCollider2D alone produces on isometric tiles.
        /// </summary>
        private void SetupIsoColliderTilemap()
        {
            if (colliderTilemap != null)
            {
                colliderTilemap.gameObject.SetActive(false);
            }

            var gridGo = new GameObject(FlatCollisionGridName);
            var grid = gridGo.AddComponent<Grid>();
            grid.cellLayout = GridLayout.CellLayout.Isometric;
            grid.cellSize = new Vector3(1f, 0.5f, 0f);

            var tilemapGo = new GameObject("IsoCollisionTilemap");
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
        /// Called by IslandTilemapBuilderQV after tile placement.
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
            // Sprite must match the iso cell world footprint (cellSize 1x0.5)
            // at PPU=64 → 64x32 px. A 64x64 sprite would produce a 1x1 world
            // collider, i.e. twice the iso cell height, which bleeds past the
            // blocked cell into adjacent passable cells when CompositeCollider2D
            // merges shapes.
            blockingTile = ScriptableObject.CreateInstance<Tile>();
            const int spriteW = 64;
            const int spriteH = 32;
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
