#if FS1_INCLUDE_LOCALBACKEND
using Cysharp.Threading.Tasks;
using SQLite;

namespace FS1.Backend.Local
{
    // DB-query/write layer for the localbackend trade (교역소) move — the "DB queries" half of the
    // domain's two-class split (LocalTradeBackend is the API/business half). It owns the ONE
    // composite transaction a trade buy/sell commits, the localbackend mirror of the go server's
    // wdb.SaveTradeCargo (buy/sell share it): the gold items change (a debit for buy, a credit
    // for sell) AND the fleet's new cargo column commit together, atomically.
    //
    // Why a DEDICATED trade DB (not LocalCargoDatabase): trade's items write targets the GOLD
    // stack (item_no = ItemNoGold, a normal items row folded by item_no), and the algebra is
    // amount-ONLY on that row — buy decrements gold, sell increments gold — with NO average_cost
    // write. Gold is currency (no cost basis), so reusing SaveUnloadCargoAsync (which stamps an
    // ABSOLUTE average_cost over the granted row) would corrupt the gold row's cost; the bespoke
    // SaveSellAsync below merges the gold row by AMOUNT ONLY. The fleets write is a single-row
    // cargo-column UPDATE keyed on (user_id, fleet_idx); pos/target/move_start are untouched (a
    // trade does not move the fleet — server parity).
    //
    // DB lock order: items → fleets (mirrors LocalCargoDatabase; the server's items → fleets →
    // main_quests minus the main_quests step — trade accumulates no GetItem TrackDiff, server
    // parity; see the LocalTradeBackend header).
    //
    // The interface lets the trade backend be tested against a fake database (no SQLite) —
    // the shared static async-pool crash hazard in tests (LOCALBACKEND.md Testing). The concrete
    // impl is SQLite over the shared LocalBackend connection; storage is always SQLite in localbackend,
    // so the interface is for test-mockability, not runtime swapping (mirrors ILocalCargoDatabase).
    public interface ILocalTradeDatabase
    {
        // BUY persist (the localbackend mirror of SaveTradeCargo for a buy): debit `goldCost` from the
        // gold stack (item_no = goldItemNo) AND UPDATE the fleet's cargo column to `newCargoJson`
        // (NULL when empty). ONE atomic tx (items → fleets). Amount-only on the gold row (no
        // average_cost write — gold is currency). The caller has validated sufficiency (the gold
        // stack holds >= goldCost). tx-owning.
        UniTask SaveBuyAsync(
            long userId, int fleetIdx, int goldItemNo, long goldCost, string newCargoJson);

        // SELL persist (the localbackend mirror of SaveTradeCargo for a sell): credit `goldCredit` to
        // the gold stack (item_no = goldItemNo) by AMOUNT ONLY — NO average_cost write, because
        // gold is currency with no cost basis (stamping it would corrupt the gold row) — AND
        // UPDATE the fleet's cargo column to `newCargoJson` (NULL when empty). ONE atomic tx
        // (items → fleets). A player holding sellable cargo always has a gold stack (buy required
        // one to spend), so the row always exists; this is a plain amount += UPDATE. tx-owning.
        UniTask SaveSellAsync(
            long userId, int fleetIdx, int goldItemNo, long goldCredit, string newCargoJson);
    }

    public sealed class LocalTradeDatabase : ILocalTradeDatabase
    {
        private readonly LocalBackend backend;

        public LocalTradeDatabase(LocalBackend backend)
        {
            this.backend = backend;
        }

        public async UniTask SaveBuyAsync(
            long userId, int fleetIdx, int goldItemNo, long goldCost, string newCargoJson)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                // items first (lock order) — debit the gold cost from the folded gold stack. ONE
                // folded row per stack item_no (the gold invariant), so the item_no UPDATE hits
                // exactly that row. The gold average_cost is NOT touched (currency, no cost basis).
                conn.Execute(
                    "UPDATE items SET amount = amount - ? WHERE user_id = ? AND item_no = ?",
                    goldCost, userId, goldItemNo);

                // then fleets — update only this fleet row's cargo column (NULL when empty). A
                // trade does not move the fleet, so pos/target/move_start are untouched.
                conn.Execute(
                    "UPDATE fleets SET cargo = ? WHERE user_id = ? AND fleet_idx = ?",
                    newCargoJson, userId, fleetIdx);
            });
        }

        public async UniTask SaveSellAsync(
            long userId, int fleetIdx, int goldItemNo, long goldCredit, string newCargoJson)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                // items first (lock order) — credit the gold proceeds onto the folded gold stack.
                // AMOUNT ONLY: NO average_cost write (gold is currency with no cost basis —
                // stamping it would corrupt the gold row; this is exactly why sell does NOT reuse
                // SaveUnloadCargoAsync, which writes an absolute average_cost). The gold row always
                // exists (buy required one to spend), so a plain amount += UPDATE suffices.
                conn.Execute(
                    "UPDATE items SET amount = amount + ? WHERE user_id = ? AND item_no = ?",
                    goldCredit, userId, goldItemNo);

                // then fleets — update only this fleet row's cargo column (NULL when empty).
                conn.Execute(
                    "UPDATE fleets SET cargo = ? WHERE user_id = ? AND fleet_idx = ?",
                    newCargoJson, userId, fleetIdx);
            });
        }
    }
}
#endif
