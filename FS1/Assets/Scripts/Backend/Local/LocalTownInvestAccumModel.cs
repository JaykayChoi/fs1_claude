#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using FS1.Backend.Dto;
using FS1.Core.Base;

namespace FS1.Backend.Local
{
    // The in-memory per-(port) personal-investment ACCUMULATOR (상업 투자 누적치) authority for the
    // localbackend — the running total of invest points one user has poured into each port (the second
    // output of the port-commerce INVEST action, beside the commerce-exp gain). It is the localbackend
    // analog of the go server's per-(server,user) Redis hash that genv.TownWorldStore.GetInvestAccum reads /
    // setInvestAccum writes (genv/town.go).
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): the go server keeps the accumulator in persistent Redis
    // (hash "townInvestAccum:{serverId}:{userId}", FIELD=portNo, VALUE=accum int64) and reads/writes it
    // directly per request — Redis is server-side and untouchable by the client, so it is the authority
    // as-is with no in-memory model. The localbackend is CLIENT-SIDE single-player, so its accumulator
    // authority MUST be an in-memory Secure* model (cheat-defense Layer 2): a memory scanner editing the
    // plaintext accum in RAM fails because Invest validates/clamps against the obfuscated SecureLong.
    // The persistence backing is a SQLite redis(key,value) JSON table (LocalTownInvestAccumDatabase)
    // loaded into this model at game-load, write-through on each invest, never reloaded mid-session. The
    // accum VALUES never match across runtimes (independent worlds); only the formula + key-encoding
    // contract are mirrored. See STEAM_BUILD_MODE.md § Trade 시세 (the accumulator shares the 시세/tax
    // storage divergence) and LocalTradeTaxModel.
    //
    // ENCODING CONTRACT (frozen, must match go + the persistence table):
    //   - key   = "townInvestAccum:{serverId}:{userId}" (serverId fixed at LocalServerId == 1; userId is the
    //             active save's user id) — keyed per-USER (each user's per-port totals live in their own
    //             hash), UNLIKE 시세/commerce/tax which are per-(server,port)/per-server
    //   - the accum is per-PORT (the FIELD in the go hash), default 0 (no investment yet)
    // The go server stores one Redis hash FIELD per portNo under the per-user key; the localbackend
    // collapses that whole portNo->accum map into a single JSON-object row's VALUE (the granularity
    // divergence — do NOT "fix" it to per-field rows; same note as LocalTradeTaxModel). This model holds
    // the deserialized per-port accum.
    //
    // Cheat-defense: the accum is a SecureLong (a cap-gated cumulative spend total — a scanner that
    // inflated it would let a future accum-gated reward unlock early). Held backend-only — NEVER on a Store.
    public sealed class LocalTownInvestAccumModel
    {
        // The "no investment yet" fallback — the default for any port with no stored accum, matching go's
        // absent-field => 0 fallback. A negative (malformed) stored accum is also read as this default.
        public const long DefaultAccum = 0;

        // (port_no -> accum SecureLong). The runtime authority. A missing port reads as DefaultAccum
        // (GetAccum), so a user who never invested needs no rows at all (the map starts empty; only a
        // non-0 invest materializes an entry).
        private readonly Dictionary<int, SecureLong> accumByPort = new Dictionary<int, SecureLong>();

        // null until the first stamped load; mirrors LocalTradeTaxModel.LoadedForSaveId so a save switch
        // before the accum loader re-populated it is distinguishable ("never loaded" vs "loaded for the
        // empty save"). A future invest route's freshness check guards mutations that depend on it.
        public SaveId? LoadedForSaveId { get; private set; }

        // Replaces the model with one save's stored per-port accum — CLEAR-THEN-LOAD, never append, so a
        // reload (switching saves) cannot leave stale entries behind. Each (port, accum) pair is
        // obfuscated on the way in. Called once at game-load from the rows the redis table JSON
        // deserializes to.
        public void LoadFrom(IEnumerable<TownInvestAccumRow> rows, SaveId loadedForSaveId)
        {
            accumByPort.Clear();
            if (rows != null)
            {
                foreach (TownInvestAccumRow row in rows)
                {
                    accumByPort[row.PortNo] = (SecureLong)row.Accum;
                }
            }
            LoadedForSaveId = loadedForSaveId;
        }

        // The per-port accumulated invest (deobfuscated). Missing port => DefaultAccum (0), mirroring the
        // go server's absent-field => 0 fallback. A NEGATIVE (malformed) stored value is clamped to the
        // default (an accum can never be negative — the invest math only ever adds). Pure read; never mutates.
        public long GetAccum(int portNo)
        {
            if (accumByPort.TryGetValue(portNo, out SecureLong accum))
            {
                long value = accum;
                return value < 0 ? DefaultAccum : value;
            }
            return DefaultAccum;
        }

        // Sets one port's accumulated invest in the in-memory model (the write-through caller persists the
        // matching JSON blob in the same operation). Obfuscates on the way in. The caller has already
        // clamped to InvestAccumHardCap (the model stores the absolute, clamped value).
        public void SetAccum(int portNo, long accum)
        {
            accumByPort[portNo] = (SecureLong)accum;
        }

        // Snapshots the whole port->accum map (deobfuscated) for the write-through JSON blob — the
        // persistence layer serializes this to the redis row's value. Empty when the model has no stored
        // entries. Returns plain longs (the blob is plaintext-at-rest inside the encrypted DB; the
        // Secure* obfuscation defends RAM, not the encrypted file).
        public IReadOnlyDictionary<int, long> Snapshot()
        {
            var result = new Dictionary<int, long>();
            foreach (KeyValuePair<int, SecureLong> kv in accumByPort)
            {
                result[kv.Key] = kv.Value;
            }
            return result;
        }
    }

    // One flattened (port, accum) entry the redis-table JSON deserializes to before LoadFrom obfuscates
    // it into the model. NOT a sqlite-net POCO — the redis table stores ONE row per (server, user) key
    // whose value is a JSON object {"<portNo>": <accum>, ...}; the database layer parses that blob into
    // these flat rows. Plain longs (parsed JSON).
    public readonly struct TownInvestAccumRow
    {
        public readonly int PortNo;
        public readonly long Accum;

        public TownInvestAccumRow(int portNo, long accum)
        {
            PortNo = portNo;
            Accum = accum;
        }
    }
}
#endif
