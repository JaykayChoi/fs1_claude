using System;
using UnityEngine;

namespace FS1.Game.World
{
    /// <summary>
    /// Post-processes IslandData to blend terrain at region boundaries,
    /// replacing hard edges with a probabilistic transition zone.
    /// </summary>
    public static class TerrainTransitionProcessor
    {
    private static readonly int[] DirX = { 0, 0, 1, -1 };
    private static readonly int[] DirY = { 1, -1, 0, 0 };

    // Probability to replace with neighbor type at each distance from boundary.
    private const float BlendChanceAt1 = 0.30f;
    private const float BlendChanceAt2 = 0.15f;

    /// <summary>
    /// Scans all tiles and softens terrain boundaries with probabilistic blending.
    /// Must be called after tile assignment but before ElevationTransitionProcessor.
    /// </summary>
    public static void Process(IslandData data)
    {
        int w = data.Width;
        int h = data.Height;

        // Snapshot original tiles so decisions are based on the unmodified state.
        var original = new TileType[w * h];
        for (int i = 0; i < original.Length; i++)
        {
            original[i] = data.GetTile(i % w, i / w);
        }

        var rng = new System.Random(42);

        for (int x = 0; x < w; x++)
        {
            for (int y = 0; y < h; y++)
            {
                TileType current = original[y * w + x];

                if (IsSlope(current) || IsWater(current))
                {
                    continue;
                }

                // Find a blendable neighbor at distance 1.
                TileType? blendTarget = FindBlendTarget(original, x, y, w, h, current);

                if (blendTarget == null)
                {
                    continue;
                }

                // This tile is at distance 1 from a boundary — apply 30% blend.
                if (rng.NextDouble() < BlendChanceAt1)
                {
                    data.SetTile(x, y, ResolveBlendTile(current, blendTarget.Value));
                    continue;
                }

                // Check if this tile is at distance 2 (neighbor is at distance 1).
                if (IsAtDistance2(original, x, y, w, h, current))
                {
                    if (rng.NextDouble() < BlendChanceAt2)
                    {
                        data.SetTile(x, y, ResolveBlendTile(current, blendTarget.Value));
                    }
                }
            }
        }
    }

    /// <summary>
    /// Returns a blendable neighbor tile type if this tile borders a different terrain,
    /// or null if no blend applies.
    /// </summary>
    private static TileType? FindBlendTarget(
        TileType[] original, int x, int y, int w, int h, TileType current)
    {
        for (int d = 0; d < 4; d++)
        {
            int nx = x + DirX[d];
            int ny = y + DirY[d];

            if (nx < 0 || nx >= w || ny < 0 || ny >= h)
            {
                continue;
            }

            TileType neighbor = original[ny * w + nx];

            if (neighbor == current)
            {
                continue;
            }

            if (CanBlend(current, neighbor))
            {
                return neighbor;
            }
        }

        return null;
    }

    /// <summary>
    /// Returns true if this tile is exactly 2 tiles from a terrain boundary —
    /// i.e., at least one cardinal neighbor is itself at distance 1.
    /// </summary>
    private static bool IsAtDistance2(
        TileType[] original, int x, int y, int w, int h, TileType current)
    {
        for (int d = 0; d < 4; d++)
        {
            int nx = x + DirX[d];
            int ny = y + DirY[d];

            if (nx < 0 || nx >= w || ny < 0 || ny >= h)
            {
                continue;
            }

            TileType neighbor = original[ny * w + nx];

            if (neighbor == current && FindBlendTarget(original, nx, ny, w, h, neighbor) != null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Determines whether two terrain types may be blended.
    /// Returns false for pairs that should not transition (water boundaries, etc.).
    /// </summary>
    private static bool CanBlend(TileType a, TileType b)
    {
        // Never blend slopes.
        if (IsSlope(a) || IsSlope(b))
        {
            return false;
        }

        // Never blend water/deep-water (handled by dedicated transition tiles).
        if (IsWater(a) || IsWater(b))
        {
            return false;
        }

        // Sand only blends with GrassLush.
        if (a == TileType.Sand || b == TileType.Sand)
        {
            return (a == TileType.GrassLush || b == TileType.GrassLush);
        }

        return true;
    }

    /// <summary>
    /// Resolves the actual tile to place when blending current toward target.
    /// GrassLush <-> GrassSparse uses GrassFlowers as an intermediate.
    /// </summary>
    private static TileType ResolveBlendTile(TileType current, TileType target)
    {
        bool lushSparse =
            (current == TileType.GrassLush && target == TileType.GrassSparse)
            || (current == TileType.GrassSparse && target == TileType.GrassLush);

        if (lushSparse)
        {
            return TileType.GrassFlowers;
        }

        return target;
    }

    private static bool IsWater(TileType tile)
    {
        return tile == TileType.Water || tile == TileType.DeepWater;
    }

    private static bool IsSlope(TileType tile)
    {
        return tile == TileType.SlopeNorth
            || tile == TileType.SlopeSouth
            || tile == TileType.SlopeEast
            || tile == TileType.SlopeWest;
    }
}
}
