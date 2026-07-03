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

// PortLevel commerce-exp DECAY — the phase-6 time-decay realmd cron job. It is a SEPARATE job from
// the 10-minute mean-reversion job (RegisterTradePricePercentJob): decay runs on its OWN cron
// (cvar town.portLevelExpDecay.cron, default "0 0,8,16 * * *" = every 8h, mirroring
// UWO's townInvestment development decay cadence) with its OWN per-server "last advanced" stamp.
// Splitting it out (rather than gating it inside the 10-min fire) keeps the two cadences and their
// catch-up math fully independent.
//
// Each fire decays every non-settlement port's commerce exp by one cycle (or N when realmd was down
// for N fires — the SAME downtime catch-up as mean reversion, via the shared catchupCycles helper).
// The decayed exp lowers the port's commerce level, which lowers its phase-2 시세 recovery speed.
//
// SERVER-PARITY (INTENTIONAL DIVERGENCE): the localbackend twin runs the SAME decay
// (exp − ceil(exp×permille/1000) → level recompute) but advances it by WALL-CLOCK catch-up at
// login/lazily instead of a cron + Redis stamp — single-player has no realmd. See
// LocalTradePricePercentCatchup's decay pass.

// maxDecayCatchupCycles caps how many decay cycles ONE fire may run after realmd downtime. The
// decay cron is 8h, so 90 == 30 days — the SAME 30-day budget as the 10-min mean-reversion job's
// maxCatchupCycles (4320 = 30d@10min), and the EXACT mirror of the localbackend's
// LocalTownCvar.PortLevelExpDecay.MaxCatchupSteps (90). A DEDICATED const (not the shared
// maxCatchupCycles) is required: reusing 4320 here would be ≈1440 days at 8h — an unintended
// go↔localbackend asymmetry + a huge per-fire burst after an absurd outage. Cycles beyond the cap
// are deferred (the stamp advances only by the applied count), so decay still fully catches up.
const maxDecayCatchupCycles = 90

// RegisterPortLevelExpDecayJob registers the phase-6 commerce-exp decay job on the scheduler.
// Cadence is the cvar town.portLevelExpDecay.cron; PerServer scope fans the handler
// out once per server. Call AFTER cvar.Load and after the server-list provider starts (same
// ordering as RegisterTradePricePercentJob).
func RegisterPortLevelExpDecayJob(sch *FScheduler) error {
	// The cron spec is read ONCE here at registration (like the mean-reversion job), so changing
	// portLevelExpDecay.cron requires a realmd RESTART. The permille DOES hot-reload —
	// runPortLevelExpDecayForServer reads it fresh on every fire.
	spec := cvar.Var().Town.PortLevelExpDecay.Cron

	// Parse the SAME spec into a schedule so the handler can count fires MISSED during downtime
	// (catch-up). The decay cron must be EVENLY spaced (8h) so the localbackend's fixed-interval
	// wall-clock catch-up produces the same number of cycles — an uneven cron would diverge.
	sched, err := cron.ParseStandard(spec)
	if err != nil {
		return fmt.Errorf("port_level_exp_decay cron %q: %w", spec, err)
	}

	return sch.RegisterPerServer("port_level_exp_decay", spec, func(srv *wdb.FServer) error {
		return runPortLevelExpDecayForServer(srv, sched, time.Now())
	})
}

// runPortLevelExpDecayForServer is the per-server decay handler. It advances the server's commerce
// exp by the number of decay cycles DUE since the last applied one (the per-server stamp
// genv.TownWorldStore.Get/SetTownExpDecayLastAdvanced): exactly one in steady state, or N when
// realmd was down for N fires (capped by maxDecayCatchupCycles = 90 = 30d@8h). A 0 stamp (first run /
// fresh Redis) anchors to now and runs ONE cycle. The permille is read fresh from cvar each fire
// (hot-reload). The stamp is written AFTER the cycles so a crash mid-catch-up re-runs the un-stamped
// cycles next fire (decay toward 0 is self-limiting, so over-application is harmless).
func runPortLevelExpDecayForServer(srv *wdb.FServer, sched cron.Schedule, now time.Time) error {
	ctx := context.Background()
	serverId := srv.ServerId
	permille := int32(cvar.Var().Town.PortLevelExpDecay.Permille)

	last := genv.TownWorldStore.GetTownExpDecayLastAdvanced(ctx, serverId)
	cycles, newStamp := catchupCycles(sched, last, now, maxDecayCatchupCycles)
	if cycles <= 0 {
		// Nothing due — only an off-schedule fire inside the current cadence slot (a scheduled
		// fire always yields >=1, and a future stamp re-anchors inside catchupCycles).
		return nil
	}

	var firstErr error
	totalDecayed := 0
	for i := 0; i < cycles; i++ {
		decayed, err := RunPortLevelExpDecayCycle(ctx, serverId, permille)
		totalDecayed += decayed
		if err != nil && firstErr == nil {
			firstErr = err
		}
	}

	// Advance the stamp by ONLY the applied cycles (sub-cadence remainder kept; cycles beyond the
	// cap deferred to the next fire — never dropped). Written after the cycles run.
	if err := genv.TownWorldStore.SetTownExpDecayLastAdvanced(ctx, serverId, newStamp); err != nil && firstErr == nil {
		firstErr = err
	}

	zapper.Info("PortLevel exp decay cycle",
		"ServerId", serverId, "Permille", permille, "Cycles", cycles,
		"Decayed", totalDecayed, "LastAdvanced", last, "NewStamp", newStamp)
	return firstErr
}
