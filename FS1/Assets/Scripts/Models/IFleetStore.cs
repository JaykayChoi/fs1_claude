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
        event Action Loaded;
        event Action FleetTargetUpdated;
        event Action<FleetWaypoints> FleetPathReceived;
        // Raised when an assignCrew response changed one or more ships' rosters.
        event Action ShipUpdated;
        void Clear();
    }
}
