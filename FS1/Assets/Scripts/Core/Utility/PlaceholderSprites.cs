using UnityEngine;

namespace FS1.Core.Utility
{
    public static class PlaceholderSprites
    {
        public static Sprite CreateColoredSquare(int size, Color color)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            texture.filterMode = FilterMode.Point;

            var pixels = new Color[size * size];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = color;
            }

            texture.SetPixels(pixels);
            texture.Apply();

            return Sprite.Create(
                texture,
                new Rect(0, 0, size, size),
                new Vector2(0.5f, 0.5f),
                size
            );
        }

        public static Sprite CreateCircleSprite(
            int size, Color bodyColor, Color indicatorColor)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            texture.filterMode = FilterMode.Point;

            float center = size / 2f;
            float radius = size / 2f - 1f;
            float indicatorRadius = size / 6f;
            float indicatorY = center + radius * 0.5f;

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - center;
                    float dy = y - center;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);

                    if (dist <= radius)
                    {
                        float idx = x - center;
                        float idy = y - indicatorY;
                        float indicatorDist = Mathf.Sqrt(idx * idx + idy * idy);

                        pixels[y * size + x] = indicatorDist <= indicatorRadius
                            ? indicatorColor
                            : bodyColor;
                    }
                    else
                    {
                        pixels[y * size + x] = Color.clear;
                    }
                }
            }

            texture.SetPixels(pixels);
            texture.Apply();

            return Sprite.Create(
                texture,
                new Rect(0, 0, size, size),
                new Vector2(0.5f, 0.5f),
                size
            );
        }
    }
}
