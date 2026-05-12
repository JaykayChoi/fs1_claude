using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Homestead
{
    [Serializable]
    public sealed class TileCatalogEntry
    {
        public int tileId;
        public TileBase tile;
        public string description;
    }

    [CreateAssetMenu(menuName = "Settlement/Tile Catalog")]
    public sealed class TileCatalog : ScriptableObject
    {
        [SerializeField] private List<TileCatalogEntry> entries = new();

        private Dictionary<int, TileBase> cache;
        private Dictionary<TileBase, int> reverseCache;

        private void OnEnable()
        {
            cache = null;
            reverseCache = null;
        }

        public TileBase GetTile(int tileId)
        {
            EnsureCache();

            if (cache.TryGetValue(tileId, out TileBase tile))
            {
                return tile;
            }

            Debug.LogWarning($"[TileCatalog] Tile ID {tileId} is not registered.");
            return null;
        }

        public int GetTileId(TileBase tile)
        {
            EnsureReverseCache();

            if (reverseCache.TryGetValue(tile, out int id))
            {
                return id;
            }

            Debug.LogWarning($"[TileCatalog] TileBase '{tile?.name}' is not registered.");
            return -1;
        }

        private void EnsureCache()
        {
            if (cache != null)
            {
                return;
            }

            cache = new Dictionary<int, TileBase>();

            foreach (TileCatalogEntry entry in entries)
            {
                if (entry == null || entry.tile == null)
                {
                    continue;
                }

                cache[entry.tileId] = entry.tile;
            }
        }

        private void EnsureReverseCache()
        {
            if (reverseCache != null)
            {
                return;
            }

            EnsureCache();
            reverseCache = new Dictionary<TileBase, int>();

            foreach (KeyValuePair<int, TileBase> kvp in cache)
            {
                reverseCache[kvp.Value] = kvp.Key;
            }
        }
    }
}
