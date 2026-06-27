#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;

namespace FS1.Backend.Local
{
    // DB-query/write layer for the localbackend per-(port, user) trade buyableCount (구매 가능 수량 /
    // 재입고) persistence — the SQLite `redis(key TEXT PRIMARY KEY, value TEXT)` table that backs
    // LocalTradeBoughtModel. Reuses the SAME generic redis table the 시세/tax/commerce persistence uses
    // (NO new migration — the table already exists from Migration_0013).
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): the go server keeps the bought tally in persistent Redis
    // read/written per request; the localbackend mirrors the SAME key string in this SQLite key/value
    // table. The go server stores one Redis hash with a single "state" FIELD per (server, user, port);
    // this collapses that into one JSON-object VALUE row (the same granularity divergence as
    // 시세/tax/commerce — one row per key). See STEAM_BUILD_MODE.md § Trade 시세 + LocalTradeBoughtModel.
    //
    // KEY ENCODING (frozen, must match go + LocalTradeBoughtModel): key =
    // "tradeBought:{serverId}:{userId}:{portNo}" (serverId fixed at LocalServerId == 1; userId = the
    // active save's user_id — this key is per-USER, unlike the per-world 시세/tax/commerce keys, because
    // the buy allowance is per player). VALUE = a JSON blob
    // {"reset":<windowStartUnixSec>,"items":{"<itemNo>":<count>}}. Loaded into the model at game-load;
    // write-through on every buy commit; never reloaded mid-session.
    //
    // The interface lets the loader/backend be tested against a fake DB (no SQLite) — the shared static
    // async-pool crash hazard in tests (LOCALBACKEND.md Testing). The concrete impl is SQLite over the
    // shared LocalBackend connection (mirrors ILocalTradeCommerceDatabase).
    public interface ILocalTradeBoughtDatabase
    {
        // Reads EVERY tradeBought row for the active save and parses each (server, user, port) key's
        // JSON blob into a (port, reset, items) row — the load entry point for
        // LocalTradeBoughtModel.LoadFrom. Empty when no active save / no stored rows (phase-3 default:
        // nothing bought yet, so the table is empty until the first buy). serverId is fixed at
        // LocalServerId; userId is the active save id.
        UniTask<List<TradeBoughtRow>> GetActiveSaveBoughtRowsAsync();

        // Write-through one port's whole bought state as the single redis row's JSON value (key =
        // tradeBought:{LocalServerId}:{userId}:{portNo}). Upsert: a present key is overwritten. Its own
        // single-row tx. The caller has already mutated the in-memory model to match (via AddBought +
        // SnapshotPort). Best-effort — a failure only lets the user buy slightly past the cap.
        UniTask SavePortBoughtAsync(int portNo, long reset, Dictionary<int, int> items);
    }

    public sealed class LocalTradeBoughtDatabase : ILocalTradeBoughtDatabase
    {
        // The frozen Redis key prefix (must match the go server's tradeBoughtKey). The full key is
        // "{Prefix}{serverId}:{userId}:{portNo}".
        private const string KeyPrefix = "tradeBought:";

        private readonly LocalBackend backend;

        public LocalTradeBoughtDatabase(LocalBackend backend)
        {
            this.backend = backend;
        }

        // Builds the frozen redis key for one (server, user, port) — the localbackend mirror of the go
        // tradeBoughtKey. serverId is the fixed LocalTradePricePercentModel.LocalServerId.
        public static string PortKey(int serverId, long userId, int portNo)
        {
            return $"{KeyPrefix}{serverId}:{userId}:{portNo}";
        }

        public async UniTask<List<TradeBoughtRow>> GetActiveSaveBoughtRowsAsync()
        {
            var rows = new List<TradeBoughtRow>();
            if (!backend.ActiveSaveId.HasValue)
            {
                return rows;
            }

            // Match only this server+user's tradeBought keys (LIKE on the frozen prefix + userId). The
            // redis table is not user-partitioned (each localbackend DB is already one user), but the
            // key carries the userId for go-key parity, so the LIKE includes it.
            long userId = backend.ActiveSaveId.Value.Value;
            string likePattern = $"{KeyPrefix}{LocalTradePricePercentModel.LocalServerId}:{userId}:%";
            List<RedisKvRow> kvRows = await backend.Db.QueryAsync<RedisKvRow>(
                "SELECT key, value FROM redis WHERE key LIKE ?", likePattern);

            foreach (RedisKvRow kv in kvRows)
            {
                int portNo = ParsePortNoFromKey(kv.Key);
                if (portNo < 0 || string.IsNullOrEmpty(kv.Value))
                {
                    continue;
                }
                BoughtJson parsed = JsonConvert.DeserializeObject<BoughtJson>(kv.Value);
                if (parsed == null)
                {
                    continue;
                }
                var items = new Dictionary<int, int>();
                if (parsed.items != null)
                {
                    foreach (KeyValuePair<string, int> it in parsed.items)
                    {
                        if (int.TryParse(it.Key, out int itemNo))
                        {
                            items[itemNo] = it.Value;
                        }
                    }
                }
                rows.Add(new TradeBoughtRow(portNo, parsed.reset, items));
            }
            return rows;
        }

        public async UniTask SavePortBoughtAsync(int portNo, long reset, Dictionary<int, int> items)
        {
            // No active save → nothing to persist (mirror GetActiveSaveBoughtRowsAsync's guard). The
            // in-game caller (BuyAsync) is already ModelsFresh-gated so this never trips there; the guard
            // makes the method safe for any future direct caller instead of throwing on ActiveSaveId.Value.
            if (!backend.ActiveSaveId.HasValue)
            {
                return;
            }

            // Serialize the bought state as {"reset":N,"items":{"<itemNo>":count}} with STRING item
            // keys (the frozen value shape, mirroring the go JSON blob). The round-trip test reads back
            // exactly this shape.
            var itemsStringKeys = new Dictionary<string, int>();
            if (items != null)
            {
                foreach (KeyValuePair<int, int> it in items)
                {
                    itemsStringKeys[it.Key.ToString()] = it.Value;
                }
            }
            string json = JsonConvert.SerializeObject(
                new BoughtJson { reset = reset, items = itemsStringKeys });
            long userId = backend.ActiveSaveId.Value.Value;
            string key = PortKey(LocalTradePricePercentModel.LocalServerId, userId, portNo);

            await backend.Db.RunInTransactionAsync(conn =>
            {
                conn.Execute(
                    "INSERT INTO redis (key, value) VALUES (?, ?) " +
                    "ON CONFLICT(key) DO UPDATE SET value = excluded.value",
                    key, json);
            });
        }

        // Extracts the port_no from a "tradeBought:{serverId}:{userId}:{portNo}" key, or -1 when the key
        // is malformed / not a tradeBought key. The port_no is always the LAST colon-segment.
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

        // The frozen JSON value shape ({"reset":N,"items":{"<itemNo>":count}}) for one (server, user,
        // port)'s bought row. items uses STRING keys (JSON object keys), parsed to int item_nos on load.
        private sealed class BoughtJson
        {
            public long reset { get; set; }
            public Dictionary<string, int> items { get; set; }
        }
    }
}
#endif
