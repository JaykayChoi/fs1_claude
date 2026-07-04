using System;
using System.Collections.Generic;
using FS1.Cms;
using FS1.Network;

namespace FS1.Models
{
    public interface IFacilityStore
    {
        IReadOnlyList<Facility> Facilities { get; }
        bool IsLoaded { get; }
        // Number of owned facilities (placed + inventory) of this CMS facility no — the
        // client mirror of the server's count input to the buy limit (CanIncItemAmount over
        // facility.MapByFacilityNo[no]). Used by the build max-count pre-check.
        int CountByNo(FacilityNo no);
        // Parsed level of the placed storage facility (from its Opt JSON
        // {"level":N}), or null when no storage is placed / Opt is missing or
        // malformed. Read by the TopBar capacity cell and the spawner's
        // level-change respawn. Display-only — never a validation source.
        int? PlacedStorageLevel { get; }
        // FacilityId of the unique placed storage facility (the twin of
        // PlacedStorageLevel), or null when no storage is placed. Same on-map
        // (State >= Placed) + FacilityType == Storage identification as
        // PlacedStorageLevel; storage is unique (Item MaxAmount=1) so the first
        // match decides. Needed to target facility/levelUpStorage from the
        // 창고 레벨업 button. Display/routing read — never a validation source.
        FacilityId? PlacedStorageFacilityId { get; }
        // True when the facility is actively producing (placed + crew assigned
        // + production selected + producing clock set). Clock-keyed to match the
        // server's producing state — materials are NOT part of it (see the impl
        // comment for why). Drives the idle / production-idle facility animation;
        // re-check on Loaded / FacilityUpdated. Display-only predicate.
        bool IsProducing(Facility facility);
        event Action Loaded;
        event Action FacilityUpdated;
        void Clear();
    }
}
