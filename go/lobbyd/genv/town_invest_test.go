package genv

// Unit tests for the commerce INVEST seam + level recompute (town.go: Invest,
// CommerceLevelForExp, MaxCommerceExp). Uses the in-memory wredis hash backend (FROZEN
// encoding round-trips through the real HGet/HSet path) and SEEDS cms.PortLevelArr (the
// exp→level table) the same way TestMain seeds the other cms tables. The invest divisor /
// item-value / accum-cap come from compile-time cms consts (no data load needed).

import (
	"context"
	"sync"
	"testing"

	"fs1/cms"
	"fs1/common/wredis"
)

const tInvestUser cms.FUserId = 7700001
const tInvestUserB cms.FUserId = 7700002
const tInvestPort cms.FPortNo = 880005
const tInvestPortY cms.FPortNo = 880006

// seedPortLevels installs the real CmsPortLevelTable shape (lv1..lv10, RequiredTotalExp
// 0/100/300/600/1000/1500/2100/2800/3600/4500) into cms.PortLevelArr and returns a restore func.
func seedPortLevels(t *testing.T) func() {
	t.Helper()
	prev := cms.PortLevelArr
	thresholds := []int32{0, 100, 300, 600, 1000, 1500, 2100, 2800, 3600, 4500}
	rows := make(cms.FPortLevelArr, 0, len(thresholds))
	for i, req := range thresholds {
		rows = append(rows, &cms.FPortLevelRow{No: cms.FPortLevelNo(i + 1), RequiredTotalExp: req})
	}
	cms.PortLevelArr = rows
	return func() { cms.PortLevelArr = prev }
}

// TestCommerceLevelForExp_Boundaries — level is the highest PortLevel.No whose RequiredTotalExp the
// exp meets, clamped to [1,10]. exactly-at-threshold rolls UP; just-below stays.
func TestCommerceLevelForExp_Boundaries(t *testing.T) {
	defer seedPortLevels(t)()
	cases := []struct {
		exp  int32
		want int32
	}{
		{0, 1}, {99, 1}, {100, 2}, {299, 2}, {300, 3}, {599, 3}, {600, 4},
		{4499, 9}, {4500, 10}, {999999, 10}, {-5, 1},
	}
	for _, c := range cases {
		if got := CommerceLevelForExp(c.exp); got != c.want {
			t.Errorf("CommerceLevelForExp(%d) = %d, want %d", c.exp, got, c.want)
		}
	}
}

// TestCommerceLevelForExp_EmptyTable — an absent/empty PortLevel table yields the floor level 1 for
// any exp (never panics, never returns 0).
func TestCommerceLevelForExp_EmptyTable(t *testing.T) {
	prev := cms.PortLevelArr
	cms.PortLevelArr = cms.FPortLevelArr{}
	defer func() { cms.PortLevelArr = prev }()
	if got := CommerceLevelForExp(9999); got != 1 {
		t.Fatalf("empty-table level: want 1, got %d", got)
	}
}

// TestMaxCommerceExp — the cap is the largest RequiredTotalExp (lv10 = 4500).
func TestMaxCommerceExp(t *testing.T) {
	defer seedPortLevels(t)()
	if got := MaxCommerceExp(); got != 4500 {
		t.Fatalf("MaxCommerceExp: want 4500, got %d", got)
	}
}

// TestInvestDivision — pop coefficient + clamp + the ccu<=0 default. Values use the shipped cms
// consts (PopPermille 200, Default 2000, Min 400, Max 20000).
func TestInvestDivision(t *testing.T) {
	cases := []struct {
		ccu  int32
		want int64
	}{
		{0, int64(cms.InvestExpDivisorDefault)},    // ccu<=0 ⇒ default
		{-100, int64(cms.InvestExpDivisorDefault)}, // negative ⇒ default
		{1000, int64(cms.InvestExpDivisorMin)},     // ceil(200*1000/1000)=200 ⇒ clamp to min 400
		{10000, 2000},                              // ceil(200*10000/1000)=2000 (in range)
		{200000, int64(cms.InvestExpDivisorMax)},   // ceil(200*200000/1000)=40000 ⇒ clamp to max 20000
	}
	for _, c := range cases {
		if got := investDivision(c.ccu); got != c.want {
			t.Errorf("investDivision(%d) = %d, want %d", c.ccu, got, c.want)
		}
	}
}

// TestInvest_GainLevelAndAccum_RoundTrip — a single invest raises exp by floor(investValue/division),
// recomputes the level, accumulates the personal total, and all three round-trip through Redis.
// With ItemPointValue 1 and ccu 0 (division = Default 2000): goldCount 600000 ⇒ investValue 600000
// ⇒ addedExp 300 ⇒ level 3; accum 600000.
func TestInvest_GainLevelAndAccum_RoundTrip(t *testing.T) {
	defer seedPortLevels(t)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	res, err := TownWorldStore.Invest(ctx, tServerId, tInvestUser, tInvestPort, 600000, 0)
	if err != nil {
		t.Fatalf("Invest: %v", err)
	}
	if res.Exp != 300 || res.Level != 3 || res.Accum != 600000 {
		t.Fatalf("invest result: want {lv3 exp300 accum600000}, got {lv%d exp%d accum%d}", res.Level, res.Exp, res.Accum)
	}
	// Reads back through the seams.
	c := TownWorldStore.GetCommerce(ctx, tServerId, tInvestPort)
	if c.Level != 3 || c.Exp != 300 {
		t.Fatalf("commerce read-back: want {lv3 exp300}, got {lv%d exp%d}", c.Level, c.Exp)
	}
	if a := TownWorldStore.GetInvestAccum(ctx, tServerId, tInvestUser, tInvestPort); a != 600000 {
		t.Fatalf("accum read-back: want 600000, got %d", a)
	}

	// Second invest accumulates onto the first: +300 exp (exp 600 ⇒ lv4), +600000 accum.
	res2, err := TownWorldStore.Invest(ctx, tServerId, tInvestUser, tInvestPort, 600000, 0)
	if err != nil {
		t.Fatalf("Invest #2: %v", err)
	}
	if res2.Exp != 600 || res2.Level != 4 || res2.Accum != 1200000 {
		t.Fatalf("invest #2: want {lv4 exp600 accum1200000}, got {lv%d exp%d accum%d}", res2.Level, res2.Exp, res2.Accum)
	}
}

// TestInvest_ExpCapAndAccumHardCap — a huge invest clamps exp to MaxCommerceExp (lv10) and the
// accumulator to InvestAccumHardCap; a further invest cannot push the accumulator past the cap.
func TestInvest_ExpCapAndAccumHardCap(t *testing.T) {
	defer seedPortLevels(t)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	// goldCount = the hard cap ⇒ investValue = hard cap ⇒ accum saturates at the cap; exp saturates
	// at MaxCommerceExp (4500 ⇒ lv10).
	res, err := TownWorldStore.Invest(ctx, tServerId, tInvestUser, tInvestPort, int64(cms.InvestAccumHardCap), 0)
	if err != nil {
		t.Fatalf("Invest: %v", err)
	}
	if res.Exp != 4500 || res.Level != 10 {
		t.Fatalf("exp cap: want {lv10 exp4500}, got {lv%d exp%d}", res.Level, res.Exp)
	}
	if res.Accum != int64(cms.InvestAccumHardCap) {
		t.Fatalf("accum cap: want %d, got %d", int64(cms.InvestAccumHardCap), res.Accum)
	}

	// A further positive invest leaves the accumulator pinned at the cap (no overflow past it).
	res2, err := TownWorldStore.Invest(ctx, tServerId, tInvestUser, tInvestPort, 1000, 0)
	if err != nil {
		t.Fatalf("Invest #2: %v", err)
	}
	if res2.Accum != int64(cms.InvestAccumHardCap) {
		t.Fatalf("accum stays capped: want %d, got %d", int64(cms.InvestAccumHardCap), res2.Accum)
	}
}

// TestTownExpDecayStamp_RoundTrip — the decay last-advanced stamp round-trips per server and
// defaults to 0 when absent (the decay job's "first run" sentinel).
func TestTownExpDecayStamp_RoundTrip(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()
	if got := TownWorldStore.GetTownExpDecayLastAdvanced(ctx, tServerId); got != 0 {
		t.Fatalf("absent decay stamp: want 0, got %d", got)
	}
	if err := TownWorldStore.SetTownExpDecayLastAdvanced(ctx, tServerId, 1_700_000_000); err != nil {
		t.Fatalf("set decay stamp: %v", err)
	}
	if got := TownWorldStore.GetTownExpDecayLastAdvanced(ctx, tServerId); got != 1_700_000_000 {
		t.Fatalf("decay stamp round-trip: want 1700000000, got %d", got)
	}
}

// TestInvest_GoldCountZeroOrNegative_NoOp — a goldCount <= 0 adds nothing (investValue clamps to 0):
// the commerce exp/level and the accumulator are unchanged from the prior state, and the returned
// result reflects that unchanged state (the seam stays total — the caller is expected to reject a
// non-positive count before charging, but Invest never corrupts state for one).
func TestInvest_GoldCountZeroOrNegative_NoOp(t *testing.T) {
	defer seedPortLevels(t)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	// Establish a baseline (exp 300 ⇒ lv3, accum 600000).
	if _, err := TownWorldStore.Invest(ctx, tServerId, tInvestUser, tInvestPort, 600000, 0); err != nil {
		t.Fatalf("baseline invest: %v", err)
	}

	for _, gold := range []int64{0, -5, -600000} {
		res, err := TownWorldStore.Invest(ctx, tServerId, tInvestUser, tInvestPort, gold, 0)
		if err != nil {
			t.Fatalf("no-op invest gold=%d: %v", gold, err)
		}
		if res.Exp != 300 || res.Level != 3 || res.Accum != 600000 {
			t.Fatalf("no-op invest gold=%d: want {lv3 exp300 accum600000}, got {lv%d exp%d accum%d}",
				gold, res.Level, res.Exp, res.Accum)
		}
	}
	// Storage confirms it too.
	c := TownWorldStore.GetCommerce(ctx, tServerId, tInvestPort)
	if c.Level != 3 || c.Exp != 300 {
		t.Fatalf("commerce after no-ops: want {lv3 exp300}, got {lv%d exp%d}", c.Level, c.Exp)
	}
	if a := TownWorldStore.GetInvestAccum(ctx, tServerId, tInvestUser, tInvestPort); a != 600000 {
		t.Fatalf("accum after no-ops: want 600000, got %d", a)
	}
}

// TestInvest_ConcurrentCrossUser_NoLostUpdate — the commerce hash is SHARED across users
// and the per-session mutex serializes only one user, so concurrent invests from DIFFERENT
// users must compose additively. Every goroutine's exp gain must survive: the commerce
// write is one atomic add step, so the final exp is exactly the sum of all adds. A
// read-compute-write commerce path loses updates here (gold spent, exp gone).
//
// 8 users × 25 invests × goldCount 2000 (ccu 0 ⇒ division Default 2000, ItemPointValue 1)
// ⇒ addedExp 1 each ⇒ final exp exactly 200 (< the 4500 cap; ⇒ lv2).
func TestInvest_ConcurrentCrossUser_NoLostUpdate(t *testing.T) {
	defer seedPortLevels(t)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	const users = 8
	const investsPerUser = 25
	var wg sync.WaitGroup
	errCh := make(chan error, users)
	for u := 0; u < users; u++ {
		wg.Add(1)
		go func(userId cms.FUserId) {
			defer wg.Done()
			for i := 0; i < investsPerUser; i++ {
				if _, err := TownWorldStore.Invest(ctx, tServerId, userId, tInvestPort, 2000, 0); err != nil {
					errCh <- err
					return
				}
			}
		}(cms.FUserId(7710000 + u))
	}
	wg.Wait()
	close(errCh)
	for err := range errCh {
		t.Fatalf("concurrent invest: %v", err)
	}

	c := TownWorldStore.GetCommerce(ctx, tServerId, tInvestPort)
	if want := int32(users * investsPerUser); c.Exp != want || c.Level != 2 {
		t.Fatalf("concurrent invests must compose additively: want {lv2 exp%d}, got {lv%d exp%d}",
			want, c.Level, c.Exp)
	}
}

// TestInvestAndDecay_SequentialExactness — the two gameplay writers of the commerce hash
// (Invest's add, DecayCommercePermille's ceil-permille subtract) agree on the stored
// exp/level through an interleaved sequence, and decay reports its no-op on a drained port.
// invest 600000 ⇒ exp300/lv3 → decay 100‰ ⇒ −ceil(300×0.1)=−30 ⇒ exp270/lv2 → invest
// 600000 ⇒ exp570/lv3.
func TestInvestAndDecay_SequentialExactness(t *testing.T) {
	defer seedPortLevels(t)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	if _, err := TownWorldStore.Invest(ctx, tServerId, tInvestUser, tInvestPort, 600000, 0); err != nil {
		t.Fatalf("invest #1: %v", err)
	}
	c, decayed, err := TownWorldStore.DecayCommercePermille(ctx, tServerId, tInvestPort, 100)
	if err != nil || !decayed {
		t.Fatalf("decay: decayed=%v err=%v, want decayed=true err=nil", decayed, err)
	}
	if c.Exp != 270 || c.Level != 2 {
		t.Fatalf("after decay: want {lv2 exp270}, got {lv%d exp%d}", c.Level, c.Exp)
	}
	res, err := TownWorldStore.Invest(ctx, tServerId, tInvestUser, tInvestPort, 600000, 0)
	if err != nil {
		t.Fatalf("invest #2: %v", err)
	}
	if res.Exp != 570 || res.Level != 3 {
		t.Fatalf("after decay+invest: want {lv3 exp570}, got {lv%d exp%d}", res.Level, res.Exp)
	}

	// An unwritten port is a decay no-op: nothing decayed, nothing materialized.
	c2, decayed2, err := TownWorldStore.DecayCommercePermille(ctx, tServerId, tInvestPortY, 100)
	if err != nil || decayed2 {
		t.Fatalf("decay on unwritten port: decayed=%v err=%v, want decayed=false err=nil", decayed2, err)
	}
	if c2.Level != 1 || c2.Exp != 0 {
		t.Fatalf("decay no-op state: want {lv1 exp0}, got {lv%d exp%d}", c2.Level, c2.Exp)
	}
}

// TestInvest_CommercePerPort_AccumPerUser — commerce exp/level is PER PORT (shared across users who
// invest there); the personal accumulator is PER (USER, PORT) (isolated). Proves both axes at once:
//   - user A invests port X (600000 ⇒ exp300) and port Y (200000 ⇒ exp100): the two ports' commerce
//     are independent, and A's accum at X ≠ A's accum at Y.
//   - user B then invests port X (200000 ⇒ +exp100): port X commerce becomes the SHARED exp400 (lv3),
//     but B's accum at X is B's own 200000 — A's accum at X stays 600000.
func TestInvest_CommercePerPort_AccumPerUser(t *testing.T) {
	defer seedPortLevels(t)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	if _, err := TownWorldStore.Invest(ctx, tServerId, tInvestUser, tInvestPort, 600000, 0); err != nil {
		t.Fatalf("A@X: %v", err)
	}
	if _, err := TownWorldStore.Invest(ctx, tServerId, tInvestUser, tInvestPortY, 200000, 0); err != nil {
		t.Fatalf("A@Y: %v", err)
	}

	// Port X and Y commerce are independent (different exp/level).
	cx := TownWorldStore.GetCommerce(ctx, tServerId, tInvestPort)
	cy := TownWorldStore.GetCommerce(ctx, tServerId, tInvestPortY)
	if cx.Exp != 300 || cx.Level != 3 {
		t.Fatalf("port X commerce: want {lv3 exp300}, got {lv%d exp%d}", cx.Level, cx.Exp)
	}
	if cy.Exp != 100 || cy.Level != 2 {
		t.Fatalf("port Y commerce: want {lv2 exp100}, got {lv%d exp%d}", cy.Level, cy.Exp)
	}
	// A's accum is per-port.
	if a := TownWorldStore.GetInvestAccum(ctx, tServerId, tInvestUser, tInvestPort); a != 600000 {
		t.Fatalf("A accum@X: want 600000, got %d", a)
	}
	if a := TownWorldStore.GetInvestAccum(ctx, tServerId, tInvestUser, tInvestPortY); a != 200000 {
		t.Fatalf("A accum@Y: want 200000, got %d", a)
	}

	// User B invests port X: commerce is SHARED (exp 300+100=400 ⇒ lv3), accum is B's own.
	resB, err := TownWorldStore.Invest(ctx, tServerId, tInvestUserB, tInvestPort, 200000, 0)
	if err != nil {
		t.Fatalf("B@X: %v", err)
	}
	if resB.Exp != 400 || resB.Level != 3 {
		t.Fatalf("port X commerce after B: want {lv3 exp400}, got {lv%d exp%d}", resB.Level, resB.Exp)
	}
	if resB.Accum != 200000 {
		t.Fatalf("B accum@X: want 200000, got %d", resB.Accum)
	}
	// A's accum at X is untouched by B's invest (per-user isolation).
	if a := TownWorldStore.GetInvestAccum(ctx, tServerId, tInvestUser, tInvestPort); a != 600000 {
		t.Fatalf("A accum@X after B invested: want 600000 (isolated), got %d", a)
	}
}
