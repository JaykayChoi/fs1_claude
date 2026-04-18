using System;
using System.Collections.Generic;
using FS1.Network;
using FS1.Network.L2C;
using UnityEngine;

namespace FS1.Models
{
    public class FacilityStore
    {
        public List<Facility> Facilities { get; private set; } = new();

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
            Facilities = data.Facilities ?? new List<Facility>();
            Debug.Log($"[FacilityStore] Facilities loaded: {Facilities.Count}");
            Loaded?.Invoke();
        }

        private void HandleSessionExpired()
        {
            Facilities = new List<Facility>();
            Debug.Log("[FacilityStore] Session expired, data cleared");
        }
    }
}
