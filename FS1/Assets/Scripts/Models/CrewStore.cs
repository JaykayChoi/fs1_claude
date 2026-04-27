using System;
using System.Collections.Generic;
using FS1.Network;
using FS1.Network.L2C;
using UnityEngine;

namespace FS1.Models
{
    public class CrewStore
    {
        public List<Crew> Crews { get; private set; } = new();

        /// <summary>
        /// Fired after CrewStatus is received so dependents can wait
        /// until user crew data is available.
        /// </summary>
        public event Action Loaded;

        public CrewStore(ClientNetwork clientNetwork)
        {
            clientNetwork.On<CrewStatus>(HandleCrewStatus);
            clientNetwork.OnSessionExpired += HandleSessionExpired;
        }

        private void HandleCrewStatus(CrewStatus data)
        {
            Crews = data.Crews ?? new List<Crew>();
            Debug.Log($"[CrewStore] Crews loaded: {Crews.Count}");
            Loaded?.Invoke();
        }

        private void HandleSessionExpired()
        {
            Crews = new List<Crew>();
            Debug.Log("[CrewStore] Session expired, data cleared");
        }
    }
}
