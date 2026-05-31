#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network;
using FS1.Network.L2C;
using SQLite;
using UnityEngine;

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

        // The active save's raw item rows (no wrapper conversion). Empty list when no active
        // save. This is the load entry point for the in-memory authoritative model
        // (LocalItemModel.LoadFrom): the model needs the plain row values so it can wrap the
        // cheat-relevant amount in SecureLong itself. GetActiveSaveItemsAsync (DTO form) is
        // kept for direct callers/tests; both run the same SELECT.
        UniTask<List<ItemRow>> GetActiveSaveItemRowsAsync();

        // The cross-domain item-write primitive: deduct `amount` from a stack item's row
        // (item_no) for `saveId`. This is the ONLY conn-taking method on the items DB — it
        // lets another domain's write tx (LocalFacilityDatabase.SaveBuyAsync, which spends
        // facility-buy materials) deduct items while the items SQL stays here, in the items
        // DB. It does NOT open its own tx: the CALLER owns `conn`, so this MUST be called
        // inside an existing RunInTransactionAsync (so the facility insert + every item
        // deduction commit atomically as one unit — a partial spend would let a buy charge
        // materials without persisting the facility, or vice versa).
        void DeductStack(SQLiteConnection conn, string saveId, int itemNo, long amount);

        // The New-Game starter-item seed primitive, mirroring the OUTCOME of lobbyd
        // giveDefaultItems (auth/defaults.go) WITHOUT porting the FItemDiff/IItemAction
        // machinery (outcome-only; seed input is trusted CMS data, no cheat surface). It is
        // a conn-TAKING write that participates in a CALLER-owned transaction (the
        // LocalSaveDatabase New-Game composite) and NEVER opens its own tx — so the items
        // INSERTs commit atomically with the save_files/save_state INSERTs and every other
        // domain's seed. Synchronous conn.* only (never await inside the caller's
        // RunInTransactionAsync lambda). The minted item_id (MAX+1 per save) is SQL, so it
        // lives here. Routing (ItemTypeEx): skip facility-type and crew-type (their own
        // domains); everything else — including vault-type Money/Exp (e.g. Gold) — is seeded.
        void SeedDefaults(SQLiteConnection conn, string saveId, List<CmsDefaultItemRow> rows);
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
            // DTO form: delegate to the raw-row query (single source of the SELECT) and map.
            List<ItemRow> rows = await GetActiveSaveItemRowsAsync();
            return rows.Select(ItemRowMapper.Map).ToList();
        }

        public async UniTask<List<ItemRow>> GetActiveSaveItemRowsAsync()
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return new List<ItemRow>();
            }

            return await backend.Db.QueryAsync<ItemRow>(
                "SELECT save_id, item_id, item_no, amount, lv, opt, save_version " +
                "FROM items WHERE save_id = ?",
                backend.ActiveSaveId.Value.ToString());
        }

        // Deducts `amount` from the stack item's row in the SAME tx the caller already owns.
        // Synchronous conn.* only (never await inside a RunInTransactionAsync lambda) — the
        // caller (LocalFacilityDatabase.SaveBuyAsync) invokes this from inside its
        // RunInTransactionAsync(conn => ...) so the deduction commits atomically with the
        // facility insert. One row per stack item_no (the seed/spend invariant), so the
        // `WHERE item_no = ?` UPDATE hits exactly that single row.
        //
        // FAILURE MODE if that invariant ever breaks: this UPDATE deducts EVERY row sharing the
        // item_no, but the model side (LocalItemModel.SpendStack) deducts only the FIRST matching
        // entry. They agree today only because materials are stack items (one folded row per
        // item_no, guaranteed by the seed fold) and no unique-type item is a facility material.
        // If a future facility ever lists a unique-type material (multiple rows per item_no),
        // validate-vs-deduct diverge (over-deduction + model/DB mismatch) — deduct by the specific
        // item_id then (mirroring SpendStack's entry identity), or guard that a material item_no
        // resolves to exactly one row.
        public void DeductStack(SQLiteConnection conn, string saveId, int itemNo, long amount)
        {
            conn.Execute(
                "UPDATE items SET amount = amount - ? WHERE save_id = ? AND item_no = ?",
                amount, saveId, itemNo);
        }

        // Seeds the New-Game starter inventory into the items table inside the CALLER's
        // RunInTransactionAsync lambda (LocalSaveDatabase's New-Game composite), so it uses
        // only synchronous conn.* calls and never opens its own tx — the whole starter state
        // commits atomically.
        //
        // Routing (ItemTypeEx): skip facility-type and crew-type (their own domains);
        // everything else — including vault-type Money/Exp (e.g. Gold) — is seeded.
        //   - stack (non-unique): ONE row per item_no, amount summed across default rows
        //     (matches the server's IncItemGroupToDiff accumulation by item_no).
        //   - unique (Maseki..SeasonPass): Amount rows, each its own item_id, lv=0, opt='{}'
        //     (the server's unique-opt machinery is intentionally not ported).
        //
        // item_id minter (Option A): next id = MAX(item_id)+1 for this save (1 for a fresh
        // save), incremented per inserted row. Unique per save (PK is (save_id, item_id));
        // deterministic for a fixed default set; id reuse after a future deletion is
        // acceptable under the casual-cheat single-player model and does not arise at New
        // Game (no deletions).
        public void SeedDefaults(SQLiteConnection conn, string saveId, List<CmsDefaultItemRow> rows)
        {
            long nextItemId = conn.ExecuteScalar<long>(
                "SELECT IFNULL(MAX(item_id), 0) + 1 FROM items WHERE save_id = ?", saveId);

            // Stack items accumulate by item_no into a single row (id, summed amount).
            var stackByNo = new Dictionary<int, (long ItemId, long Amount)>();
            bool seededUnique = false;

            foreach (CmsDefaultItemRow d in rows)
            {
                CmsItemRow ir = d.ItemNoRow;
                if (ir == null)
                {
                    // Mirror the server's "No cms item" skip for an unresolved row.
                    continue;
                }
                if (!ItemTypeEx.BelongsInItemsTable(ir.ItemType))
                {
                    // Facility-type / crew-type land in their own domains.
                    continue;
                }

                // Observability (NOT validation): warn when a default grant exceeds the item
                // cap. MaxAmount == 0 means unlimited (mirrors the server GetItemMaxAmount).
                // The full ValidateDiff is deliberately not ported (trusted CMS data); this
                // only surfaces a misconfigured row — it still inserts.
                if (ir.MaxAmount != 0 && d.Amount > ir.MaxAmount)
                {
                    Debug.LogWarning(
                        $"[ItemSeed] default item_no {d.ItemNo} amount {d.Amount} " +
                        $"exceeds MaxAmount {ir.MaxAmount}");
                }

                if (ItemTypeEx.IsUniqueType(ir.ItemType))
                {
                    seededUnique = true;
                    for (int i = 0; i < d.Amount; i++)
                    {
                        conn.Execute(
                            "INSERT INTO items " +
                            "(save_id, item_id, item_no, amount, lv, opt, save_version) " +
                            "VALUES (?, ?, ?, ?, ?, '{}', ?)",
                            saveId,
                            nextItemId++,
                            d.ItemNo,
                            1L,
                            0,
                            LocalBackend.CurrentSaveVersion);
                    }
                }
                else
                {
                    if (stackByNo.TryGetValue(d.ItemNo, out var existing))
                    {
                        stackByNo[d.ItemNo] = (existing.ItemId, existing.Amount + d.Amount);
                    }
                    else
                    {
                        stackByNo[d.ItemNo] = (nextItemId++, d.Amount);
                    }
                }
            }

            foreach (KeyValuePair<int, (long ItemId, long Amount)> kv in stackByNo)
            {
                conn.Execute(
                    "INSERT INTO items " +
                    "(save_id, item_id, item_no, amount, lv, opt, save_version) " +
                    "VALUES (?, ?, ?, ?, ?, '{}', ?)",
                    saveId,
                    kv.Value.ItemId,
                    kv.Key,
                    kv.Value.Amount,
                    0,
                    LocalBackend.CurrentSaveVersion);
            }

            // Observability: make the data-untested unique branch visible rather than silent
            // — no current CMS default item resolves to a unique type.
            if (!seededUnique)
            {
                Debug.Log(
                    "[ItemSeed] no unique-type default items — unique seed branch not " +
                    "exercised (Risk #5)");
            }
        }
    }
}
#endif
