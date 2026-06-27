package schedule

// Trade 시세 mean reversion — the phase-2 mean-reverting recovery toward 100.
//
// This is the AUTHORITATIVE integer implementation of the LOCKED recovery formula
// in DEVELOPMENT_BACKLOG.md ("Mean-reversion formula (phase 2, LOCKED)"). The
// localbackend C# twin (FS1 TradePricePercentMeanReversion / LocalTradeBackend)
// mirrors this math bit-for-bit. Chosen design: stability = 선형+시너지 ; 동접 배수 =
// 기울기+클램프 ; mean reversion = 확률 편향 (probability bias).
//
// EVERY operation is integer with truncation-toward-zero division (Go `/` and C#
// integer `/` agree on this for both signs), so the two runtimes compute identical
// values given identical inputs + RNG draws. RNG draws DIFFER across runtimes
// (independent worlds, independent seeds) — only the formula SHAPE is parity-tested;
// determinism within one runtime is via an injected IRng (see tests).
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

// ComputeStability maps a port's commerce level (C, 1..10) and Port.TradePower
// (T, 1..100) to a 0..1000 stability score: higher = recovers toward 100 faster.
// linear = weighted average of the two normalized axes; synergy = their product
// (rewards ports strong on BOTH); stability = weighted blend of linear + synergy.
// All weights are cvar (commerceWeight/tradePowerWeight, synLinWeight/synSynWeight).
func ComputeStability(commerceLevel, tradePower, commerceWeight, tradePowerWeight, synLinWeight, synSynWeight int32) int32 {
	cNorm := clampI32((commerceLevel-1)*1000/9, 0, 1000) // C in [1,10] -> [0,1000]
	tNorm := clampI32((tradePower-1)*1000/99, 0, 1000)   // T in [1,100] -> [0,1000]

	linWeightSum := commerceWeight + tradePowerWeight
	if linWeightSum == 0 {
		linWeightSum = 1 // defensive: a 0/0 cvar must not divide-by-zero
	}
	linear := (commerceWeight*cNorm + tradePowerWeight*tNorm) / linWeightSum

	synergy := cNorm * tNorm / 1000

	synWeightSum := synLinWeight + synSynWeight
	if synWeightSum == 0 {
		synWeightSum = 1
	}
	return (synLinWeight*linear + synSynWeight*synergy) / synWeightSum
}

// ComputeCcuFactor maps the server's current CCU to a basis-point multiplier on the
// recovery push: 10000 (×1.0) at ccuBase, sloped by ccuSlopeBp per unit of relative
// CCU deviation, clamped to [ccuMinFactorBp, ccuMaxFactorBp]. localbackend is
// single-player so it passes CCU=ccuBase ⇒ exactly 10000 (×1.0).
func ComputeCcuFactor(ccu, ccuBase, ccuSlopeBp, ccuMinFactorBp, ccuMaxFactorBp int32) int32 {
	base := int64(ccuBase)
	if base == 0 {
		base = 1 // defensive divide-by-zero guard (cvar misconfig)
	}
	// int64 intermediate: (ccu-ccuBase)*ccuSlopeBp overflows int32 at a per-server CCU
	// of ~215k (with ccuSlopeBp 10000). The factor saturates at ccuMaxFactorBp far below
	// that, so this only matters for a hypothetical very-popular server — but widen so an
	// extreme population can never wrap the intermediate to a wrong (lower) factor.
	factor := int64(10000) + int64(ccu-ccuBase)*int64(ccuSlopeBp)/base
	if factor < int64(ccuMinFactorBp) {
		return ccuMinFactorBp
	}
	if factor > int64(ccuMaxFactorBp) {
		return ccuMaxFactorBp
	}
	return int32(factor)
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
func AdvanceTick(percent, lower, upper, pBonus, asym, timeRatio, probBase, probDistDiv, probPCap int32, rng IRng) int32 {
	delta := percent - 100

	if delta == 0 {
		percent += rng.Sign() * rng.UpTo(timeRatio)
		return clampI32(percent, lower, upper)
	}

	absDelta := delta
	if absDelta < 0 {
		absDelta = -absDelta
	}

	pToward := clampI32(probBase+absDelta/probDistDiv+pBonus, 50, probPCap)
	toward := rng.Pct() < pToward

	var mult int32
	var dir int32
	if toward {
		mult = 10000 + asym
		dir = -signI32(delta) // toward 100 = opposite the current deviation
	} else {
		mult = 10000 - asym
		dir = signI32(delta) // away from 100 = same as the current deviation
	}
	step := rng.UpTo(timeRatio) * mult / 10000

	percent += dir * step
	return clampI32(percent, lower, upper)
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
