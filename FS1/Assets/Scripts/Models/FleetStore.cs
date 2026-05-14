using System;
using System.Collections.Generic;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Clients;
using FS1.Network.L2C;
using UnityEngine;

namespace FS1.Models
{
    public class FleetStore : IFleetStore, IDisposable
    {
        private readonly NetworkEventBus eventBus;
        private readonly ILobbyClient lobby;

        private List<Fleet> fleets = new();

        public IReadOnlyList<Fleet> Fleets => fleets;

        public event Action Loaded;

        public FleetStore(NetworkEventBus eventBus, ILobbyClient lobby)
        {
            this.eventBus = eventBus;
            this.lobby = lobby;
            eventBus.Subscribe<FleetStatus>(HandleFleetStatus);
            lobby.OnSessionExpired += HandleSessionExpired;
        }

        public void Dispose()
        {
            eventBus.Unsubscribe<FleetStatus>(HandleFleetStatus);
            lobby.OnSessionExpired -= HandleSessionExpired;
        }

        private void HandleFleetStatus(FleetStatus data)
        {
            fleets = data.Fleets ?? new List<Fleet>();
            Debug.Log($"[FleetStore] Fleets loaded: {fleets.Count}");
            Loaded?.Invoke();
        }

        public void Clear()
        {
            fleets = new List<Fleet>();
        }

        private void HandleSessionExpired()
        {
            Clear();
            Debug.Log("[FleetStore] Session expired, data cleared");
        }
    }
}
