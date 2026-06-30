#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;

namespace FS1.Backend.Local
{
    // DB-query/write layer for the localbackend personal-investment accumulator (상업 투자 누적치)
    // persistence — the SQLite `redis(key TEXT PRIMARY KEY, value TEXT)` table that backs
    // LocalTownInvestAccumModel. Reuses the SAME generic redis table the 시세/tax/commerce persistence
    // uses (NO new migration — the table already exists from Migration_0013).
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): the go server keeps the accumulator in persistent Redis;
    // the localbackend mirrors the SAME key string in a SQLite key/value table. The go server stores one
    // Redis hash FIELD per portNo under the single per-(server,user) key; this collapses that whole
    // portNo->accum map into a single JSON-object VALUE row (the granularity divergence — one row per
    // (server, user), not per (server, user, port)). See STEAM_BUILD_MODE.md § Trade 시세 +
    // LocalTownInvestAccumModel.
    //
    // KEY ENCODING (frozen, must match go genv.townInvestAccumKey + LocalTownInvestAccumModel): key =
    // "townInvestAccum:{serverId}:{userId}" (serverId fixed at LocalServerId == 1; userId = the active save's
    // user id). VALUE = a JSON object mapping the port_no (as the JSON string key) to the accum LONG, e.g.
    // {"3":1500,"7":900000}. UNLIKE 시세 (one key per port) / tax (one key per server), the accumulator
    // is one key per (server, USER) — the redis table is per-DB (one user) so the userId in the key is
    // for go-parity key-string fidelity. Loaded into the model at game-load; write-through on each invest;
    // never reloaded mid-session.
    //
    // The interface lets the loader / invest seam be tested against a fake DB (no SQLite) — the shared
    // static async-pool crash hazard in tests (LOCALBACKEND.md Testing). The concrete impl is SQLite over
    // the shared LocalBackend connection (mirrors ILocalTradeTaxDatabase).
    public interface ILocalTownInvestAccumDatabase
    {
        // Reads the single investAccum row for the active save's user and flattens its JSON blob into
        // (port, accum) rows — the load entry point for LocalTownInvestAccumModel.LoadFrom. Empty when no
        // active save / no stored row (default: all 0, so the row is absent until a non-0 invest is
        // written). serverId is fixed at LocalServerId; userId comes from the active save.
        UniTask<List<TownInvestAccumRow>> GetActiveSaveInvestAccumRowsAsync();

        // Write-through the whole port->accum map as the single redis row's JSON value (key =
        // townInvestAccum:{LocalServerId}:{userId}). Upsert: a present key is overwritten. Its own single-row
        // tx. The caller has already mutated the in-memory model to match.
        UniTask SaveAccumsAsync(IReadOnlyDictionary<int, long> portAccums);
    }

    public sealed class LocalTownInvestAccumDatabase : ILocalTownInvestAccumDatabase
    {
        // The frozen Redis key prefix (must match the go server's townInvestAccumKey). The full key is
        // "{Prefix}{serverId}:{userId}". Unlike 시세 (key per port) / tax (key per server), the
        // accumulator is ONE key per (server, USER).
        private const string KeyPrefix = "townInvestAccum:";

        private readonly LocalBackend backend;

        public LocalTownInvestAccumDatabase(LocalBackend backend)
        {
            this.backend = backend;
        }

        // Builds the frozen redis key for one (server, user) — the localbackend mirror of the go
        // townInvestAccumKey. serverId is the fixed LocalTradePricePercentModel.LocalServerId.
        public static string UserKey(int serverId, long userId)
        {
            return $"{KeyPrefix}{serverId}:{userId}";
        }

        public async UniTask<List<TownInvestAccumRow>> GetActiveSaveInvestAccumRowsAsync()
        {
            var rows = new List<TownInvestAccumRow>();
            if (!backend.ActiveSaveId.HasValue)
            {
                return rows;
            }

            // The accumulator is one row keyed by the frozen per-(server,user) key (the redis table is not
            // user-partitioned — each localbackend DB is already one user, and the active-save check above
            // is the partition). Read that single row directly.
            string key = UserKey(LocalTradePricePercentModel.LocalServerId, backend.ActiveSaveId.Value.Value);
            string value = await backend.Db.ExecuteScalarAsync<string>(
                "SELECT value FROM redis WHERE key = ?", key);
            if (string.IsNullOrEmpty(value))
            {
                return rows;
            }
            Dictionary<string, long> portAccums =
                JsonConvert.DeserializeObject<Dictionary<string, long>>(value);
            if (portAccums == null)
            {
                return rows;
            }
            foreach (KeyValuePair<string, long> pa in portAccums)
            {
                if (int.TryParse(pa.Key, out int portNo))
                {
                    rows.Add(new TownInvestAccumRow(portNo, pa.Value));
                }
            }
            return rows;
        }

        public async UniTask SaveAccumsAsync(IReadOnlyDictionary<int, long> portAccums)
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return;
            }

            // Serialize port_no -> accum as a JSON object with STRING keys (the frozen value shape,
            // mirroring the go Redis hash fields). An empty map still writes "{}" so the row exists
            // deterministically (the round-trip test reads back exactly this shape).
            var asStringKeys = new Dictionary<string, long>();
            if (portAccums != null)
            {
                foreach (KeyValuePair<int, long> pa in portAccums)
                {
                    asStringKeys[pa.Key.ToString()] = pa.Value;
                }
            }
            string json = JsonConvert.SerializeObject(asStringKeys);
            string key = UserKey(LocalTradePricePercentModel.LocalServerId, backend.ActiveSaveId.Value.Value);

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
