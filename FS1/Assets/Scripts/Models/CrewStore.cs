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
            // Both assignCrew responses carry every crew whose assigned_id changed
            // (assigned / displaced / unassigned) — upsert each by No so the cache
            // reflects assignments without waiting for the next full CrewStatus.
            eventBus.Subscribe<FacilityAssignCrew>(HandleFacilityAssignCrew);
            eventBus.Subscribe<FleetAssignCrew>(HandleFleetAssignCrew);
            lobby.OnSessionExpired += HandleSessionExpired;
        }

        public void Dispose()
        {
            eventBus.Unsubscribe<CrewStatus>(HandleCrewStatus);
            eventBus.Unsubscribe<FacilityAssignCrew>(HandleFacilityAssignCrew);
            eventBus.Unsubscribe<FleetAssignCrew>(HandleFleetAssignCrew);
            lobby.OnSessionExpired -= HandleSessionExpired;
        }

        private void HandleCrewStatus(CrewStatus data)
        {
            crews = data.Crews ?? new List<Crew>();
            Debug.Log($"[CrewStore] Crews loaded: {crews.Count}");
            Loaded?.Invoke();
        }

        private void HandleFacilityAssignCrew(FacilityAssignCrew data)
        {
            UpsertCrews(data?.Crews);
        }

        private void HandleFleetAssignCrew(FleetAssignCrew data)
        {
            UpsertCrews(data?.Crews);
        }

        // Upsert each carried crew by No (the crews PK — there is no per-crew instance
        // id). An unknown No is added so duplicate dispatch / event ordering cannot
        // wedge the cache; Loaded is raised so crew-displaying UI refreshes.
        private void UpsertCrews(List<Crew> updated)
        {
            if (updated == null || updated.Count == 0)
            {
                return;
            }
            foreach (Crew crew in updated)
            {
                bool found = false;
                for (int i = 0; i < crews.Count; i++)
                {
                    if (crews[i].No.Equals(crew.No))
                    {
                        crews[i] = crew;
                        found = true;
                        break;
                    }
                }
                if (!found)
                {
                    crews.Add(crew);
                }
            }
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
