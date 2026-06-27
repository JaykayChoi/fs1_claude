#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using FS1.Backend.Dto;
using FS1.Core.Base;

namespace FS1.Backend.Local
{
    // The in-memory per-port commerce (상업 레벨 + exp) authority for the localbackend trade economy —
    // the phase-2 input that, together with Port.TradePower and the (single-player) server CCU,
    // modulates how fast a port's 시세 recovers toward 100 (see FS1.Backend.TradePricePercentMeanReversion.ComputeStability).
    // It is the localbackend analog of the go server's genv.GetCommerce read seam (genv/trade_commerce.go).
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): the go server reads commerce from persistent Redis per
    // request (hash "tradeCommerce:{serverId}:{portNo}", fields level+exp) and holds NO in-memory
    // model. The localbackend is CLIENT-SIDE single-player, so its commerce authority is an in-memory
    // Secure* model (cheat-defense Layer 2) loaded from the shared SQLite redis table at game-load,
    // never reloaded mid-session. There is no in-game WRITER yet — exp-gain + time-decay is phase 6 —
    // so every port reads the default level=1/exp=0 (the recovery floor for all ports, the correct "no
    // commerce developed yet" behavior). The VALUES never match across runtimes (independent worlds);
    // only the read-seam contract is mirrored. See STEAM_BUILD_MODE.md § Trade 시세 + LocalTradePricePercentModel.
    //
    // ENCODING CONTRACT (frozen, must match go + the persistence table):
    //   - key   = "tradeCommerce:{serverId}:{portNo}" (serverId fixed at LocalServerId == 1)
    //   - level + exp are per-PORT; default level=1 (the minimum tier), exp=0 (no progress)
    // The go server stores one Redis hash with FIELDS "level"/"exp" per (server, port); the localbackend
    // collapses that into a single JSON-object VALUE row {"level":N,"exp":M} (the same granularity
    // divergence as 시세/tax — one row per (server, port); do NOT "fix" it to per-field rows).
    //
    // Cheat-defense: level + exp are SecureInt (level feeds the recovery speed, so a scanner that
    // raised it would speed recovery; exp is the phase-6 progress toward the next level). Held
    // backend-only — NEVER on a Store.
    public sealed class LocalTradeCommerceModel
    {
        // The "no commerce developed yet" baseline returned for any port with no stored row. level=1
        // is the minimum (a port always has at least the base commerce tier); exp=0 means no progress
        // toward the next level. Mirrors go genv.defaultCommerceLevel / defaultCommerceExp.
        public const int DefaultLevel = 1;
        public const int DefaultExp = 0;

        // (port_no -> commerce SecureInt level+exp). The runtime authority. A missing port reads as
        // (DefaultLevel, DefaultExp) (GetCommerce), so phase-2's all-default state needs no rows at all
        // (the table starts empty; only a non-default write would materialize an entry).
        private readonly Dictionary<int, SecureCommerce> commerceByPort = new Dictionary<int, SecureCommerce>();

        // null until the first stamped load; mirrors LocalTradePricePercentModel.LoadedForSaveId so a save
        // switch before the commerce loader re-populated it is distinguishable ("never loaded" vs
        // "loaded for the empty save"). The trade backend / catch-up freshness checks read this stamp.
        public SaveId? LoadedForSaveId { get; private set; }

        // Replaces the model with one save's stored per-port commerce — CLEAR-THEN-LOAD, never append,
        // so a reload (switching saves) cannot leave stale entries behind. Each (port, level, exp)
        // triple is obfuscated on the way in. Called once at game-load from the rows the redis table
        // JSON deserializes to.
        public void LoadFrom(IEnumerable<TradeCommerceRow> rows, SaveId loadedForSaveId)
        {
            commerceByPort.Clear();
            if (rows != null)
            {
                foreach (TradeCommerceRow row in rows)
                {
                    commerceByPort[row.PortNo] =
                        new SecureCommerce { Level = (SecureInt)row.Level, Exp = (SecureInt)row.Exp };
                }
            }
            LoadedForSaveId = loadedForSaveId;
        }

        // The per-port commerce level (deobfuscated). Missing port => DefaultLevel (1), mirroring go's
        // absent-field => 1 fallback so a port with no developed commerce recovers at the base speed.
        // This is the ONLY field the phase-2 mean reversion consumes. Pure read; never mutates.
        public int GetLevel(int portNo)
        {
            if (commerceByPort.TryGetValue(portNo, out SecureCommerce c))
            {
                return c.Level;
            }
            return DefaultLevel;
        }

        // The per-port commerce exp (deobfuscated). Missing port => DefaultExp (0). Carried for the
        // phase-6 lifecycle (gain + decay → level recompute); the mean reversion does not read it.
        public int GetExp(int portNo)
        {
            if (commerceByPort.TryGetValue(portNo, out SecureCommerce c))
            {
                return c.Exp;
            }
            return DefaultExp;
        }

        // Sets one port's commerce level+exp in the in-memory model (a write-through caller persists
        // the matching JSON blob in the same operation). Obfuscates on the way in. There is no in-game
        // writer yet (the exp-gain/decay lifecycle is phase 6); this exists so the persistence
        // round-trip + the future writer mutate the one authority.
        public void SetCommerce(int portNo, int level, int exp)
        {
            commerceByPort[portNo] =
                new SecureCommerce { Level = (SecureInt)level, Exp = (SecureInt)exp };
        }

        // Snapshots one port's commerce (deobfuscated) for the write-through JSON blob — the
        // persistence layer serializes this to the redis row's value. The blob is plaintext-at-rest
        // inside the encrypted DB; the Secure* obfuscation defends RAM, not the encrypted file.
        public TradeCommerceRow SnapshotPort(int portNo)
        {
            if (commerceByPort.TryGetValue(portNo, out SecureCommerce c))
            {
                return new TradeCommerceRow(portNo, c.Level, c.Exp);
            }
            return new TradeCommerceRow(portNo, DefaultLevel, DefaultExp);
        }

        // The Secure* pair held per port. A struct (value-copied into/out of the dictionary) so the
        // two obfuscated fields stay together; both are cheat-relevant (level drives recovery speed).
        private struct SecureCommerce
        {
            public SecureInt Level;
            public SecureInt Exp;
        }
    }

    // One flattened (port, level, exp) entry the redis-table JSON deserializes to before LoadFrom
    // obfuscates it into the model. NOT a sqlite-net POCO — the redis table stores ONE row per
    // (server, port) key whose value is a JSON object {"level":N,"exp":M}; the database layer parses
    // that blob into these flat rows. Plain ints (parsed JSON).
    public readonly struct TradeCommerceRow
    {
        public readonly int PortNo;
        public readonly int Level;
        public readonly int Exp;

        public TradeCommerceRow(int portNo, int level, int exp)
        {
            PortNo = portNo;
            Level = level;
            Exp = exp;
        }
    }
}
#endif
