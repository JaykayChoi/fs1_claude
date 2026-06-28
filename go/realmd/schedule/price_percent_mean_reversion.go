package schedule

import "fs1/lobbyd/genv"

// Trade 시세 mean reversion — the phase-2 mean-reverting recovery toward 100.
//
// This is the AUTHORITATIVE integer implementation of the LOCKED recovery formula
// in DEVELOPMENT_BACKLOG.md ("Mean-reversion formula (phase 2, LOCKED)"). The
// localbackend C# twin (FS1 TradePricePercentMeanReversion / LocalTradeBackend)
// mirrors this math bit-for-bit. Chosen design: stability = 선형+시너지 ; 동접 배수 =
// 기울기+클램프 ; mean reversion = 확률 편향 (probability bias).
//
// The 시세 percent ACCUMULATES as a float64 (NOT rounded) — the stored value keeps its
// fractional part so sub-1%p moves never truncate away (the same float storage phase-4
// trade impact shares). Only the percent + its per-tick step/noise are float; the tuning
// COEFFICIENTS (stability, pBonus, asym, mult, ccuFactor) stay integer bp. IEEE-754
// float64 +−×/ are identical across Go and C#, so the C# twin transcribes this directly;
// the wire/price path stays integer (genv.GetPercent rounds the stored float to int32).
// RNG draws DIFFER across runtimes (independent worlds, independent seeds) — only the
// formula SHAPE is parity-tested; determinism within one runtime is via an injected IRng.
//
// Tuning constants come from cvar cvar.Var().TradePricePercent (go) /
// LocalTradePricePercentCvar (localbackend); the pure functions below take them as
// explicit int32 params so the core has zero config dependency and the C# mirror is a
// direct transcription.

// IRng supplies the three random primitives the mean reversion needs. The call ORDER
// is part of the contract (tests script a fake to assert exact toward/away/step), so it
// is documented at each call site:
//   - delta==0 branch: Sign() then UpTo(timeRatio)
//   - delta!=0 branch: Pct() then UpTo(timeRatio)
type IRng interface {
	// Sign returns -1 or +1 with equal probability (randSign()).
	Sign() int32
	// UpTo returns a uniform integer in [0, n] INCLUSIVE (random(0, n)); n>=0.
	UpTo(n int32) int32
	// Pct returns a uniform integer in [0, 100) (rand(0..99)).
	Pct() int32
}

// ComputeStability forwards to genv.ComputeStability — the body lives in genv because
// BOTH this mean reversion AND the phase-4 trade impact (lobbyd route/trade) share it,
// and genv is the one package below both consumers (genv can't import schedule; this
// would cycle). Kept as a forwarder so the phase-2 call sites + tests here are unchanged.
func ComputeStability(commerceLevel, tradePower, commerceWeight, tradePowerWeight, synLinWeight, synSynWeight int32) int32 {
	return genv.ComputeStability(commerceLevel, tradePower, commerceWeight, tradePowerWeight, synLinWeight, synSynWeight)
}

// ComputeCcuFactor forwards to genv.ComputeCcuFactor — shared with the trade impact (see
// ComputeStability above for why the body lives in genv).
func ComputeCcuFactor(ccu, ccuBase, ccuSlopeBp, ccuMinFactorBp, ccuMaxFactorBp int32) int32 {
	return genv.ComputeCcuFactor(ccu, ccuBase, ccuSlopeBp, ccuMinFactorBp, ccuMaxFactorBp)
}

// ComputePBonus is the toward-100 probability bonus in percentage POINTS:
// (stability scaled by probPortBonus) then scaled by the CCU factor. Added to the
// base probability in AdvanceTick.
func ComputePBonus(stability, probPortBonus, ccuFactor int32) int32 {
	return (stability * probPortBonus / 1000) * ccuFactor / 10000
}

// ComputeAsym is the step-size asymmetry in basis points: how much bigger a
// toward-100 step is (and smaller an away step) than the neutral step. Scaled by
// stability and the CCU factor, clamped to probAsymCapBp so an away step's
// (10000 - asym) multiplier can never go negative.
func ComputeAsym(stability, probStepAsym, ccuFactor, probAsymCapBp int32) int32 {
	return clampI32((stability*probStepAsym/1000)*ccuFactor/10000, 0, probAsymCapBp)
}

// AdvanceTick advances one (port, goods) 시세 percent by ONE hourly mean-reversion tick
// and returns the new percent clamped to the per-goods band [lower, upper].
//
//   - At the pivot (delta==0): a small symmetric noise nudge, ± random(0, timeRatio).
//   - Off the pivot: pick a direction with probability pToward biased toward 100
//     (base + |delta|/probDistDiv + pBonus, clamped [50, probPCap]); the toward step
//     is scaled up by asym and the away step down by asym, so over many ticks the
//     percent mean-reverts to 100 at a rate set by stability×CCU.
//
// pBonus/asym are the per-port scalars from ComputePBonus/ComputeAsym; passing them
// in (rather than recomputing per goods) keeps the per-port work out of the per-goods
// loop. See the IRng call-order contract above.
func AdvanceTick(percent float64, lower, upper, pBonus, asym, timeRatio, probBase, probDistDiv, probPCap int32, rng IRng) float64 {
	delta := percent - 100

	if delta == 0 {
		percent += float64(rng.Sign()) * float64(rng.UpTo(timeRatio))
		return clampF64(percent, float64(lower), float64(upper))
	}

	absDelta := delta
	if absDelta < 0 {
		absDelta = -absDelta
	}

	// pToward stays an integer whole-percent probability (compared to rng.Pct() 0..99);
	// the percent's fractional part is truncated only for this probability lookup (int32),
	// NOT for the stored value, which keeps its fraction.
	pToward := clampI32(probBase+int32(absDelta)/probDistDiv+pBonus, 50, probPCap)
	toward := rng.Pct() < pToward

	sgnDelta := 1.0
	if delta < 0 {
		sgnDelta = -1.0
	}
	var mult int32
	var dir float64
	if toward {
		mult = 10000 + asym
		dir = -sgnDelta // toward 100 = opposite the current deviation
	} else {
		mult = 10000 - asym
		dir = sgnDelta // away from 100 = same as the current deviation
	}
	// step keeps its fraction (float division, not int truncation) so a sub-1%p move
	// accumulates into the float percent instead of rounding to 0.
	step := float64(rng.UpTo(timeRatio)) * float64(mult) / 10000

	percent += dir * step
	return clampF64(percent, float64(lower), float64(upper))
}

// clampI32 returns v clamped to [lo, hi]. Used throughout the mean-reversion math.
func clampI32(v, lo, hi int32) int32 {
	if v < lo {
		return lo
	}
	if v > hi {
		return hi
	}
	return v
}

// clampF64 returns v clamped to [lo, hi] — the band clamp for the float64 percent
// accumulator (lo/hi are the per-goods band, widened from int32 by the caller).
func clampF64(v, lo, hi float64) float64 {
	if v < lo {
		return lo
	}
	if v > hi {
		return hi
	}
	return v
}

// signI32 returns -1, 0, or +1 for the sign of v.
func signI32(v int32) int32 {
	switch {
	case v > 0:
		return 1
	case v < 0:
		return -1
	default:
		return 0
	}
}
