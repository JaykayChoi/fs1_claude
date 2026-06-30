#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using FS1.Backend.Dto;
using FS1.Cms;
using FS1.Core.Base;

namespace FS1.Backend.Local
{
    // The in-memory per-(port, goods) 교역 이벤트(phase 5) authority for the localbackend trade economy —
    // the runtime source of truth for which market event (폭등 Soar / 폭락 Slump / 품귀 Shortage / 과잉 Glut)
    // is active at a (port, goods). It is the localbackend analog of the go server's persistent Redis
    // hash that genv.TradeWorldStore reads per request (genv/trade_event.go).
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): the go server keeps the active event in persistent Redis
    // (hash "tradeEvents:{serverId}:{portNo}", field=<goodsNo>, value=<eventType int 1..4>) and reads it
    // directly per request — Redis is server-side and untouchable by the client, so it is the authority
    // as-is with no in-memory model. The localbackend is CLIENT-SIDE single-player, so its event
    // authority MUST be an in-memory Secure* model (cheat-defense Layer 2): the event OVERRIDES the 시세
    // band (it forces the price into the event's cvar band every tick), so a memory scanner editing the
    // plaintext event-type in RAM would shift the buy/sell price — wrapping it in SecureInt blocks the
    // naive scan. The persistence backing is the shared SQLite redis(key,value) JSON table
    // (LocalTradeEventDatabase) loaded into this model at game-load, write-through on change, never
    // reloaded mid-session. The event VALUES never match across runtimes (independent worlds); only the
    // occurrence/retention/band logic is mirrored. See STEAM_BUILD_MODE.md § Trade 시세 + genv/trade_event.go.
    //
    // ENCODING CONTRACT (frozen, must match go + the persistence table):
    //   - key   = "tradeEvents:{serverId}:{portNo}" (serverId fixed at LocalServerId == 1)
    //   - the event type is per-(port, goods); None(0) is NEVER stored — an absent entry IS "no event"
    //     (mirrors the go absent-field => None fallback). Only Soar/Slump/Shortage/Glut (1..4) live here.
    // The go server stores one Redis hash FIELD per goods; the localbackend collapses one (server, port)
    // key's whole goods->eventType map into a single JSON blob row (the same granularity divergence as
    // 시세/tax/commerce — do NOT "fix" it to per-field rows).
    //
    // Cheat-defense: the event type is a SecureInt (it overrides the 시세 band, so a scanner that set
    // Soar/Shortage would inflate the price). Held backend-only — NEVER on a Store.
    public sealed class LocalTradeEventModel
    {
        // (port_no -> (goods_no -> event type SecureInt)). The runtime authority. A missing port or
        // missing goods reads as None (GetEvent), so the all-None default state needs no rows at all
        // (the table starts empty; only an occurrence write materializes an entry, and a retention
        // delete removes it again — None is never stored).
        private readonly Dictionary<int, Dictionary<int, SecureInt>> eventByPortGoods =
            new Dictionary<int, Dictionary<int, SecureInt>>();

        // null until the first stamped load; a mismatch against backend.ActiveSaveId means this shared
        // singleton is stale for a different save (a save switch before the event loader re-populated
        // it). The catch-up's event pass MUTATES + PERSISTS this model, so a stale-model advance would
        // corrupt the wrong save — the catch-up + trade freshness guards check this stamp. SaveId? so
        // "never loaded" is distinct from "loaded for the empty save".
        public SaveId? LoadedForSaveId { get; private set; }

        // Replaces the model with one save's stored events — CLEAR-THEN-LOAD, never append, so a reload
        // (switching saves) cannot leave stale entries behind. Each (port, goods, type) triple is
        // obfuscated on the way in; a None / out-of-range row is skipped (absent == None). Called once
        // at game-load from the rows the redis table JSON deserializes to.
        public void LoadFrom(IEnumerable<TradeEventRow> rows, SaveId loadedForSaveId)
        {
            eventByPortGoods.Clear();
            if (rows != null)
            {
                foreach (TradeEventRow row in rows)
                {
                    if (!ETradeEventTypeExtensions.IsValid(row.EventType)
                        || row.EventType == (int)ETradeEventType.None)
                    {
                        continue; // None / out-of-range ⇒ no event for this goods (absent == None)
                    }
                    if (!eventByPortGoods.TryGetValue(row.PortNo, out Dictionary<int, SecureInt> byGoods))
                    {
                        byGoods = new Dictionary<int, SecureInt>();
                        eventByPortGoods[row.PortNo] = byGoods;
                    }
                    byGoods[row.GoodsNo] = (SecureInt)row.EventType;
                }
            }
            LoadedForSaveId = loadedForSaveId;
        }

        // The active event at one (port, goods) — the single-goods read the impact path
        // (ApplyImpact) + the wire surface (ComputePortGoods) use. Absent port / goods => None (no
        // event). Mirror of go GetEvent. Pure read; never mutates.
        public ETradeEventType GetEvent(int portNo, int goodsNo)
        {
            if (eventByPortGoods.TryGetValue(portNo, out Dictionary<int, SecureInt> byGoods)
                && byGoods.TryGetValue(goodsNo, out SecureInt evt))
            {
                return (ETradeEventType)(int)evt;
            }
            return ETradeEventType.None;
        }

        // Every active event of one port (goods_no -> event type), deobfuscated — the per-port batch
        // read the mean-reversion override AND ComputePortGoods consume once per port (mirror of go
        // GetPortEvents). Empty (never null) when the port has no active event. The returned map is a
        // fresh snapshot; mutating it does not touch the model.
        public IReadOnlyDictionary<int, ETradeEventType> GetPortEvents(int portNo)
        {
            var result = new Dictionary<int, ETradeEventType>();
            if (eventByPortGoods.TryGetValue(portNo, out Dictionary<int, SecureInt> byGoods))
            {
                foreach (KeyValuePair<int, SecureInt> kv in byGoods)
                {
                    result[kv.Key] = (ETradeEventType)(int)kv.Value;
                }
            }
            return result;
        }

        // Stores an active event at one (port, goods) — the event cycle calls it on an occurrence hit.
        // Obfuscates on the way in. Storing None is meaningless (absent == None), so a None call CLEARS
        // the entry instead (defensive — keeps the "None is never stored" invariant). Mirror of go
        // SetEvent (callers pass a real type).
        public void SetEvent(int portNo, int goodsNo, ETradeEventType eventType)
        {
            if (eventType == ETradeEventType.None || !eventType.IsValid())
            {
                DeleteEvent(portNo, goodsNo);
                return;
            }
            if (!eventByPortGoods.TryGetValue(portNo, out Dictionary<int, SecureInt> byGoods))
            {
                byGoods = new Dictionary<int, SecureInt>();
                eventByPortGoods[portNo] = byGoods;
            }
            byGoods[goodsNo] = (SecureInt)(int)eventType;
        }

        // Clears the event at one (port, goods) — the event cycle calls it when the per-pass retention
        // dice fails. Empties the port's sub-map when its last entry is removed so SnapshotPort serializes
        // "{}" rather than a phantom port. Mirror of go DeleteEvent.
        public void DeleteEvent(int portNo, int goodsNo)
        {
            if (eventByPortGoods.TryGetValue(portNo, out Dictionary<int, SecureInt> byGoods))
            {
                byGoods.Remove(goodsNo);
            }
        }

        // Snapshots one port's whole goods->eventType map (deobfuscated) for the write-through JSON blob
        // — the persistence layer serializes this to the redis row's value. Empty when the port has no
        // active event. Returns plain ints (the blob is plaintext-at-rest inside the encrypted DB; the
        // Secure* obfuscation defends RAM, not the encrypted file).
        public IReadOnlyDictionary<int, int> SnapshotPort(int portNo)
        {
            var result = new Dictionary<int, int>();
            if (eventByPortGoods.TryGetValue(portNo, out Dictionary<int, SecureInt> byGoods))
            {
                foreach (KeyValuePair<int, SecureInt> kv in byGoods)
                {
                    result[kv.Key] = kv.Value;
                }
            }
            return result;
        }
    }

    // One flattened (port, goods, eventType) entry the redis-table JSON deserializes to before LoadFrom
    // obfuscates it into the model. NOT a sqlite-net POCO — the redis table stores ONE row per (server,
    // port) key whose value is a JSON object {"<goodsNo>": <eventType int>, ...}; the database layer
    // parses that blob into these flat rows. Plain ints (parsed JSON).
    public readonly struct TradeEventRow
    {
        public readonly int PortNo;
        public readonly int GoodsNo;
        public readonly int EventType;

        public TradeEventRow(int portNo, int goodsNo, int eventType)
        {
            PortNo = portNo;
            GoodsNo = goodsNo;
            EventType = eventType;
        }
    }
}
#endif
