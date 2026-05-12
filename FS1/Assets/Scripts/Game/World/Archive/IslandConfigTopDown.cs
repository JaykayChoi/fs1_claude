using System;
using UnityEngine;

using FS1.Game.World.Homestead;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Archive
{
    [CreateAssetMenu(
        fileName = "IslandConfigTopDown",
        menuName = "FS1/World/Island Config")]
    [System.Obsolete("TopDown view is archived - do not extend.", error: false)]
    public sealed class IslandConfigTopDown : ScriptableObject
    {
        [Header("Island Size")]
        [Tooltip("Total island grid width in tiles.")]
        [SerializeField]
        private int totalWidth = 128;

        [Tooltip("Total island grid height in tiles.")]
        [SerializeField]
        private int totalHeight = 128;

        [Header("Expansion")]
        [Tooltip("Number of expansion levels (1~8).")]
        [SerializeField, Range(1, 8)]
        private int expansionLevels = 8;

        [Tooltip("Max expansion multiplier relative to initial land.")]
        [SerializeField, Range(2, 20)]
        private int expansionMultiplier = 10;

        [Header("Zone Colors (for AI image parsing)")]
        [SerializeField]
        private ZoneColorEntry[] zoneColors = DefaultZoneColors();

        public int TotalWidth => totalWidth;
        public int TotalHeight => totalHeight;
        public int ExpansionLevels => expansionLevels;
        public int ExpansionMultiplier => expansionMultiplier;

        public Color GetZoneColor(ZoneTypeTopDown zone)
        {
            foreach (ZoneColorEntry entry in zoneColors)
            {
                if (entry.Zone == zone)
                {
                    return entry.Color;
                }
            }

            return Color.black;
        }

        public ZoneTypeTopDown FindClosestZone(Color pixel)
        {
            float bestDistance = float.MaxValue;
            ZoneTypeTopDown bestZone = ZoneTypeTopDown.DeepWater;

            foreach (ZoneColorEntry entry in zoneColors)
            {
                float dist = ColorDistanceSq(pixel, entry.Color);
                if (dist < bestDistance)
                {
                    bestDistance = dist;
                    bestZone = entry.Zone;
                }
            }

            return bestZone;
        }

        /// <summary>
        /// Maps a ZoneTypeTopDown to the corresponding TileTypeTopDown biome.
        /// All land zones map to Grass; Beach maps to Sand; Dock maps to Dock; water zones map to Water/DeepWater.
        /// </summary>
        public static TileTypeTopDown ZoneToTile(ZoneTypeTopDown zone)
        {
            switch (zone)
            {
                case ZoneTypeTopDown.DeepWater:
                    return TileTypeTopDown.DeepWater;
                case ZoneTypeTopDown.ShallowWater:
                    return TileTypeTopDown.Water;
                case ZoneTypeTopDown.Beach:
                    return TileTypeTopDown.Sand;
                case ZoneTypeTopDown.Dock:
                    return TileTypeTopDown.Dock;
                default:
                    return TileTypeTopDown.Grass;
            }
        }

        /// <summary>
        /// Returns true if the zone is any NPC land (NpcLand1~20).
        /// </summary>
        public static bool IsNpcLand(ZoneTypeTopDown zone)
        {
            return zone >= ZoneTypeTopDown.NpcLand1 && zone <= ZoneTypeTopDown.NpcLand20;
        }

        private static float ColorDistanceSq(Color a, Color b)
        {
            float dr = a.r - b.r;
            float dg = a.g - b.g;
            float db = a.b - b.b;
            return dr * dr + dg * dg + db * db;
        }

        private static ZoneColorEntry[] DefaultZoneColors()
        {
            return new[]
            {
                new ZoneColorEntry(ZoneTypeTopDown.DeepWater, HexColor("000080")),
                new ZoneColorEntry(ZoneTypeTopDown.ShallowWater, HexColor("4488CC")),
                new ZoneColorEntry(ZoneTypeTopDown.Beach, HexColor("FFD700")),
                new ZoneColorEntry(ZoneTypeTopDown.PlayerStart, HexColor("00FF00")),
                new ZoneColorEntry(ZoneTypeTopDown.PlayerExpand1, HexColor("008080")),
                new ZoneColorEntry(ZoneTypeTopDown.PlayerExpand2, HexColor("008080")),
                new ZoneColorEntry(ZoneTypeTopDown.PlayerExpand3, HexColor("CCCC00")),
                new ZoneColorEntry(ZoneTypeTopDown.PlayerExpand4, HexColor("CCCC00")),
                new ZoneColorEntry(ZoneTypeTopDown.PlayerExpand5, HexColor("808000")),
                new ZoneColorEntry(ZoneTypeTopDown.PlayerExpand6, HexColor("808000")),
                new ZoneColorEntry(ZoneTypeTopDown.PlayerExpand7, HexColor("ADFF2F")),
                new ZoneColorEntry(ZoneTypeTopDown.PlayerExpand8, HexColor("ADFF2F")),
                new ZoneColorEntry(ZoneTypeTopDown.NpcLand1, HexColor("FF6600")),
                new ZoneColorEntry(ZoneTypeTopDown.SharedFacility, HexColor("FF00FF")),
                new ZoneColorEntry(ZoneTypeTopDown.Dock, HexColor("8B4513")),
            };
        }

        private static Color HexColor(string hex)
        {
            ColorUtility.TryParseHtmlString($"#{hex}", out Color color);
            return color;
        }

        [Serializable]
        public struct ZoneColorEntry
        {
            [SerializeField]
            private ZoneTypeTopDown zone;

            [SerializeField]
            private Color color;

            public ZoneTypeTopDown Zone => zone;
            public Color Color => color;

            public ZoneColorEntry(ZoneTypeTopDown zone, Color color)
            {
                this.zone = zone;
                this.color = color;
            }
        }
    }
}
