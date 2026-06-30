#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Backend.Dto;
using FS1.Cms;

namespace FS1.Backend.Local
{
    // The localbackend 시세 (market-price percent) wall-clock CATCH-UP engine — it advances the
    // mean reversion (FS1.Backend.TradePricePercentMeanReversion) over the REAL time elapsed since the last advance, at login
    // AND lazily before each trade/port_status/buy/sell. It is the localbackend driver of the SAME mean reversion
    // math the go server drives from its realmd cron every 10 minutes.
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): the go server advances 시세 from a realmd cron every 10 minutes
    // (schedule.RunMeanReversionCycle, one cycle per 10 real minutes, server-side). The localbackend has no server
    // and no cron, so it advances by WALL-CLOCK catch-up: at login (and lazily) it computes how many whole
    // IntervalSec spans elapsed since the persisted "last advanced" stamp and runs that many cycles, capped.
    // Wall-clock (DateTimeOffset.UtcNow) is the localbackend convention for time-elapsed-while-not-
    // playing (LOCALBACKEND.md; same basis as mail expiry) — a system-clock rollback simply yields a
    // non-positive elapsed and no advance, an accepted casual-cheat hole. The cron cadence (10 minutes) is
    // mirrored as IntervalSec; the go-only cvar tradePricePercent.schedule.cron is NOT read here. The produced
    // 시세 VALUES never match go (independent worlds; independent RNG) — only the mean-reversion SHAPE is parity-
    // tested. See STEAM_BUILD_MODE.md § Trade 시세 + LOCALBACKEND_NO_COUNTERPART.md.
    //
    // The cycle itself is the localbackend mirror of schedule.RunMeanReversionCycle: ports advanced ASCENDING by
    // portNo starting at portNo 2 (settlement portNo 1 excluded — no market 시세); per port the
    // ccuFactor is constant (single-player CCU == CcuBase ⇒ exactly 10000 ×1.0) and stability/pBonus/
    // asym are per-port (commerce level + Port.TradePower); per goods the band guard skips a goods whose
    // CMS band is unset/inverted (lower<=0 || upper<lower). The RNG is shared across the run's cycles
    // (independent draws), mirroring the go cycle's shared rng.
    public sealed class LocalTradePricePercentCatchup
    {
        // The catch-up cadence in seconds — ONE mean-reversion cycle per 10 real minutes (= 6 per hour),
        // matching the go realmd cron "*/10 * * * *" so go and localbackend run the SAME effective cadence with
        // the SAME scaled cvar values (no value divergence). A new save's stamp is initialized to "now" so there
        // is no retro-advance on the first login; thereafter floor(elapsed / IntervalSec) cycles are applied.
        public const int IntervalSec = 600;

        // The catch-up cap: at most this many cycles are applied per run, bounding login cost. 4320 ==
        // 30 days of 10-minute cycles. The percent MEAN-REVERTS toward 100, so a percent left for far longer
        // than the cap is already at/near 100 anyway — capping just stops paying for cycles whose net
        // effect is nil. When the elapsed steps exceed the cap, the stamp advances by ONLY cap*Interval
        // (NOT to "now"), so the leftover whole-intervals are NOT dropped — the stamp still trails now, so the
        // next catch-up call (lazily before the next port_status/buy/sell, or the next login) applies the
        // next batch, and so on until fully caught up. The SUB-interval remainder is always preserved by the
        // appliedSteps*IntervalSec advance.
        public const int MaxCatchupSteps = 4320;

        private readonly LocalBackend backend;
        private readonly ICmsProvider cms;

        // The SHARED in-memory 시세 authority the catch-up mutates (the SAME DI singleton the economy
        // seam prices against + the 시세 loader fills). NEVER the Store. Write-through keeps it == DB.
        private readonly LocalTradePricePercentModel pricePercentModel;

        // The SHARED in-memory commerce authority feeding ComputeStability (the SAME DI singleton the
        // commerce loader fills). Single-player has no commerce growth yet (phase 6), so every port
        // reads the default level=1 — the recovery floor.
        private readonly LocalTownCommerceModel commerceModel;

        // The 시세 persistence — write-through for the moved percents (per dirty port) + the
        // last-advanced unix-seconds stamp.
        private readonly ILocalTradePricePercentDatabase pricePercentDb;

        // The mean-reversion RNG (production MeanReversionRng in DI; a scripted/seeded fake in tests). Shared across the
        // run's cycles, mirroring the go cycle's shared rng. The produced VALUES differ from go by
        // design — only the formula SHAPE is parity-tested. The event pass (RunTradeEventPass) draws
        // FROM THE SAME rng FIRST (occurrence/retention/type dice before any AdvanceTick draw), mirroring
        // the go cycle's shared-rng draw order.
        private readonly IMeanReversionRng rng;

        // The SHARED in-memory 교역 이벤트(phase 5) authority the catch-up's event pass MUTATES (the SAME DI
        // singleton the economy seam reads in ApplyImpact + ComputePortGoods surfaces + the event loader
        // fills). NEVER the Store. RunTradeEventPass rolls occurrence/retention into it; RunOneCycle then
        // forces an evented goods' 시세 into the event band.
        private readonly LocalTradeEventModel eventModel;

        // The 교역 이벤트 persistence — write-through for the event pass (per dirty port). Same redis-table
        // store the loader reads at game-load.
        private readonly ILocalTradeEventDatabase eventDb;

        // The commerce persistence — write-through for the PortLevel exp-decay pass (per decayed port's
        // level+exp) + the source of the decay catch-up's OWN "last advanced" stamp (separate from the
        // 시세 stamp). The decay pass mutates the shared commerceModel then persists each decayed port here.
        private readonly ILocalTownCommerceDatabase commerceDb;

        public LocalTradePricePercentCatchup(
            LocalBackend backend, ICmsProvider cms, LocalTradePricePercentModel pricePercentModel,
            LocalTownCommerceModel commerceModel, ILocalTradePricePercentDatabase pricePercentDb, IMeanReversionRng rng,
            LocalTradeEventModel eventModel, ILocalTradeEventDatabase eventDb,
            ILocalTownCommerceDatabase commerceDb)
        {
            this.backend = backend;
            this.cms = cms;
            this.pricePercentModel = pricePercentModel;
            this.commerceModel = commerceModel;
            this.pricePercentDb = pricePercentDb;
            this.rng = rng;
            this.eventModel = eventModel;
            this.eventDb = eventDb;
            this.commerceDb = commerceDb;
        }

        // Advances the mean reversion over the elapsed real time using the wall-clock NOW. The production entry
        // point (login loader + the lazy trade calls). Returns the number of cycles actually applied.
        public UniTask<int> RunCatchupAsync()
        {
            return RunCatchupAsync(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        }

        // Advances the mean reversion over (nowUnixSec - lastAdvanced). Split out so tests can drive a controlled
        // "now" to simulate elapsed time deterministically (the production overload passes wall-clock).
        //
        // IDEMPOTENT + FRESHNESS-GUARDED: a no-active-save or a stale/never-loaded 시세/commerce model
        // (a save switch before the trade loaders re-populated) is a no-op — the lazy trade-path calls
        // must never advance against the wrong save's models. A brand-new save (absent stamp)
        // initializes the stamp to now and does NOT retro-advance. Otherwise it applies
        // min(floor(elapsed/IntervalSec), MaxCatchupSteps) cycles, write-through's every moved port's
        // percents, advances the stamp by appliedSteps*IntervalSec (keeping the sub-interval remainder),
        // and refreshes the backup once for the whole run.
        public async UniTask<int> RunCatchupAsync(long nowUnixSec)
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return 0;
            }
            SaveId active = backend.ActiveSaveId.Value;
            // All three models must be loaded for the ACTIVE save (the catch-up reads commerce + mutates
            // 시세 AND mutates+persists the event model in RunTradeEventPass). A stale stamp would
            // otherwise advance the previous save's percents/events into this save — a save-switch with a
            // stale event model would corrupt the wrong save (the event pass writes the redis blob).
            if (pricePercentModel.LoadedForSaveId == null || pricePercentModel.LoadedForSaveId != active
                || commerceModel.LoadedForSaveId == null || commerceModel.LoadedForSaveId != active
                || eventModel.LoadedForSaveId == null || eventModel.LoadedForSaveId != active)
            {
                return 0;
            }

            // 상업 레벨(PortLevel) exp 시간 감소(phase 6) — an INDEPENDENT catch-up over its OWN stamp +
            // interval (8h), run on every catch-up (login + lazy before each trade op). It mutates ONLY
            // the commerce model, so it is sequenced BEFORE the 시세 mean-reversion block below (which
            // reads the commerce level for ComputeStability — the decayed level feeds this pass's recovery
            // speed, matching the go fire order where the decay cron and the mean-reversion cron are
            // independent). It does NOT affect the 시세 cycle count this method returns.
            await RunPortLevelExpDecayCatchupAsync(nowUnixSec);

            long? lastAdvanced = await pricePercentDb.GetTradePricePercentLastAdvancedAsync();
            if (lastAdvanced == null)
            {
                // Brand-new save's first login: anchor the stamp to now (no retro-advance on a fresh save).
                await pricePercentDb.SetTradePricePercentLastAdvancedAsync(nowUnixSec);
                return 0;
            }

            long elapsed = nowUnixSec - lastAdvanced.Value;
            if (elapsed < IntervalSec)
            {
                return 0; // not yet a whole interval since the last advance (a clock rollback lands here too)
            }

            long steps = elapsed / IntervalSec; // floor (both non-negative here)
            int applied = steps > MaxCatchupSteps ? MaxCatchupSteps : (int)steps;

            // Hoist the per-run invariants OUT of the per-cycle loop (L5): the sorted non-settlement
            // port list and the constant ccuFactor are identical for every one of the up-to-720 cycles,
            // so building/sorting the list inside RunOneCycle would re-allocate + re-sort it once per
            // cycle for no behavioral gain. Compute them once here and thread them into RunOneCycle —
            // same ports, same ascending order, same factor as before.
            List<CmsPortRow> ports = BuildSortedNonSettlementPorts();
            int ccuFactor = TradePricePercentMeanReversion.ComputeCcuFactor(
                LocalTradePricePercentCvar.CcuBase, LocalTradePricePercentCvar.CcuBase, LocalTradePricePercentCvar.CcuSlopeBp,
                LocalTradePricePercentCvar.CcuMinFactorBp, LocalTradePricePercentCvar.CcuMaxFactorBp);

            // 교역 이벤트(phase 5) occurrence/retention pass — run ONCE per catch-up pass (NOT per cycle),
            // BEFORE the mean-reversion cycles, mirroring the go fire order (RunTradeEventCycle first, then
            // the N RunMeanReversionCycle). The localbackend has no cron, so "once per fire" maps to "once
            // per catch-up pass" — a missed fire is not replayed (events are a live coin-flip, not an
            // accumulator), the same no-catch-up semantics as go. A brand-new save's first login runs 0
            // catch-up cycles (the inherited phase-2 first-fire divergence — it returns above at the absent
            // stamp before reaching here, so no event pass runs on a fresh save either; not a bug).
            await RunTradeEventPass(ports);

            // Run `applied` cycles, accumulating which ports moved so each dirty port is persisted ONCE
            // (not once per cycle). The 시세 model is mutated in place during the cycles (an evented goods
            // is forced into its event band by RunOneCycle).
            var dirtyPorts = new HashSet<int>();
            for (int i = 0; i < applied; i++)
            {
                RunOneCycle(ports, ccuFactor, dirtyPorts);
            }

            // Write-through every moved port's whole goods->percent blob (the economy already sees the
            // mutated model in RAM; this persists it).
            foreach (int portNo in dirtyPorts)
            {
                await pricePercentDb.SavePortPercentsAsync(portNo, pricePercentModel.SnapshotPort(portNo));
            }

            // Advance the stamp by the APPLIED whole-intervals only (keep the sub-interval remainder; any intervals
            // beyond the cap are DEFERRED, not dropped — the stamp still trails now, so the next catch-up
            // call applies them incrementally). NEVER set to now.
            long newLastAdvanced = lastAdvanced.Value + (long)applied * IntervalSec;
            await pricePercentDb.SetTradePricePercentLastAdvancedAsync(newLastAdvanced);

            // Refresh the write-driven .bak once for the whole run. Triggered on applied > 0 (guaranteed
            // here — the elapsed < IntervalSec early-return is already past), NOT on dirtyPorts.Count > 0:
            // the stamp write (SetTradePricePercentLastAdvancedAsync above) is its own committed DB write that happens
            // whenever applied > 0, even when no percent moved (e.g. every band already at the pivot). If
            // the backup were gated on dirtyPorts, that stamp advance would NOT be captured in the .bak,
            // so a restore would re-apply the same already-applied catch-up steps (LOCALBACKEND.md §6 —
            // refresh the backup after EVERY committed transaction, not only when a percent changed).
            if (backend.OpenedSteamId.HasValue)
            {
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);
            }

            return applied;
        }

        // SERVER-PARITY (INTENTIONAL DIVERGENCE): mirror of go/realmd/schedule/port_level_exp_decay_cycle.go#RunPortLevelExpDecayCycle
        // + port_level_exp_decay_job.go#runPortLevelExpDecayForServer — change both sides. The DECAY MATH
        // (exp -= ceil(exp × permille / 1000) → level recompute, settlement excluded) is mirrored; the
        // SCHEDULING diverges (go runs the cycle from a SEPARATE realmd cron on its own 8h cadence + a
        // per-server Redis stamp; the localbackend has no cron so it catches up here over wall-clock
        // elapsed against its OWN persisted stamp). go/realmd is outside the serverparity scan roots
        // (go/lobbyd + FS1/.../Backend/Local), so this is a prose anchor, not a checker edge (same as the
        // 시세 mean-reversion + event catch-up's realmd twins above).
        //
        // The 상업 레벨(PortLevel) exp DECAY catch-up: advance every non-settlement port's commerce exp by
        // the number of 8h cycles DUE since the last applied one (the decay stamp on the commerce DB),
        // capped. A brand-new save (absent stamp) anchors to now and runs 0. Otherwise it applies
        // min(floor(elapsed/IntervalSec), MaxCatchupSteps) cycles, each decaying every port's exp +
        // recomputing its level, write-through's each decayed port's commerce, advances the stamp by ONLY
        // the applied whole-intervals (sub-interval remainder kept; over-cap deferred — NEVER set to now),
        // and refreshes the backup once for the run. The active-save + model-freshness guards are the
        // caller's (RunCatchupAsync) — this runs AFTER they pass.
        private async UniTask RunPortLevelExpDecayCatchupAsync(long nowUnixSec)
        {
            int permille = LocalTownCvar.PortLevelExpDecay.Permille;

            long? lastAdvanced = await commerceDb.GetPortLevelExpDecayLastAdvancedAsync();
            if (lastAdvanced == null)
            {
                // Brand-new save's first login: anchor the stamp to now (no retro-decay on a fresh save).
                await commerceDb.SetPortLevelExpDecayLastAdvancedAsync(nowUnixSec);
                return;
            }

            long elapsed = nowUnixSec - lastAdvanced.Value;
            if (elapsed < LocalTownCvar.PortLevelExpDecay.IntervalSec)
            {
                return; // not yet a whole 8h interval since the last decay (a clock rollback lands here too).
            }

            long steps = elapsed / LocalTownCvar.PortLevelExpDecay.IntervalSec; // floor.
            int applied = steps > LocalTownCvar.PortLevelExpDecay.MaxCatchupSteps
                ? LocalTownCvar.PortLevelExpDecay.MaxCatchupSteps
                : (int)steps;

            // permille <= 0 is a no-op decay (every port unchanged) — but the stamp STILL advances (mirror
            // of the go job: a misconfigured/disabled decay must never corrupt commerce, yet the cron fire
            // is consumed). So skip the cycles, not the stamp advance below.
            List<CmsPortRow> ports = BuildSortedNonSettlementPorts();
            var dirtyPorts = new HashSet<int>();
            if (permille > 0)
            {
                for (int i = 0; i < applied; i++)
                {
                    RunOneDecayCycle(ports, permille, dirtyPorts);
                }
            }

            // Write-through every decayed port's commerce (level+exp together) ONCE (not once per cycle).
            foreach (int portNo in dirtyPorts)
            {
                TownCommerceRow snap = commerceModel.SnapshotPort(portNo);
                await commerceDb.SavePortCommerceAsync(portNo, snap.Level, snap.Exp);
            }

            // Advance the stamp by the APPLIED whole-intervals only (keep the sub-interval remainder; any
            // intervals beyond the cap are DEFERRED to the next catch-up, not dropped). NEVER set to now.
            long newLastAdvanced = lastAdvanced.Value
                + (long)applied * LocalTownCvar.PortLevelExpDecay.IntervalSec;
            await commerceDb.SetPortLevelExpDecayLastAdvancedAsync(newLastAdvanced);

            // Refresh the write-driven .bak once for the run — gated on applied > 0 (the stamp write above
            // is a committed DB write even when no port decayed, so the backup must capture it; same
            // reasoning as the 시세 catch-up's applied>0 gate, NOT dirtyPorts.Count).
            if (backend.OpenedSteamId.HasValue)
            {
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);
            }
        }

        // One PortLevel exp-decay cycle over every non-settlement port — the localbackend mirror of
        // schedule.RunPortLevelExpDecayCycle. Per port: exp' = max(0, exp − ceil(exp × permille / 1000));
        // level' = CommerceLevelForExp(exp'). A port already at exp 0 is skipped (the all-default state —
        // every port with no developed commerce). The level is recomputed and written TOGETHER with the
        // exp (SnapshotPort persists both), so a reader never sees a level/exp mismatch. permille is
        // guaranteed > 0 by the caller. Decayed ports are added to `dirty` so the caller persists them.
        private void RunOneDecayCycle(List<CmsPortRow> ports, int permille, HashSet<int> dirty)
        {
            foreach (CmsPortRow port in ports)
            {
                int exp = commerceModel.GetExp(port.No);
                if (exp <= 0)
                {
                    continue; // nothing to decay (also the all-default state — every unwritten port).
                }

                // dec = ceil(exp × permille / 1000), via long to avoid overflow + the add-(denom-1) ceil
                // trick. exp > 0 and permille > 0 ⇒ dec >= 1, so a non-zero exp always loses at least 1
                // (mirror of go's ceil-based decrease — decay never stalls just under a level).
                int dec = (int)(((long)exp * permille + 999) / 1000);
                int newExp = exp - dec;
                if (newExp < 0)
                {
                    newExp = 0;
                }
                int newLevel = LocalBackendTradeEconomy.CommerceLevelForExp(cms, newExp);
                commerceModel.SetCommerce(port.No, newLevel, newExp);
                dirty.Add(port.No);
            }
        }

        // The sorted non-settlement port list every cycle iterates — ascending portNo, settlement
        // (portNo 1) excluded, mirror of the go cycle's port fan-out. Built ONCE per catch-up run
        // (the CMS port set + order are invariant across the run's cycles) and threaded into
        // RunOneCycle, so the list is not re-allocated/re-sorted up to MaxCatchupSteps times.
        private List<CmsPortRow> BuildSortedNonSettlementPorts()
        {
            var ports = new List<CmsPortRow>();
            foreach (CmsPortRow port in cms.GetAllPortRows())
            {
                if (port != null && port.No >= 2)
                {
                    ports.Add(port);
                }
            }
            ports.Sort((a, b) => a.No.CompareTo(b.No));
            return ports;
        }

        // SERVER-PARITY (INTENTIONAL DIVERGENCE): mirror of go/realmd/schedule/trade_event_cycle.go#RunTradeEventCycle —
        // change both sides. The LOGIC (occurrence/retention/type dice + the iterated port/goods set) is
        // mirrored; the SCHEDULING diverges (go runs this ONCE per realmd cron fire; the localbackend has
        // no cron so it runs it ONCE per wall-clock catch-up pass — NOT per cycle). go/realmd is outside
        // the serverparity scan roots (go/lobbyd + FS1/.../Backend/Local), so this is a prose anchor, not a
        // checker edge (same as the mean-reversion catch-up's realmd twin).
        //
        // One 교역 이벤트 occurrence/retention pass over the whole server's non-settlement ports — per port,
        // per tradable + valid-band goods:
        //   - if an event is already active: roll the RETENTION dice (rng.UpTo(9999) < RetainProbBp keep,
        //     else delete) and continue REGARDLESS (one event per key, never re-roll occurrence on it);
        //   - else: roll the OCCURRENCE dice (rng.UpTo(9999) < OccurProbBp); on a hit pick a type 1/4
        //     uniform (Soar/Slump/Shortage/Glut = Soar + rng.UpTo(3)) and store it.
        // Mutates ONLY the event model (the 시세 is moved by the mean-reversion cycles that follow, which
        // force an evented goods into its band). Each port whose events changed is persisted ONCE (its
        // whole goods->eventType blob). The rng is SHARED with the cycles and consumed HERE FIRST (event
        // dice before any AdvanceTick draw), mirroring the go cycle's draw order.
        private async UniTask RunTradeEventPass(List<CmsPortRow> ports)
        {
            int occurProbBp = LocalTradePricePercentCvar.Schedule.TradeEvent.OccurProbBp;
            int retainProbBp = LocalTradePricePercentCvar.Schedule.TradeEvent.RetainProbBp;

            var dirtyEventPorts = new HashSet<int>();
            foreach (CmsPortRow port in ports)
            {
                bool portDirty = false;
                foreach (CmsGoodsRow goods in cms.GetAllGoodsRows())
                {
                    if (goods == null || !goods.IsTradable)
                    {
                        continue;
                    }
                    // Same valid-band guard as the mean-reversion cycle, so the two passes iterate the
                    // identical goods set (a goods whose 시세 can't move shouldn't receive an event).
                    if (goods.LowerLimitPricePercent <= 0
                        || goods.UpperLimitPricePercent < goods.LowerLimitPricePercent)
                    {
                        continue;
                    }

                    if (eventModel.GetEvent(port.No, goods.No) != ETradeEventType.None)
                    {
                        // Already evented → retention dice ONLY; keep on success, delete on failure, and
                        // continue REGARDLESS of the outcome.
                        if (rng.UpTo(9999) >= retainProbBp)
                        {
                            eventModel.DeleteEvent(port.No, goods.No);
                            portDirty = true;
                        }
                        continue;
                    }

                    // No event → occurrence dice; on a hit pick a type 1/4 uniform and store it.
                    if (rng.UpTo(9999) < occurProbBp)
                    {
                        var eventType = (ETradeEventType)((int)ETradeEventType.Soar + rng.UpTo(3)); // [Soar..Glut]
                        eventModel.SetEvent(port.No, goods.No, eventType);
                        portDirty = true;
                    }
                }
                if (portDirty)
                {
                    dirtyEventPorts.Add(port.No);
                }
            }

            // Write-through every changed port's whole goods->eventType blob (the economy already sees the
            // mutated model in RAM; this persists it). The percent + stamp persists ride the caller's run.
            foreach (int portNo in dirtyEventPorts)
            {
                await eventDb.SavePortEventsAsync(portNo, eventModel.SnapshotPort(portNo));
            }
        }

        // Maps an active event type to its cvar 시세 band [lower, upper] — the range the override re-rolls
        // into while the event is active. Returns false for None / an unknown type / an unset (≤0 or
        // inverted) band (the caller then leaves the goods on the normal recovery path). Mirror of go
        // genv.EventBand; the type→band switch lives ONLY here.
        private static bool TryEventBand(ETradeEventType eventType, out int lower, out int upper)
        {
            switch (eventType)
            {
                case ETradeEventType.Soar:
                    lower = LocalTradePricePercentCvar.Schedule.TradeEvent.Soar.Lower;
                    upper = LocalTradePricePercentCvar.Schedule.TradeEvent.Soar.Upper;
                    break;
                case ETradeEventType.Slump:
                    lower = LocalTradePricePercentCvar.Schedule.TradeEvent.Slump.Lower;
                    upper = LocalTradePricePercentCvar.Schedule.TradeEvent.Slump.Upper;
                    break;
                case ETradeEventType.Shortage:
                    lower = LocalTradePricePercentCvar.Schedule.TradeEvent.Shortage.Lower;
                    upper = LocalTradePricePercentCvar.Schedule.TradeEvent.Shortage.Upper;
                    break;
                case ETradeEventType.Glut:
                    lower = LocalTradePricePercentCvar.Schedule.TradeEvent.Glut.Lower;
                    upper = LocalTradePricePercentCvar.Schedule.TradeEvent.Glut.Upper;
                    break;
                default:
                    lower = 0;
                    upper = 0;
                    return false;
            }
            if (lower <= 0 || upper < lower)
            {
                lower = 0;
                upper = 0;
                return false; // misconfigured band — leave the goods on normal mean reversion
            }
            return true;
        }

        // One mean-reversion cycle over the whole server's ports — the localbackend mirror of
        // schedule.RunMeanReversionCycle. The sorted non-settlement port list and the constant ccuFactor
        // (single-player CCU == CcuBase ⇒ 10000) are computed once per run and passed in; per port
        // stability/pBonus/asym come from the commerce level + Port.TradePower; per goods the band
        // guard skips an unset/inverted band. Moved ports are added to `dirty` so the caller persists
        // them. The RNG is shared across cycles (independent draws).
        private void RunOneCycle(List<CmsPortRow> ports, int ccuFactor, HashSet<int> dirty)
        {
            foreach (CmsPortRow port in ports)
            {
                int commerceLevel = commerceModel.GetLevel(port.No);
                int stability = TradePricePercentMeanReversion.ComputeStability(
                    commerceLevel, port.TradePower,
                    LocalTradePricePercentCvar.CommerceWeight, LocalTradePricePercentCvar.TradePowerWeight,
                    LocalTradePricePercentCvar.SynLinWeight, LocalTradePricePercentCvar.SynSynWeight);
                int pBonus = TradePricePercentMeanReversion.ComputePBonus(
                    stability, LocalTradePricePercentCvar.Schedule.MeanReversion.ProbPortBonus, ccuFactor);
                int asym = TradePricePercentMeanReversion.ComputeAsym(
                    stability, LocalTradePricePercentCvar.Schedule.MeanReversion.ProbStepAsym, ccuFactor, LocalTradePricePercentCvar.Schedule.MeanReversion.ProbAsymCapBp);

                // Load this port's active events ONCE per cycle (an in-memory snapshot; the event pass
                // mutated the model before this cycle and nothing changes it during the cycle). An
                // evented goods takes the event-band override below instead of the normal recovery.
                IReadOnlyDictionary<int, ETradeEventType> portEvents = eventModel.GetPortEvents(port.No);

                foreach (CmsGoodsRow goods in cms.GetAllGoodsRows())
                {
                    if (goods == null || !goods.IsTradable)
                    {
                        continue;
                    }
                    int lower = goods.LowerLimitPricePercent;
                    int upper = goods.UpperLimitPricePercent;
                    // Misconfigured-band guard: a goods whose CMS band is unset/inverted would
                    // otherwise be clamped to a nonsense value — skip it rather than corrupt it
                    // (mirror of the go cycle's lower<=0 || upper<lower guard).
                    if (lower <= 0 || upper < lower)
                    {
                        continue;
                    }
                    // Read/write the RAW double percent so fractional moves accumulate across cycles
                    // (GetPercentRaw, not GetPercent which rounds for the wire). Mirror of the go cycle.
                    double cur = pricePercentModel.GetPercentRaw(port.No, goods.No);

                    // 교역 이벤트(phase 5) override: an active event forces the 시세 into its cvar band, a fresh
                    // random value in [eLo, eHi] re-rolled each tick (so the price drifts within the event
                    // band while the event is active). EventBand returns false for a misconfigured event
                    // band → fall through to the normal recovery below.
                    if (portEvents.TryGetValue(goods.No, out ETradeEventType evt)
                        && TryEventBand(evt, out int eLo, out int eHi))
                    {
                        // SERVER-PARITY (INTENTIONAL DIVERGENCE): single writer, absolute set. The go cycle
                        // submits the target as an additive DELTA into its atomic batch (Option A — a
                        // concurrent lobbyd impact writer); the localbackend has a SINGLE writer under the
                        // trade lock, so it sets the ABSOLUTE value directly. Same band, same re-roll.
                        // UpTo(n) is inclusive [0,n], so eLo + UpTo(eHi-eLo) already lands in [eLo, eHi] — no
                        // clamp needed (matches the go cycle's unclamped `eLo + rng.UpTo(eHi-eLo)`).
                        double randInBand = eLo + rng.UpTo(eHi - eLo);
                        if (randInBand != cur)
                        {
                            pricePercentModel.SetPercent(port.No, goods.No, randInBand);
                            dirty.Add(port.No);
                        }
                        continue; // evented goods never takes the normal recovery path
                    }

                    double next = TradePricePercentMeanReversion.AdvanceTick(
                        cur, lower, upper, pBonus, asym,
                        LocalTradePricePercentCvar.Schedule.MeanReversion.StepSize, LocalTradePricePercentCvar.Schedule.MeanReversion.ProbBase,
                        LocalTradePricePercentCvar.Schedule.MeanReversion.ProbDistDiv, LocalTradePricePercentCvar.Schedule.MeanReversion.ProbPCap, rng);
                    if (next != cur)
                    {
                        pricePercentModel.SetPercent(port.No, goods.No, next);
                        dirty.Add(port.No);
                    }
                }
            }
        }
    }
}
#endif
