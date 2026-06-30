#if FS1_INCLUDE_LOCALBACKEND
using Cysharp.Threading.Tasks;

namespace FS1.Backend.Local
{
    // DB-query/write layer for the localbackend town (상업 발전/투자) invest — the gold-debit half of
    // the domain's split (LocalTownBackend is the API/business half). It owns the ONE transaction the
    // invest commits durably: the gold items debit, the localbackend mirror of the go server's
    // wdb.SaveInventory(userId, itemDiff, nil) in route/town/invest.go (a single-table items write —
    // invest SPENDS gold, it never grants/moves anything else, so there is no fleets/facilities row).
    //
    // The commerce-exp gain + the per-port accumulator are persisted SEPARATELY by the economy seam
    // (LocalBackendTradeEconomy.Invest → LocalTownCommerceDatabase / LocalTownInvestAccumDatabase),
    // post-commit + best-effort, exactly like the go server applies genv.TownWorldStore.Invest's Redis
    // writes AFTER the gold tx commits (a Redis blip there only skips the commerce move; the gold is
    // already debited durably). So this DB owns the gold tx only.
    //
    // The algebra is amount-ONLY on the gold row (no average_cost write — gold is currency with no
    // cost basis; stamping it would corrupt the row), exactly like LocalTradeDatabase's gold debit.
    //
    // The interface lets the backend be tested against a fake database (no SQLite) — the shared static
    // async-pool crash hazard in tests (LOCALBACKEND.md Testing). The concrete impl is SQLite over the
    // shared LocalBackend connection (mirrors ILocalTradeDatabase).
    public interface ILocalTownDatabase
    {
        // INVEST persist (the localbackend mirror of route/town/invest.go's gold tx): debit `goldCost`
        // from the gold stack (item_no = goldItemNo) in ONE atomic tx. Amount-only on the gold row (no
        // average_cost write — gold is currency). The caller has validated sufficiency (the gold stack
        // holds >= goldCost). tx-owning.
        UniTask SaveInvestAsync(long userId, int goldItemNo, long goldCost);
    }

    public sealed class LocalTownDatabase : ILocalTownDatabase
    {
        private readonly LocalBackend backend;

        public LocalTownDatabase(LocalBackend backend)
        {
            this.backend = backend;
        }

        public async UniTask SaveInvestAsync(long userId, int goldItemNo, long goldCost)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                // Debit the gold cost from the folded gold stack. ONE folded row per stack item_no
                // (the gold invariant), so the item_no UPDATE hits exactly that row. The gold
                // average_cost is NOT touched (currency, no cost basis).
                conn.Execute(
                    "UPDATE items SET amount = amount - ? WHERE user_id = ? AND item_no = ?",
                    goldCost, userId, goldItemNo);
            });
        }
    }
}
#endif
