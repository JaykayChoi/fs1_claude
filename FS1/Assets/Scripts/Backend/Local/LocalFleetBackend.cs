#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.L2C;

namespace FS1.Backend.Local
{
    // Fleet domain offline backend (the "API/business" half of the domain's two-class
    // split: LocalFleetDatabase = DB queries, this = API processing). Offline fleets are
    // load-only stationary snapshots — the Fleet movement mutations (Target/Path/Arrive)
    // are out of scope offline (the client recomputes motion from pos/target/move_start),
    // so its only API operation is the status load: assemble the L2C FleetStatus from the
    // database and publish it. Mirrors LocalCrewBackend, with Order => 3 (the Fleet slot,
    // matching RemotePostLoginGameStateLoader's Item 0 -> Facility 1 -> Crew 2 -> Fleet 3
    // -> Mail 4 order).
    public sealed class LocalFleetBackend : ILocalStatusLoader
    {
        private readonly NetworkEventBus eventBus;
        private readonly ILocalFleetDatabase db;

        // The in-memory authoritative fleet model (the genv mirror; LOCALBACKEND.md §3/§4).
        // Owned and `new`d here, NOT DI-registered: it is per-save state private to this
        // backend, and the backend is the only thing that loads/reads it. It has no
        // dependencies, so a plain field initializer suffices. (Fleet wraps the 4 positions
        // in SecureInt — they are the cheat-relevant map coordinates — and keeps the model
        // for genv-parity and so a future fleet mutation drops in identically.)
        private readonly LocalFleetModel model = new LocalFleetModel();

        public LocalFleetBackend(NetworkEventBus eventBus, ILocalFleetDatabase db)
        {
            this.eventBus = eventBus;
            this.db = db;
        }

        public int Order => 3;

        public async UniTask LoadAndPublishAsync()
        {
            // Load the raw rows into the authoritative model (clear-then-replace), then
            // publish the PLAIN L2C status the model emits. A new save loads whatever
            // fleets were seeded (or none), so Fleets is simply that list. The published
            // FleetStatus is identical to a server response, so FleetStore is unchanged
            // across modes.
            List<FleetRow> rows = await db.GetActiveSaveFleetRowsAsync();
            model.LoadFrom(rows);

            var status = new FleetStatus
            {
                Fleets = model.ToStatusDtos(),
            };
            eventBus.Publish<FleetStatus>(status);
        }
    }
}
#endif
