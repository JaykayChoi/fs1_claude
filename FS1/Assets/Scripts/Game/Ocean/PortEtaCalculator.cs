using System.Collections.Generic;
using FS1.Core.Ocean;
using UnityEngine;

namespace FS1.Game.Ocean
{
    public static class PortEtaCalculator
    {
        public static int? Calculate(Vector2 fleetPos, Vector2 portPos, WorldTilemapData tilemap, float speedTilesPerSec)
        {
            if (speedTilesPerSec <= 0f)
            {
                return null;
            }

            Vector2 start = OceanPathfinder.TrySnapToNavigable(fleetPos, tilemap, out Vector2 snapped)
                ? snapped
                : fleetPos;

            List<Vector2> path = OceanPathfinder.FindPath(start, portPos, tilemap);
            if (path == null || path.Count == 0)
            {
                return null;
            }

            float total = 0f;
            Vector2 prev = start;
            for (int i = 0; i < path.Count; i++)
            {
                float dx = OceanCoordConverter.GetWrapAround(prev.x, path[i].x);
                float dy = path[i].y - prev.y;
                total += Mathf.Sqrt(dx * dx + dy * dy);
                prev = path[i];
            }

            return Mathf.CeilToInt(total / speedTilesPerSec);
        }
    }
}
