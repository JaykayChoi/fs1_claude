#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using FS1.Backend.Dto;
using FS1.Cms;
using FS1.Core.Base;

namespace FS1.Backend.Local
{
    // The in-memory per-(port, user) trade buyableCount (구매 가능 수량 / 재입고) authority for the
    // localbackend trade economy — the phase-3 input that caps how many units of a goods the user may
    // BUY at a port this restock window: the port's per-window STOCK minus what THIS user has already
    // bought in the current window. Stock is the CMS BaseBuyableAmount scaled by the port's commerce
    // level (LocalBackendTradeEconomy.GetBuyableCount); the window restocks (the bought tally resets to
    // 0) every TradeGoodsRefillCycleSec. It is the localbackend analog of the go server's
    // genv.FTradeWorldStore bought state (genv/trade_bought.go).
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): the go server keeps the bought tally + window anchor in
    // persistent Redis and reads/writes it per request (hash "tradeBought:{serverId}:{userId}:{portNo}",
    // field "state" = a JSON blob), holding NO in-memory model. The localbackend is CLIENT-SIDE
    // single-player, so its bought authority is this in-memory Secure* model (cheat-defense Layer 2)
    // loaded from the shared SQLite redis table at game-load and write-through on every buy commit,
    // never reloaded mid-session. The bought VALUES never match across runtimes (independent play) —
    // only the stock formula + window/reset logic + the JSON key-encoding contract are mirrored. See
    // STEAM_BUILD_MODE.md § Trade 시세 + LocalTradePricePercentModel.
    //
    // ENCODING CONTRACT (frozen, must match go + the persistence table):
    //   - key   = "tradeBought:{serverId}:{userId}:{portNo}" (serverId fixed at LocalServerId == 1;
    //             userId = the active save's user_id) — per-USER, unlike the per-world 시세/tax/commerce
    //             keys, because the buy allowance is per player.
    //   - value = a JSON blob {"reset":<windowStartUnixSec>,"items":{"<itemNo>":<count>}}
    // The whole bought state is ONE JSON blob per (server, user, port) (NOT a field-per-item hash) so a
    // window RESET can clear every item's tally by overwriting the one value — the same granularity
    // divergence as 시세/tax (one row per key; do NOT "fix" it to per-field rows).
    //
    // Cheat-defense: the per-item bought COUNTS are SecureInt (a scanner that lowered them would let the
    // user buy past the cap). The per-port reset anchor is SecureLong — a RAM edit moving it backward
    // would make the window appear expired (now >= reset+cycle), forcing an early restock and letting the
    // user buy past the cap. Held backend-only — NEVER on a Store.
    public sealed class LocalTradeBoughtModel
    {
        // (port_no -> the user's bought tally + restock-window anchor). The runtime authority. A missing
        // port reads as "nothing bought yet" (GetEffectiveBought => 0), so the phase-3 all-empty state
        // needs no rows at all (the table starts empty; only a buy materializes an entry).
        private readonly Dictionary<int, PortBought> boughtByPort = new Dictionary<int, PortBought>();

        // null until the first stamped load; mirrors the 시세/commerce models' LoadedForSaveId so a save
        // switch before the bought loader re-populated it is distinguishable ("never loaded" vs "loaded
        // for the empty save"). The trade backend's freshness guard reads this stamp.
        public SaveId? LoadedForSaveId { get; private set; }

        // Wall-clock unix-seconds — the localbackend single-player has no server clock, so the restock
        // window advances by real time (mirrors LocalMailBackend.NowSec). A system-clock rollback
        // shortening the window is an accepted casual-cheat hole, not a defect.
        public static long NowSec() => System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        // Replaces the model with one save's stored per-(port) bought state — CLEAR-THEN-LOAD, never
        // append, so a reload (switching saves) cannot leave stale entries behind. Both item counts and
        // the reset anchor are obfuscated on the way in (SecureInt / SecureLong). Called once at
        // game-load from the rows the redis table JSON deserializes to.
        public void LoadFrom(IEnumerable<TradeBoughtRow> rows, SaveId loadedForSaveId)
        {
            boughtByPort.Clear();
            if (rows != null)
            {
                foreach (TradeBoughtRow row in rows)
                {
                    var items = new Dictionary<int, SecureInt>();
                    if (row.Items != null)
                    {
                        foreach (KeyValuePair<int, int> kv in row.Items)
                        {
                            items[kv.Key] = (SecureInt)kv.Value;
                        }
                    }
                    boughtByPort[row.PortNo] = new PortBought { Reset = (SecureLong)row.Reset, Items = items };
                }
            }
            LoadedForSaveId = loadedForSaveId;
        }

        // How many units of itemNo count against the CURRENT restock window at portNo: the stored tally,
        // OR 0 when the window has EXPIRED (nowSec past reset + TradeGoodsRefillCycleSec) — a read path
        // must not persist, so an expired window reads as fully restocked WITHOUT advancing reset (that
        // happens lazily on the next AddBought). A missing port / reset 0 (no buy yet) ⇒ 0. Mirror of go
        // boughtInWindow. Pure read; never mutates.
        public int GetEffectiveBought(int portNo, int itemNo, long nowSec)
        {
            if (!boughtByPort.TryGetValue(portNo, out PortBought pb))
            {
                return 0;
            }
            long cycle = TradeGoodsRefillCycleSec.Value;
            if (pb.Reset != 0 && cycle > 0 && nowSec >= pb.Reset + cycle)
            {
                return 0;
            }
            if (pb.Items != null && pb.Items.TryGetValue(itemNo, out SecureInt v))
            {
                return v;
            }
            return 0;
        }

        // Records `count` units of (port, item) bought by the user, lazily advancing the restock window
        // first when it has expired — the localbackend mirror of go FTradeStore.AddBought. Call it AFTER
        // a buy's gold+cargo tx commits (best-effort; a failure only lets the user buy slightly past the
        // cap until the window resets, never a gold/cargo inconsistency). Window handling: reset 0 (first
        // buy here) ⇒ anchor the window at nowSec + a fresh tally; expired ⇒ advance reset by whole
        // elapsed cycles (keeping the sub-cycle remainder so the schedule does not drift) AND clear the
        // tally; the active window ⇒ keep reset, accumulate. Then items[itemNo] += count.
        public void AddBought(int portNo, int itemNo, int count, long nowSec)
        {
            long cycle = TradeGoodsRefillCycleSec.Value;
            if (!boughtByPort.TryGetValue(portNo, out PortBought pb) || pb.Items == null)
            {
                pb = new PortBought { Reset = pb.Reset, Items = new Dictionary<int, SecureInt>() };
            }

            if (pb.Reset == 0)
            {
                // First buy at this port — anchor the window at now; start a fresh tally.
                pb.Reset = (SecureLong)nowSec;
                pb.Items = new Dictionary<int, SecureInt>();
            }
            else if (cycle > 0 && nowSec >= pb.Reset + cycle)
            {
                // Window expired — restock: advance reset by whole elapsed cycles and clear the tally.
                long oldReset = pb.Reset;
                pb.Reset = (SecureLong)(oldReset + ((nowSec - oldReset) / cycle) * cycle);
                pb.Items = new Dictionary<int, SecureInt>();
            }

            int prev = pb.Items.TryGetValue(itemNo, out SecureInt cur) ? (int)cur : 0;
            pb.Items[itemNo] = (SecureInt)(prev + count);
            boughtByPort[portNo] = pb;
        }

        // Snapshots one port's bought state (deobfuscated) for the write-through JSON blob — the
        // persistence layer serializes this to the redis row's value. The blob is plaintext-at-rest
        // inside the encrypted DB; the Secure* obfuscation defends RAM, not the encrypted file. A
        // missing port snapshots as reset 0 + an empty items map.
        public TradeBoughtRow SnapshotPort(int portNo)
        {
            var items = new Dictionary<int, int>();
            long reset = 0;
            if (boughtByPort.TryGetValue(portNo, out PortBought pb))
            {
                reset = pb.Reset;
                if (pb.Items != null)
                {
                    foreach (KeyValuePair<int, SecureInt> kv in pb.Items)
                    {
                        items[kv.Key] = kv.Value;
                    }
                }
            }
            return new TradeBoughtRow(portNo, reset, items);
        }

        // The per-port bought tally + window anchor. A struct (value-copied into/out of the dictionary),
        // so AddBought always writes the mutated copy back. Reset is SecureLong — a RAM edit moving it
        // backward forces an early restock (cheat-relevant); the item counts are SecureInt for the same
        // reason (lowering them lets the user buy past the cap).
        private struct PortBought
        {
            public SecureLong Reset;
            public Dictionary<int, SecureInt> Items;
        }
    }

    // One flattened (port, reset, items) entry the redis-table JSON deserializes to before LoadFrom
    // obfuscates the counts into the model (and the shape SnapshotPort serializes back out). NOT a
    // sqlite-net POCO — the redis table stores ONE row per (server, user, port) key whose value is a
    // JSON object {"reset":N,"items":{"<itemNo>":<count>}}; the database layer parses that blob into
    // these flat rows. Plain ints/longs (parsed JSON).
    public readonly struct TradeBoughtRow
    {
        public readonly int PortNo;
        public readonly long Reset;
        public readonly Dictionary<int, int> Items;

        public TradeBoughtRow(int portNo, long reset, Dictionary<int, int> items)
        {
            PortNo = portNo;
            Reset = reset;
            Items = items;
        }
    }
}
#endif
