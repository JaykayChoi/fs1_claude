using System;
using System.Collections.Generic;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Clients;
using FS1.Network.L2C;
using UnityEngine;

namespace FS1.Models
{
    public class CrewStore : ICrewStore, IDisposable
    {
        private readonly NetworkEventBus eventBus;
        private readonly ILobbyClient lobby;

        private List<Crew> crews = new();

        public IReadOnlyList<Crew> Crews => crews;

        public event Action Loaded;

        public CrewStore(NetworkEventBus eventBus, ILobbyClient lobby)
        {
            this.eventBus = eventBus;
            this.lobby = lobby;
            eventBus.Subscribe<CrewStatus>(HandleCrewStatus);
            lobby.OnSessionExpired += HandleSessionExpired;
        }

        public void Dispose()
        {
            eventBus.Unsubscribe<CrewStatus>(HandleCrewStatus);
            lobby.OnSessionExpired -= HandleSessionExpired;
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
