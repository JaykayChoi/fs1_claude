using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Models;
using FS1.Network.Core;
using FS1.Network.L2C;

namespace FS1.Models.Application
{
    // Owns the 여관(inn) snapshot freshness policy + the gated crew/port_status fetch shared by
    // the two call sites that need it: the PortScene-entry warmup (PortHudView.OnEnterHud) and
    // the inn popup open (InnPopupViewModel). Both ask EnsureFreshAsync, which SKIPS the server
    // round-trip when CrewStore already holds a snapshot within the CMS reset cycle — so
    // Homestead↔Port transitions no longer re-fetch an inn the client already has.
    //
    // The inn snapshot itself lives in CrewStore (fed by the crew/port_status + crew/hire L2C
    // events, online and localbackend alike); this service only READS it and decides whether to fetch.
    // A Store must never call a backend (CLIENT_RULE §6), which is exactly why the gated fetch
    // lives here — the single shared freshness seam — and not on CrewStore or duplicated in two
    // ViewModels.
    public interface IPortInnService
    {
        bool IsExpired(long innUpdatedSec);
        int RemainingSec(long innUpdatedSec);
        bool IsFresh(PortNo port);
        UniTask<bool> EnsureFreshAsync(PortNo port);
    }

    public sealed class PortInnService : IPortInnService
    {
        private readonly ICrewStore crewStore;
        private readonly IPortBackend portBackend;
        private readonly IGameClock clock;

        public PortInnService(ICrewStore crewStore, IPortBackend portBackend, IGameClock clock)
        {
            this.crewStore = crewStore;
            this.portBackend = portBackend;
            this.clock = clock;
        }

        // Reset cycle in seconds (CMS hours). A tutorial inn (InnUpdatedSec == 0) is always past
        // it, so it always reads as expired and refetches — the intended tutorial behaviour.
        private static long CycleSec => (long)CrewPortResetCycleHours.Value * 3600L;

        // Expired when now has passed InnUpdatedSec + the reset cycle. Uses IGameClock on purpose:
        // ONLINE GetUnixSec() is server-aligned (UtcNow + diffSec seeded from Login/Pong), so it
        // compares a server-aligned "now" against the InnUpdatedSec the server stamped against its
        // own clock. In the localbackend (Steam) there is no Pong, so diffSec == 0 and it falls back to raw
        // local UtcNow, which matches LocalPortBackend's wall-clock InnUpdatedSec stamp (a
        // clock-rollback hole is the same accepted casual cheat as Mail expiry — LOCALBACKEND §4).
        // Do NOT swap to DateTimeOffset.UtcNow: that would regress the online server-alignment.
        public bool IsExpired(long innUpdatedSec)
        {
            return clock.GetUnixSec() - innUpdatedSec >= CycleSec;
        }

        // Seconds until the inn refreshes (InnUpdatedSec + cycle − now), clamped to >= 0.
        public int RemainingSec(long innUpdatedSec)
        {
            long remaining = innUpdatedSec + CycleSec - clock.GetUnixSec();
            return remaining > 0 ? (int)remaining : 0;
        }

        // A cached snapshot exists for this port AND is still within the reset cycle.
        public bool IsFresh(PortNo port)
        {
            return crewStore.TryGetPortInn(port, out PortInn inn) && !IsExpired(inn.InnUpdatedSec);
        }

        // Fetch crew/port_status ONLY when the cache is missing/expired for this port. The
        // response flows into CrewStore via its crew/port_status subscription, so the caller can
        // read the fresh snapshot straight from the Store afterwards. Returns true when the
        // snapshot is fresh afterwards (already-fresh short-circuit OR a successful fetch).
        public async UniTask<bool> EnsureFreshAsync(PortNo port)
        {
            if (IsFresh(port))
            {
                return true;
            }
            NetworkResponse<CrewPortStatus> res = await portBackend.ReqCrewPortStatusAsync(port);
            // Require non-null Data: a success with a null body would leave CrewStore's
            // HandleCrewPortStatus (which early-returns on null) un-updated, so reporting it as
            // "fresh" would mask the miss. Mirrors the old InnPopupViewModel.FetchAsync guard.
            return res.IsSuccess && res.Data != null;
        }
    }
}
