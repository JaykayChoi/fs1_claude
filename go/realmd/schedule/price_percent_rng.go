package schedule

import "math/rand"

// fRng is the production IRng — a math/rand source seeded per realmd recompute cycle.
// The 시세 mean reversion does NOT need crypto-grade randomness (it only nudges a
// mean-reverting percent), so a fast PRNG is correct. Tests inject a scripted fake
// instead (see price_percent_mean_reversion_test.go); the localbackend twin uses its
// own C# RNG, so the produced VALUES differ across runtimes by design — only the
// formula SHAPE is parity-tested.
type fRng struct {
	r *rand.Rand
}

// NewRng builds a seeded production mean-reversion RNG. realmd seeds it per cycle (e.g.
// from the cycle's wall-clock) so a run is reproducible from its logged seed.
func NewRng(seed int64) IRng {
	return &fRng{r: rand.New(rand.NewSource(seed))}
}

// Sign returns -1 or +1 with equal probability.
func (this *fRng) Sign() int32 {
	if this.r.Intn(2) == 0 {
		return -1
	}
	return 1
}

// UpTo returns a uniform integer in [0, n] INCLUSIVE; n<=0 yields 0.
func (this *fRng) UpTo(n int32) int32 {
	if n <= 0 {
		return 0
	}
	return int32(this.r.Intn(int(n) + 1))
}

// Pct returns a uniform integer in [0, 100).
func (this *fRng) Pct() int32 {
	return int32(this.r.Intn(100))
}
