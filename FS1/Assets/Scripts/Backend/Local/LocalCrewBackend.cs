#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.L2C;

namespace FS1.Backend.Local
{
    // SERVER-PARITY: go/lobbyd/route/crew/crew.go#handleStatus — change both sides
    // Crew domain localbackend (the "API/business" half of the domain's two-class
    // split: LocalCrewDatabase = DB queries, this = API processing). Crew is load-only
    // (the go server `crews` table has no Req* mutation -> no ICrewBackend), so its only
    // API operation is the status load: assemble the L2C CrewStatus from the database
    // and publish it. Mirrors LocalItemBackend, with Order => 1 — the Crew slot in the
    // sweep Item 0 -> Crew 1 -> Facility 2 -> Fleet 3 -> Mail 4 -> Port 5 -> Track 6. Crew runs
    // BEFORE facility (2) and fleet (3) on purpose: the derived assigned_crew_no view
    // (FacilityModelEntry.AssignedCrewNo / ShipModelEntry.AssignedCrewNos) is rebuilt by
    // LocalAssignmentRebuilder from these crew rows, and that rebuild only fills entries for
    // models already loaded — so with crew loaded first the facility/fleet loaders derive
    // straight from the already-loaded crew model. (The facility/fleet loaders also force-load
    // crew via the rebuilder, so correctness does not strictly depend on this order — but
    // loading crew first matches the go server sweep and keeps the localbackend and remote
    // orchestrators identical, and makes the rebuilder's force-load a no-op.)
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

        public int Order => 1;

        public async UniTask LoadAndPublishAsync()
        {
            // Load the raw rows into the authoritative model (clear-then-replace), stamping
            // the active save id (the freshness stamp the assignCrew authorities and
            // LocalAssignmentRebuilder check), then publish the PLAIN L2C status the model
            // emits. A new save is seeded with the default crews — the crew-type default
            // items LocalCrewDatabase.SeedDefaults routes into `crews`, mirroring go
            // giveDefaultItems granting the crew-type DefaultItem rows into Store().Crew — so
            // Crews reflects those owned-unassigned crews, not an empty list. The tutorial inn
            // gate keys on this starting count (LocalPortBackend, CmsEx.DefaultCrewCount = the
            // client mirror of len(cms.DefaultCrewNos)). The published CrewStatus is identical
            // to a server response, so CrewStore is unchanged across modes.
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
