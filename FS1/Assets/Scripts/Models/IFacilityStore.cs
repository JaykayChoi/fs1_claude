using System;
using System.Collections.Generic;
using FS1.Network;

namespace FS1.Models
{
    public interface IFacilityStore
    {
        IReadOnlyList<Facility> Facilities { get; }
        bool IsLoaded { get; }
        event Action Loaded;
        event Action FacilityUpdated;
        void Clear();
    }
}
