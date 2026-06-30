//go:build integration

package integration

import (
	"context"
	"fmt"
	"strconv"
	"testing"
	"time"

	_ "github.com/go-sql-driver/mysql"

	"fs1/cms"
	"fs1/common/wredis"
	"fs1/integration/harness"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/proto/l2c"
)

// TestJ4_TownInvest_EndToEnd is the phase-6 town/invest cross-process scenario: it proves the gold-
// consuming invest endpoint end to end across the test process + lobbyd against the dev Redis/MySQL:
//
//	a bot funds gold → calls /secure/town/invest for a non-settlement port → lobbyd CHARGES the gold
//	(real MySQL inventory tx) and raises the port's commerce exp + the user's per-port invest
//	accumulator in REAL Redis → the test asserts the gold debit, the response, and that the REAL Redis
//	townCommerce/townInvestAccum match the response (cross-process consistency) → a SECOND invest
//	ACCUMULATES the accumulator.
//
// The personal accumulator is DETERMINISTIC (= goldCount × InvestItemPointValue), so it is asserted
// exactly. The commerce EXP depends on the live server CCU (the divisor), so it is asserted only as
// ">0 and the stored value equals the response value and the level is consistent" — never an exact
// number. The min/max + insufficient-gold REJECT paths are covered by the in-process route tests
// (lobbyd/town_test.go); this scenario is the cross-process happy path the in-process tests cannot prove.
func TestJ4_TownInvest_EndToEnd(t *testing.T) {
	h := harness.New(t)
	defer h.Teardown()

	if err := cms.Init("", "kr"); err != nil {
		t.Fatalf("cms.Init: %v", err)
	}
	if err := wredis.Init(&wredis.FConfig{Addr: "localhost:6379"}); err != nil {
		t.Fatalf("wredis.Init: %v", err)
	}
	defer wredis.Close()
	ctx := context.Background()

	port := j3FirstNonSettlementPort(t) // any port No>=2 (invest needs no settlement exclusion, but use a real port)

	// --- spawn lobbyd + a bot (invest is a direct lobbyd endpoint — no realmd, no fleet docking). ---
	lobbydPort := harness.NextPort()
	gconf.RequiredVersions[cms.ClientPlatformBot] = [3]int{1, 0, 0}
	h.Spawn("lobbyd", bins(h).Lobbyd,
		[]string{fmt.Sprintf("LD_USER_BINDADDR=:%d", lobbydPort), "LD_SQFLAKE_NODEID=1"},
		fmt.Sprintf("http://127.0.0.1:%d/health", lobbydPort), 20*time.Second)
	lobbydURL := fmt.Sprintf("http://127.0.0.1:%d", lobbydPort)

	k, err := harness.PrepareDevToPlay(lobbydURL)
	if err != nil {
		t.Fatalf("PrepareDevToPlay: %v", err)
	}
	defer harness.RemoveKaijuFromDb(t, k)

	serverId := j1ReadUserServerId(t, k.NumUserId())

	// Fund gold generously (the dev cheat route updates lobbyd's store + DB together).
	k.CheatItem(cms.ItemNoGold, 100_000_000)
	if err := k.GetLastErr(); err != nil {
		t.Fatalf("cheat gold: %v", err)
	}

	// goldCount inside the fresh-user band: accum 0 ⇒ min = InvestMinBase (50000), max = min ×
	// InvestMaxMultiple. 600000 is comfortably in range and not at a cap.
	const goldCount int64 = 600_000
	investValue := goldCount * int64(cms.InvestItemPointValue)

	commerceKey := fmt.Sprintf("townCommerce:%d:%d", int(serverId), int(port.No))
	accumKey := fmt.Sprintf("townInvestAccum:%d:%d", int(serverId), k.NumUserId())

	goldBefore := k.CountItem(cms.ItemNoGold)
	k.ReqTownInvest(port.No, goldCount)
	if err := k.GetLastErr(); err != nil {
		t.Fatalf("town/invest: %v", err)
	}
	resp, ok := k.LastL2cPacket().(*l2c.FTownInvest)
	if !ok {
		t.Fatal("town/invest: unexpected packet type")
	}

	// Gold debited EXACTLY goldCount.
	if got := goldBefore - k.CountItem(cms.ItemNoGold); got != int(goldCount) {
		t.Fatalf("gold debit: want %d, got %d", goldCount, got)
	}
	// Response: exp gained (>0), level consistent with exp, accum == investValue (deterministic).
	if resp.Exp <= 0 {
		t.Fatalf("invest: response Exp = %d, want > 0", resp.Exp)
	}
	if want := genv.CommerceLevelForExp(resp.Exp); resp.Level != want {
		t.Fatalf("invest: response Level %d disagrees with Exp %d (recomputes to %d)", resp.Level, resp.Exp, want)
	}
	if int64(resp.Accum) != investValue {
		t.Fatalf("invest: response Accum = %d, want %d", int64(resp.Accum), investValue)
	}

	// REAL Redis matches the response (cross-process consistency).
	if exp := j4ReadInt(t, ctx, commerceKey, "exp"); exp != int64(resp.Exp) {
		t.Fatalf("real-Redis townCommerce exp = %d, response Exp = %d", exp, resp.Exp)
	}
	if lv := j4ReadInt(t, ctx, commerceKey, "level"); lv != int64(resp.Level) {
		t.Fatalf("real-Redis townCommerce level = %d, response Level = %d", lv, resp.Level)
	}
	if acc := j4ReadInt(t, ctx, accumKey, strconv.Itoa(int(port.No))); acc != investValue {
		t.Fatalf("real-Redis townInvestAccum = %d, want %d", acc, investValue)
	}

	// --- Second invest ACCUMULATES the personal accumulator (deterministic: +investValue). ---
	k.ReqTownInvest(port.No, goldCount)
	if err := k.GetLastErr(); err != nil {
		t.Fatalf("town/invest #2: %v", err)
	}
	resp2, ok := k.LastL2cPacket().(*l2c.FTownInvest)
	if !ok {
		t.Fatal("town/invest #2: unexpected packet type")
	}
	if int64(resp2.Accum) != 2*investValue {
		t.Fatalf("invest #2 accum: want %d (accumulated), got %d", 2*investValue, int64(resp2.Accum))
	}
	if acc := j4ReadInt(t, ctx, accumKey, strconv.Itoa(int(port.No))); acc != 2*investValue {
		t.Fatalf("real-Redis townInvestAccum after #2 = %d, want %d", acc, 2*investValue)
	}
	// Exp is monotonic non-decreasing (it rose or hit the cap); never below the first invest.
	if resp2.Exp < resp.Exp {
		t.Fatalf("invest #2 exp %d < first invest exp %d (should accumulate or cap)", resp2.Exp, resp.Exp)
	}
}

// j4ReadInt reads one int field from a Redis hash in REAL Redis (helper local to this scenario).
func j4ReadInt(t *testing.T, ctx context.Context, key, field string) int64 {
	t.Helper()
	raw, err := wredis.HGet(ctx, key, field)
	if err != nil {
		t.Fatalf("read %s/%s: %v", key, field, err)
	}
	v, perr := strconv.ParseInt(raw, 10, 64)
	if perr != nil {
		t.Fatalf("parse %s/%s %q: %v", key, field, raw, perr)
	}
	return v
}
