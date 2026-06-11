using System;
using System.Collections.Generic;
using FS1.Network;

namespace FS1.Models
{
    public interface IFacilityStore
    {
        IReadOnlyList<Facility> Facilities { get; }
        bool IsLoaded { get; }
        // Parsed level of the placed storage facility (from its Opt JSON
        // {"level":N}), or null when no storage is placed / Opt is missing or
        // malformed. Read by the TopBar capacity cell and the spawner's
        // level-change respawn. Display-only — never a validation source.
        int? PlacedStorageLevel { get; }
        // True when the facility is actively producing (placed + crew assigned
        // + production selected + all recipe materials held). Drives the
        // idle / production-idle facility animation; re-check on Loaded /
        // FacilityUpdated / IItemStore.ItemsChanged. Display-only predicate.
        bool IsProducing(Facility facility);
        event Action Loaded;
        event Action FacilityUpdated;
        void Clear();
    }
}
