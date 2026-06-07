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
        // none; mirrors go witem.StorageCapacity and the offline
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

        public event Action Loaded;
        public event Action FacilityUpdated;

        public FacilityStore(NetworkEventBus eventBus, ILobbyClient lobby, ICmsProvider cms)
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

        private void UpsertFacility(Facility updated)
        {
            for (int i = 0; i < facilities.Count; i++)
            {
                if (facilities[i].Id.Equals(updated.Id))
                {
                    facilities[i] = updated;
                    return;
                }
            }
            facilities.Add(updated);
        }

        private void HandleFacilityStatus(FacilityStatus data)
        {
            facilities = data.Facilities ?? new List<Facility>();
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

        private void UpdateFacility(Facility updated)
        {
            bool found = false;
            for (int i = 0; i < facilities.Count; i++)
            {
                if (facilities[i].Id.Equals(updated.Id))
                {
                    facilities[i] = updated;
                    found = true;
                    break;
                }
            }

            if (found)
            {
                FacilityUpdated?.Invoke();
            }
            else
            {
                Debug.LogWarning($"[FacilityStore] UpdateFacility: id={updated.Id} not found in local cache.");
            }
        }

        public void Clear()
        {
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
        // Mirrors the offline LocalFacilityModel.ParseStorageLevel so client and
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
