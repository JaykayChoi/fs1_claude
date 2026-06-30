//go:build integration

package integration

import (
	"context"
	"fmt"
	"os"
	"path/filepath"
	"regexp"
	"strconv"
	"testing"
	"time"

	_ "github.com/go-sql-driver/mysql"

	"fs1/cms"
	"fs1/common/wredis"
	"fs1/integration/harness"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
)

// j3DecayPopulation — population forced onto the bot's servers row so realmd's per-server fan-out
// picks the server up (decay does not use CCU, but the server-list provider only iterates rows with
// a live population; a fresh user is population 1, which is enough but we set it explicitly).
const j3DecayPopulation = 1000

// j3SeedExp — the commerce exp we seed in REAL Redis for the target port (the lv10 threshold from
// CmsPortLevelTable). The decay job must pull it DOWN and drop the level below 10.
const j3SeedExp = 4500
const j3SeedLevel = 10

// TestJ3_PortLevelExpDecay_RealmdDropsCommerce is the phase-6 cross-process scenario: it proves the
// PortLevel commerce-exp DECAY realmd cron job end to end across the test process + lobbyd + realmd
// against the dev Redis/MySQL:
//
//	a bot creates a real user+server (so realmd's per-server fan-out has a row) → the test seeds a
//	HIGH commerce {level 10, exp 4500} for a non-settlement port in REAL Redis → realmd's decay job
//	(overridden to a FAST "@every 1s" cron + a strong permille via a temp cvar) fires → it lowers the
//	exp and recomputes the level DOWNWARD in Redis → realmd is killed to freeze the value → the test
//	asserts exp < seed, level < 10, and that the stored level is consistent with the stored exp
//	(genv.CommerceLevelForExp).
//
// Decay is deterministic (no RNG); the test asserts MOVEMENT (exp dropped) + level-drop + level/exp
// consistency rather than an exact value (the number of fires within the poll window varies).
func TestJ3_PortLevelExpDecay_RealmdDropsCommerce(t *testing.T) {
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

	// Pick any non-settlement CMS port (No >= 2) — the decay job iterates them all; we seed exactly
	// one and assert it drops. Settlement port 1 is excluded by the cycle.
	port := j3FirstNonSettlementPort(t)

	// --- spawn lobbyd + a bot so a real user+server row exists for realmd's fan-out. ---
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
	j1UpsertServerPopulation(t, serverId, j3DecayPopulation)

	// --- Seed a HIGH commerce {level, exp} for the target port in REAL Redis (the value decay lowers). ---
	commerceKey := fmt.Sprintf("townCommerce:%d:%d", int(serverId), int(port.No))
	if err := wredis.HSet(ctx, commerceKey, "level", strconv.Itoa(j3SeedLevel)); err != nil {
		t.Fatalf("seed commerce level: %v", err)
	}
	if err := wredis.HSet(ctx, commerceKey, "exp", strconv.Itoa(j3SeedExp)); err != nil {
		t.Fatalf("seed commerce exp: %v", err)
	}

	// --- spawn realmd pointed at a cvar with a FAST decay cron + strong permille. ---
	cvarPath := j3WriteFastDecayCvar(t)
	realmdPort := harness.NextPort()
	realmd := h.Spawn("realmd", bins(h).Realmd,
		[]string{
			fmt.Sprintf("RM_ADMIN_BINDADDR=:%d", realmdPort),
			fmt.Sprintf("RM_CVAR_FILE=%s", cvarPath),
			"RM_SCHEDULE_SERVERLISTREFRESHSEC=2",
		},
		fmt.Sprintf("http://127.0.0.1:%d/readyz", realmdPort), 15*time.Second)

	// --- Wait for the decay job to LOWER the seeded exp, then freeze (kill realmd) and assert. ---
	if !j3WaitExpDropped(t, ctx, commerceKey, j3SeedExp, 25*time.Second) {
		t.Fatalf("commerce exp at %s did not drop from seed %d within timeout", commerceKey, j3SeedExp)
	}
	realmd.KillNow()

	finalLevel := j3ReadCommerceField(t, ctx, commerceKey, "level")
	finalExp := j3ReadCommerceField(t, ctx, commerceKey, "exp")
	if finalExp >= j3SeedExp {
		t.Fatalf("decay did not lower exp: seed %d, final %d", j3SeedExp, finalExp)
	}
	if finalExp < 0 {
		t.Fatalf("decay produced negative exp: %d", finalExp)
	}
	if finalLevel >= j3SeedLevel {
		t.Fatalf("decay did not drop level: seed lv%d, final lv%d (exp %d)", j3SeedLevel, finalLevel, finalExp)
	}
	// The stored level MUST match what the exp recomputes to (SetCommerce always writes them together).
	if want := genv.CommerceLevelForExp(finalExp); finalLevel != want {
		t.Fatalf("stored level lv%d disagrees with exp %d (recomputes to lv%d)", finalLevel, finalExp, want)
	}

	_ = os.Remove(cvarPath)
}

// j3FirstNonSettlementPort returns the lowest-No CMS port with No >= 2 (settlement port 1 is decay-
// excluded). cms.Init must have run.
func j3FirstNonSettlementPort(t *testing.T) *cms.FPortRow {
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

// j3WriteFastDecayCvar copies lobbyd's default_cvar.yml and rewrites the phase-6 decay block for the
// test: portLevelExpDecay.cron → "@every 1s" (realmd fires every second) and permille → 500 (=0.5,
// so each fire halves the exp — a decisive, fast level drop within the poll window). Only these two
// values change; every other validation (clientCacheJsons vs cms enums) is preserved. Anchored on
// `portLevelExpDecay:\s*cron:` so it targets the DECAY cron, NOT the mean-reversion schedule.cron.
func j3WriteFastDecayCvar(t *testing.T) string {
	t.Helper()
	src, err := os.ReadFile("../lobbyd/config/default_cvar.yml")
	if err != nil {
		t.Fatalf("read default_cvar.yml: %v", err)
	}
	out := src
	for _, sub := range []struct {
		re  *regexp.Regexp
		rep string
	}{
		{regexp.MustCompile(`(portLevelExpDecay:\s*cron:\s*)"[^"]*"`), `${1}"@every 1s"`},
		// Scope the permille rewrite UNDER portLevelExpDecay: (?s) makes . span newlines, .*? stops
		// at the FIRST permille after the block header — so it no longer depends on "exactly one
		// permille in the whole yaml" (the n!=1 guard stays as a belt-and-suspenders).
		{regexp.MustCompile(`(?s)(portLevelExpDecay:.*?permille:\s*)\d+`), "${1}500"},
	} {
		if n := len(sub.re.FindAll(out, -1)); n != 1 {
			t.Fatalf("expected exactly 1 %q match in default_cvar.yml, found %d — fast-decay override ambiguous", sub.re.String(), n)
		}
		out = sub.re.ReplaceAll(out, []byte(sub.rep))
	}
	f, err := os.CreateTemp(t.TempDir(), "j3_cvar_*.yml")
	if err != nil {
		t.Fatalf("create temp cvar: %v", err)
	}
	if _, err := f.Write(out); err != nil {
		t.Fatalf("write temp cvar: %v", err)
	}
	if err := f.Close(); err != nil {
		t.Fatalf("close temp cvar: %v", err)
	}
	abs, err := filepath.Abs(f.Name())
	if err != nil {
		t.Fatalf("abs temp cvar path: %v", err)
	}
	return abs
}

// j3WaitExpDropped polls the commerce exp field until it is below the seeded value (decay observed)
// or the timeout elapses. Decay is deterministic, so any observed drop proves the job ran.
func j3WaitExpDropped(t *testing.T, ctx context.Context, key string, seed int32, timeout time.Duration) bool {
	t.Helper()
	deadline := time.Now().Add(timeout)
	for time.Now().Before(deadline) {
		raw, err := wredis.HGet(ctx, key, "exp")
		if err == nil {
			if v, perr := strconv.Atoi(raw); perr == nil && int32(v) < seed {
				return true
			}
		}
		time.Sleep(250 * time.Millisecond)
	}
	return false
}

// j3ReadCommerceField reads one int field (level|exp) from the commerce hash in REAL Redis.
func j3ReadCommerceField(t *testing.T, ctx context.Context, key, field string) int32 {
	t.Helper()
	raw, err := wredis.HGet(ctx, key, field)
	if err != nil {
		t.Fatalf("read commerce %s/%s: %v", key, field, err)
	}
	v, perr := strconv.Atoi(raw)
	if perr != nil {
		t.Fatalf("parse commerce %s %q: %v", field, raw, perr)
	}
	return int32(v)
}
