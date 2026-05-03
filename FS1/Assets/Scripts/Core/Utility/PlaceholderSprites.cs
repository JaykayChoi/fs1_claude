using System.Collections.Generic;
using UnityEngine;

namespace FS1.Core.Utility
{
    public static class PlaceholderSprites
    {
        private const int DefaultFacilitySize = 64;
        private const float DefaultFacilityPivotY = 0f;
        private const float DefaultFacilityPpu = 64f;

        private static readonly Dictionary<string, Sprite> FacilityCache = new Dictionary<string, Sprite>();

        /// <summary>
        /// Returns a stable, code-keyed colored placeholder for a facility whose
        /// art was deleted in the QV migration. Foot-pivot, 64 PPU.
        /// </summary>
        public static Sprite For(string code)
        {
            if (string.IsNullOrEmpty(code))
            {
                code = "_default";
            }

            if (FacilityCache.TryGetValue(code, out Sprite cached) && cached != null)
            {
                return cached;
            }

            int hash = code.GetHashCode();
            float hue = Mathf.Repeat((hash & 0x3FF) / 1024f, 1f);
            Color tint = Color.HSVToRGB(hue, 0.65f, 0.85f);

            Texture2D texture = new Texture2D(
                DefaultFacilitySize, DefaultFacilitySize, TextureFormat.RGBA32, false);
            texture.filterMode = FilterMode.Point;

            Color[] pixels = new Color[DefaultFacilitySize * DefaultFacilitySize];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = tint;
            }
            for (int x = 0; x < DefaultFacilitySize; x++)
            {
                pixels[x] = Color.black;
                pixels[(DefaultFacilitySize - 1) * DefaultFacilitySize + x] = Color.black;
            }
            for (int y = 0; y < DefaultFacilitySize; y++)
            {
                pixels[y * DefaultFacilitySize] = Color.black;
                pixels[y * DefaultFacilitySize + (DefaultFacilitySize - 1)] = Color.black;
            }
            texture.SetPixels(pixels);
            texture.Apply();

            Sprite sprite = Sprite.Create(
                texture,
                new Rect(0, 0, DefaultFacilitySize, DefaultFacilitySize),
                new Vector2(0.5f, DefaultFacilityPivotY),
                DefaultFacilityPpu);
            sprite.name = $"Placeholder_{code}";
            FacilityCache[code] = sprite;
            return sprite;
        }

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
