#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #13 — the `redis(key, value)` generic key/value table backing the localbackend trade
    // 시세 (market-price percent) persistence.
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): the go server keeps 시세 in persistent Redis read per
    // request; the localbackend persists the SAME key strings in this SQLite key/value table (loaded
    // into an in-memory Secure* model at game-load, write-through on change). One row per (server,
    // port) key "tradePricePercents:{serverId}:{portNo}", value = a JSON object {"<goodsNo>":
    // <percent>, ...} — the go Redis hash's per-field entries collapsed into one blob (the
    // granularity divergence). See LocalTradePricePercentDatabase / LocalTradePricePercentModel / STEAM_BUILD_MODE.md.
    //
    // NOT user-partitioned (no user_id / FK): each localbackend DB is already one user, and the key
    // is server-scoped; the table is generic so phase-2's other Redis-shaped keys reuse it. Additive
    // CREATE TABLE, no backfill — fresh saves start with no rows (phase-1 default: all percents 100,
    // which the model returns for any absent (port, goods) without a row).
    public sealed class Migration_0013_TradePricePercentRedisTable : ISaveMigration
    {
        public string Id => "20260626120000-trade_sise_redis_table";

        public string Up =>
            @"CREATE TABLE redis (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );";

        // Dev/test only — never run by the forward-only runtime migrator.
        public string Down =>
            @"DROP TABLE redis;";
    }
}
#endif
