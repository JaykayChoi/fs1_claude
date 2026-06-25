using System;
using System.Collections.Generic;
using FS1.Cms;
using FS1.Network;

namespace FS1.Models
{
    // One port's cached 여관(inn) snapshot: the hireable-crew list + the unix-seconds timestamp
    // the go server (or localbackend authority) last (re)generated it. Held by CrewStore keyed by
    // port_no, fed by the crew/port_status and crew/hire L2C events. Read-only to callers — the
    // backing dictionary is never leaked.
    public sealed class PortInn
    {
        public long InnUpdatedSec { get; }
        public IReadOnlyList<CrewUnhired> Crews { get; }

        public PortInn(long innUpdatedSec, IReadOnlyList<CrewUnhired> crews)
        {
            InnUpdatedSec = innUpdatedSec;
            Crews = crews ?? Array.Empty<CrewUnhired>();
        }
    }

    public interface ICrewStore
    {
        IReadOnlyList<Crew> Crews { get; }
        event Action Loaded;

        // Per-port inn snapshot cache (fed by crew/port_status + the crew/hire response inn),
        // keyed by port_no. PortInnUpdated fires whenever a port's inn entry is added/updated, so
        // an open inn popup can re-read without a server round-trip. The inn snapshot lives here
        // (server-state in a Store, not a session-long ViewModel — CLIENT_RULE §6); the freshness
        // policy + gated fetch live in PortInnService (a Store must not call a backend).
        event Action PortInnUpdated;
        bool TryGetPortInn(PortNo port, out PortInn inn);

        void Clear();
    }
}
