using UnityEngine;
using UnityEngine.Tilemaps;
using FS1.Core.Utility;

namespace FS1.Game.World
{
    public sealed class IslandTilemapBuilder : MonoBehaviour
    {
        [SerializeField]
        private int islandWidth = 64;

        [SerializeField]
        private int islandHeight = 64;

        [SerializeField]
        private Tilemap groundTilemap;

        [SerializeField]
        private Tilemap waterColliderTilemap;

        private const string GrassPath = "Art/Tiles/tile-grass";
        private const string SandPath = "Art/Tiles/tile-sand";
        private const string WaterPath = "Art/Tiles/tile-water";
        private const string DeepWaterPath = "Art/Tiles/tile-deepwater";

        private static readonly Color FallbackGrass = new Color(0.35f, 0.65f, 0.25f);
        private static readonly Color FallbackSand = new Color(0.86f, 0.78f, 0.55f);
        private static readonly Color FallbackWater = new Color(0.35f, 0.65f, 0.85f);
        private static readonly Color FallbackDeepWater = new Color(0.12f, 0.25f, 0.55f);

        private void Awake()
        {
            BuildIsland();
        }

        private void BuildIsland()
        {
            var tileData = IslandGenerator.Generate(islandWidth, islandHeight);

            var grassTile = CreateTile(GrassPath, FallbackGrass);
            var sandTile = CreateTile(SandPath, FallbackSand);
            var waterTile = CreateTile(WaterPath, FallbackWater);
            var deepWaterTile = CreateTile(DeepWaterPath, FallbackDeepWater);

            int halfW = islandWidth / 2;
            int halfH = islandHeight / 2;

            for (int x = 0; x < islandWidth; x++)
            {
                for (int y = 0; y < islandHeight; y++)
                {
                    var pos = new Vector3Int(x - halfW, y - halfH, 0);
                    var tileType = tileData[x, y];

                    switch (tileType)
                    {
                        case TileType.Grass:
                            groundTilemap.SetTile(pos, grassTile);
                            break;
                        case TileType.Sand:
                            groundTilemap.SetTile(pos, sandTile);
                            break;
                        case TileType.Water:
                            waterColliderTilemap.SetTile(pos, waterTile);
                            break;
                        case TileType.DeepWater:
                            waterColliderTilemap.SetTile(pos, deepWaterTile);
                            break;
                    }
                }
            }
        }

        private Tile CreateTile(string resourcePath, Color fallbackColor)
        {
            var tile = ScriptableObject.CreateInstance<Tile>();
            var texture = Resources.Load<Texture2D>(resourcePath);

            if (texture != null)
            {
                tile.sprite = Sprite.Create(
                    texture,
                    new Rect(0, 0, texture.width, texture.height),
                    new Vector2(0.5f, 0.5f),
                    texture.width
                );
            }
            else
            {
                tile.sprite = PlaceholderSprites.CreateColoredSquare(32, fallbackColor);
            }

            tile.color = Color.white;
            return tile;
        }
    }
}
