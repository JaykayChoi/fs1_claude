#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using FS1.Backend.Dto;
using FS1.Core.Base;

namespace FS1.Backend.Local
{
    // The in-memory trade-tax (총독 per-port tariff, 천분율) authority for the localbackend trade
    // economy — the runtime source of truth the buy/sell price math adds/subtracts the port tax
    // against, the localbackend analog of the go server's persistent Redis hash that
    // genv.TradeWorldStore.GetTaxPermille reads per request.
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): the go server keeps the per-port tax in persistent
    // Redis (key "tradeTaxPermille:{serverId}", field=<portNo>, value=<permille>) and reads it
    // directly per request — Redis is server-side and untouchable by the client, so it is the
    // authority as-is with no in-memory model. The localbackend is CLIENT-SIDE single-player, so
    // its tax authority MUST be an in-memory Secure* model (cheat-defense Layer 2): a memory scanner
    // editing the plaintext permille in RAM fails because the price math validates against the
    // obfuscated SecureInt. The persistence backing is a SQLite redis(key,value) JSON table
    // (LocalTradeTaxDatabase) loaded into this model at game-load, write-through on change, never
    // reloaded mid-session. The tax VALUES never match across runtimes (independent worlds); only
    // the price FORMULA + key-encoding contract are mirrored. See STEAM_BUILD_MODE.md § Trade 시세
    // (the tax shares the 시세 storage divergence) and LocalTradePricePercentModel.
    //
    // ENCODING CONTRACT (frozen, must match go + the persistence table):
    //   - key   = "tradeTaxPermille:{serverId}" (serverId fixed at LocalServerId == 1 in localbackend)
    //   - the permille is per-PORT (the 총독 sets ONE tariff for the whole port), default 0 (untaxed)
    // The go server stores one Redis hash FIELD per portNo under the single per-server key; the
    // localbackend collapses that whole portNo->permille map into a single JSON-object row's VALUE
    // (the granularity divergence — do NOT "fix" it to per-field rows; same note as LocalTradePricePercentModel).
    // This model holds the deserialized per-port permille.
    //
    // Cheat-defense: the permille is a SecureInt (it directly sets buy/sell prices, so a scanner that
    // raised/cleared it would mis-price the tax). Held backend-only — NEVER on a Store.
    public sealed class LocalTradeTaxModel
    {
        // The trade-tax fallback — 0 means "no tax". The default for any port with no stored permille,
        // matching go's absent-field => 0 fallback (a port whose 총독 set no tariff is untaxed).
        public const int DefaultTaxPermille = 0;

        // (port_no -> permille SecureInt). The runtime authority. A missing port reads as
        // DefaultTaxPermille (GetTaxPermille), so phase-1's all-untaxed state needs no rows at all
        // (the table starts empty; only a non-0 write materializes an entry).
        private readonly Dictionary<int, SecureInt> permilleByPort = new Dictionary<int, SecureInt>();

        // null until the first stamped load; mirrors LocalTradePricePercentModel.LoadedForSaveId so a save
        // switch before the tax loader re-populated it is distinguishable ("never loaded" vs "loaded
        // for the empty save"). The trade backend's freshness check guards reads that depend on it.
        public SaveId? LoadedForSaveId { get; private set; }

        // Replaces the model with one save's stored per-port tax — CLEAR-THEN-LOAD, never append, so
        // a reload (switching saves) cannot leave stale entries behind. Each (port, value) pair is
        // obfuscated on the way in. Called once at game-load from the rows the redis table JSON
        // deserializes to.
        public void LoadFrom(IEnumerable<TradeTaxPermilleRow> rows, SaveId loadedForSaveId)
        {
            permilleByPort.Clear();
            if (rows != null)
            {
                foreach (TradeTaxPermilleRow row in rows)
                {
                    permilleByPort[row.PortNo] = (SecureInt)row.Permille;
                }
            }
            LoadedForSaveId = loadedForSaveId;
        }

        // The per-port trade-tax permille (deobfuscated). Missing port => DefaultTaxPermille (0),
        // mirroring the go server's absent-field => 0 fallback so a port with no stored tariff is
        // untaxed. Pure read; never mutates.
        //
        // Defensive: a NEGATIVE (malformed) permille is clamped to the untaxed default, mirror of go
        // GetTaxPermille — a negative tax would discount a buy / bonus a sell, so it can never be
        // honored. The upper-bound/overflow clamp is deferred to the phase-2 총독 tax writer (same as
        // go), which validates the value at write time.
        public int GetTaxPermille(int portNo)
        {
            if (permilleByPort.TryGetValue(portNo, out SecureInt permille))
            {
                int value = permille;
                return value < 0 ? DefaultTaxPermille : value;
            }
            return DefaultTaxPermille;
        }

        // Sets one port's tax permille in the in-memory model (write-through callers persist the
        // matching JSON blob in the same operation). Obfuscates on the way in. Phase-1 has no in-game
        // writer (총독 tax-setting is a future feature); this exists so the persistence round-trip +
        // the future writer mutate the one authority. Not used by the price reads (they only
        // GetTaxPermille).
        public void SetTaxPermille(int portNo, int permille)
        {
            permilleByPort[portNo] = (SecureInt)permille;
        }

        // Snapshots the whole port->permille map (deobfuscated) for the write-through JSON blob — the
        // persistence layer serializes this to the redis row's value. Empty when the model has no
        // stored entries. Returns plain ints (the blob is plaintext-at-rest inside the encrypted DB;
        // the Secure* obfuscation defends RAM, not the encrypted file).
        public IReadOnlyDictionary<int, int> Snapshot()
        {
            var result = new Dictionary<int, int>();
            foreach (KeyValuePair<int, SecureInt> kv in permilleByPort)
            {
                result[kv.Key] = kv.Value;
            }
            return result;
        }
    }

    // One flattened (port, permille) entry the redis-table JSON deserializes to before LoadFrom
    // obfuscates it into the model. NOT a sqlite-net POCO — the redis table stores ONE row per
    // server key whose value is a JSON object {"<portNo>": <permille>, ...}; the database layer
    // parses that blob into these flat rows. Plain ints (parsed JSON).
    public readonly struct TradeTaxPermilleRow
    {
        public readonly int PortNo;
        public readonly int Permille;

        public TradeTaxPermilleRow(int portNo, int permille)
        {
            PortNo = portNo;
            Permille = permille;
        }
    }
}
#endif
