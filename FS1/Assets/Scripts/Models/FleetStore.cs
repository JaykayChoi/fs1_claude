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
        // Single-fleet client assumption: every fleet operation targets index 1.
        // Multi-fleet support is out of scope; expand here when introduced.
        public const int FirstFleetIdx = 1;

        private readonly NetworkEventBus eventBus;
        private readonly ILobbyClient lobby;

        private List<Fleet> fleets = new();

        public IReadOnlyList<Fleet> Fleets => fleets;

        public event Action Loaded;
        public event Action FleetTargetUpdated;

        public FleetStore(NetworkEventBus eventBus, ILobbyClient lobby)
        {
            this.eventBus = eventBus;
            this.lobby = lobby;
            eventBus.Subscribe<FleetStatus>(HandleFleetStatus);
            eventBus.Subscribe<FleetTarget>(HandleFleetTarget);
            eventBus.Subscribe<FleetArrive>(HandleFleetArrive);
            lobby.OnSessionExpired += HandleSessionExpired;
        }

        public void Dispose()
        {
            eventBus.Unsubscribe<FleetStatus>(HandleFleetStatus);
            eventBus.Unsubscribe<FleetTarget>(HandleFleetTarget);
            eventBus.Unsubscribe<FleetArrive>(HandleFleetArrive);
            lobby.OnSessionExpired -= HandleSessionExpired;
        }

        private void HandleFleetStatus(FleetStatus data)
        {
            fleets = data.Fleets ?? new List<Fleet>();
            Loaded?.Invoke();
        }

        // FleetTarget responses always carry a single fleet (the one whose
        // target was set). Match by No against the cached fleet; if the cache
        // is empty or has no match, seed it with the server reply so consumers
        // can still react.
        private void HandleFleetTarget(FleetTarget data)
        {
            ApplySingleFleetReply(data?.Fleet);
        }

        // FleetArrive responses also carry a single updated fleet (PosXY now
        // equals TargetXY, MoveStartUs stamped to server-now). Same cache-
        // update + notification path as FleetTarget.
        private void HandleFleetArrive(FleetArrive data)
        {
            ApplySingleFleetReply(data?.Fleet);
        }

        private void ApplySingleFleetReply(Fleet fleet)
        {
            if (fleet == null)
            {
                Debug.LogWarning("[FleetStore] ApplySingleFleetReply called with null fleet — skipped");
                return;
            }

            bool replaced = false;
            for (int i = 0; i < fleets.Count; i++)
            {
                if (fleets[i].No.Equals(fleet.No))
                {
                    fleets[i] = fleet;
                    replaced = true;
                    break;
                }
            }

            if (!replaced)
            {
                fleets = new List<Fleet> { fleet };
            }

            FleetTargetUpdated?.Invoke();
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
