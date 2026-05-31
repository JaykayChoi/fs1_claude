#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.L2C;

namespace FS1.Backend.Local
{
    // Mail domain offline backend (the "API/business" half of the domain's two-class
    // split: LocalMailDatabase = DB queries, this = API processing). Mail mutations
    // (Read/Receive/ReceiveAll/Delete) are out of scope for this load-only iteration, so
    // its only API operation today is the status load: assemble the L2C MailStatus from
    // the database + CMS and publish it. Mirrors LocalFleetBackend, with Order => 4 (the
    // Mail slot, matching RemotePostLoginGameStateLoader's Item 0 -> Facility 1 ->
    // Crew 2 -> Fleet 3 -> Mail 4 order).
    //
    // Unlike the other load-only backends, this one injects ICmsProvider: the Mail DTO's
    // SenderName/SenderProfile (and the Title/Body fallback) are NOT persisted in the mails
    // row — they are resolved from the CMS mail row at DTO-build time — so the model's
    // ToStatusDtos needs the provider. The provider is threaded through here from DI.
    public sealed class LocalMailBackend : ILocalStatusLoader
    {
        private readonly NetworkEventBus eventBus;
        private readonly ILocalMailDatabase db;
        private readonly ICmsProvider cms;

        // The in-memory authoritative mail model (the genv mirror; LOCALBACKEND.md §3/§4).
        // Owned and `new`d here, NOT DI-registered: it is per-save state private to this
        // backend, and the backend is the only thing that loads/reads it. It has no
        // dependencies, so a plain field initializer suffices. (Mail wraps state in SecureInt
        // — it gates reward claiming — and attachment amounts in SecureLong, and keeps the
        // model for genv-parity and so a future mail mutation drops in identically.)
        private readonly LocalMailModel model = new LocalMailModel();

        public LocalMailBackend(NetworkEventBus eventBus, ILocalMailDatabase db, ICmsProvider cms)
        {
            this.eventBus = eventBus;
            this.db = db;
            this.cms = cms;
        }

        public int Order => 4;

        public async UniTask LoadAndPublishAsync()
        {
            // Load the raw rows into the authoritative model (clear-then-replace), then
            // publish the PLAIN L2C status the model emits (resolving sender/title from CMS).
            // A new save loads whatever mails were seeded (or none), so Mails is simply that
            // list. The published MailStatus is identical to a server response, so MailStore
            // is unchanged across modes.
            List<MailRow> rows = await db.GetActiveSaveMailRowsAsync();
            model.LoadFrom(rows);

            var status = new MailStatus
            {
                Mails = model.ToStatusDtos(cms),
            };
            eventBus.Publish<MailStatus>(status);
        }
    }
}
#endif
