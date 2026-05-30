#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.L2C;

namespace FS1.Backend.Local
{
    // IPostLoginGameStateLoader for the Steam (offline) path. Publishes typed-empty
    // status for not-yet-implemented domains FIRST, then runs each implemented domain's
    // offline backend (collected via ILocalStatusLoader) in Order — so a real load
    // OVERWRITES its transitional empty.
    //
    // Per-domain offline logic NEVER lives here — each domain is two classes
    // (XDatabase = DB queries, LocalXBackend = API/business). The backend does the load
    // (load-only domains) or load + mutations (mutation domains) and is collected here
    // through ILocalStatusLoader.
    //
    // Contrast RemotePostLoginGameStateLoader (5 lobby status fetches): there the
    // server owns the logic, so the Remote adapter stays a thin pass-through.
    public sealed class LocalPostLoginGameStateLoader : IPostLoginGameStateLoader
    {
        private readonly IReadOnlyList<ILocalStatusLoader> backends;
        private readonly NetworkEventBus eventBus;

        public LocalPostLoginGameStateLoader(
            IEnumerable<ILocalStatusLoader> backends, NetworkEventBus eventBus)
        {
            // Real loaders run in Order (mirrors RemotePostLoginGameStateLoader:
            // Item -> Facility -> Crew -> Fleet -> Mail) so any ordering-dependent store
            // code is consistent. Transitional empties (below) are placeholders and run
            // before all of them.
            this.backends = backends.OrderBy(b => b.Order).ToList();
            this.eventBus = eventBus;
        }

        /// <inheritdoc/>
        public async UniTask LoadAllAsync()
        {
            // TRANSITIONAL empties FIRST. Domains without an offline table yet publish
            // empty so their Stores init to a clean slate. Publishing these BEFORE the
            // real loaders makes the convergence step safe: when a domain ships, its
            // LocalXBackend registers as ILocalStatusLoader and runs in the loop below,
            // OVERWRITING the empty — so forgetting to delete a line here can no longer
            // clobber a real status (the real publish runs last and wins). Delete each
            // line as its domain ships. No real query/business logic ever goes here.
            eventBus.Publish<FacilityStatus>(new FacilityStatus { Facilities = new List<Facility>() });
            eventBus.Publish<CrewStatus>(new CrewStatus { Crews = new List<Crew>() });
            eventBus.Publish<FleetStatus>(new FleetStatus { Fleets = new List<Fleet>() });
            eventBus.Publish<MailStatus>(new MailStatus { Mails = new List<Mail>() });

            // Implemented domains own their load + publish, in Order — these overwrite
            // any transitional empty above for the same domain.
            foreach (ILocalStatusLoader backend in backends)
            {
                await backend.LoadAndPublishAsync();
            }
        }
    }
}
#endif
