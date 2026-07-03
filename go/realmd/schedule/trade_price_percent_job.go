package schedule

import (
	"context"
	"fmt"
	"time"

	"fs1/common/zapper"
	"fs1/cvar"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"

	"github.com/robfig/cron/v3"
)

// Trade 시세 mean reversion — FS1's FIRST scheduled cron job (the schedule framework had
// zero jobs before this). Each fire advances every server's per-(port,goods) 시세 toward 100,
// recovering faster for ports with higher commerce level × Port.TradePower × server CCU (the
// mean-reversion math + per-server fan-out core live in RunMeanReversionCycle; this file is the
// realmd registration + per-fire wiring).
//
// DOWNTIME CATCH-UP: a per-server "last advanced" stamp in Redis
// (genv.TradeWorldStore.Get/SetTradePricePercentLastAdvanced) lets ONE fire run the cycles MISSED
// while realmd was down — robfig/cron never replays missed fires on its own, so without the stamp
// an outage would silently skip that much reversion. A normal fire runs exactly one cycle; the
// first fire (or a fresh Redis) anchors the stamp and runs one. The count is capped
// (maxCatchupCycles) so a long outage cannot make one fire run unboundedly.
//
// SERVER-PARITY (INTENTIONAL DIVERGENCE): the localbackend twin runs the SAME mean reversion (the
// genv-driven formula mirrored in C#) and ALSO catches up missed time, but by WALL-CLOCK at
// login/lazily instead of a cron with a Redis stamp — single-player has no realmd. See
// LocalTradePricePercentCatchup.

// maxCatchupCycles caps how many mean-reversion cycles ONE fire may run when catching up after
// realmd downtime. The percent mean-reverts toward 100, so cycles beyond a long outage are
// near-no-ops; capping bounds the per-fire cost (each cycle iterates every port×goods of the
// server). 4320 == 30 days at the 10-minute default cadence. Cycles beyond the cap are NOT
// dropped — the stamp advances only by the applied count, so the next fire continues the
// catch-up. (Mirrors the localbackend LocalTradePricePercentCatchup.MaxCatchupSteps intent.)
const maxCatchupCycles = 4320

// RegisterTradePricePercentJob registers the recompute job on the scheduler. Cadence is the cvar
// tradePricePercent.schedule.cron (default "*/10 * * * *"); PerServer scope fans the handler out
// once per server (one realmd owns all servers). Call AFTER cvar.Load (it reads the cron spec
// from the cvar) and after the server-list provider starts.
func RegisterTradePricePercentJob(sch *FScheduler) error {
	// The cron spec is read ONCE here at registration, so changing tradePricePercent.schedule.cron
	// in the cvar file requires a realmd RESTART to take effect (re-registering a cron mid-run is
	// out of scope). The OTHER tradePricePercent fields DO hot-reload — runTradePricePercentForServer
	// reads cvar.Var().TradePricePercent fresh on every fire.
	spec := cvar.Var().TradePricePercent.Schedule.Cron

	// Parse the SAME spec into a schedule so the handler can count how many fires were MISSED while
	// realmd was down (downtime catch-up). cron.ParseStandard uses the same standard parser (incl.
	// @every / descriptors) the scheduler's AddFunc uses, so the counted cadence matches the real one.
	sched, err := cron.ParseStandard(spec)
	if err != nil {
		return fmt.Errorf("trade_price_percent cron %q: %w", spec, err)
	}

	return sch.RegisterPerServer("trade_price_percent_recompute", spec, func(srv *wdb.FServer) error {
		return runTradePricePercentForServer(srv, sched, time.Now())
	})
}

// runTradePricePercentForServer is the per-server handler. It advances the server's 시세 by the
// number of mean-reversion cycles DUE since the last applied one (the per-server Redis stamp,
// genv.TradeWorldStore.Get/SetTradePricePercentLastAdvanced): exactly one in steady state, or N when
// realmd was down for N fires (capped at maxCatchupCycles). A 0 stamp (first run, or a fresh
// Redis) anchors to now and runs ONE cycle.
//
// CCU = the server's persisted population (servers.population, refreshed by the server-list
// provider) — realmd is a separate process from lobbyd, so it CANNOT read lobbyd's in-memory
// social.GetCcu; the persisted population is the cross-process CCU source. ONE RNG is seeded per
// fire from wall-clock and shared across all the fire's cycles (independent draws per cycle,
// mirroring RunMeanReversionCycle's shared rng). The stamp is written AFTER the cycles run, so a
// crash mid-catch-up re-runs the un-stamped cycles next fire. Per-port write errors are isolated
// inside RunMeanReversionCycle; a returned error is logged by the scheduler's Recover/skip chain.
func runTradePricePercentForServer(srv *wdb.FServer, sched cron.Schedule, now time.Time) error {
	ctx := context.Background()
	cv := cvar.Var().TradePricePercent
	serverId := srv.ServerId

	last := genv.TradeWorldStore.GetTradePricePercentLastAdvanced(ctx, serverId)
	cycles, newStamp := catchupCycles(sched, last, now, maxCatchupCycles)
	if cycles <= 0 {
		// Nothing due — only an off-schedule fire inside the current cadence slot (a scheduled
		// fire always yields >=1, and a future stamp re-anchors inside catchupCycles).
		return nil
	}

	seed := now.UnixNano() ^ (int64(serverId) << 32)
	rng := NewRng(seed)

	var firstErr error

	// 교역 이벤트(phase 5): run the occurrence/retention pass EXACTLY ONCE per fire (NO catch-up —
	// events are a live coin-flip, not an accumulator), BEFORE the N mean-reversion cycles, sharing
	// the per-fire rng (event dice drawn first). Its returned snapshot is threaded into every
	// mean-reversion cycle so the event set is read ONCE per fire, not re-read per cycle (S2).
	// NOTE (S6): localbackend's first login on a brand-new save anchors its stamp and runs 0 catch-up
	// cycles, while go's first fire runs event ×1 + meanRev ×1 — the inherited phase-2 first-fire
	// divergence, not a bug.
	portEvents, evtErr := RunTradeEventCycle(ctx, serverId, cv, rng)
	if evtErr != nil {
		firstErr = evtErr
	}

	totalMoved := 0
	for i := 0; i < cycles; i++ {
		moved, err := RunMeanReversionCycle(ctx, serverId, int32(srv.Population), cv, rng, portEvents)
		totalMoved += moved
		if err != nil && firstErr == nil {
			firstErr = err
		}
	}

	// Advance the stamp by ONLY the applied cycles (the sub-cadence remainder is kept, and any
	// cycles beyond the cap are deferred to the next fire — never dropped). Written after the cycles.
	if err := genv.TradeWorldStore.SetTradePricePercentLastAdvanced(ctx, serverId, newStamp); err != nil && firstErr == nil {
		firstErr = err
	}

	zapper.Info("Trade 시세 recompute cycle",
		"ServerId", serverId, "Ccu", srv.Population, "Cycles", cycles,
		"Moved", totalMoved, "Seed", seed, "LastAdvanced", last, "NewStamp", newStamp)
	return firstErr
}

// catchupCycles returns how many cycles this fire should run and the new last-advanced stamp
// (unix seconds). last<=0 is the first run: anchor to now and run exactly ONE cycle (every
// scheduled fire advances once). A stamp in the FUTURE (last > now — a backward wall-clock
// step: NTP correction, VM migration, a hand-edited value) RE-ANCHORS the same way. Without
// the re-anchor, every fire would count 0 due cycles and the caller returns WITHOUT rewriting
// the stamp — freezing this server's job until real time catches up to the stale stamp, with
// no self-recovery; one re-anchored cycle now is harmless (the math mean-reverts) while a
// silent multi-hour freeze is not.
//
// SERVER-PARITY (INTENTIONAL DIVERGENCE): the localbackend wall-clock catch-up
// (LocalTradePricePercentCatchup) deliberately does NOT re-anchor on a future stamp — there
// the clock is the PLAYER's (untrusted): no-advance-on-rollback is its documented casual-
// cheat defense, and re-anchoring would move the stamp backward, granting free extra cycles
// when the clock returns. Here the clock is the server's (trusted), so the freeze is an ops
// hazard, not a cheat defense.
//
// Otherwise it counts the scheduled fires in (last, now] — 1
// in steady state, N after realmd downtime — capped at maxCycles, and newStamp is the time of
// the last counted fire (so a capped run defers the rest to the next fire). maxCycles is the
// CALLER's cap (it MUST match the caller's cadence/30-day budget): the 10-min mean reversion
// passes maxCatchupCycles (4320 = 30d@10min); the 8h PortLevel decay passes
// maxDecayCatchupCycles (90 = 30d@8h). A shared const would mis-size whichever cadence it was
// not tuned for.
func catchupCycles(sched cron.Schedule, last int64, now time.Time, maxCycles int) (cycles int, newStamp int64) {
	if last <= 0 || last > now.Unix() {
		return 1, now.Unix()
	}
	t := time.Unix(last, 0)
	newStamp = last
	for cycles < maxCycles {
		t = sched.Next(t)
		if t.After(now) {
			break
		}
		cycles++
		newStamp = t.Unix()
	}
	return cycles, newStamp
}
