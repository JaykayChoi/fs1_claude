#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;

namespace FS1.Backend.Local
{
    // DB-query/write layer for the localbackend 교역 이벤트(phase 5) persistence — the SQLite
    // `redis(key TEXT PRIMARY KEY, value TEXT)` table that backs LocalTradeEventModel. Reuses the SAME
    // generic redis table the 시세/tax/commerce persistence uses (NO new migration — the table already
    // exists from Migration_0013).
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): the go server keeps events in persistent Redis read per
    // request; the localbackend mirrors the SAME key string in this SQLite key/value table. The go
    // server stores one Redis hash FIELD per goods; this collapses one (server, port) key's whole
    // goods->eventType map into a single JSON-object VALUE row (the granularity divergence — one row
    // per (server, port)). See STEAM_BUILD_MODE.md § Trade 시세 + LocalTradeEventModel + genv/trade_event.go.
    //
    // KEY ENCODING (frozen, must match go + LocalTradeEventModel): key =
    // "tradeEvents:{serverId}:{portNo}" (serverId fixed at LocalServerId == 1). VALUE = a JSON object
    // mapping the goods_no (as the JSON string key) to the eventType INT (1..4), e.g. {"12":1,"45":4}.
    // None(0) is never written (an absent goods key IS "no event"). Loaded into the model at game-load;
    // write-through on change; never reloaded mid-session.
    //
    // The interface lets the loader / catch-up be tested against a fake DB (no SQLite) — the shared
    // static async-pool crash hazard in tests (LOCALBACKEND.md Testing). The concrete impl is SQLite
    // over the shared LocalBackend connection (mirrors ILocalTradePricePercentDatabase).
    public interface ILocalTradeEventDatabase
    {
        // Reads EVERY tradeEvents row for the active save and flattens each port's JSON blob into
        // (port, goods, eventType) rows — the load entry point for LocalTradeEventModel.LoadFrom. Empty
        // when no active save / no stored rows (the all-None default: the table is empty until an
        // occurrence write stores an event). serverId is fixed at LocalServerId.
        UniTask<List<TradeEventRow>> GetActiveSaveTradeEventRowsAsync();

        // Write-through one port's whole goods->eventType map as the single redis row's JSON value
        // (key = tradeEvents:{LocalServerId}:{portNo}). Upsert: a present key is overwritten. Its own
        // single-row tx. The caller has already mutated the in-memory model to match. An empty map still
        // writes "{}" so a port whose last event was deleted persists the cleared state deterministically.
        UniTask SavePortEventsAsync(int portNo, IReadOnlyDictionary<int, int> goodsEvents);
    }

    public sealed class LocalTradeEventDatabase : ILocalTradeEventDatabase
    {
        // The frozen Redis key prefix (must match the go server's tradeEventsKey). The full key is
        // "{Prefix}{serverId}:{portNo}".
        private const string KeyPrefix = "tradeEvents:";

        private readonly LocalBackend backend;

        public LocalTradeEventDatabase(LocalBackend backend)
        {
            this.backend = backend;
        }

        // Builds the frozen redis key for one (server, port) — the localbackend mirror of the go
        // tradeEventsKey. serverId is the fixed LocalTradePricePercentModel.LocalServerId.
        public static string PortKey(int serverId, int portNo)
        {
            return $"{KeyPrefix}{serverId}:{portNo}";
        }

        public async UniTask<List<TradeEventRow>> GetActiveSaveTradeEventRowsAsync()
        {
            var rows = new List<TradeEventRow>();
            if (!backend.ActiveSaveId.HasValue)
            {
                return rows;
            }

            // Match only this server's tradeEvents keys (LIKE on the frozen prefix). The redis table is
            // not user-partitioned (each localbackend DB is already one user), so the active-save check
            // above is the partition.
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
                Dictionary<string, int> goodsEvents =
                    JsonConvert.DeserializeObject<Dictionary<string, int>>(kv.Value);
                if (goodsEvents == null)
                {
                    continue;
                }
                foreach (KeyValuePair<string, int> ge in goodsEvents)
                {
                    if (int.TryParse(ge.Key, out int goodsNo))
                    {
                        rows.Add(new TradeEventRow(portNo, goodsNo, ge.Value));
                    }
                }
            }
            return rows;
        }

        public async UniTask SavePortEventsAsync(int portNo, IReadOnlyDictionary<int, int> goodsEvents)
        {
            // Serialize goods_no -> eventType as a JSON object with STRING keys (the frozen value shape,
            // mirroring the go Redis hash fields). An empty map still writes "{}" so the row exists
            // deterministically (a deleted-last-event port persists the cleared state).
            var asStringKeys = new Dictionary<string, int>();
            if (goodsEvents != null)
            {
                foreach (KeyValuePair<int, int> ge in goodsEvents)
                {
                    asStringKeys[ge.Key.ToString()] = ge.Value;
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

        // Extracts the port_no from a "tradeEvents:{serverId}:{portNo}" key, or -1 when the key is
        // malformed / not a tradeEvents key.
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
}
#endif
