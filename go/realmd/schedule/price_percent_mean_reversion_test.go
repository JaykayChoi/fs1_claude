package schedule

// Pure unit tests for the 시세 mean reversion (price_percent_mean_reversion.go). No cms /
// no wredis — the formula functions take explicit int32 tuning params. A scripted IRng
// pins the toward/away/step branches so the integer math is asserted exactly.
//
// Tuning values below mirror the staged cvar defaults (default_cvar.yml tradePricePercent):
// commerceWeight 60, tradePowerWeight 40, synLinWeight 70, synSynWeight 30,
// ccuBase 1000, ccuSlopeBp 10000, ccuMinFactorBp 5000, ccuMaxFactorBp 20000,
// probBase 55, probDistDiv 2, probPortBonus 30, probPCap 92, probStepAsym 4000,
// probAsymCapBp 9000, timeRatio 5.

import "testing"

const (
	twCommerceW   int32 = 60
	twTradePowerW int32 = 40
	twSynLinW     int32 = 70
	twSynSynW     int32 = 30
	twCcuBase     int32 = 1000
	twCcuSlopeBp  int32 = 10000
	twCcuMinBp    int32 = 5000
	twCcuMaxBp    int32 = 20000
	twProbBase    int32 = 55
	twProbDistDiv int32 = 2
	twProbBonus   int32 = 30
	twProbPCap    int32 = 92
	twProbStepAsm int32 = 4000
	twProbAsymCap int32 = 9000
	twTimeRatio   int32 = 5
)

// scriptedRng returns fixed values for one AdvanceTick (each primitive is called at
// most once per tick). UpTo clamps to [0, n] so a scripted value cannot exceed the
// requested bound.
type scriptedRng struct {
	sign int32
	upTo int32
	pct  int32
}

func (r scriptedRng) Sign() int32 { return r.sign }
func (r scriptedRng) UpTo(n int32) int32 {
	if r.upTo > n {
		return n
	}
	if r.upTo < 0 {
		return 0
	}
	return r.upTo
}
func (r scriptedRng) Pct() int32 { return r.pct }

func stability(t *testing.T, c, tp int32) int32 {
	t.Helper()
	return ComputeStability(c, tp, twCommerceW, twTradePowerW, twSynLinW, twSynSynW)
}

// TestComputeStability_BoundsAndMonotonic — the extremes pin 0 and 1000, and
// stability rises with both commerce level and TradePower.
func TestComputeStability_BoundsAndMonotonic(t *testing.T) {
	if got := stability(t, 1, 1); got != 0 {
		t.Fatalf("stability(C=1,T=1): want 0, got %d", got)
	}
	if got := stability(t, 10, 100); got != 1000 {
		t.Fatalf("stability(C=10,T=100): want 1000, got %d", got)
	}
	// Hand-computed mid point: C=5,T=50 ⇒ cNorm 444, tNorm 494, linear 464,
	// synergy 219, stability (70*464+30*219)/100 = 390.
	if got := stability(t, 5, 50); got != 390 {
		t.Fatalf("stability(C=5,T=50): want 390 (hand-computed), got %d", got)
	}
	// Monotonic in C (fixed T) and in T (fixed C).
	if !(stability(t, 1, 50) < stability(t, 5, 50) && stability(t, 5, 50) < stability(t, 10, 50)) {
		t.Fatalf("stability must rise with commerce level at fixed T=50")
	}
	if !(stability(t, 5, 1) < stability(t, 5, 50) && stability(t, 5, 50) < stability(t, 5, 100)) {
		t.Fatalf("stability must rise with TradePower at fixed C=5")
	}
}

// TestComputeCcuFactor_BaselineAndClamp — ×1.0 at ccuBase, sloped above/below,
// clamped to [min,max].
func TestComputeCcuFactor_BaselineAndClamp(t *testing.T) {
	cf := func(ccu int32) int32 {
		return ComputeCcuFactor(ccu, twCcuBase, twCcuSlopeBp, twCcuMinBp, twCcuMaxBp)
	}
	if got := cf(1000); got != 10000 {
		t.Fatalf("ccuFactor at base: want 10000 (×1.0), got %d", got)
	}
	// ccu 1500: 10000 + 500*10000/1000 = 15000.
	if got := cf(1500); got != 15000 {
		t.Fatalf("ccuFactor 1500: want 15000, got %d", got)
	}
	// ccu 5000: 10000 + 4000*10000/1000 = 50000 ⇒ clamp 20000.
	if got := cf(5000); got != twCcuMaxBp {
		t.Fatalf("ccuFactor high: want clamp %d, got %d", twCcuMaxBp, got)
	}
	// ccu 0: 10000 - 10000 = 0 ⇒ clamp 5000.
	if got := cf(0); got != twCcuMinBp {
		t.Fatalf("ccuFactor low: want clamp %d, got %d", twCcuMinBp, got)
	}
}

// TestComputePBonusAndAsym — pBonus/asym scale with stability and the CCU factor;
// asym clamps to the cap.
func TestComputePBonusAndAsym(t *testing.T) {
	// stability 1000, bonus 30, ccuFactor 10000 ⇒ 30.
	if got := ComputePBonus(1000, twProbBonus, 10000); got != 30 {
		t.Fatalf("pBonus base: want 30, got %d", got)
	}
	// ccuFactor 20000 doubles it ⇒ 60.
	if got := ComputePBonus(1000, twProbBonus, 20000); got != 60 {
		t.Fatalf("pBonus ×2 ccu: want 60, got %d", got)
	}
	// stability 1000, stepAsym 4000, ccuFactor 10000 ⇒ 4000.
	if got := ComputeAsym(1000, twProbStepAsm, 10000, twProbAsymCap); got != 4000 {
		t.Fatalf("asym base: want 4000, got %d", got)
	}
	// ccuFactor 20000 ⇒ 8000 (< cap 9000).
	if got := ComputeAsym(1000, twProbStepAsm, 20000, twProbAsymCap); got != 8000 {
		t.Fatalf("asym ×2 ccu: want 8000, got %d", got)
	}
	// A factor that would exceed the cap clamps to 9000.
	if got := ComputeAsym(1000, twProbStepAsm, 30000, twProbAsymCap); got != twProbAsymCap {
		t.Fatalf("asym cap: want %d, got %d", twProbAsymCap, got)
	}
}

// TestAdvanceTick_PivotNoise — at the pivot (delta==0) the step is a symmetric
// ± random(0,timeRatio) nudge (Sign then UpTo).
func TestAdvanceTick_PivotNoise(t *testing.T) {
	const lower, upper int32 = 50, 200
	up := AdvanceTick(100, lower, upper, 0, 0, twTimeRatio, twProbBase, twProbDistDiv, twProbPCap,
		scriptedRng{sign: 1, upTo: 3})
	if up != 103 {
		t.Fatalf("pivot +noise: want 103, got %g", up)
	}
	down := AdvanceTick(100, lower, upper, 0, 0, twTimeRatio, twProbBase, twProbDistDiv, twProbPCap,
		scriptedRng{sign: -1, upTo: 3})
	if down != 97 {
		t.Fatalf("pivot -noise: want 97, got %g", down)
	}
}

// TestAdvanceTick_TowardBiggerThanAway — the asymmetry: from the SAME deviation with
// the SAME random draw, a toward-100 step is larger than an away step, so the percent
// mean-reverts. percent 130, pBonus 30, asym 4000.
// toward: pToward clamp(55+30/2+30=100)→92, Pct 0<92 ⇒ mult 14000, step 5*14000/10000=7, 130-7=123.
// away:   Pct 95≥92 ⇒ mult 6000, step 5*6000/10000=3, 130+3=133.
func TestAdvanceTick_TowardBiggerThanAway(t *testing.T) {
	const lower, upper int32 = 50, 200
	toward := AdvanceTick(130, lower, upper, 30, 4000, twTimeRatio, twProbBase, twProbDistDiv, twProbPCap,
		scriptedRng{pct: 0, upTo: 5})
	if toward != 123 {
		t.Fatalf("toward step: want 123 (130-7), got %g", toward)
	}
	away := AdvanceTick(130, lower, upper, 30, 4000, twTimeRatio, twProbBase, twProbDistDiv, twProbPCap,
		scriptedRng{pct: 95, upTo: 5})
	if away != 133 {
		t.Fatalf("away step: want 133 (130+3), got %g", away)
	}
	towardMove := 130 - toward // 7
	awayMove := away - 130     // 3
	if towardMove <= awayMove {
		t.Fatalf("toward move (%g) must exceed away move (%g) — asymmetry broken", towardMove, awayMove)
	}
}

// TestAdvanceTick_BelowPivotTowardIncreases — below 100 the toward direction is
// UPWARD. percent 70 (delta -30), toward ⇒ percent rises.
func TestAdvanceTick_BelowPivotTowardIncreases(t *testing.T) {
	const lower, upper int32 = 50, 200
	// pToward clamp(55+30/2+30=100)→92; Pct 0<92 ⇒ toward; mult 14000; step 7; dir=-sign(-30)=+1 ⇒ 70+7=77.
	got := AdvanceTick(70, lower, upper, 30, 4000, twTimeRatio, twProbBase, twProbDistDiv, twProbPCap,
		scriptedRng{pct: 0, upTo: 5})
	if got != 77 {
		t.Fatalf("below-pivot toward: want 77 (70+7), got %g", got)
	}
}

// TestAdvanceTick_ClampToBand — a step that would cross the per-goods band is clamped.
func TestAdvanceTick_ClampToBand(t *testing.T) {
	const lower, upper int32 = 50, 200
	// Upper: percent 199, away (dir +1), step 3 ⇒ 202 ⇒ clamp 200.
	hi := AdvanceTick(199, lower, upper, 30, 4000, twTimeRatio, twProbBase, twProbDistDiv, twProbPCap,
		scriptedRng{pct: 95, upTo: 5})
	if hi != float64(upper) {
		t.Fatalf("upper clamp: want %d, got %g", upper, hi)
	}
	// Lower: percent 51 (delta -49), away (dir -1), step 3 ⇒ 48 ⇒ clamp 50.
	lo := AdvanceTick(51, lower, upper, 30, 4000, twTimeRatio, twProbBase, twProbDistDiv, twProbPCap,
		scriptedRng{pct: 95, upTo: 5})
	if lo != float64(lower) {
		t.Fatalf("lower clamp: want %d, got %g", lower, lo)
	}
}

// TestAdvanceTick_SeededCycleConverges — over many ticks with a REAL seeded RNG, a
// far-from-pivot percent drifts back toward 100 (the mean-reversion property, not an
// exact value). High stability (pBonus/asym) makes this reliable.
func TestAdvanceTick_SeededCycleConverges(t *testing.T) {
	const lower, upper int32 = 10, 300
	stab := ComputeStability(10, 100, twCommerceW, twTradePowerW, twSynLinW, twSynSynW) // 1000
	ccuFactor := ComputeCcuFactor(twCcuBase, twCcuBase, twCcuSlopeBp, twCcuMinBp, twCcuMaxBp)
	pBonus := ComputePBonus(stab, twProbBonus, ccuFactor)
	asym := ComputeAsym(stab, twProbStepAsm, ccuFactor, twProbAsymCap)

	rng := NewRng(42)
	percent := float64(250) // far above the pivot
	for range 2000 {
		percent = AdvanceTick(percent, lower, upper, pBonus, asym, twTimeRatio,
			twProbBase, twProbDistDiv, twProbPCap, rng)
	}
	// After many ticks it should have recovered well below the start, near the pivot.
	if percent > 160 {
		t.Fatalf("seeded convergence: want percent recovered near 100 (<=160) after 2000 ticks, got %g", percent)
	}
	if percent < float64(lower) || percent > float64(upper) {
		t.Fatalf("seeded convergence: percent %g escaped band [%d,%d]", percent, lower, upper)
	}
}
