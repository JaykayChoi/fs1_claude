using System;
using System.Collections.Generic;
using FS1.Network;

namespace FS1.Models
{
    public interface ICrewStore
    {
        IReadOnlyList<Crew> Crews { get; }
        event Action Loaded;
        void Clear();
    }
}
