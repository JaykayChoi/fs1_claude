#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;

namespace FS1.Backend.Local
{
    // DB-query/write layer for the localbackend per-port commerce (상업 레벨 + exp) persistence — the
    // SQLite `redis(key TEXT PRIMARY KEY, value TEXT)` table that backs LocalTownCommerceModel.
    // Reuses the SAME generic redis table the 시세/tax persistence uses (NO new migration — the table
    // already exists from Migration_0013).
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): the go server keeps commerce in persistent Redis read
    // per request; the localbackend mirrors the SAME key string in this SQLite key/value table. The
    // go server stores one Redis hash with FIELDS level+exp per (server, port); this collapses that
    // into a single JSON-object VALUE row {"level":N,"exp":M} (the granularity divergence — one row
    // per (server, port)). See STEAM_BUILD_MODE.md § Trade 시세 + LocalTownCommerceModel.
    //
    // KEY ENCODING (frozen, must match go + LocalTownCommerceModel): key =
    // "townCommerce:{serverId}:{portNo}" (serverId fixed at LocalServerId == 1). VALUE = a JSON
    // object {"level":<int>,"exp":<int>}, e.g. {"level":4,"exp":1500}. Loaded into the model at
    // game-load; write-through on change (phase 6); never reloaded mid-session.
    //
    // The interface lets the loader be tested against a fake DB (no SQLite) — the shared static
    // async-pool crash hazard in tests (LOCALBACKEND.md Testing). The concrete impl is SQLite over the
    // shared LocalBackend connection (mirrors ILocalTradePricePercentDatabase).
    public interface ILocalTownCommerceDatabase
    {
        // Reads EVERY townCommerce row for the active save and parses each (server, port) key's JSON
        // blob into a (port, level, exp) row — the load entry point for LocalTownCommerceModel.LoadFrom.
        // Empty when no active save / no stored rows (phase-2 default: every port level=1/exp=0, so the
        // table is empty until a non-default commerce is written — phase 6). serverId is fixed at
        // LocalServerId.
        UniTask<List<TownCommerceRow>> GetActiveSaveCommerceRowsAsync();

        // Write-through one port's commerce as the single redis row's JSON value (key =
        // townCommerce:{LocalServerId}:{portNo}). Upsert: a present key is overwritten. Its own
        // single-row tx. The caller has already mutated the in-memory model to match. Written by the
        // phase-6 invest gain (LocalBackendTradeEconomy.Invest) + the PortLevel exp-decay catch-up
        // (LocalTradePricePercentCatchup's decay pass).
        UniTask SavePortCommerceAsync(int portNo, int level, int exp);

        // Reads the PortLevel exp-decay catch-up "last advanced" unix-SECONDS stamp (scalar redis key
        // "townExpDecayLastAdvanced:{LocalServerId}"), or null when absent (a brand-new save). The
        // localbackend decay advances every non-settlement port's commerce exp over elapsed REAL time at
        // login + lazily; this stamp is how many whole 8h cycles have already been applied. UNIX SECONDS,
        // written/read verbatim — NEVER µs/ms. SEPARATE from the 시세 mean-reversion stamp (different
        // cadence). See LocalTradePricePercentCatchup's decay pass.
        UniTask<long?> GetPortLevelExpDecayLastAdvancedAsync();

        // Write-through the decay catch-up "last advanced" unix-seconds stamp (scalar redis key). Upsert.
        // Its own single-row tx. The catch-up advances this by appliedSteps*IntervalSec (keeping the
        // sub-interval remainder), NOT to "now", so a capped catch-up resumes from where it stopped.
        UniTask SetPortLevelExpDecayLastAdvancedAsync(long unixSec);
    }

    public sealed class LocalTownCommerceDatabase : ILocalTownCommerceDatabase
    {
        // The frozen Redis key prefix (must match the go server's townCommerceKey). The full key is
        // "{Prefix}{serverId}:{portNo}".
        private const string KeyPrefix = "townCommerce:";

        private readonly LocalBackend backend;

        public LocalTownCommerceDatabase(LocalBackend backend)
        {
            this.backend = backend;
        }

        // Builds the frozen redis key for one (server, port) — the localbackend mirror of the go
        // townCommerceKey. serverId is the fixed LocalTradePricePercentModel.LocalServerId.
        public static string PortKey(int serverId, int portNo)
        {
            return $"{KeyPrefix}{serverId}:{portNo}";
        }

        public async UniTask<List<TownCommerceRow>> GetActiveSaveCommerceRowsAsync()
        {
            var rows = new List<TownCommerceRow>();
            if (!backend.ActiveSaveId.HasValue)
            {
                return rows;
            }

            // Match only this server's townCommerce keys (LIKE on the frozen prefix). The redis table
            // is not user-partitioned (each localbackend DB is already one user), so the active-save
            // check above is the partition.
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
                CommerceJson parsed = JsonConvert.DeserializeObject<CommerceJson>(kv.Value);
                if (parsed == null)
                {
                    continue;
                }
                rows.Add(new TownCommerceRow(portNo, parsed.level, parsed.exp));
            }
            return rows;
        }

        public async UniTask SavePortCommerceAsync(int portNo, int level, int exp)
        {
            // Serialize level+exp as a JSON object (the frozen value shape, mirroring the go Redis hash
            // fields). The round-trip test reads back exactly this shape.
            string json = JsonConvert.SerializeObject(new CommerceJson { level = level, exp = exp });
            string key = PortKey(LocalTradePricePercentModel.LocalServerId, portNo);

            await backend.Db.RunInTransactionAsync(conn =>
            {
                conn.Execute(
                    "INSERT INTO redis (key, value) VALUES (?, ?) " +
                    "ON CONFLICT(key) DO UPDATE SET value = excluded.value",
                    key, json);
            });
        }

        // The scalar redis key holding the PortLevel exp-decay catch-up "last advanced" unix-seconds
        // stamp. ONE per server (no portNo) — the decay advances the whole server's commerce in lockstep.
        // Mirror of the go server's townExpDecayLastAdvanced hash (genv/town.go), the
        // SEPARATE sibling of the 시세 stamp (tradePricePercentLastAdvanced).
        private const string DecayLastAdvancedKey = "townExpDecayLastAdvanced:";

        public async UniTask<long?> GetPortLevelExpDecayLastAdvancedAsync()
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return null;
            }
            string key = $"{DecayLastAdvancedKey}{LocalTradePricePercentModel.LocalServerId}";
            string value = await backend.Db.ExecuteScalarAsync<string>(
                "SELECT value FROM redis WHERE key = ?", key);
            if (string.IsNullOrEmpty(value) || !long.TryParse(value, out long unixSec))
            {
                return null; // absent or malformed => "never advanced" (the catch-up initializes it)
            }
            return unixSec;
        }

        public async UniTask SetPortLevelExpDecayLastAdvancedAsync(long unixSec)
        {
            string key = $"{DecayLastAdvancedKey}{LocalTradePricePercentModel.LocalServerId}";
            string value = unixSec.ToString();
            await backend.Db.RunInTransactionAsync(conn =>
            {
                conn.Execute(
                    "INSERT INTO redis (key, value) VALUES (?, ?) " +
                    "ON CONFLICT(key) DO UPDATE SET value = excluded.value",
                    key, value);
            });
        }

        // Extracts the port_no from a "townCommerce:{serverId}:{portNo}" key, or -1 when the key is
        // malformed / not a townCommerce key.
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

        // The frozen JSON value shape ({"level":N,"exp":M}) for one (server, port)'s commerce row.
        private sealed class CommerceJson
        {
            public int level { get; set; }
            public int exp { get; set; }
        }
    }
}
#endif
