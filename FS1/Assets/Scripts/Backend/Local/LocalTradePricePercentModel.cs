#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using FS1.Backend.Dto;
using FS1.Core.Base;

namespace FS1.Backend.Local
{
    // The in-memory 시세 (market-price percent) authority for the localbackend trade economy — the
    // runtime source of truth every buy/sell price is computed against, the localbackend analog of
    // the go server's persistent Redis hash that genv.TradeWorldStore reads per request.
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): the go server keeps the 시세 percent in persistent
    // Redis (key "tradePricePercents:{serverId}:{portNo}", field=<goodsNo>, value=<percent>) and
    // reads it directly per request — Redis is server-side and untouchable by the client, so it is
    // the authority as-is with no in-memory model. The localbackend is CLIENT-SIDE single-player,
    // so its 시세 authority MUST be an in-memory Secure* model (cheat-defense Layer 2): a memory
    // scanner editing the plaintext percent in RAM fails because the price math validates against
    // the obfuscated SecureDouble. The persistence backing is a SQLite redis(key,value) JSON table
    // (LocalTradePricePercentDatabase) loaded into this model at game-load, write-through on change, never
    // reloaded mid-session. The 시세 VALUES never match across runtimes (independent worlds); only
    // the price FORMULA + key-encoding contract are mirrored. See STEAM_BUILD_MODE.md § Trade 시세.
    //
    // ENCODING CONTRACT (frozen, must match go + the persistence table):
    //   - key   = "tradePricePercents:{serverId}:{portNo}" (serverId fixed at 1 in localbackend mode)
    //   - the percent is per-(port, goods), default 100 (== baseline, no change from BasePrice)
    // The go server stores one Redis hash FIELD per goods; the localbackend collapses one (server,
    // port) key's whole goods->percent map into a single JSON blob row (the granularity divergence —
    // do NOT "fix" it to per-field rows). This model holds the deserialized per-(port,goods) percent.
    //
    // Cheat-defense: the percent is a SecureDouble (it directly sets buy/sell prices, so a scanner that
    // raised it would inflate sell proceeds / cut buy cost). Held backend-only — NEVER on a Store.
    public sealed class LocalTradePricePercentModel
    {
        // The fixed localbackend serverId — the go server is multi-server, the localbackend is a
        // single independent world. Pinned at 1 (mirrors users.server_id DEFAULT 1) so the redis
        // key string matches the one the go server would use for serverId 1.
        public const int LocalServerId = 1;

        // The 시세 baseline pivot — 100 means "no change from BasePrice". The default for any
        // (port, goods) with no stored percent, matching go's absent-field => 100 fallback.
        public const int DefaultPercent = 100;

        // (port_no -> (goods_no -> percent SecureDouble)). The runtime authority. A missing port or
        // missing goods reads as DefaultPercent (GetPercent), so phase-1's all-100 state needs no
        // rows at all (the table starts empty; only a non-100 write materializes an entry).
        private readonly Dictionary<int, Dictionary<int, SecureDouble>> percentByPortGoods =
            new Dictionary<int, Dictionary<int, SecureDouble>>();

        // null until the first stamped load; a mismatch against backend.ActiveSaveId means this
        // shared singleton is stale for a different save (a save switch before the trade loader
        // re-populated it), so a price read that depends on it is guarded by the trade backend's
        // freshness check. SaveId? so "never loaded" is distinct from "loaded for the empty save".
        public SaveId? LoadedForSaveId { get; private set; }

        // Replaces the model with one save's stored 시세 percents — CLEAR-THEN-LOAD, never append,
        // so a reload (switching saves) cannot leave stale entries behind. Each (port, goods, value)
        // triple is obfuscated on the way in. Called once at game-load from the rows the redis table
        // JSON deserializes to.
        public void LoadFrom(IEnumerable<TradePricePercentRow> rows, SaveId loadedForSaveId)
        {
            percentByPortGoods.Clear();
            if (rows != null)
            {
                foreach (TradePricePercentRow row in rows)
                {
                    if (!percentByPortGoods.TryGetValue(row.PortNo, out Dictionary<int, SecureDouble> byGoods))
                    {
                        byGoods = new Dictionary<int, SecureDouble>();
                        percentByPortGoods[row.PortNo] = byGoods;
                    }
                    byGoods[row.GoodsNo] = (SecureDouble)row.Percent;
                }
            }
            LoadedForSaveId = loadedForSaveId;
        }

        // The per-(port, goods) 시세 percent ROUNDED to int — the value the wire + price math use
        // (mirror of go genv.GetPercent). Rounds the raw stored double half-away-from-zero;
        // authority-local (the client never re-derives it). Missing port / goods => 100.
        public int GetPercent(int portNo, int goodsNo)
        {
            return (int)Math.Round(GetPercentRaw(portNo, goodsNo), MidpointRounding.AwayFromZero);
        }

        // The RAW (deobfuscated, UNROUNDED) per-(port, goods) 시세 percent — the value the mean
        // reversion catch-up (and phase-4 trade impact) read/accumulate so sub-1%p moves keep their
        // fraction (mirror of go genv.GetPercentRaw). Missing port / missing goods => DefaultPercent
        // (100), matching the go absent-field fallback. Pure read; never mutates.
        public double GetPercentRaw(int portNo, int goodsNo)
        {
            if (percentByPortGoods.TryGetValue(portNo, out Dictionary<int, SecureDouble> byGoods)
                && byGoods.TryGetValue(goodsNo, out SecureDouble percent))
            {
                return percent;
            }
            return DefaultPercent;
        }

        // Sets one (port, goods) percent in the in-memory model (write-through callers persist the
        // matching JSON blob in the same operation). Obfuscates on the way in. Phase-1 has no in-game
        // writer (the 시세 mean reversion is phase 2); this exists so the persistence round-trip + the future
        // mean reversion mutates the one authority. Not used by the price reads (they only GetPercent).
        public void SetPercent(int portNo, int goodsNo, double percent)
        {
            if (!percentByPortGoods.TryGetValue(portNo, out Dictionary<int, SecureDouble> byGoods))
            {
                byGoods = new Dictionary<int, SecureDouble>();
                percentByPortGoods[portNo] = byGoods;
            }
            byGoods[goodsNo] = (SecureDouble)percent;
        }

        // Snapshots one port's whole goods->percent map (deobfuscated) for the write-through JSON
        // blob — the persistence layer serializes this to the redis row's value. Empty when the port
        // has no stored entries. Returns plain ints (the blob is plaintext-at-rest inside the
        // encrypted DB; the Secure* obfuscation defends RAM, not the encrypted file).
        public IReadOnlyDictionary<int, double> SnapshotPort(int portNo)
        {
            var result = new Dictionary<int, double>();
            if (percentByPortGoods.TryGetValue(portNo, out Dictionary<int, SecureDouble> byGoods))
            {
                foreach (KeyValuePair<int, SecureDouble> kv in byGoods)
                {
                    result[kv.Key] = kv.Value;
                }
            }
            return result;
        }
    }

    // One flattened (port, goods, percent) entry the redis-table JSON deserializes to before
    // LoadFrom obfuscates it into the model. NOT a sqlite-net POCO — the redis table stores ONE row
    // per (server, port) key whose value is a JSON object {"<goodsNo>": <percent>, ...}; the
    // database layer parses that blob into these flat rows. Plain ints (parsed JSON).
    public readonly struct TradePricePercentRow
    {
        public readonly int PortNo;
        public readonly int GoodsNo;
        public readonly double Percent;

        public TradePricePercentRow(int portNo, int goodsNo, double percent)
        {
            PortNo = portNo;
            GoodsNo = goodsNo;
            Percent = percent;
        }
    }
}
#endif
