#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.L2C;

namespace FS1.Backend.Local
{
    // Crew domain offline backend (the "API/business" half of the domain's two-class
    // split: LocalCrewDatabase = DB queries, this = API processing). Crew is load-only
    // (the server `crews` table has no Req* mutation -> no ICrewBackend), so its only
    // API operation is the status load: assemble the L2C CrewStatus from the database
    // and publish it. Mirrors LocalItemBackend, with Order => 2 (the Crew slot, matching
    // RemotePostLoginGameStateLoader's Item 0 -> Facility 1 -> Crew 2 -> ... order).
    public sealed class LocalCrewBackend : ILocalStatusLoader
    {
        private readonly LocalBackend backend;
        private readonly NetworkEventBus eventBus;
        private readonly ILocalCrewDatabase db;

        // The in-memory authoritative crew model (the genv mirror; LOCALBACKEND.md §3/§4).
        // A SHARED DI singleton (the LocalItemModel precedent), NOT `new`d here: crew
        // assignment is a cross-domain effect of facility/fleet assignCrew, so
        // LocalFacilityBackend / LocalFleetBackend validate against and mutate THIS same
        // instance while this backend remains its load-only filler. RunBootDiSmoke asserts
        // the reference equality (the single-instance cheat-defense invariant).
        private readonly LocalCrewModel model;

        public LocalCrewBackend(LocalBackend backend, NetworkEventBus eventBus,
            ILocalCrewDatabase db, LocalCrewModel model)
        {
            this.backend = backend;
            this.eventBus = eventBus;
            this.db = db;
            this.model = model;
        }

        public int Order => 2;

        public async UniTask LoadAndPublishAsync()
        {
            // Load the raw rows into the authoritative model (clear-then-replace), stamping
            // the active save id (the freshness stamp the assignCrew authorities and
            // LocalAssignmentRebuilder check), then publish the PLAIN L2C status the model
            // emits. A new save has zero crews (no default crew seed), so Crews is simply an
            // empty list in that case. The published CrewStatus is identical to a server
            // response, so CrewStore is unchanged across modes.
            List<CrewRow> rows = await db.GetActiveSaveCrewRowsAsync();
            model.LoadFrom(rows, backend.ActiveSaveId);

            var status = new CrewStatus
            {
                Crews = model.ToStatusDtos(),
            };
            eventBus.Publish<CrewStatus>(status);
        }
    }
}
#endif
