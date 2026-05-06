using System;
using System.Collections.Generic;
using FS1.Network;
using FS1.Network.L2C;
using UnityEngine;

namespace FS1.Models
{
    public class FacilityStore : IFacilityStore
    {
        private List<Facility> facilities = new();

        public IReadOnlyList<Facility> Facilities => facilities;
        public bool IsLoaded { get; private set; }

        /// <summary>
        /// Fired after FacilityStatus is received so scene spawners can wait
        /// until user facility data is available before placing tiles.
        /// </summary>
        public event Action Loaded;
        public event Action FacilityUpdated;

        public FacilityStore(ClientNetwork clientNetwork)
        {
            clientNetwork.On<FacilityStatus>(HandleFacilityStatus);
            clientNetwork.On<FacilityKeep>(HandleFacilityKeep);
            clientNetwork.On<FacilityMove>(HandleFacilityMove);
            clientNetwork.OnSessionExpired += HandleSessionExpired;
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
