#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using SQLite;

namespace FS1.Backend.Local
{
    // DB-query/write layer for the localbackend trade 시세 (market-price percent) persistence — the
    // SQLite `redis(key TEXT PRIMARY KEY, value TEXT)` table that backs LocalTradeSiseModel.
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): the go server keeps 시세 in persistent Redis; the
    // localbackend mirrors the SAME key string in a SQLite key/value table. The go server stores one
    // Redis hash FIELD per goods; this table collapses one (server, port) key's whole goods->percent
    // map into a single JSON-object VALUE row (the granularity divergence — one row per (server,
    // port), not per (server, port, goods)). The redis table is generic (key/value) so phase-2's
    // other Redis-shaped keys can reuse it. See STEAM_BUILD_MODE.md § Trade 시세 + LocalTradeSiseModel.
    //
    // KEY ENCODING (frozen, must match go + LocalTradeSiseModel): key =
    // "tradePricePercents:{serverId}:{portNo}" (serverId fixed at LocalServerId == 1). VALUE = a JSON
    // object mapping the goods_no (as the JSON string key) to the percent int, e.g.
    // {"12":130,"45":80}. Loaded into the model at game-load; write-through on change; never reloaded
    // mid-session.
    //
    // The interface lets the trade backend / loader be tested against a fake DB (no SQLite) — the
    // shared static async-pool crash hazard in tests (LOCALBACKEND.md Testing). The concrete impl is
    // SQLite over the shared LocalBackend connection (mirrors ILocalTradeDatabase).
    public interface ILocalTradeSiseDatabase
    {
        // Reads EVERY tradePricePercents row for the active save and flattens each port's JSON blob
        // into (port, goods, percent) rows — the load entry point for LocalTradeSiseModel.LoadFrom.
        // Empty when no active save / no stored rows (phase-1 default: all 100, so the table is
        // empty until a non-100 percent is written). serverId is fixed at LocalServerId.
        UniTask<List<TradeSisePercentRow>> GetActiveSaveSiseRowsAsync();

        // Write-through one port's whole goods->percent map as the single redis row's JSON value
        // (key = tradePricePercents:{LocalServerId}:{portNo}). Upsert: a present key is overwritten.
        // Its own single-row tx. The caller has already mutated the in-memory model to match.
        UniTask SavePortPercentsAsync(int portNo, IReadOnlyDictionary<int, int> goodsPercents);
    }

    public sealed class LocalTradeSiseDatabase : ILocalTradeSiseDatabase
    {
        // The frozen Redis key prefix (must match the go server's tradePricePercentsKey). The full
        // key is "{Prefix}{serverId}:{portNo}".
        private const string KeyPrefix = "tradePricePercents:";

        private readonly LocalBackend backend;

        public LocalTradeSiseDatabase(LocalBackend backend)
        {
            this.backend = backend;
        }

        // Builds the frozen redis key for one (server, port) — the localbackend mirror of the go
        // tradePricePercentsKey. serverId is the fixed LocalTradeSiseModel.LocalServerId.
        public static string PortKey(int serverId, int portNo)
        {
            return $"{KeyPrefix}{serverId}:{portNo}";
        }

        public async UniTask<List<TradeSisePercentRow>> GetActiveSaveSiseRowsAsync()
        {
            var rows = new List<TradeSisePercentRow>();
            if (!backend.ActiveSaveId.HasValue)
            {
                return rows;
            }

            // Match only this server's tradePricePercents keys (LIKE on the frozen prefix). The
            // redis table is not user-partitioned (it is a per-DB key/value store, and each
            // localbackend DB is already one user), so the active-save check above is the partition.
            string likePattern = $"{KeyPrefix}{LocalTradeSiseModel.LocalServerId}:%";
            List<RedisKvRow> kvRows = await backend.Db.QueryAsync<RedisKvRow>(
                "SELECT key, value FROM redis WHERE key LIKE ?", likePattern);

            foreach (RedisKvRow kv in kvRows)
            {
                int portNo = ParsePortNoFromKey(kv.Key);
                if (portNo < 0 || string.IsNullOrEmpty(kv.Value))
                {
                    continue;
                }
                Dictionary<string, int> goodsPercents =
                    JsonConvert.DeserializeObject<Dictionary<string, int>>(kv.Value);
                if (goodsPercents == null)
                {
                    continue;
                }
                foreach (KeyValuePair<string, int> gp in goodsPercents)
                {
                    if (int.TryParse(gp.Key, out int goodsNo))
                    {
                        rows.Add(new TradeSisePercentRow(portNo, goodsNo, gp.Value));
                    }
                }
            }
            return rows;
        }

        public async UniTask SavePortPercentsAsync(int portNo, IReadOnlyDictionary<int, int> goodsPercents)
        {
            // Serialize goods_no -> percent as a JSON object with STRING keys (the frozen value
            // shape, mirroring the go Redis hash fields). An empty map still writes "{}" so the row
            // exists deterministically (the round-trip test reads back exactly this shape).
            var asStringKeys = new Dictionary<string, int>();
            if (goodsPercents != null)
            {
                foreach (KeyValuePair<int, int> gp in goodsPercents)
                {
                    asStringKeys[gp.Key.ToString()] = gp.Value;
                }
            }
            string json = JsonConvert.SerializeObject(asStringKeys);
            string key = PortKey(LocalTradeSiseModel.LocalServerId, portNo);

            await backend.Db.RunInTransactionAsync(conn =>
            {
                conn.Execute(
                    "INSERT INTO redis (key, value) VALUES (?, ?) " +
                    "ON CONFLICT(key) DO UPDATE SET value = excluded.value",
                    key, json);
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
