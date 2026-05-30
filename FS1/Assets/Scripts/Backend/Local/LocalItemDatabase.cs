#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using FS1.Network;
using FS1.Network.L2C;

namespace FS1.Backend.Local
{
    // DB-query layer for the offline `items` table (the "DB queries" half of the
    // domain's two-class split; LocalItemBackend is the API/business half). The ONLY
    // place that knows the items SQL + row shape (ItemRow / ItemRowMapper).
    //
    // The interface lets a domain's business logic be tested against a fake database
    // (no SQLite) — sidestepping the shared static async-pool crash hazard in tests
    // (LOCALBACKEND.md Testing). The concrete impl is SQLite over the shared
    // LocalBackend connection; storage is always SQLite offline, so the interface is
    // for test-mockability, not runtime swapping.
    public interface ILocalItemDatabase
    {
        // The active save's items as L2C DTOs. Empty list when no active save.
        UniTask<List<Item>> GetActiveSaveItemsAsync();
    }

    public sealed class LocalItemDatabase : ILocalItemDatabase
    {
        private readonly LocalBackend backend;

        public LocalItemDatabase(LocalBackend backend)
        {
            this.backend = backend;
        }

        public async UniTask<List<Item>> GetActiveSaveItemsAsync()
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return new List<Item>();
            }

            var rows = await backend.Db.QueryAsync<ItemRow>(
                "SELECT save_id, item_id, item_no, amount, lv, opt, save_version " +
                "FROM items WHERE save_id = ?",
                backend.ActiveSaveId.Value.ToString());

            return rows.Select(ItemRowMapper.Map).ToList();
        }
    }
}
#endif
