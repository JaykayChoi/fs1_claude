#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using FS1.Network.Core;

namespace FS1.Backend.Local
{
    // IPostLoginGameStateLoader for the Steam (localbackend) path. Publishes typed-empty
    // status for not-yet-implemented domains FIRST, then runs each implemented domain's
    // localbackend (collected via ILocalStatusLoader) in Order — so a real load
    // OVERWRITES its transitional empty.
    //
    // Per-domain localbackend logic NEVER lives here — each domain is two classes
    // (XDatabase = DB queries, LocalXBackend = API/business). The backend does the load
    // (load-only domains) or load + mutations (mutation domains) and is collected here
    // through ILocalStatusLoader.
    //
    // Contrast RemotePostLoginGameStateLoader: there the go server owns the logic, so the
    // Remote adapter stays a thin pass-through.
    public sealed class LocalPostLoginGameStateLoader : IPostLoginGameStateLoader
    {
        private readonly IReadOnlyList<ILocalStatusLoader> backends;
        private readonly NetworkEventBus eventBus;

        // The store-completeness latch + the active-save source for it. After the sweep
        // loop finishes, this loader latches completion for the active save — the localbackend
        // mirror of go's track/status (last loader) calling RevalidateStoreComplete. The
        // model-less mutation backends (prologue) gate on it. See LocalStoreCompletion.
        private readonly LocalStoreCompletion storeCompletion;
        private readonly LocalBackend backend;

        public LocalPostLoginGameStateLoader(
            IEnumerable<ILocalStatusLoader> backends, NetworkEventBus eventBus,
            LocalStoreCompletion storeCompletion, LocalBackend backend)
        {
            // Real loaders run in Order (mirrors RemotePostLoginGameStateLoader's
            // Item(0) -> Crew(1) -> Facility(2) -> Shipyard(3) -> Fleet(4) -> Mail(5) -> Port(6) ->
            // Track(7) sweep). The
            // Order is LOAD-BEARING — the same ordering constraints the online sweep documents:
            //   - Item BEFORE Facility: Facility's loader (LocalFacilityBackend, Order 2) now
            //     SETTLES elapsed production on load and CONSUMES materials against the shared
            //     LocalItemModel, so the item model must be loaded first (it asserts this and
            //     skips settlement otherwise).
            //   - Crew BEFORE Facility (+ Fleet): each derives its own assigned_crew_no from the
            //     already-loaded crew; the facility batch settlement only settles a crewed
            //     facility, so it needs the derived AssignedCrewNo current.
            //   - Shipyard BEFORE Fleet: Shipyard (Order 3) is a PUBLISH-NOTHING loader — it only
            //     stamps the shared LocalShipyardModel; Fleet (Order 4, the SOLE shipyard publisher)
            //     reads that model into FleetStatus.Shipyard, so the model must be stamped first.
            //   - Track LAST: it latches store completeness once every preceding domain landed.
            // Each domain encodes its slot via its ILocalStatusLoader.Order; do NOT renumber a
            // backend's Order without re-checking these dependencies.
            this.backends = backends.OrderBy(b => b.Order).ToList();
            this.eventBus = eventBus;
            this.storeCompletion = storeCompletion;
            this.backend = backend;
        }

        /// <inheritdoc/>
        public async UniTask LoadAllAsync()
        {
            // Every status domain (Item / Crew / Facility / Fleet / Mail / Port / Track) now
            // ships a real loader, so there are no transitional empties left to publish —
            // domain's LocalXBackend registers as ILocalStatusLoader and runs in the loop
            // below, in Order. (The transitional-empties step existed only while domains
            // were being built out one at a time; the last empty was Facility's, removed
            // when its loader shipped.) Per-domain query/business logic still lives in each
            // backend, never here.
            // `backends` is pre-sorted by Order in the ctor — this loop runs item -> crew ->
            // facility -> shipyard -> fleet -> mail -> port -> track. The order is load-bearing (see
            // ctor): facility's load-time settlement needs item + crew already published, and
            // shipyard must stamp its model before fleet publishes FleetStatus.Shipyard. Do not reorder.
            foreach (ILocalStatusLoader backend in backends)
            {
                await backend.LoadAndPublishAsync();
            }

            // Sweep done for the active save — latch store completeness (the localbackend mirror
            // of go's track/status RevalidateStoreComplete). Reached ONLY when every loader
            // above succeeded; a loader that throws propagates out of LoadAllAsync before
            // this, leaving the store incomplete (correct — a half-loaded sweep must not
            // read as complete). The model-less mutation backends (prologue) gate on it.
            if (this.backend.ActiveSaveId.HasValue)
            {
                this.storeCompletion.MarkComplete(this.backend.ActiveSaveId.Value);
            }
        }
    }
}
#endif
