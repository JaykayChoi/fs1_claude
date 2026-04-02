using UnityEngine;

namespace FS1.Game.World
{
    public static class IslandGenerator
    {
        public static TileType[,] Generate(int width, int height)
        {
            var tiles = new TileType[width, height];
            float centerX = width / 2f;
            float centerY = height / 2f;
            float maxRadius = Mathf.Min(width, height) / 2f;

            float noiseScale = 0.08f;
            float noiseOffsetX = Random.Range(0f, 1000f);
            float noiseOffsetY = Random.Range(0f, 1000f);

            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    float dx = (x - centerX) / maxRadius;
                    float dy = (y - centerY) / maxRadius;
                    float distance = Mathf.Sqrt(dx * dx + dy * dy);

                    float noise = Mathf.PerlinNoise(
                        x * noiseScale + noiseOffsetX,
                        y * noiseScale + noiseOffsetY
                    ) * 0.3f;

                    float elevation = 1f - distance + noise;

                    if (elevation > 0.55f)
                    {
                        tiles[x, y] = TileType.Grass;
                    }
                    else if (elevation > 0.45f)
                    {
                        tiles[x, y] = TileType.Sand;
                    }
                    else if (elevation > 0.3f)
                    {
                        tiles[x, y] = TileType.Water;
                    }
                    else
                    {
                        tiles[x, y] = TileType.DeepWater;
                    }
                }
            }

            return tiles;
        }
    }
}
