#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.L2C;

namespace FS1.Backend.Local
{
    // Item domain localbackend (the "API/business" half of the domain's two-class
    // split: LocalItemDatabase = DB queries, this = API processing). Item is load-only
    // (no gameplay mutations -> no IItemBackend), so its only API operation is the
    // status load: assemble the L2C ItemStatus from the database and publish it.
    //
    // A mutation domain's backend additionally implements its gameplay port, e.g.
    // LocalFacilityBackend : IFacilityBackend, ILocalStatusLoader — load + Move/Keep/Buy
    // in ONE class over the same LocalFacilityDatabase. There is never a separate
    // status-loader class.
    //
    // SERVER-PARITY: go/lobbyd/route/item/status.go#handleStatus — change both sides
    public sealed class LocalItemBackend : ILocalStatusLoader
    {
        private readonly LocalBackend backend;
        private readonly NetworkEventBus eventBus;
        private readonly ILocalItemDatabase db;

        // The in-memory authoritative items model (the genv mirror; LOCALBACKEND.md §3/§4).
        // INJECTED (not `new`d) and DI-registered as a Lifetime.Singleton, because it is now
        // SHARED: LocalFacilityBackend.Buy validates/spends materials against this SAME
        // instance (the cross-domain spend — items have no IItemBackend, so item-quantity
        // changes happen inside the Facility/Mail mutation backends; STEAM_BUILD_MODE.md).
        // This backend still owns the load (LoadFrom on it), and the model stays per-user
        // (the Singleton lives for the session); a save switch reloads it via LoadFrom's
        // clear-then-replace. One shared instance is the cheat-defense invariant — Facility.Buy
        // must spend the very amounts this loader populated, never a second copy.
        private readonly LocalItemModel model;

        public LocalItemBackend(
            LocalBackend backend, NetworkEventBus eventBus, ILocalItemDatabase db, LocalItemModel model)
        {
            this.backend = backend;
            this.eventBus = eventBus;
            this.db = db;
            this.model = model;
        }

        public int Order => 0;

        public async UniTask LoadAndPublishAsync()
        {
            // Load the raw rows into the authoritative model (clear-then-replace, amount
            // wrapped in SecureLong), then publish the PLAIN L2C status the model emits.
            // DpTransformedItems is always a non-null empty list — the server
            // dp_transformed_items table is unused in localbackend, and ItemStore.HandleItemStatus
            // guards null on both lists. The published ItemStatus is identical to a server
            // response (no Secure*), so ItemStore is unchanged across modes.
            List<ItemRow> rows = await db.GetActiveSaveItemRowsAsync();
            // Stamp the active save id so a cross-domain item mutation (the Cheat backend's
            // freshness guard, Facility.Buy, Mail.Receive) can assert the shared items model
            // was loaded for the active save. LoadAndPublishAsync only runs with an active
            // save context, so GetValueOrDefault() yields the real id (mirrors the Mail loader).
            model.LoadFrom(rows, backend.ActiveSaveId.GetValueOrDefault());

            var status = new ItemStatus
            {
                Items = model.ToStatusDtos(),
                DpTransformedItems = new List<ItemNo>(),
            };
            eventBus.Publish<ItemStatus>(status);
        }
    }
}
#endif
