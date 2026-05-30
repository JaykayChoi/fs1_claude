#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.L2C;

namespace FS1.Backend.Local
{
    // Item domain offline backend (the "API/business" half of the domain's two-class
    // split: LocalItemDatabase = DB queries, this = API processing). Item is load-only
    // (no gameplay mutations -> no IItemBackend), so its only API operation is the
    // status load: assemble the L2C ItemStatus from the database and publish it.
    //
    // A mutation domain's backend additionally implements its gameplay port, e.g.
    // LocalFacilityBackend : IFacilityBackend, ILocalStatusLoader — load + Move/Keep/Buy
    // in ONE class over the same LocalFacilityDatabase. There is never a separate
    // status-loader class.
    public sealed class LocalItemBackend : ILocalStatusLoader
    {
        private readonly NetworkEventBus eventBus;
        private readonly ILocalItemDatabase db;

        public LocalItemBackend(NetworkEventBus eventBus, ILocalItemDatabase db)
        {
            this.eventBus = eventBus;
            this.db = db;
        }

        public int Order => 0;

        public async UniTask LoadAndPublishAsync()
        {
            // DpTransformedItems is always a non-null empty list — the server
            // dp_transformed_items table is unused offline, and ItemStore.HandleItemStatus
            // guards null on both lists. Items come from the database.
            var status = new ItemStatus
            {
                Items = await db.GetActiveSaveItemsAsync(),
                DpTransformedItems = new List<ItemNo>(),
            };
            eventBus.Publish<ItemStatus>(status);
        }
    }
}
#endif
