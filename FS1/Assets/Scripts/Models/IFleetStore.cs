using System;
using System.Collections.Generic;
using FS1.Network;

namespace FS1.Models
{
    public interface IFleetStore
    {
        IReadOnlyList<Fleet> Fleets { get; }
        event Action Loaded;
        event Action FleetTargetUpdated;
        event Action<FleetWaypoints> FleetPathReceived;
        void Clear();
    }
}
