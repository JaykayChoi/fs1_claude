using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace FS1.Game.World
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

        private void OnEnable()
        {
            cache = null;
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
    }
}
