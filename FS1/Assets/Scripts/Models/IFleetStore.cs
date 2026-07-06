using System;
using System.Collections.Generic;
using FS1.Network;

namespace FS1.Models
{
    public interface IFleetStore
    {
        IReadOnlyList<Fleet> Fleets { get; }
        // The first fleet, matched by fleet No (FleetStore.FirstFleetIdx) — NOT list
        // index — so a future multi-fleet roster cannot pick the wrong entry. Null when
        // no fleet with that No is loaded. Mirrors HomesteadShipArrivalBinder.GetPrimaryFleet.
        Fleet FirstFleet { get; }
        // The user's ships (id, CMS ship type, owning fleet_idx, and the
        // cabin-ordered roster — assigned_crew_nos[0] is the captain). Ships ride
        // the fleet domain surface (FleetStatus.Ships / FleetAssignCrew.Ships).
        IReadOnlyList<Ship> Ships { get; }
        // The shipyard snapshot (level / exp / building slot). Rides the fleet-status surface
        // (FleetStatus.Shipyard) and is refreshed by the fleet/buildShip + fleet/getShip replies.
        // Pure display cache — null until the first FleetStatus arrives.
        Shipyard Shipyard { get; }
        event Action Loaded;
        event Action FleetTargetUpdated;
        event Action<FleetWaypoints> FleetPathReceived;
        // Raised when an assignCrew response changed one or more ships' rosters.
        event Action ShipUpdated;
        // Raised when the shipyard snapshot changed (status load, buildShip, or getShip). The
        // concrete FleetStore already declares + fires this from HandleFleetStatus /
        // HandleFleetBuildShip / HandleFleetGetShip; exposing it on the interface lets a
        // ViewModel observe shipyard changes without depending on the concrete Store
        // (CLIENT_RULE §10.2). Mirrors the existing FleetCargoChanged event below.
        event Action ShipyardChanged;
        // Raised after a cargo move (trade/buy or item/{load,unload,unloadAll}Cargo) refreshes
        // the cached fleet's cargo. A SILENT cache refresh raises no movement signal, but cargo
        // CONTENTS changed — UIs that display the hold (StoragePopup ship-hold grid) subscribe to
        // this so they re-render after a move. Movement state is unaffected (see FleetTargetUpdated).
        event Action FleetCargoChanged;
        void Clear();
    }
}
