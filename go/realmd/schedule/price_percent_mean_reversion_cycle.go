package schedule

import (
	"context"
	"slices"
	"strconv"

	"fs1/cms"
	"fs1/common/wredis"
	"fs1/cvar"
	"fs1/lobbyd/genv"
)

// RunMeanReversionCycle advances ONE server's 시세 by one mean-reversion cycle and
// writes the moved percents back to Redis. It is the shared core of the realmd hourly
// cron job (the realmd handler is a thin wrapper that supplies serverId, the live CCU
// from servers.population, the cvar tuning, and a seeded RNG). The 시세 store seam
// (genv.TradeWorldStore) stays in genv so it can be read per-request by lobbyd; this cycle
// drives that seam from realmd and the localbackend twin mirrors the SAME port/goods
// iteration.
//
// FAN-OUT (decided): ports are iterated SEQUENTIALLY in ascending portNo, starting at
// portNo 2 — portNo 1 is the settlement port (no market 시세). One port completes
// (read every goods → advance → ONE atomic delta batch) before the next; never parallel.
//
// CONCURRENCY: lobbyd's phase-4 trade impact is a SECOND concurrent writer of the same hash,
// so this cron writes per-goods DELTAS (next − cur) applied additively + atomically
// (AccumulatePortPercents → one Lua step per port) rather than absolute values. The read of
// cur is still outside the atomic block (so AdvanceTick / the seeded RNG stay in Go, not
// duplicated into Lua), but applying a DELTA means a concurrent impact write that lands between
// the read and the apply is composed with, never clobbered — no lost updates either direction.
//
// Per server the ccuFactor is constant (CCU is per-server), so it is computed once;
// stability/pBonus/asym are per-port (they depend on commerce level + TradePower).
// The RNG is shared across the cycle's ports (independent draws). Returns the number of
// (port,goods) DELTAS submitted this cycle (for the cycle log) — i.e. goods whose AdvanceTick
// produced a non-zero move; the atomic apply may net-clamp a few at a band edge.
//
// EVENT OVERRIDE (phase 5): portEvents is the per-fire event snapshot (portNo → goodsNo →
// eventType) produced ONCE by RunTradeEventCycle before this fire's N catch-up cycles (so it is
// NOT re-read per cycle — S2 hoist). For a (port, goods) with an active event, the normal
// AdvanceTick recovery is REPLACED by a fresh random value in the event's cvar band
// [eLo, eHi] (re-rolled every tick), and the atomic delta-clamp uses the EVENT band. nil/absent
// ⇒ no event for that goods (normal path). See the evented branch's comment for the Option-A
// composition choice. RNG draw-order (S4): the evented branch draws ONE rng.UpTo(eHi-eLo) and
// SKIPS AdvanceTick (which draws Sign/Pct + UpTo), so per-goods draw count is event-dependent.
func RunMeanReversionCycle(ctx context.Context, serverId cms.FServerId, ccu int32, cv cvar.FTradePricePercentCvar, rng IRng, portEvents map[cms.FPortNo]map[cms.FGoodsNo]cms.ETradeEventType) (moved int, err error) {
	ccuFactor := ComputeCcuFactor(ccu, int32(cv.CcuBase), int32(cv.CcuSlopeBp), int32(cv.CcuMinFactorBp), int32(cv.CcuMaxFactorBp))

	var firstErr error
	for _, port := range buildSortedNonSettlementPorts() {
		commerce := genv.TownWorldStore.GetCommerce(ctx, serverId, port.No)
		stability := ComputeStability(commerce.Level, port.TradePower,
			int32(cv.CommerceWeight), int32(cv.TradePowerWeight), int32(cv.SynLinWeight), int32(cv.SynSynWeight))
		pBonus := ComputePBonus(stability, int32(cv.Schedule.MeanReversion.ProbPortBonus), ccuFactor)
		asym := ComputeAsym(stability, int32(cv.Schedule.MeanReversion.ProbStepAsym), ccuFactor, int32(cv.Schedule.MeanReversion.ProbAsymCapBp))

		events := portEvents[port.No] // nil-safe: a nil map lookup below yields ok=false

		items := make([]wredis.FAccumClampItem, 0, len(cms.GoodsArr))
		for _, goods := range cms.GoodsArr {
			if !goods.IsTradable {
				continue
			}
			// Read the RAW float percent so fractional moves accumulate across cycles
			// (GetPercentRaw, not GetPercent which rounds for the wire). The read is OUTSIDE
			// the atomic apply (AdvanceTick + the seeded RNG stay in Go — not duplicated into
			// Lua); applying next−cur as an additive DELTA keeps it concurrency-safe (see the
			// CONCURRENCY note on this func).
			cur := genv.TradeWorldStore.GetPercentRaw(ctx, serverId, port.No, goods.No)

			// EVENT OVERRIDE branch: an active event forces the 시세 into its band, re-rolled
			// each tick. Option A (consensus ADR): submit the absolute target as an additive
			// DELTA (next−cur) into the SAME atomic batch, clamped to the EVENT band — no new
			// Lua primitive, composes with a concurrent lobbyd impact write (the residual is
			// re-clamped into the event band next tick anyway). The localbackend twin sets the
			// absolute value directly (single writer). EventBand returns ok=false for a
			// misconfigured event band → fall through to the normal recovery path below.
			if evt, has := events[goods.No]; has {
				if eLo, eHi, ok := genv.EventBand(cv.Schedule.TradeEvent, evt); ok {
					next := float64(eLo) + float64(rng.UpTo(eHi-eLo))
					if next != cur {
						items = append(items, wredis.FAccumClampItem{
							Field: strconv.Itoa(int(goods.No)),
							Delta: next - cur,
							Lo:    float64(eLo),
							Hi:    float64(eHi),
						})
					}
					continue // evented goods never takes the normal recovery path
				}
			}

			lower := goods.LowerLimitPricePercent
			upper := goods.UpperLimitPricePercent
			// Misconfigured band guard: a goods whose CMS band is unset/inverted would
			// otherwise be clamped to a nonsense value — skip it rather than corrupt it.
			if lower <= 0 || upper < lower {
				continue
			}
			next := AdvanceTick(cur, lower, upper, pBonus, asym,
				int32(cv.Schedule.MeanReversion.StepSize), int32(cv.Schedule.MeanReversion.ProbBase), int32(cv.Schedule.MeanReversion.ProbDistDiv), int32(cv.Schedule.MeanReversion.ProbPCap), rng)
			if next == cur {
				continue // no move → no delta → leave any concurrent impact write untouched
			}
			items = append(items, wredis.FAccumClampItem{
				Field: strconv.Itoa(int(goods.No)),
				Delta: next - cur,
				Lo:    float64(lower),
				Hi:    float64(upper),
			})
		}

		if e := genv.TradeWorldStore.AccumulatePortPercents(ctx, serverId, port.No, items); e != nil {
			// Isolate per-port write failure: record the first error but keep iterating the
			// remaining ports so one bad port cannot starve the rest of the cycle.
			if firstErr == nil {
				firstErr = e
			}
			continue
		}
		moved += len(items)
	}
	return moved, firstErr
}

// buildSortedNonSettlementPorts returns the cycle's port set: every CMS port with No >= 2
// (the settlement port No 1 has no market 시세), ascending by portNo. Shared by
// RunMeanReversionCycle AND RunTradeEventCycle so the two passes iterate the EXACT same
// ports in the same order (and the localbackend twin mirrors this one set).
func buildSortedNonSettlementPorts() []*cms.FPortRow {
	ports := make([]*cms.FPortRow, 0, len(cms.PortArr))
	for _, p := range cms.PortArr {
		if int(p.No) >= 2 {
			ports = append(ports, p)
		}
	}
	slices.SortFunc(ports, func(a, b *cms.FPortRow) int { return int(a.No) - int(b.No) })
	return ports
}
