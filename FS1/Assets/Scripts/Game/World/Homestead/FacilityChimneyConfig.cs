using System;
using System.Collections.Generic;
using UnityEngine;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// Per-facility chimney anchor data for the always-on smoke idle animation shown on
    /// SecondarySite/TertiarySite facilities. One asset instance lives at
    /// Assets/Content/Shared/Config/FacilityChimneyConfig.asset (Addressables "Config"
    /// group, address "FacilityChimneyConfig") and is loaded by FacilitySpawner during
    /// its pre-spawn asset window.
    ///
    /// Offsets are in WORLD units relative to the facility root (sprite pivot,
    /// bottom-center = footprint south vertex), measured on the UN-FLIPPED art.
    /// FacilitySmoke negates X when the facility's direction is 1 — offsets here must
    /// never be pre-mirrored. Keyed by CmsFacilityRow.Sprite (the art asset name), not
    /// FacilityNo, because the anchor is a property of the artwork: replacing a sprite
    /// invalidates its entry regardless of CMS numbering.
    /// </summary>
    public sealed class FacilityChimneyConfig : ScriptableObject
    {
        [Serializable]
        public struct Entry
        {
            public string SpriteKey;
            // World units from the facility root pivot to the chimney mouth.
            // Derived from sprite pixels: x = (px - canvasW/2) / PPU, y = (canvasH - py) / PPU.
            public Vector2 Offset;
        }

        [SerializeField] private List<Entry> entries = new List<Entry>();

        // Uniform smoke transform scale applied to every spawned smoke child. All
        // target sprites share canvas 384px / PPU 128, so a single global scale is
        // enough; promote to a per-entry field only if QA shows a per-facility need.
        [SerializeField] private float smokeScale = 1f;

        private Dictionary<string, Vector2> lookup;

        public float SmokeScale => smokeScale;

#if UNITY_EDITOR
        /// <summary>
        /// Editor-only bulk writer used by the FS1/Build Chimney Smoke Assets menu
        /// (FacilityChimneySmokeAssetBuilder). Replaces all entries and resets the
        /// runtime lookup so a rebuilt asset re-caches on next use.
        /// </summary>
        public void EditorSetEntries(List<Entry> newEntries)
        {
            entries = new List<Entry>(newEntries);
            lookup = null;
        }
#endif

        /// <summary>
        /// O(1) chimney offset lookup by CmsFacilityRow.Sprite key. Returns false for
        /// facilities with no entry — the caller spawns without smoke (and warns once).
        /// </summary>
        public bool TryGetOffset(string spriteKey, out Vector2 offset)
        {
            if (lookup == null)
            {
                lookup = new Dictionary<string, Vector2>(entries.Count);
                foreach (Entry entry in entries)
                {
                    if (!string.IsNullOrEmpty(entry.SpriteKey))
                    {
                        lookup[entry.SpriteKey] = entry.Offset;
                    }
                }
            }
            return lookup.TryGetValue(spriteKey, out offset);
        }
    }
}
