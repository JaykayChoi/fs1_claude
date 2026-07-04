using System;
using System.Collections.Generic;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Clients;
using FS1.Network.L2C;
using UnityEngine;

namespace FS1.Models
{
    public class FacilityStore : IFacilityStore, IDisposable
    {
        private readonly NetworkEventBus eventBus;
        private readonly ILobbyClient lobby;
        private readonly ICmsProvider cms;

        // The cache is a MAP keyed by facility instance id (locked design decision):
        // assignCrew responses carry an ARRAY of affected facilities (target + the
        // facility the crew was pulled from) and every entry must upsert by id — a map
        // makes the multi-entry upsert O(1) per entry and structurally prevents
        // duplicate-id entries. `facilities` is the materialized list VIEW the
        // IReadOnlyList consumers iterate; it is rebuilt from the map on every change
        // (tens of entries — negligible).
        private readonly Dictionary<FacilityId, Facility> facilitiesById = new();
        private List<Facility> facilities = new();

        public IReadOnlyList<Facility> Facilities => facilities;
        public bool IsLoaded { get; private set; }

        // Parsed level of the placed storage facility, or null when none is
        // placed (or its Opt is missing/malformed). A storage facility is
        // identified by its CMS row's FacilityType (read-only CMS lookup —
        // same precedent as ItemStore.GoodsAmountSum; a display-only CMS read
        // keeps the Store a pure cache, it is NOT validation). Identifying by
        // type (not by "Opt carries a positive level") stays correct even if a
        // future non-storage facility type adopts a {"level":N} opt format.
        // States >= Placed are considered — design rule: any on-map state
        // grants capacity, only an Inventory-state (kept off-map) storage has
        // none; mirrors go witem.StorageCapacity and the localbackend
        // LocalFacilityModel.PlacedStorageCapacity. Storage is unique (Item
        // MaxAmount=1), so the first storage-typed match decides: its parsed
        // level, or null when the Opt is missing/malformed (level 0 has no CMS
        // StorageLevel row).
        public int? PlacedStorageLevel
        {
            get
            {
                for (int i = 0; i < facilities.Count; i++)
                {
                    Facility f = facilities[i];
                    if (f.State < EFacilityState.Placed)
                    {
                        continue;
                    }
                    CmsFacilityRow row = cms?.GetFacility(f.No);
                    if (row == null || row.FacilityType != EFacilityType.Storage)
                    {
                        continue;
                    }
                    int level = ParseStorageLevel(f.Opt);
                    return level > 0 ? level : (int?)null;
                }
                return null;
            }
        }

        // FacilityId of the unique placed storage facility (the twin of
        // PlacedStorageLevel above), or null when none is placed. Same on-map
        // (State >= Placed) + FacilityType == Storage identification; storage is
        // unique (Item MaxAmount=1) so the first storage-typed match decides.
        // The 창고 레벨업 button reads this to target facility/levelUpStorage —
        // a pure cache read, never a validation source (mirrors PlacedStorageLevel).
        public FacilityId? PlacedStorageFacilityId
        {
            get
            {
                for (int i = 0; i < facilities.Count; i++)
                {
                    Facility f = facilities[i];
                    if (f.State < EFacilityState.Placed)
                    {
                        continue;
                    }
                    CmsFacilityRow row = cms?.GetFacility(f.No);
                    if (row == null || row.FacilityType != EFacilityType.Storage)
                    {
                        continue;
                    }
                    return f.Id;
                }
                return null;
            }
        }

        public event Action Loaded;
        public event Action FacilityUpdated;

        public FacilityStore(
            NetworkEventBus eventBus, ILobbyClient lobby, ICmsProvider cms)
        {
            this.eventBus = eventBus;
            this.lobby = lobby;
            this.cms = cms;
            eventBus.Subscribe<FacilityStatus>(HandleFacilityStatus);
            eventBus.Subscribe<FacilityKeep>(HandleFacilityKeep);
            eventBus.Subscribe<FacilityMove>(HandleFacilityMove);
            eventBus.Subscribe<FacilityBuy>(HandleFacilityBuy);
            // The two storage L2C events carry the post-mutation Facility (with
            // its new Opt level) exactly like FacilityBuy — ingested the same way
            // so PlacedStorageLevel and the spawner respawn pick up the change.
            eventBus.Subscribe<FacilityLevelUpStorage>(HandleFacilityLevelUpStorage);
            eventBus.Subscribe<CheatStorageLevel>(HandleCheatStorageLevel);
            // assignCrew carries an ARRAY of affected facilities (target + pulled-from)
            // whose derived AssignedCrewNo changed — every entry upserts into the map.
            eventBus.Subscribe<FacilityAssignCrew>(HandleFacilityAssignCrew);
            // The four production-flow L2C events each carry the post-mutation Facility (with
            // its new production_no / produced_count / producing_start_unix_sec), exactly like
            // FacilityBuy carries the post-buy facility — so they are ingested the SAME way
            // (UpsertFacility by Id + FacilityUpdated). Without these subscriptions the client
            // cache never reflects the production state change (the recipe set, the produced
            // count accrued/collected, the producing clock advanced/cleared), so any UI bound
            // to FacilityStore (the production popup, the producing-vs-idle facility animation
            // the spawner derives from IsProducing) would stay stale until the next full
            // FacilityStatus reload. ItemStore needs NO subscription here — the item side of
            // addProducedCount (consumed materials) and getProducedItems (granted products) is
            // bridged separately via ItemDiffEvent / ItemStatusEvent (online by
            // NetworkClientBase.DispatchResponseEffects, localbackend by the LocalFacilityBackend).
            eventBus.Subscribe<FacilityChangeProduction>(HandleFacilityChangeProduction);
            eventBus.Subscribe<FacilityAddProducedCount>(HandleFacilityAddProducedCount);
            eventBus.Subscribe<FacilityGetProducedItems>(HandleFacilityGetProducedItems);
            // getAllProducedItems (harvest-all "모두 획득") carries an ARRAY of touched facilities
            // (every collected facility's drained produced_count), exactly like assignCrew's array
            // — every entry upserts into the map. Without this subscription the cache never reflects
            // a batch collect (each touched facility's produced_count stays stale until the next full
            // FacilityStatus reload). The aggregated granted items ride a SEPARATE ItemStatusEvent
            // (online via DispatchResponseEffects, localbackend published by LocalFacilityBackend), so
            // this handler only refreshes the facility cache.
            eventBus.Subscribe<FacilityGetAllProducedItems>(HandleFacilityGetAllProducedItems);
            eventBus.Subscribe<CheatFacilityProducingStart>(HandleCheatFacilityProducingStart);
            lobby.OnSessionExpired += HandleSessionExpired;
        }

        public void Dispose()
        {
            eventBus.Unsubscribe<FacilityStatus>(HandleFacilityStatus);
            eventBus.Unsubscribe<FacilityKeep>(HandleFacilityKeep);
            eventBus.Unsubscribe<FacilityMove>(HandleFacilityMove);
            eventBus.Unsubscribe<FacilityBuy>(HandleFacilityBuy);
            eventBus.Unsubscribe<FacilityLevelUpStorage>(HandleFacilityLevelUpStorage);
            eventBus.Unsubscribe<CheatStorageLevel>(HandleCheatStorageLevel);
            eventBus.Unsubscribe<FacilityAssignCrew>(HandleFacilityAssignCrew);
            eventBus.Unsubscribe<FacilityChangeProduction>(HandleFacilityChangeProduction);
            eventBus.Unsubscribe<FacilityAddProducedCount>(HandleFacilityAddProducedCount);
            eventBus.Unsubscribe<FacilityGetProducedItems>(HandleFacilityGetProducedItems);
            eventBus.Unsubscribe<FacilityGetAllProducedItems>(HandleFacilityGetAllProducedItems);
            eventBus.Unsubscribe<CheatFacilityProducingStart>(HandleCheatFacilityProducingStart);
            lobby.OnSessionExpired -= HandleSessionExpired;
        }

        // Buy adds a brand-new facility, but use Upsert by Id so duplicate
        // dispatch (retry, push event overlap, etc.) cannot wedge the cache
        // with two entries for the same id.
        private void HandleFacilityBuy(FacilityBuy data)
        {
            if (data?.Facility == null)
            {
                return;
            }
            UpsertFacility(data.Facility);
            FacilityUpdated?.Invoke();
        }

        // Storage level-up: the facility already exists in the cache (storage is
        // placed before it can be upgraded). Upsert by Id so the cached entry's
        // Opt (carrying the new {"level":N}) is replaced, then raise the changed
        // event so the TopBar recomputes capacity and the spawner respawns the
        // storage with its new-level sprite. Upsert (not Update) tolerates the
        // rare case where the cache has not yet seen this facility.
        private void HandleFacilityLevelUpStorage(FacilityLevelUpStorage data)
        {
            if (data?.Facility == null)
            {
                return;
            }
            UpsertFacility(data.Facility);
            FacilityUpdated?.Invoke();
        }

        // storagelevel cheat: same ingestion as level-up — replace the cached
        // facility's Opt and notify. Carries only the Facility (no item diff).
        private void HandleCheatStorageLevel(CheatStorageLevel data)
        {
            if (data?.Facility == null)
            {
                return;
            }
            UpsertFacility(data.Facility);
            FacilityUpdated?.Invoke();
        }

        // changeProduction response: the facility's running production_no (and, when a crew
        // is assigned, its producing_start_unix_sec clock) changed — upsert by Id so the cached
        // entry carries the new recipe, then notify so IsProducing re-evaluates (the spawner
        // re-derives the producing-vs-idle animation) and the production popup rebinds. Upsert
        // (not Update) tolerates the rare case where the cache has not yet seen this facility.
        private void HandleFacilityChangeProduction(FacilityChangeProduction data)
        {
            if (data?.Facility == null)
            {
                return;
            }
            UpsertFacility(data.Facility);
            FacilityUpdated?.Invoke();
        }

        // addProducedCount response (stop model): the facility's produced_count advanced (+= the
        // settled count) and, when time-limited, its producing_start_unix_sec advanced. When
        // material-limited, production_no is set to 0 (the stop) while producing_start_unix_sec and
        // produced_production_no are PRESERVED and the crew stays assigned (the carried Facility
        // reflects this). Upsert the returned Facility by Id and notify (the consumed-material
        // item delta rides a SEPARATE ItemDiffEvent; addProducedCount no longer frees a crew, so
        // there is no crew side-channel — this handler only refreshes the facility cache).
        private void HandleFacilityAddProducedCount(FacilityAddProducedCount data)
        {
            if (data?.Facility == null)
            {
                return;
            }
            UpsertFacility(data.Facility);
            FacilityUpdated?.Invoke();
        }

        // getProducedItems response: the facility's produced_count was zeroed (its output was
        // collected) while production_no / producing_start_unix_sec are preserved (the recipe keeps
        // running) — upsert the returned Facility by Id so the cache reflects the drained
        // produced_count, then notify. The granted product items ride a SEPARATE ItemStatusEvent
        // (ItemStore's concern), so this handler only refreshes the facility cache.
        private void HandleFacilityGetProducedItems(FacilityGetProducedItems data)
        {
            if (data?.Facility == null)
            {
                return;
            }
            UpsertFacility(data.Facility);
            FacilityUpdated?.Invoke();
        }

        // getAllProducedItems (harvest-all) response: EVERY carried facility's produced_count was
        // drained (fully collected → 0, or the frontier facility → its whole-cycle leftover) while
        // production_no / producing_start_unix_sec are preserved (the recipes keep running) — upsert each
        // into the map, rebuild the view once, notify once (the assignCrew array-handler shape). The
        // aggregated granted product items ride a SEPARATE ItemStatusEvent (ItemStore's concern), so
        // this handler only refreshes the facility cache.
        private void HandleFacilityGetAllProducedItems(FacilityGetAllProducedItems data)
        {
            if (data?.Facilities == null || data.Facilities.Count == 0)
            {
                return;
            }
            foreach (Facility f in data.Facilities)
            {
                facilitiesById[f.Id] = f;
            }
            RebuildView();
            FacilityUpdated?.Invoke();
        }

        // producingStart cheat (dev only): the facility's producing_start_unix_sec was backdated so a
        // collectable amount of time has elapsed — production_no is unchanged but the clock
        // moved, so upsert the returned Facility by Id and notify (same ingestion as the storage
        // cheat: carries only the Facility, no item diff).
        private void HandleCheatFacilityProducingStart(CheatFacilityProducingStart data)
        {
            if (data?.Facility == null)
            {
                return;
            }
            UpsertFacility(data.Facility);
            FacilityUpdated?.Invoke();
        }

        // assignCrew response: EVERY carried facility's derived AssignedCrewNo changed
        // (the target + the facility the crew was pulled from) — upsert each into the
        // map, rebuild the view once, notify once.
        private void HandleFacilityAssignCrew(FacilityAssignCrew data)
        {
            if (data?.Facilities == null || data.Facilities.Count == 0)
            {
                return;
            }
            foreach (Facility f in data.Facilities)
            {
                facilitiesById[f.Id] = f;
            }
            RebuildView();
            FacilityUpdated?.Invoke();
        }

        // The single upsert path EVERY single-entry handler routes through: map upsert
        // by id (an unknown id is added, so duplicate dispatch or an out-of-order event
        // cannot wedge the cache), then rebuild the list view.
        private void UpsertFacility(Facility updated)
        {
            facilitiesById[updated.Id] = updated;
            RebuildView();
        }

        private void RebuildView()
        {
            facilities = new List<Facility>(facilitiesById.Values);
        }

        private void HandleFacilityStatus(FacilityStatus data)
        {
            // Full replace: rebuild the map from the status payload (last-write-wins on
            // a duplicated id rather than throwing — server payloads are id-unique).
            facilitiesById.Clear();
            if (data.Facilities != null)
            {
                foreach (Facility f in data.Facilities)
                {
                    facilitiesById[f.Id] = f;
                }
            }
            RebuildView();
            IsLoaded = true;
            Debug.Log($"[FacilityStore] Facilities loaded: {facilities.Count}");
            Loaded?.Invoke();
        }

        private void HandleFacilityKeep(FacilityKeep data)
        {
            UpdateFacility(data.Facility);
        }

        private void HandleFacilityMove(FacilityMove data)
        {
            UpdateFacility(data.Facility);
        }

        // Single-entry update — routes through the same map upsert as every other
        // handler (the locked one-upsert-path decision); kept as a separate method only
        // for the not-yet-cached diagnostic, which is still worth a breadcrumb for the
        // Keep/Move flows (those always target an already-loaded facility).
        private void UpdateFacility(Facility updated)
        {
            if (!facilitiesById.ContainsKey(updated.Id))
            {
                Debug.LogWarning($"[FacilityStore] UpdateFacility: id={updated.Id} not found in local cache.");
            }
            UpsertFacility(updated);
            FacilityUpdated?.Invoke();
        }

        // Display-state predicate: is this facility actively producing right now?
        // Keyed on the producing CLOCK so it matches the server's own notion of an
        // actively-producing facility (and the crop-grow overlay's gate), driving the
        // idle vs production-idle visual (chimney smoke / animator). The spawner
        // re-evaluates it on FacilityStore.Loaded / FacilityUpdated, which cover every
        // transition that flips it: facility/status (batch settle), facility/assignCrew,
        // changeProduction, and addProducedCount (the material-limited stop). Producing
        // when ALL of:
        //   1. State >= Placed (an Inventory facility has no world presence),
        //   2. a crew is assigned AND a production recipe is selected (the
        //      0-valued No is the protocol's "unset" — both are derived server
        //      fields carried on the Facility DTO),
        //   3. the producing clock is set (ProducingStartUnixSec != 0) — a cycle is live.
        // Materials are deliberately NOT checked: the server keeps a facility producing
        // (production_no set, clock advancing) as long as each ELAPSED cycle was
        // affordable and only stops it (production_no -> 0) when a cycle cannot be paid —
        // it never requires the inventory to afford the NEXT cycle. A material-inclusive
        // check therefore turned the visual OFF for the entire final cycle of a low-stock
        // facility while the server still considered it producing (the chimney-smoke
        // divergence); keying on the clock removes that. Pure read over caches; never a
        // validation source.
        public bool IsProducing(Facility facility)
        {
            if (facility == null || facility.State < EFacilityState.Placed)
            {
                return false;
            }
            if (facility.AssignedCrewNo.Value == 0 || facility.ProductionNo.Value == 0)
            {
                return false;
            }
            return facility.ProducingStartUnixSec.Value != 0;
        }

        // Owned facilities (ANY state — placed + inventory) of `no`, mirroring the server's
        // len(facility.MapByFacilityNo[no]) that feeds the buy count-limit. A pure cache read.
        public int CountByNo(FacilityNo no)
        {
            int count = 0;
            for (int i = 0; i < facilities.Count; i++)
            {
                if (facilities[i].No.Value == no.Value)
                {
                    count++;
                }
            }
            return count;
        }

        public void Clear()
        {
            facilitiesById.Clear();
            facilities = new List<Facility>();
            IsLoaded = false;
        }

        private void HandleSessionExpired()
        {
            Clear();
            Debug.Log("[FacilityStore] Session expired, data cleared");
        }

        // Tolerant parse of a facility Opt JSON blob's {"level":N}. Returns 0
        // for null/empty/"{}"/malformed opt or a missing level key — a
        // non-storage facility, or one whose level is unencoded, resolves to 0
        // (CMS StorageLevel rows are 1..N, so 0 means "no storage level").
        // Mirrors the localbackend LocalFacilityModel.ParseStorageLevel so client and
        // backend agree. Never throws on a malformed blob.
        private static int ParseStorageLevel(string opt)
        {
            if (string.IsNullOrEmpty(opt) || opt == "{}")
            {
                return 0;
            }
            try
            {
                StorageOptJson parsed =
                    Newtonsoft.Json.JsonConvert.DeserializeObject<StorageOptJson>(opt);
                return parsed != null ? parsed.Level : 0;
            }
            catch (Newtonsoft.Json.JsonException)
            {
                return 0;
            }
        }

        // Newtonsoft target for a facility Opt JSON blob's level field —
        // {"level":N}. Unknown extra keys are ignored (Newtonsoft default).
        private sealed class StorageOptJson
        {
            [Newtonsoft.Json.JsonProperty("level")]
            public int Level { get; set; }
        }
    }
}
