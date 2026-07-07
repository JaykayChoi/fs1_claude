using System;
using System.Collections.Generic;
using FS1.Cms;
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

        // Per-port 여관(inn) snapshot cache keyed by port_no. Fed by crew/port_status (full inn)
        // and the crew/hire response (post-hire inn for that port). PortInnService reads it to
        // decide whether a (warmup / popup) fetch is needed; an open inn popup re-reads it on
        // PortInnUpdated.
        private readonly Dictionary<int, PortInn> portInns = new();

        public IReadOnlyList<Crew> Crews => crews;

        public event Action Loaded;
        public event Action PortInnUpdated;

        public CrewStore(NetworkEventBus eventBus, ILobbyClient lobby)
        {
            this.eventBus = eventBus;
            this.lobby = lobby;
            eventBus.Subscribe<CrewStatus>(HandleCrewStatus);
            // Per-port inn snapshot sink. crew/port_status is published by BOTH RemotePortBackend
            // (via SendAsync → PublishL2CResponse) and the localbackend LocalPortBackend
            // (eventBus.Publish<CrewPortStatus>), so this caches identically online and localbackend.
            eventBus.Subscribe<CrewPortStatus>(HandleCrewPortStatus);
            // Both assignCrew responses carry every crew whose assigned_id changed
            // (assigned / displaced / unassigned) — upsert each by No so the cache
            // reflects assignments without waiting for the next full CrewStatus.
            eventBus.Subscribe<FacilityAssignCrew>(HandleFacilityAssignCrew);
            eventBus.Subscribe<FleetAssignCrew>(HandleFleetAssignCrew);
            // fleet/changeFleet carries every crew whose assigned_id changed when a ship moves
            // between the dock and a fleet (joining assigns a roster, docking clears it) — upsert
            // each by No, exactly like the assignCrew handlers.
            eventBus.Subscribe<FleetChangeFleet>(HandleFleetChangeFleet);
            // Crew GRANT sink (crew/hire response; cheat item / mail attachments synthesize
            // the same packet). The transport is the crew/hire response packet L2C.CrewHire —
            // emitted by the server's hire reply, and synthesized by NetworkClientBase from a
            // response's Crew field for cheat/mail (mirrors how facility grants reuse
            // FacilityBuy). It routes to UpsertCrews (additive upsert-by-No), NOT
            // HandleCrewStatus — the latter full-replaces the cache, so a partial granted-only
            // payload would wipe every other owned crew.
            eventBus.Subscribe<CrewHire>(HandleCrewHire);
            lobby.OnSessionExpired += HandleSessionExpired;
        }

        public void Dispose()
        {
            eventBus.Unsubscribe<CrewStatus>(HandleCrewStatus);
            eventBus.Unsubscribe<CrewPortStatus>(HandleCrewPortStatus);
            eventBus.Unsubscribe<FacilityAssignCrew>(HandleFacilityAssignCrew);
            eventBus.Unsubscribe<FleetAssignCrew>(HandleFleetAssignCrew);
            eventBus.Unsubscribe<FleetChangeFleet>(HandleFleetChangeFleet);
            eventBus.Unsubscribe<CrewHire>(HandleCrewHire);
            lobby.OnSessionExpired -= HandleSessionExpired;
        }

        private void HandleCrewStatus(CrewStatus data)
        {
            crews = data.Crews ?? new List<Crew>();
            Debug.Log($"[CrewStore] Crews loaded: {crews.Count}");
            Loaded?.Invoke();
        }

        // crew/port_status — cache the port's inn snapshot by port_no (overwriting any prior
        // entry for that port). InnUpdatedSec == 0 is the server's tutorial signal; stored
        // verbatim (it always reads as expired so the next open refetches).
        private void HandleCrewPortStatus(CrewPortStatus data)
        {
            if (data == null)
            {
                return;
            }
            portInns[data.PortNo.Value] = new PortInn(data.InnUpdatedSec, data.CrewUnhired);
            PortInnUpdated?.Invoke();
        }

        private void HandleFacilityAssignCrew(FacilityAssignCrew data)
        {
            UpsertCrews(data?.Crews);
        }

        private void HandleFleetAssignCrew(FleetAssignCrew data)
        {
            UpsertCrews(data?.Crews);
        }

        private void HandleFleetChangeFleet(FleetChangeFleet data)
        {
            UpsertCrews(data?.Crews);
        }

        // Crew grant (crew/hire response; cheat/mail synthesize the same packet) — additive
        // upsert into the cache, exactly like the assignCrew handlers. The hire response
        // carries the single granted crew in Crew; wrap it in a one-element list for
        // UpsertCrews. Never routes through HandleCrewStatus (full-replace) — see the ctor
        // subscription comment.
        private void HandleCrewHire(CrewHire data)
        {
            if (data == null)
            {
                return;
            }
            if (data.Crew != null)
            {
                UpsertCrews(new List<Crew> { data.Crew });
            }
            // The hire response also carries the POST-hire inn for this port (InnCrews +
            // InnUpdatedSec, the just-hired crew excluded), so the popup refreshes WITHOUT a
            // crew/port_status round-trip. Only a genuine crew/hire reply sets a real port — the
            // cheat/mail-synthesized CrewHire packets carry no port (PortNo 0) / no inn, so guard
            // on a non-zero port to avoid polluting the cache. A TUTORIAL hire returns
            // InnUpdatedSec == 0 + empty InnCrews; store it verbatim (0 reads as expired so the
            // next open refetches the now-normal inn) — do NOT substitute a real timestamp.
            if (data.PortNo.Value != 0)
            {
                portInns[data.PortNo.Value] = new PortInn(data.InnUpdatedSec, data.InnCrews);
                PortInnUpdated?.Invoke();
            }
        }

        public bool TryGetPortInn(PortNo port, out PortInn inn)
        {
            return portInns.TryGetValue(port.Value, out inn);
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
            portInns.Clear();
        }

        private void HandleSessionExpired()
        {
            Clear();
            Debug.Log("[CrewStore] Session expired, data cleared");
        }
    }
}
