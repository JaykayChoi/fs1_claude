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

        public FacilityStore(ClientNetwork clientNetwork)
        {
            clientNetwork.On<FacilityStatus>(HandleFacilityStatus);
            clientNetwork.OnSessionExpired += HandleSessionExpired;
        }

        private void HandleFacilityStatus(FacilityStatus data)
        {
            facilities = data.Facilities ?? new List<Facility>();
            IsLoaded = true;
            Debug.Log($"[FacilityStore] Facilities loaded: {facilities.Count}");
            Loaded?.Invoke();
        }

        private void HandleSessionExpired()
        {
            facilities = new List<Facility>();
            IsLoaded = false;
            Debug.Log("[FacilityStore] Session expired, data cleared");
        }
    }
}
