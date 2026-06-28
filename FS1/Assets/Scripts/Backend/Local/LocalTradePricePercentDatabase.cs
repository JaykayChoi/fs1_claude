#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using SQLite;

namespace FS1.Backend.Local
{
    // DB-query/write layer for the localbackend trade 시세 (market-price percent) persistence — the
    // SQLite `redis(key TEXT PRIMARY KEY, value TEXT)` table that backs LocalTradePricePercentModel.
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): the go server keeps 시세 in persistent Redis; the
    // localbackend mirrors the SAME key string in a SQLite key/value table. The go server stores one
    // Redis hash FIELD per goods; this table collapses one (server, port) key's whole goods->percent
    // map into a single JSON-object VALUE row (the granularity divergence — one row per (server,
    // port), not per (server, port, goods)). The redis table is generic (key/value) so phase-2's
    // other Redis-shaped keys can reuse it. See STEAM_BUILD_MODE.md § Trade 시세 + LocalTradePricePercentModel.
    //
    // KEY ENCODING (frozen, must match go + LocalTradePricePercentModel): key =
    // "tradePricePercents:{serverId}:{portNo}" (serverId fixed at LocalServerId == 1). VALUE = a JSON
    // object mapping the goods_no (as the JSON string key) to the percent FLOAT, e.g.
    // {"12":130.37,"45":80}. The percent is stored unrounded (double) so the mean reversion / phase-4
    // trade impact accumulate sub-1%p moves; the wire rounds it (LocalTradePricePercentModel.GetPercent).
    // Old integer values ("130") deserialize as 130.0, so no migration is needed. Loaded into the model
    // at game-load; write-through on change; never reloaded mid-session.
    //
    // The interface lets the trade backend / loader be tested against a fake DB (no SQLite) — the
    // shared static async-pool crash hazard in tests (LOCALBACKEND.md Testing). The concrete impl is
    // SQLite over the shared LocalBackend connection (mirrors ILocalTradeDatabase).
    public interface ILocalTradePricePercentDatabase
    {
        // Reads EVERY tradePricePercents row for the active save and flattens each port's JSON blob
        // into (port, goods, percent) rows — the load entry point for LocalTradePricePercentModel.LoadFrom.
        // Empty when no active save / no stored rows (phase-1 default: all 100, so the table is
        // empty until a non-100 percent is written). serverId is fixed at LocalServerId.
        UniTask<List<TradePricePercentRow>> GetActiveSaveTradePricePercentRowsAsync();

        // Write-through one port's whole goods->percent map as the single redis row's JSON value
        // (key = tradePricePercents:{LocalServerId}:{portNo}). Upsert: a present key is overwritten.
        // Its own single-row tx. The caller has already mutated the in-memory model to match.
        UniTask SavePortPercentsAsync(int portNo, IReadOnlyDictionary<int, double> goodsPercents);

        // Reads the wall-clock catch-up "last advanced" unix-SECONDS stamp (scalar redis key
        // "tradePricePercentLastAdvanced:{LocalServerId}"), or null when absent (a brand-new save). The
        // localbackend 시세 mean reversion advances over elapsed REAL time at login + lazily; this stamp is how
        // many whole hours have already been applied. UNIX SECONDS, written/read verbatim — NEVER
        // µs/ms. See LocalTradePricePercentCatchup.
        UniTask<long?> GetTradePricePercentLastAdvancedAsync();

        // Write-through the catch-up "last advanced" unix-seconds stamp (scalar redis key). Upsert.
        // Its own single-row tx. The catch-up advances this by appliedSteps*3600 (keeping the
        // sub-hour remainder), NOT to "now", so a capped catch-up resumes from where it stopped.
        UniTask SetTradePricePercentLastAdvancedAsync(long unixSec);
    }

    public sealed class LocalTradePricePercentDatabase : ILocalTradePricePercentDatabase
    {
        // The frozen Redis key prefix (must match the go server's tradePricePercentsKey). The full
        // key is "{Prefix}{serverId}:{portNo}".
        private const string KeyPrefix = "tradePricePercents:";

        private readonly LocalBackend backend;

        public LocalTradePricePercentDatabase(LocalBackend backend)
        {
            this.backend = backend;
        }

        // Builds the frozen redis key for one (server, port) — the localbackend mirror of the go
        // tradePricePercentsKey. serverId is the fixed LocalTradePricePercentModel.LocalServerId.
        public static string PortKey(int serverId, int portNo)
        {
            return $"{KeyPrefix}{serverId}:{portNo}";
        }

        public async UniTask<List<TradePricePercentRow>> GetActiveSaveTradePricePercentRowsAsync()
        {
            var rows = new List<TradePricePercentRow>();
            if (!backend.ActiveSaveId.HasValue)
            {
                return rows;
            }

            // Match only this server's tradePricePercents keys (LIKE on the frozen prefix). The
            // redis table is not user-partitioned (it is a per-DB key/value store, and each
            // localbackend DB is already one user), so the active-save check above is the partition.
            string likePattern = $"{KeyPrefix}{LocalTradePricePercentModel.LocalServerId}:%";
            List<RedisKvRow> kvRows = await backend.Db.QueryAsync<RedisKvRow>(
                "SELECT key, value FROM redis WHERE key LIKE ?", likePattern);

            foreach (RedisKvRow kv in kvRows)
            {
                int portNo = ParsePortNoFromKey(kv.Key);
                if (portNo < 0 || string.IsNullOrEmpty(kv.Value))
                {
                    continue;
                }
                Dictionary<string, double> goodsPercents =
                    JsonConvert.DeserializeObject<Dictionary<string, double>>(kv.Value);
                if (goodsPercents == null)
                {
                    continue;
                }
                foreach (KeyValuePair<string, double> gp in goodsPercents)
                {
                    if (int.TryParse(gp.Key, out int goodsNo))
                    {
                        rows.Add(new TradePricePercentRow(portNo, goodsNo, gp.Value));
                    }
                }
            }
            return rows;
        }

        public async UniTask SavePortPercentsAsync(int portNo, IReadOnlyDictionary<int, double> goodsPercents)
        {
            // Serialize goods_no -> percent as a JSON object with STRING keys (the frozen value
            // shape, mirroring the go Redis hash fields). An empty map still writes "{}" so the row
            // exists deterministically (the round-trip test reads back exactly this shape).
            var asStringKeys = new Dictionary<string, double>();
            if (goodsPercents != null)
            {
                foreach (KeyValuePair<int, double> gp in goodsPercents)
                {
                    asStringKeys[gp.Key.ToString()] = gp.Value;
                }
            }
            string json = JsonConvert.SerializeObject(asStringKeys);
            string key = PortKey(LocalTradePricePercentModel.LocalServerId, portNo);

            await backend.Db.RunInTransactionAsync(conn =>
            {
                conn.Execute(
                    "INSERT INTO redis (key, value) VALUES (?, ?) " +
                    "ON CONFLICT(key) DO UPDATE SET value = excluded.value",
                    key, json);
            });
        }

        // The scalar redis key holding the wall-clock catch-up "last advanced" unix-seconds stamp.
        // ONE per server (no portNo) — the catch-up advances the whole server's 시세 in lockstep.
        private const string LastAdvancedKey = "tradePricePercentLastAdvanced:";

        public async UniTask<long?> GetTradePricePercentLastAdvancedAsync()
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return null;
            }
            string key = $"{LastAdvancedKey}{LocalTradePricePercentModel.LocalServerId}";
            string value = await backend.Db.ExecuteScalarAsync<string>(
                "SELECT value FROM redis WHERE key = ?", key);
            if (string.IsNullOrEmpty(value) || !long.TryParse(value, out long unixSec))
            {
                return null; // absent or malformed => "never advanced" (the catch-up initializes it)
            }
            return unixSec;
        }

        public async UniTask SetTradePricePercentLastAdvancedAsync(long unixSec)
        {
            string key = $"{LastAdvancedKey}{LocalTradePricePercentModel.LocalServerId}";
            string value = unixSec.ToString();
            await backend.Db.RunInTransactionAsync(conn =>
            {
                conn.Execute(
                    "INSERT INTO redis (key, value) VALUES (?, ?) " +
                    "ON CONFLICT(key) DO UPDATE SET value = excluded.value",
                    key, value);
            });
        }

        // Extracts the port_no from a "tradePricePercents:{serverId}:{portNo}" key, or -1 when the
        // key is malformed / not a tradePricePercents key.
        private static int ParsePortNoFromKey(string key)
        {
            if (string.IsNullOrEmpty(key) || !key.StartsWith(KeyPrefix))
            {
                return -1;
            }
            int lastColon = key.LastIndexOf(':');
            if (lastColon < 0 || lastColon + 1 >= key.Length)
            {
                return -1;
            }
            return int.TryParse(key.Substring(lastColon + 1), out int portNo) ? portNo : -1;
        }
    }

    // sqlite-net maps a redis-table query row onto this plain settable POCO (the generic key/value
    // store; trade 시세 is its only user this pass).
    public sealed class RedisKvRow
    {
        [Column("key")]
        public string Key { get; set; }

        [Column("value")]
        public string Value { get; set; }
    }
}
#endif
