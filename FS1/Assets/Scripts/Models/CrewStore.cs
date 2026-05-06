using System;
using System.Collections.Generic;
using FS1.Network;
using FS1.Network.L2C;
using UnityEngine;

namespace FS1.Models
{
    public class CrewStore : ICrewStore
    {
        private List<Crew> crews = new();

        public IReadOnlyList<Crew> Crews => crews;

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
            crews = data.Crews ?? new List<Crew>();
            Debug.Log($"[CrewStore] Crews loaded: {crews.Count}");
            Loaded?.Invoke();
        }

        public void Clear()
        {
            crews = new List<Crew>();
        }

        private void HandleSessionExpired()
        {
            Clear();
            Debug.Log("[CrewStore] Session expired, data cleared");
        }
    }
}
