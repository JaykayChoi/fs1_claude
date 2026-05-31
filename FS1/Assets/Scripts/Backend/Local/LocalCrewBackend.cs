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
        private readonly NetworkEventBus eventBus;
        private readonly ILocalCrewDatabase db;

        // The in-memory authoritative crew model (the genv mirror; LOCALBACKEND.md §3/§4).
        // Owned and `new`d here, NOT DI-registered: it is per-save state private to this
        // backend, and the backend is the only thing that loads/reads it. It has no
        // dependencies, so a plain field initializer suffices. (Crew wraps nothing in
        // Secure* — it has no cheat-relevant field — but it keeps the model anyway for
        // genv-parity and so a future crew mutation drops in identically.)
        private readonly LocalCrewModel model = new LocalCrewModel();

        public LocalCrewBackend(NetworkEventBus eventBus, ILocalCrewDatabase db)
        {
            this.eventBus = eventBus;
            this.db = db;
        }

        public int Order => 2;

        public async UniTask LoadAndPublishAsync()
        {
            // Load the raw rows into the authoritative model (clear-then-replace), then
            // publish the PLAIN L2C status the model emits. A new save has zero crews (no
            // default crew seed), so Crews is simply an empty list in that case. The
            // published CrewStatus is identical to a server response, so CrewStore is
            // unchanged across modes.
            List<CrewRow> rows = await db.GetActiveSaveCrewRowsAsync();
            model.LoadFrom(rows);

            var status = new CrewStatus
            {
                Crews = model.ToStatusDtos(),
            };
            eventBus.Publish<CrewStatus>(status);
        }
    }
}
#endif
