using System;
using UnityEngine;
using UnityEngine.Tilemaps;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// QV-mode passability manager. Mutates the collider tilemap directly via
    /// SetTilesBlock so Unity's TilemapCollider2D + CompositeCollider2D pipeline
    /// reflects passability changes on the next physics step.
    /// </summary>
    public sealed class PassabilityManager
    {
        private readonly Tilemap colliderTilemap;
        private readonly TileBase blockerTile;

        /// <summary>Raised after Block / Unblock mutates the collider tilemap.</summary>
        public event Action<BoundsInt> BlockChanged;

        public PassabilityManager(TilemapBuilder builder, TileBase blockerTile)
        {
            if (builder == null)
            {
                throw new ArgumentNullException(nameof(builder));
            }
            this.colliderTilemap = builder.ColliderTilemap;
            this.blockerTile = blockerTile;
        }

        public bool IsPassable(Vector3Int cell)
        {
            return colliderTilemap == null || !colliderTilemap.HasTile(cell);
        }

        public void Block(BoundsInt bounds)
        {
            if (colliderTilemap == null)
            {
                return;
            }

            int count = bounds.size.x * bounds.size.y * bounds.size.z;
            TileBase[] tiles = new TileBase[count];
            for (int i = 0; i < count; i++)
            {
                tiles[i] = blockerTile;
            }
            colliderTilemap.SetTilesBlock(bounds, tiles);
            BlockChanged?.Invoke(bounds);
        }

        public void Unblock(BoundsInt bounds)
        {
            if (colliderTilemap == null)
            {
                return;
            }

            int count = bounds.size.x * bounds.size.y * bounds.size.z;
            TileBase[] tiles = new TileBase[count];
            colliderTilemap.SetTilesBlock(bounds, tiles);
            BlockChanged?.Invoke(bounds);
        }
    }
}
