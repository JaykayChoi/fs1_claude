package schedule

import (
	"context"

	"fs1/cms"
	"fs1/lobbyd/genv"
)

// RunPortLevelExpDecayCycle applies ONE commerce-exp decay cycle to every one of a server's
// non-settlement ports and writes the decayed (level, exp) back. It is the shared core of the
// phase-6 PortLevel exp-decay realmd cron job (the handler is a thin wrapper supplying serverId +
// the cvar permille + the catch-up cycle count). It is the time-DECAY counterpart of the invest
// action's exp GAIN (genv.TownWorldStore.Invest): invest raises a port's commerce exp, this pulls it
// back down over time, so a port that stops being invested in slowly loses commerce level — which
// in turn lowers its phase-2 시세 recovery speed (ComputeStability reads the commerce level).
//
// Per port: exp' = max(0, exp − ceil(exp × permille / 1000)); level' = CommerceLevelForExp(exp').
// A port already at exp 0 is skipped (nothing to decay). The level is recomputed and written
// TOGETHER with the exp via SetCommerce, so a reader never sees a level that disagrees with the
// stored exp. permille <= 0 is a no-op (every port unchanged) — a misconfigured/disabled decay
// must never corrupt the commerce state.
//
// FAN-OUT: the SAME non-settlement port set + ascending order as RunMeanReversionCycle
// (buildSortedNonSettlementPorts) — settlement port 1 has no commerce 시세 economy. Returns the
// number of ports actually decayed (for the cycle log). Per-port write errors are isolated: the
// first is recorded and returned, but the loop continues so one bad port cannot starve the rest.
//
// CONCURRENCY: unlike the 시세 hash (which has the concurrent cron + lobbyd impact writers and so
// needs atomic Lua deltas), the commerce hash has only this decay job + the per-request invest
// writer. Invest is a per-(user-driven) action and decay is the realmd job; they both
// read-modify-write the commerce hash non-atomically. A lost update here is benign and rare (a
// decay tick coinciding with an invest on the SAME port within the read-write window just drops one
// tick's worth of one of them); the commerce values are slow-moving balance state, not gold, so the
// 시세-hash atomic machinery is intentionally NOT used here.
func RunPortLevelExpDecayCycle(ctx context.Context, serverId cms.FServerId, permille int32) (decayed int, err error) {
	if permille <= 0 {
		return 0, nil // decay disabled/misconfigured — leave every port untouched
	}

	var firstErr error
	for _, port := range buildSortedNonSettlementPorts() {
		c := genv.TownWorldStore.GetCommerce(ctx, serverId, port.No)
		if c.Exp <= 0 {
			continue // nothing to decay (also the all-default state — every unwritten port)
		}

		// dec = ceil(exp × permille / 1000), via int64 to avoid overflow and the add-(denom-1)
		// ceil trick. exp > 0 and permille > 0 ⇒ dec >= 1, so a non-zero exp always loses at least
		// 1 (mirrors UWO's ceil-based development decrease — decay never stalls just under a level).
		dec := int32((int64(c.Exp)*int64(permille) + 999) / 1000)
		newExp := c.Exp - dec
		if newExp < 0 {
			newExp = 0
		}
		newLevel := genv.CommerceLevelForExp(newExp)

		if e := genv.TownWorldStore.SetCommerce(ctx, serverId, port.No, newLevel, newExp); e != nil {
			if firstErr == nil {
				firstErr = e
			}
			continue
		}
		decayed++
	}
	return decayed, firstErr
}
