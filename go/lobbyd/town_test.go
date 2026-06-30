package main

import (
	"testing"

	"fs1/cms"
	"fs1/common/color"
	"fs1/common/wredis"
	"fs1/lobbyd/genv"
	"fs1/proto/l2c"
	"fs1/serr"
)

// Route-handler tests for POST /secure/town/invest (route/town/invest.go), driven end-to-end
// through the real handler over the bot. The economy MATH (exp/level/accum) is covered by the
// genv unit tests (town_invest_test.go); these assert the HANDLER WIRING that the unit tests
// cannot reach: the exact gold debit, the per-action min/max gate, the gold-sufficiency gate,
// and that the response carries the applied (level, exp, accum).
//
// Each gate that is handle:toast (town_invest_below_min / above_max / insufficient_item) does
// NOT log the bot out, so it can be a chained request; the goldCount<=0 / unknown-port gates
// are handle:close (invalid_param), so they are kept as a bot's LAST request.

// firstInvestPort returns the lowest-No non-settlement CMS port (No >= 2) — any valid port the
// invest handler accepts (invest is not location-gated). cms.Init must have run.
func firstInvestPort(t *testing.T) *cms.FPortRow {
	t.Helper()
	var best *cms.FPortRow
	for _, p := range cms.PortArr {
		if int(p.No) < 2 {
			continue
		}
		if best == nil || p.No < best.No {
			best = p
		}
	}
	if best == nil {
		t.Skip("no CMS port with No >= 2")
	}
	return best
}

// TestTownInvestHappy funds gold, invests an in-range amount, and asserts: gold debited by
// exactly goldCount, the response accumulator equals investValue (= goldCount ×
// InvestItemPointValue) for the fresh per-user accum, exp gained (>0), and the response level
// is consistent with the response exp (CommerceLevelForExp). An in-memory wredis hash backend
// (installed after login) captures the commerce/accum writes so the assertion is deterministic
// without a live Redis.
func TestTownInvestHappy(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	port := firstInvestPort(t)

	// Fund gold first (CheatItem mutates the server session + the bot mirror). THEN install the
	// in-memory commerce/accum backend so only the invest's Redis ops route there and the
	// per-user accumulator starts empty (fresh user, accum 0).
	const goldCount int64 = 600000 // within [50000, 1000000] for a fresh accum (min 50000, max 1000000)
	k.CheatItem(cms.ItemNoGold, int(goldCount)+1000)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat gold failed: %v"), k.GetLastErr())
	}
	defer wredis.UseInMemoryHashBackendForTest()()

	goldBefore := k.CountItem(cms.ItemNoGold)

	k.ReqTownInvest(port.No, goldCount)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("town/invest failed: %v"), k.GetLastErr())
	}

	// Gold debit == goldCount exactly (the gold spent, NOT investValue).
	if got := goldBefore - k.CountItem(cms.ItemNoGold); got != int(goldCount) {
		t.Fatalf(color.Red("gold debit: want goldCount %d, got %d"), int(goldCount), got)
	}

	resp, ok := k.LastL2cPacket().(*l2c.FTownInvest)
	if !ok {
		t.Fatal(color.Red("town/invest: unexpected packet type"))
	}

	// Accumulator == investValue for a fresh (accum 0) user at this port.
	wantAccum := goldCount * int64(cms.InvestItemPointValue)
	if int64(resp.Accum) != wantAccum {
		t.Fatalf(color.Red("accum: want investValue %d, got %d"), wantAccum, int64(resp.Accum))
	}
	// Some exp was gained, and the response level is consistent with the response exp (the
	// handler always writes level + exp together via CommerceLevelForExp).
	if resp.Exp <= 0 {
		t.Fatalf(color.Red("exp: want a positive gain, got %d"), resp.Exp)
	}
	if want := genv.CommerceLevelForExp(resp.Exp); resp.Level != want {
		t.Fatalf(color.Red("level/exp inconsistent: level %d but exp %d recomputes to %d"), resp.Level, resp.Exp, want)
	}
}

// TestTownInvestBelowMin: an investValue below the per-action minimum (50000 for a fresh
// accum) is rejected with CodeTownInvestBelowMin (toast), before any gold is charged.
func TestTownInvestBelowMin(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	defer wredis.UseInMemoryHashBackendForTest()()

	port := firstInvestPort(t)

	// goldCount 1 ⇒ investValue 1 < min 50000. No gold needed (gate is before the charge).
	k.ReqTownInvest(port.No, 1)
	if k.GetLastSerr() != serr.CodeTownInvestBelowMin {
		t.Fatalf(color.Red("below-min invest: want CodeTownInvestBelowMin, got %v"), k.GetLastSerr())
	}
}

// TestTownInvestAboveMax: an investValue above the per-action maximum (1000000 for a fresh
// accum = min 50000 × InvestMaxMultiple 20) is rejected with CodeTownInvestAboveMax (toast),
// before any gold is charged (so gold balance is irrelevant).
func TestTownInvestAboveMax(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	defer wredis.UseInMemoryHashBackendForTest()()

	port := firstInvestPort(t)

	// goldCount 2,000,000 ⇒ investValue 2,000,000 > max 1,000,000 for accum 0.
	k.ReqTownInvest(port.No, 2_000_000)
	if k.GetLastSerr() != serr.CodeTownInvestAboveMax {
		t.Fatalf(color.Red("above-max invest: want CodeTownInvestAboveMax, got %v"), k.GetLastSerr())
	}
}

// TestTownInvestInsufficientGold: an in-range investValue with the gold drained to zero is
// rejected with CodeInsufficientItem (toast) — the min/max gate passes, then the gold gate
// fires.
func TestTownInvestInsufficientGold(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	defer wredis.UseInMemoryHashBackendForTest()()

	port := firstInvestPort(t)

	// Drain gold to zero so the (in-range) invest cannot be afforded.
	if cur := k.CountItem(cms.ItemNoGold); cur > 0 {
		k.CheatItem(cms.ItemNoGold, -cur)
	}

	// goldCount 100000 is within [50000, 1000000], so the min/max gate passes and the gold gate
	// is the one that fires.
	k.ReqTownInvest(port.No, 100000)
	if k.GetLastSerr() != serr.CodeInsufficientItem {
		t.Fatalf(color.Red("no-gold invest: want CodeInsufficientItem, got %v"), k.GetLastSerr())
	}
}

// TestTownInvestBadParam: a non-positive goldCount and an unknown port are both rejected with
// CodeInvalidParam (handle:close → logs the bot out, so each is the bot's LAST request).
func TestTownInvestBadGoldCount(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	port := firstInvestPort(t)
	k.ReqTownInvest(port.No, 0)
	if k.GetLastSerr() != serr.CodeInvalidParam {
		t.Fatalf(color.Red("goldCount<=0: want CodeInvalidParam, got %v"), k.GetLastSerr())
	}
}

func TestTownInvestUnknownPort(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	// goldCount in range so the port gate (not the param gate) is what rejects.
	k.ReqTownInvest(cms.FPortNo(999999), 100000)
	if k.GetLastSerr() != serr.CodeInvalidParam {
		t.Fatalf(color.Red("unknown port: want CodeInvalidParam, got %v"), k.GetLastSerr())
	}
}
