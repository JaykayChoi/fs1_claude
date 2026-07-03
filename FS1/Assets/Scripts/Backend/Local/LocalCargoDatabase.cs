#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using SQLite;

namespace FS1.Backend.Local
{
    // DB-query/write layer for the localbackend cargo (선창) move — the "DB queries" half of the
    // domain's two-class split (LocalCargoBackend is the API/business half). It owns the ONE
    // composite transaction a cargo load/unload commits, the localbackend mirror of the go server's
    // wdb.SaveItemCargoMove (item_cargo.go): the itemstore change (a consume for load, a grant
    // for unload) AND the fleet's new cargo column commit together, atomically.
    //
    // Why a DEDICATED cargo DB (not just LocalFleetDatabase + LocalItemDatabase): the cargo
    // move's items write is unique — load is a plain stack DEDUCT (reusable), but unload is a
    // stack GRANT that ALSO writes an ABSOLUTE average_cost over the row (the freshly-blended
    // cost), which neither LocalItemDatabase.GrantAttachments (no average_cost) nor DeductStack
    // covers. Rather than widen the shared items grant primitive with a cargo-only cost param,
    // the cargo move owns its own composite tx here, exactly as the go server gives cargo its own
    // wdb.SaveItemCargoMove instead of routing through the generic inventory save. The fleets
    // write is a single-row cargo-column UPDATE keyed on (user_id, fleet_idx); pos/target/
    // move_start are untouched (a cargo move does not move the fleet — server parity).
    //
    // DB lock order: items → fleets → main_quests/play_tracks (the go server's
    // items → fleets → main_quests). An unload IS an itemstore acquisition, so it accumulates
    // a GetItem TrackDiff in the SAME tx (LocalTrackDatabase.UpsertInTransaction as the LAST
    // write, after the fleets cargo UPDATE — the canonical lock order). A load does NOT (cargo
    // is not an inventory acquire — server parity), so SaveLoadCargoAsync takes no track upsert.
    //
    // The interface lets the cargo backend be tested against a fake database (no SQLite) —
    // the shared static async-pool crash hazard in tests (LOCALBACKEND.md Testing). The
    // concrete impl is SQLite over the shared LocalBackend connection; storage is always
    // SQLite in localbackend, so the interface is for test-mockability, not runtime swapping.
    public interface ILocalCargoDatabase
    {
        // LOAD persist (the localbackend mirror of SaveItemCargoMove for a load): deduct `count` of
        // the goods stack `itemNo` from the itemstore, and UPDATE the fleet's cargo column to
        // `newCargoJson` (NULL when empty). ONE atomic tx (items → fleets). The source stack's
        // average_cost is UNCHANGED (a load reads it as the blend SOURCE but never rewrites it),
        // so this is a plain amount DEDUCT plus the cargo UPDATE — no average_cost write here.
        // The caller has validated sufficiency (the stack holds >= count). tx-owning.
        UniTask SaveLoadCargoAsync(
            long userId, int fleetIdx, int itemNo, long count, string newCargoJson);

        // UNLOAD persist (the localbackend mirror of SaveItemCargoMove for an unload): grant the
        // `slots` (each an itemNo + amount + the already-BLENDED absolute average_cost the
        // caller computed) into the itemstore — stack-MERGE the amount onto the existing row (or
        // INSERT a fresh one) AND write the blended average_cost as an ABSOLUTE value over the
        // row — and UPDATE the fleet's cargo column to `newCargoJson` (NULL when empty), then
        // (the unload IS an itemstore acquisition — server parity) write the GetItem `trackUpsert`
        // as the LAST step. ONE atomic tx (items → fleets → main_quests/play_tracks). `trackUpsert`
        // null = no accumulation (no-op). Returns each granted stack's POST-STATE row so the caller
        // mirrors it into the in-memory items model + publishes the matching ItemDiffEvent. A
        // single-slot list is the unloadCargo case; a multi-slot list is the unloadAllCargo
        // batch (every slot grants in the SAME tx). tx-owning.
        UniTask<List<ItemRow>> SaveUnloadCargoAsync(
            long userId, int fleetIdx, List<CargoGrant> slots, string newCargoJson,
            TrackUpsertData trackUpsert = null);
    }

    // One itemstore grant the unload persist applies: `count` of `itemNo` at the already-blended
    // absolute `averageCost`. The blend itself is computed by the backend (CargoCostBlend) before
    // the tx, so the DB layer only writes the final absolute values. Plain settable POCO.
    public sealed class CargoGrant
    {
        public int ItemNo { get; set; }

        public long Count { get; set; }

        public int AverageCost { get; set; }
    }

    public sealed class LocalCargoDatabase : ILocalCargoDatabase
    {
        private readonly LocalBackend backend;

        public LocalCargoDatabase(LocalBackend backend)
        {
            this.backend = backend;
        }

        public async UniTask SaveLoadCargoAsync(
            long userId, int fleetIdx, int itemNo, long count, string newCargoJson)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                // items first (lock order) — deduct the moved goods from the source stack. ONE
                // folded row per stack item_no (the goods invariant), so the item_no UPDATE hits
                // exactly that row. The source average_cost is NOT touched (a load reads it as the
                // blend source but leaves the remaining stack's cost unchanged — server parity).
                conn.Execute(
                    "UPDATE items SET amount = amount - ? WHERE user_id = ? AND item_no = ?",
                    count, userId, itemNo);

                // then fleets — update only this fleet row's cargo column (NULL when empty). A
                // cargo move does not move the fleet, so pos/target/move_start are untouched.
                conn.Execute(
                    "UPDATE fleets SET cargo = ? WHERE user_id = ? AND fleet_idx = ?",
                    newCargoJson, userId, fleetIdx);
            });
        }

        public async UniTask<List<ItemRow>> SaveUnloadCargoAsync(
            long userId, int fleetIdx, List<CargoGrant> slots, string newCargoJson,
            TrackUpsertData trackUpsert = null)
        {
            var granted = new List<ItemRow>(slots != null ? slots.Count : 0);

            await backend.Db.RunInTransactionAsync(conn =>
            {
                // items first (lock order) — grant every slot's amount into the itemstore and
                // write its blended average_cost as an ABSOLUTE value. Goods are stack items, so
                // each grant stack-MERGEs onto the single existing row (or INSERTs a fresh one).
                // The minted id continues the per-save MAX(item_id)+1 sequence (the seed/grant
                // minter), advanced once per inserted row.
                long nextItemId = conn.ExecuteScalar<long>(
                    "SELECT IFNULL(MAX(item_id), 0) + 1 FROM items WHERE user_id = ?", userId);

                foreach (CargoGrant slot in slots)
                {
                    List<ItemRow> existing = conn.Query<ItemRow>(
                        "SELECT user_id, item_id, item_no, amount, lv, average_cost, opt " +
                        "FROM items WHERE user_id = ? AND item_no = ?",
                        userId, slot.ItemNo);

                    if (existing.Count > 0)
                    {
                        // Stack-merge: bump the amount AND write the blended cost absolutely
                        // (NOT a delta) — the go server's standalone average_cost UPDATE per granted
                        // item_id, decoupled from the amount accumulation.
                        ItemRow row = existing[0];
                        long newAmount = row.Amount + slot.Count;
                        conn.Execute(
                            "UPDATE items SET amount = ?, average_cost = ? " +
                            "WHERE user_id = ? AND item_id = ?",
                            newAmount, slot.AverageCost, userId, row.ItemId);
                        granted.Add(new ItemRow
                        {
                            UserId = userId,
                            ItemId = row.ItemId,
                            ItemNo = slot.ItemNo,
                            Amount = newAmount,
                            Lv = row.Lv,
                            AverageCost = slot.AverageCost,
                            Opt = row.Opt,
                        });
                    }
                    else
                    {
                        // Brand-new stack — INSERT with the blended cost and a minted id.
                        long mintedId = nextItemId++;
                        conn.Execute(
                            "INSERT INTO items " +
                            "(user_id, item_id, item_no, amount, lv, average_cost, opt) " +
                            "VALUES (?, ?, ?, ?, ?, ?, '{}')",
                            userId, mintedId, slot.ItemNo, slot.Count, 0, slot.AverageCost);
                        granted.Add(new ItemRow
                        {
                            UserId = userId,
                            ItemId = mintedId,
                            ItemNo = slot.ItemNo,
                            Amount = slot.Count,
                            Lv = 0,
                            AverageCost = slot.AverageCost,
                            Opt = "{}",
                        });
                    }
                }

                // then fleets — update only this fleet row's cargo column (NULL when empty).
                conn.Execute(
                    "UPDATE fleets SET cargo = ? WHERE user_id = ? AND fleet_idx = ?",
                    newCargoJson, userId, fleetIdx);

                // GetItem 적립의 track upsert — 같은 tx 의 마지막 (락 순서:
                // items < fleets < main_quests/play_tracks). null 이면 no-op (a load never
                // accumulates — server parity — so only the unload path passes a non-null value).
                LocalTrackDatabase.UpsertInTransaction(conn, userId, trackUpsert);
            });

            return granted;
        }
    }
}
#endif
