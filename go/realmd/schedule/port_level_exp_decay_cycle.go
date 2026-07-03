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
// Per port: exp' = max(0, exp − ceil(exp × permille / 1000)); level' recomputed from the
// PortLevel cuts — applied as ONE atomic step per port via genv.TownWorldStore.
// DecayCommercePermille, which also writes level+exp together so a reader never sees a
// level that disagrees with the stored exp. A port already at exp 0 is skipped without
// materializing its hash (nothing to decay). exp > 0 always loses at least 1 (the ceil —
// mirrors UWO's ceil-based development decrease; decay never stalls just under a level).
// permille <= 0 is a no-op (every port unchanged) — a misconfigured/disabled decay must
// never corrupt the commerce state.
//
// FAN-OUT: the SAME non-settlement port set + ascending order as RunMeanReversionCycle
// (buildSortedNonSettlementPorts) — settlement port 1 has no commerce 시세 economy. Returns the
// number of ports actually decayed (for the cycle log). Per-port write errors are isolated: the
// first is recorded and returned, but the loop continues so one bad port cannot starve the rest.
//
// CONCURRENCY: the commerce hash is shared across uncoordinated writers — this decay job
// plus per-request invest calls from many users (the per-session mutex serializes only one
// user). Each mutation is therefore a single atomic Lua step (the decay amount depends on
// the LIVE exp, so it must be computed inside that step); a read-compute-write here would
// silently lose a concurrent invest's paid-for exp gain.
func RunPortLevelExpDecayCycle(ctx context.Context, serverId cms.FServerId, permille int32) (decayed int, err error) {
	if permille <= 0 {
		return 0, nil // decay disabled/misconfigured — leave every port untouched
	}

	var firstErr error
	for _, port := range buildSortedNonSettlementPorts() {
		_, ok, e := genv.TownWorldStore.DecayCommercePermille(ctx, serverId, port.No, permille)
		if e != nil {
			if firstErr == nil {
				firstErr = e
			}
			continue
		}
		if ok {
			decayed++
		}
	}
	return decayed, firstErr
}
