using System;
using UnityEngine;

namespace FS1.Game.World
{
    [CreateAssetMenu(
        fileName = "IslandConfig",
        menuName = "FS1/World/Island Config")]
    public sealed class IslandConfig : ScriptableObject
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

        public Color GetZoneColor(ZoneType zone)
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

        public ZoneType FindClosestZone(Color pixel)
        {
            float bestDistance = float.MaxValue;
            ZoneType bestZone = ZoneType.DeepWater;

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
        /// Maps a ZoneType to the corresponding TileType biome.
        /// </summary>
        public static TileType ZoneToTile(ZoneType zone)
        {
            if (IsNpcLand(zone))
            {
                return TileType.GrassLush;
            }

            switch (zone)
            {
                case ZoneType.DeepWater:
                    return TileType.DeepWater;
                case ZoneType.ShallowWater:
                    return TileType.Water;
                case ZoneType.Beach:
                    return TileType.Sand;
                case ZoneType.PlayerStart:
                case ZoneType.PlayerExpand1:
                case ZoneType.PlayerExpand2:
                    return TileType.GrassLush;
                case ZoneType.PlayerExpand3:
                case ZoneType.PlayerExpand4:
                    return TileType.Jungle;
                case ZoneType.PlayerExpand5:
                case ZoneType.PlayerExpand6:
                    return TileType.GrassSparse;
                case ZoneType.PlayerExpand7:
                case ZoneType.PlayerExpand8:
                    return TileType.RockyGround;
                case ZoneType.SharedFacility:
                    return TileType.GrassSparse;
                case ZoneType.Dock:
                    return TileType.Dock;
                default:
                    return TileType.DeepWater;
            }
        }

        /// <summary>
        /// Returns true if the zone is any NPC land (NpcLand1~20).
        /// </summary>
        public static bool IsNpcLand(ZoneType zone)
        {
            return zone >= ZoneType.NpcLand1 && zone <= ZoneType.NpcLand20;
        }

        /// <summary>
        /// Maps a ZoneType to its base elevation level.
        /// </summary>
        public static int ZoneToElevation(ZoneType zone)
        {
            if (IsNpcLand(zone))
            {
                return 1;
            }

            switch (zone)
            {
                case ZoneType.DeepWater:
                case ZoneType.ShallowWater:
                    return -1;
                case ZoneType.Beach:
                case ZoneType.Dock:
                    return 0;
                case ZoneType.PlayerStart:
                case ZoneType.PlayerExpand1:
                case ZoneType.PlayerExpand2:
                    return 1;
                case ZoneType.PlayerExpand3:
                case ZoneType.PlayerExpand4:
                case ZoneType.PlayerExpand5:
                case ZoneType.PlayerExpand6:
                case ZoneType.SharedFacility:
                    return 2;
                case ZoneType.PlayerExpand7:
                case ZoneType.PlayerExpand8:
                    return 3;
                default:
                    return 0;
            }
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
                new ZoneColorEntry(ZoneType.DeepWater, HexColor("000080")),
                new ZoneColorEntry(ZoneType.ShallowWater, HexColor("4488CC")),
                new ZoneColorEntry(ZoneType.Beach, HexColor("FFD700")),
                new ZoneColorEntry(ZoneType.PlayerStart, HexColor("00FF00")),
                new ZoneColorEntry(ZoneType.PlayerExpand1, HexColor("008080")),
                new ZoneColorEntry(ZoneType.PlayerExpand2, HexColor("008080")),
                new ZoneColorEntry(ZoneType.PlayerExpand3, HexColor("CCCC00")),
                new ZoneColorEntry(ZoneType.PlayerExpand4, HexColor("CCCC00")),
                new ZoneColorEntry(ZoneType.PlayerExpand5, HexColor("808000")),
                new ZoneColorEntry(ZoneType.PlayerExpand6, HexColor("808000")),
                new ZoneColorEntry(ZoneType.PlayerExpand7, HexColor("ADFF2F")),
                new ZoneColorEntry(ZoneType.PlayerExpand8, HexColor("ADFF2F")),
                new ZoneColorEntry(ZoneType.NpcLand1, HexColor("FF6600")),
                new ZoneColorEntry(ZoneType.SharedFacility, HexColor("FF00FF")),
                new ZoneColorEntry(ZoneType.Dock, HexColor("8B4513")),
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
            private ZoneType zone;

            [SerializeField]
            private Color color;

            public ZoneType Zone => zone;
            public Color Color => color;

            public ZoneColorEntry(ZoneType zone, Color color)
            {
                this.zone = zone;
                this.color = color;
            }
        }
    }
}
