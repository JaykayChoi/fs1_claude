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
        event Action Loaded;
        event Action FacilityUpdated;
        void Clear();
    }
}
