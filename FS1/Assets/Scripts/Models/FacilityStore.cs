using System;
using System.Collections.Generic;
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

        private List<Facility> facilities = new();

        public IReadOnlyList<Facility> Facilities => facilities;
        public bool IsLoaded { get; private set; }

        public event Action Loaded;
        public event Action FacilityUpdated;

        public FacilityStore(NetworkEventBus eventBus, ILobbyClient lobby)
        {
            this.eventBus = eventBus;
            this.lobby = lobby;
            eventBus.Subscribe<FacilityStatus>(HandleFacilityStatus);
            eventBus.Subscribe<FacilityKeep>(HandleFacilityKeep);
            eventBus.Subscribe<FacilityMove>(HandleFacilityMove);
            eventBus.Subscribe<FacilityBuy>(HandleFacilityBuy);
            lobby.OnSessionExpired += HandleSessionExpired;
        }

        public void Dispose()
        {
            eventBus.Unsubscribe<FacilityStatus>(HandleFacilityStatus);
            eventBus.Unsubscribe<FacilityKeep>(HandleFacilityKeep);
            eventBus.Unsubscribe<FacilityMove>(HandleFacilityMove);
            eventBus.Unsubscribe<FacilityBuy>(HandleFacilityBuy);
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
    }
}
