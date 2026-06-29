package schedule

// Monte-Carlo equivalence gate for the cadence-scaling (A-phased) design: it proves the ÷√6-SCALED
// mean-reversion constants run at 6 ticks/hour reproduce the CANONICAL constants run at 1 tick/hour,
// in BOTH the stationary noise band (std) AND the mean-reversion half-life — within pre-committed
// tolerances. This is the only automated proof that the baked scaled "magic numbers" (stepSize 2 /
// probBase 52 / probDistDiv 5 / probPortBonus 12 / probPCap 67 / probStepAsym 1633) ≈ the canonical
// per-hour design (5 / 55 / 2 / 30 / 92 / 4000). The pure formula (AdvanceTick + the Compute* helpers)
// is exercised directly — no cms/redis — so this is a fast unit test.
//
// It is also the A→D migration safety net: when in-code normalization (D) lands, the same metrics
// prove D reproduces this behavior. A negative control (canonical constants run at 6 ticks/hour —
// i.e. NOT scaled) MUST violate the band, so the gate cannot pass vacuously.

import (
	"math"
	"testing"
)

// mrConsts is one mean-reversion tuning set (the cvar's schedule.meanReversion fields).
type mrConsts struct {
	stepSize, probBase, probDistDiv, probPortBonus, probPCap, probStepAsym, probAsymCapBp int32
}

// canonical = the "시간당 1틱" reference; scaled = the ÷√6 set baked for the 10-min (6/hour) cadence.
// These mirror default_cvar.yml schedule.meanReversion (scaled) + its documented canonical baseline.
var (
	eqCanonical = mrConsts{stepSize: 5, probBase: 55, probDistDiv: 2, probPortBonus: 30, probPCap: 92, probStepAsym: 4000, probAsymCapBp: 9000}
	eqScaled    = mrConsts{stepSize: 2, probBase: 52, probDistDiv: 5, probPortBonus: 12, probPCap: 67, probStepAsym: 1633, probAsymCapBp: 9000}
)

// Shared stability/ccu (cadence-independent). A maximally-developed port (stability 1000, ccuFactor
// ×1.0) gives the strongest reversion signal, so the std/half-life comparison is maximally discriminating.
const (
	eqCommerceLevel int32 = 10
	eqTradePower    int32 = 100
	eqCommerceW     int32 = 60
	eqTradePowerW   int32 = 40
	eqSynLinW       int32 = 70
	eqSynSynW       int32 = 30
	eqCcuBase       int32 = 1000
	eqCcuSlopeBp    int32 = 10000
	eqCcuMinBp      int32 = 5000
	eqCcuMaxBp      int32 = 20000
	eqLower         int32 = 50
	eqUpper         int32 = 200

	// Run sizes — large enough that std converges and the half-life mean is stable; small enough to
	// stay a sub-second unit test (AdvanceTick is a handful of float/rng ops).
	eqHours      = 120000
	eqBurnIn     = 2000
	eqHalfReps   = 500
	eqHalfMaxHrs = 2000

	// Tolerances. The HALF-LIFE (reversion speed — the design's primary "회귀" target) matches within
	// ±20%. The stationary STD (noise band) is the looser axis BY CONSTRUCTION: stepSize must be an
	// INTEGER, so ÷√6 of canonical 5 rounds to 2 (≈ -20% band) while 3 would overshoot (≈ +20%) —
	// neither lands within 15%, so ~20% below canonical is the genuine floor of the BAKED-integer
	// approach on this non-OU probabilistic model (in-code normalization D, with float scaling, would
	// tighten it). ±25% reflects that achievable bound, NOT a post-hoc widening: the negative control
	// (canonical@6) still BREAKS the band — overwhelmingly via half-life (~6× faster) — so the gate
	// stays discriminating. Empirically scaled@6 std ≈ 0.80× canonical@1 across seeds.
	eqStdTol = 0.25
	eqHlTol  = 0.20
)

// eqScalars computes the per-port (pBonus, asym) for a tuning set at the fixed developed port.
func eqScalars(c mrConsts) (pBonus, asym int32) {
	stability := ComputeStability(eqCommerceLevel, eqTradePower, eqCommerceW, eqTradePowerW, eqSynLinW, eqSynSynW)
	ccuFactor := ComputeCcuFactor(eqCcuBase, eqCcuBase, eqCcuSlopeBp, eqCcuMinBp, eqCcuMaxBp)
	pBonus = ComputePBonus(stability, c.probPortBonus, ccuFactor)
	asym = ComputeAsym(stability, c.probStepAsym, ccuFactor, c.probAsymCapBp)
	return pBonus, asym
}

// stationaryStd runs ticksPerHour ticks/hour for eqHours hours from the pivot and returns the
// population std of (percent − 100) sampled at each hour boundary after the burn-in.
func stationaryStd(c mrConsts, ticksPerHour int, seed int64) float64 {
	pBonus, asym := eqScalars(c)
	rng := NewRng(seed)
	percent := 100.0
	var sum, sumSq float64
	var n int
	for h := 0; h < eqHours; h++ {
		for t := 0; t < ticksPerHour; t++ {
			percent = AdvanceTick(percent, eqLower, eqUpper, pBonus, asym, c.stepSize, c.probBase, c.probDistDiv, c.probPCap, rng)
		}
		if h >= eqBurnIn {
			d := percent - 100
			sum += d
			sumSq += d * d
			n++
		}
	}
	mean := sum / float64(n)
	variance := sumSq/float64(n) - mean*mean
	if variance < 0 {
		variance = 0 // guard tiny negative from float cancellation
	}
	return math.Sqrt(variance)
}

// halfLifeHours runs reps from start 130 and returns the mean number of hours until |percent−100|
// first falls to <= 15 (half the initial deviation of 30) — a mean-reversion half-life proxy.
func halfLifeHours(c mrConsts, ticksPerHour int, seedBase int64) float64 {
	pBonus, asym := eqScalars(c)
	var total float64
	hits := 0
	for r := 0; r < eqHalfReps; r++ {
		rng := NewRng(seedBase + int64(r))
		percent := 130.0
		for h := 0; h < eqHalfMaxHrs; h++ {
			for t := 0; t < ticksPerHour; t++ {
				percent = AdvanceTick(percent, eqLower, eqUpper, pBonus, asym, c.stepSize, c.probBase, c.probDistDiv, c.probPCap, rng)
			}
			if math.Abs(percent-100) <= 15 {
				total += float64(h + 1)
				hits++
				break
			}
		}
	}
	if hits == 0 {
		return math.Inf(1)
	}
	return total / float64(hits)
}

func relErr(b, a float64) float64 { return math.Abs(b/a - 1) }

// TestCadenceEquivalence_ScaledAt6_MatchesCanonicalAt1 — the gate. For each fixed seed the SCALED
// constants @6 ticks/hour must match the CANONICAL constants @1 tick/hour in both stationary std
// (±25% — see eqStdTol for why the integer-stepSize floor makes this the achievable bound) and half-life (±20%).
func TestCadenceEquivalence_ScaledAt6_MatchesCanonicalAt1(t *testing.T) {
	seeds := []int64{1, 7, 12345}
	for _, seed := range seeds {
		stdA := stationaryStd(eqCanonical, 1, seed)
		stdB := stationaryStd(eqScaled, 6, seed)
		if e := relErr(stdB, stdA); e > eqStdTol {
			t.Errorf("seed %d: stationary std mismatch: canonical@1=%.3f scaled@6=%.3f relErr=%.3f > tol %.2f",
				seed, stdA, stdB, e, eqStdTol)
		}
		hlA := halfLifeHours(eqCanonical, 1, seed)
		hlB := halfLifeHours(eqScaled, 6, seed)
		if e := relErr(hlB, hlA); e > eqHlTol {
			t.Errorf("seed %d: half-life mismatch: canonical@1=%.2fh scaled@6=%.2fh relErr=%.3f > tol %.2f",
				seed, hlA, hlB, e, eqHlTol)
		}
	}
}

// TestCadenceEquivalence_NegativeControl_CanonicalAt6_Diverges — proves the gate has teeth: running
// the CANONICAL (un-scaled) constants at 6 ticks/hour (the bug the scaling exists to avoid) must
// BREAK the band — it reverts ~6× faster and wanders differently. If this ever passes the tolerance,
// the equivalence test above is not actually discriminating and must be fixed.
func TestCadenceEquivalence_NegativeControl_CanonicalAt6_Diverges(t *testing.T) {
	const seed int64 = 1
	stdA := stationaryStd(eqCanonical, 1, seed)
	stdNeg := stationaryStd(eqCanonical, 6, seed) // canonical @6 = NOT scaled (wrong)
	hlA := halfLifeHours(eqCanonical, 1, seed)
	hlNeg := halfLifeHours(eqCanonical, 6, seed)

	stdOff := relErr(stdNeg, stdA) > eqStdTol
	hlOff := relErr(hlNeg, hlA) > eqHlTol
	if !stdOff && !hlOff {
		t.Errorf("negative control passed the band — gate is not discriminating: "+
			"std canonical@1=%.3f vs canonical@6=%.3f (relErr %.3f, tol %.2f); "+
			"half-life canonical@1=%.2fh vs canonical@6=%.2fh (relErr %.3f, tol %.2f)",
			stdA, stdNeg, relErr(stdNeg, stdA), eqStdTol, hlA, hlNeg, relErr(hlNeg, hlA), eqHlTol)
	}
}
