#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using FS1.Network.Core;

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
            // Real loaders run in Order (mirrors RemotePostLoginGameStateLoader's
            // Item(0) -> Crew(1) -> Facility(2) -> Fleet(3) -> Mail(4) -> Track(5) sweep). The
            // Order is LOAD-BEARING — the same ordering constraints the online sweep documents:
            //   - Item BEFORE Facility: Facility's loader (LocalFacilityBackend, Order 2) now
            //     SETTLES elapsed production on load and CONSUMES materials against the shared
            //     LocalItemModel, so the item model must be loaded first (it asserts this and
            //     skips settlement otherwise).
            //   - Crew BEFORE Facility (+ Fleet): each derives its own assigned_crew_no from the
            //     already-loaded crew; the facility batch settlement only settles a crewed
            //     facility, so it needs the derived AssignedCrewNo current.
            //   - Track LAST: it latches store completeness once every preceding domain landed.
            // Each domain encodes its slot via its ILocalStatusLoader.Order; do NOT renumber a
            // backend's Order without re-checking these dependencies.
            this.backends = backends.OrderBy(b => b.Order).ToList();
            this.eventBus = eventBus;
        }

        /// <inheritdoc/>
        public async UniTask LoadAllAsync()
        {
            // All six status domains (Item / Crew / Facility / Fleet / Mail / Track) now ship
            // a real loader, so there are no transitional empties left to publish — every
            // domain's LocalXBackend registers as ILocalStatusLoader and runs in the loop
            // below, in Order. (The transitional-empties step existed only while domains
            // were being built out one at a time; the last empty was Facility's, removed
            // when its loader shipped.) Per-domain query/business logic still lives in each
            // backend, never here.
            // `backends` is pre-sorted by Order in the ctor — this loop runs item -> crew ->
            // facility -> fleet -> mail -> track. The order is load-bearing (see ctor): facility's
            // load-time settlement needs item + crew already published. Do not reorder.
            foreach (ILocalStatusLoader backend in backends)
            {
                await backend.LoadAndPublishAsync();
            }
        }
    }
}
#endif
