#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;

namespace FS1.Backend.Local
{
    // DB-query/write layer for the localbackend trade-tax (총독 per-port tariff, 천분율) persistence —
    // the SQLite `redis(key TEXT PRIMARY KEY, value TEXT)` table that backs LocalTradeTaxModel. Reuses
    // the SAME generic redis table the 시세 percent uses (NO new migration — the table already exists).
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): the go server keeps the tax in persistent Redis; the
    // localbackend mirrors the SAME key string in a SQLite key/value table. The go server stores one
    // Redis hash FIELD per portNo under the single per-server key; this collapses that whole
    // portNo->permille map into a single JSON-object VALUE row (the granularity divergence — one row
    // per server, not per (server, port)). See STEAM_BUILD_MODE.md § Trade 시세 + LocalTradeTaxModel.
    //
    // KEY ENCODING (frozen, must match go + LocalTradeTaxModel): key = "tradeTaxPermille:{serverId}"
    // (serverId fixed at LocalServerId == 1). VALUE = a JSON object mapping the port_no (as the JSON
    // string key) to the permille int, e.g. {"3":100,"7":250}. Loaded into the model at game-load;
    // write-through on change; never reloaded mid-session.
    //
    // The interface lets the trade backend / loader be tested against a fake DB (no SQLite) — the
    // shared static async-pool crash hazard in tests (LOCALBACKEND.md Testing). The concrete impl is
    // SQLite over the shared LocalBackend connection (mirrors ILocalTradePricePercentDatabase).
    public interface ILocalTradeTaxDatabase
    {
        // Reads the single tradeTaxPermille row for the active save and flattens its JSON blob into
        // (port, permille) rows — the load entry point for LocalTradeTaxModel.LoadFrom. Empty when no
        // active save / no stored row (phase-1 default: all 0, so the row is absent until a non-0 tax
        // is written). serverId is fixed at LocalServerId.
        UniTask<List<TradeTaxPermilleRow>> GetActiveSaveTaxRowsAsync();

        // Write-through the whole port->permille map as the single redis row's JSON value (key =
        // tradeTaxPermille:{LocalServerId}). Upsert: a present key is overwritten. Its own single-row
        // tx. The caller has already mutated the in-memory model to match.
        UniTask SaveTaxPermillesAsync(IReadOnlyDictionary<int, int> portPermilles);
    }

    public sealed class LocalTradeTaxDatabase : ILocalTradeTaxDatabase
    {
        // The frozen Redis key prefix (must match the go server's tradeTaxPermilleKey). The full key
        // is "{Prefix}{serverId}". Unlike 시세 (one key PER port), the tax is ONE key per server.
        private const string KeyPrefix = "tradeTaxPermille:";

        private readonly LocalBackend backend;

        public LocalTradeTaxDatabase(LocalBackend backend)
        {
            this.backend = backend;
        }

        // Builds the frozen redis key for one server — the localbackend mirror of the go
        // tradeTaxPermilleKey. serverId is the fixed LocalTradePricePercentModel.LocalServerId.
        public static string ServerKey(int serverId)
        {
            return $"{KeyPrefix}{serverId}";
        }

        public async UniTask<List<TradeTaxPermilleRow>> GetActiveSaveTaxRowsAsync()
        {
            var rows = new List<TradeTaxPermilleRow>();
            if (!backend.ActiveSaveId.HasValue)
            {
                return rows;
            }

            // The tax is one row keyed by the frozen per-server key (the redis table is not
            // user-partitioned — each localbackend DB is already one user, and the active-save check
            // above is the partition). Read that single row directly.
            string key = ServerKey(LocalTradePricePercentModel.LocalServerId);
            string value = await backend.Db.ExecuteScalarAsync<string>(
                "SELECT value FROM redis WHERE key = ?", key);
            if (string.IsNullOrEmpty(value))
            {
                return rows;
            }
            Dictionary<string, int> portPermilles =
                JsonConvert.DeserializeObject<Dictionary<string, int>>(value);
            if (portPermilles == null)
            {
                return rows;
            }
            foreach (KeyValuePair<string, int> pp in portPermilles)
            {
                if (int.TryParse(pp.Key, out int portNo))
                {
                    rows.Add(new TradeTaxPermilleRow(portNo, pp.Value));
                }
            }
            return rows;
        }

        public async UniTask SaveTaxPermillesAsync(IReadOnlyDictionary<int, int> portPermilles)
        {
            // Serialize port_no -> permille as a JSON object with STRING keys (the frozen value
            // shape, mirroring the go Redis hash fields). An empty map still writes "{}" so the row
            // exists deterministically (the round-trip test reads back exactly this shape).
            var asStringKeys = new Dictionary<string, int>();
            if (portPermilles != null)
            {
                foreach (KeyValuePair<int, int> pp in portPermilles)
                {
                    asStringKeys[pp.Key.ToString()] = pp.Value;
                }
            }
            string json = JsonConvert.SerializeObject(asStringKeys);
            string key = ServerKey(LocalTradePricePercentModel.LocalServerId);

            await backend.Db.RunInTransactionAsync(conn =>
            {
                conn.Execute(
                    "INSERT INTO redis (key, value) VALUES (?, ?) " +
                    "ON CONFLICT(key) DO UPDATE SET value = excluded.value",
                    key, json);
            });
        }
    }
}
#endif
