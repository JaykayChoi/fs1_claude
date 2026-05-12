// UNUSED: Legacy feature map system. Superseded by passability.json + section rendering.
// Data file moved to: backup/legacy-feature-map/
using System;
using System.Collections.Generic;
using UnityEngine;

using FS1.Game.World.Homestead;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Archive
{
    /// <summary>
    /// Converts a FeatureMapDataTopDown definition into a fully populated IslandDataTopDown.
    /// </summary>
    [System.Obsolete("TopDown view is archived - do not extend.", error: false)]
    public static class FeatureMapGeneratorTopDown
    {
        /// <summary>
        /// Generates a fully populated IslandDataTopDown from a FeatureMapDataTopDown definition.
        /// </summary>
        public static IslandDataTopDown Generate(FeatureMapDataTopDown map, int width, int height)
        {
            var data = new IslandDataTopDown(width, height);

            // Default all tiles to deep water.
            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    data.SetZone(x, y, ZoneTypeTopDown.DeepWater);
                }
            }

            AssignZones(map, data, width, height);
            data.DeriveTilesFromZones();
            ApplyRegionTerrain(map, data, width, height);
            ApplyGlobalTerrain(map, data);
            SetSpecialPositions(map, data);

            return data;
        }

        private static void AssignZones(
            FeatureMapDataTopDown map, IslandDataTopDown data, int width, int height)
        {
            if (map.regions == null)
            {
                return;
            }

            // First pass: assign all non-expand zones and collect expand candidates.
            var expandCandidates = new List<(FeatureRegion region, Vector2Int center)>();
            int npcCounter = 0;

            // Determine player start center for distance sorting.
            Vector2Int playerStartCenter = map.playerStart != null
                ? ComputeCenter(map.playerStart)
                : Vector2Int.zero;

            foreach (FeatureRegion region in map.regions)
            {
                if (region.rect == null)
                {
                    continue;
                }

                ZoneTypeTopDown zone = DetermineZone(region, ref npcCounter, ref expandCandidates);

                if (zone != ZoneTypeTopDown.PlayerExpand1)
                {
                    FillRegion(data, region.rect, zone, width, height);
                }
            }

            // Assign PlayerStart from top-level field if set.
            if (map.playerStart != null)
            {
                FillRegion(data, map.playerStart, ZoneTypeTopDown.PlayerStart, width, height);
            }

            // Assign dock from top-level field if set.
            if (map.dock != null)
            {
                FillRegion(data, map.dock, ZoneTypeTopDown.Dock, width, height);
            }

            // Second pass: assign PlayerExpand1~8 sorted by distance from player start.
            if (expandCandidates.Count > 0)
            {
                expandCandidates.Sort((a, b) =>
                {
                    float distA = DistanceSq(a.center, playerStartCenter);
                    float distB = DistanceSq(b.center, playerStartCenter);
                    return distA.CompareTo(distB);
                });

                for (int i = 0; i < expandCandidates.Count; i++)
                {
                    int expandIndex = Mathf.Clamp(i + 1, 1, 8);
                    ZoneTypeTopDown expandZone = ZoneTypeTopDown.PlayerExpand1 + (expandIndex - 1);
                    FeatureRegion region = expandCandidates[i].region;
                    FillRegion(data, region.rect, expandZone, width, height);
                }
            }
        }

        private static ZoneTypeTopDown DetermineZone(
            FeatureRegion region,
            ref int npcCounter,
            ref List<(FeatureRegion, Vector2Int)> expandCandidates)
        {
            // Boolean fields take priority over flags list.
            if (region.isPlayerStart)
            {
                return ZoneTypeTopDown.PlayerStart;
            }

            if (region.isDock)
            {
                return ZoneTypeTopDown.Dock;
            }

            if (region.isNpcSettlement)
            {
                npcCounter++;
                int index = Mathf.Clamp(npcCounter, 1, 20);
                return ZoneTypeTopDown.NpcLand1 + (index - 1);
            }

            // Check terrain-based zones.
            if (!string.IsNullOrEmpty(region.terrain))
            {
                if (Enum.TryParse(region.terrain, true, out TileTypeTopDown tileType))
                {
                    if (tileType == TileTypeTopDown.DeepWater)
                    {
                        return ZoneTypeTopDown.DeepWater;
                    }

                    if (tileType == TileTypeTopDown.Water)
                    {
                        return ZoneTypeTopDown.ShallowWater;
                    }

                    if (tileType == TileTypeTopDown.Sand)
                    {
                        return ZoneTypeTopDown.Beach;
                    }

                    if (tileType == TileTypeTopDown.Dock)
                    {
                        return ZoneTypeTopDown.Dock;
                    }
                }
            }

            // Fall back to flags list.
            if (region.flags != null)
            {
                foreach (string flag in region.flags)
                {
                    switch (flag.ToLowerInvariant())
                    {
                        case "deepwater":
                            return ZoneTypeTopDown.DeepWater;
                        case "water":
                            return ZoneTypeTopDown.ShallowWater;
                        case "beach":
                            return ZoneTypeTopDown.Beach;
                        case "player":
                            // Queued for distance-based expand assignment.
                            expandCandidates.Add((region, ComputeCenter(region.rect)));
                            return ZoneTypeTopDown.PlayerExpand1;
                        case "npc":
                            npcCounter++;
                            int index = Mathf.Clamp(npcCounter, 1, 20);
                            return ZoneTypeTopDown.NpcLand1 + (index - 1);
                        case "shared":
                            return ZoneTypeTopDown.SharedFacility;
                        case "dock":
                            return ZoneTypeTopDown.Dock;
                        default:
                            break;
                    }
                }
            }

            // Default land → queue as player-expand candidate.
            expandCandidates.Add((region, ComputeCenter(region.rect)));
            return ZoneTypeTopDown.PlayerExpand1;
        }

        private static void ApplyRegionTerrain(
            FeatureMapDataTopDown map, IslandDataTopDown data, int width, int height)
        {
            if (map.regions == null)
            {
                return;
            }

            foreach (FeatureRegion region in map.regions)
            {
                if (region.rect == null || string.IsNullOrEmpty(region.terrain))
                {
                    continue;
                }

                if (Enum.TryParse(region.terrain, true, out TileTypeTopDown tileType))
                {
                    int xEnd = Mathf.Min(region.rect.x + region.rect.width, width);
                    int yEnd = Mathf.Min(region.rect.y + region.rect.height, height);

                    for (int x = Mathf.Max(region.rect.x, 0); x < xEnd; x++)
                    {
                        for (int y = Mathf.Max(region.rect.y, 0); y < yEnd; y++)
                        {
                            data.SetTile(x, y, tileType);
                        }
                    }
                }
            }
        }

        private static void ApplyGlobalTerrain(FeatureMapDataTopDown map, IslandDataTopDown data)
        {
            if (map.terrain == null)
            {
                return;
            }

            int w = data.Width;
            int h = data.Height;

            for (int y = 0; y < h && y < map.terrain.Length; y++)
            {
                string row = map.terrain[y];
                if (string.IsNullOrEmpty(row))
                {
                    continue;
                }

                string[] cells = row.Split(',');

                for (int x = 0; x < w && x < cells.Length; x++)
                {
                    string token = cells[x].Trim();
                    if (Enum.TryParse(token, true, out TileTypeTopDown tileType))
                    {
                        data.SetTile(x, y, tileType);
                    }
                }
            }
        }

        private static void FillRegion(
            IslandDataTopDown data, FeatureRect rect, ZoneTypeTopDown zone, int width, int height)
        {
            if (rect == null)
            {
                return;
            }

            int xEnd = Mathf.Min(rect.x + rect.width, width);
            int yEnd = Mathf.Min(rect.y + rect.height, height);

            for (int x = Mathf.Max(rect.x, 0); x < xEnd; x++)
            {
                for (int y = Mathf.Max(rect.y, 0); y < yEnd; y++)
                {
                    data.SetZone(x, y, zone);
                }
            }
        }

        private static void SetSpecialPositions(FeatureMapDataTopDown map, IslandDataTopDown data)
        {
            if (map.playerStart != null)
            {
                data.SetPlayerStartPosition(ComputeCenter(map.playerStart));
            }

            if (map.dock != null)
            {
                data.SetDockPosition(ComputeCenter(map.dock));
            }
        }

        private static Vector2Int ComputeCenter(FeatureRect rect)
        {
            if (rect == null)
            {
                return Vector2Int.zero;
            }

            return new Vector2Int(rect.x + rect.width / 2, rect.y + rect.height / 2);
        }

        private static float DistanceSq(Vector2Int a, Vector2Int b)
        {
            int dx = a.x - b.x;
            int dy = a.y - b.y;
            return dx * dx + dy * dy;
        }
    }
}
