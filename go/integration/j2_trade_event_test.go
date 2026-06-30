//go:build integration

package integration

import (
	"context"
	"fmt"
	"math"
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
	"fs1/proto/l2c"
)

// TestJ2_TradeEventRealmdToPortStatus is the cross-process trade 시세 PHASE-5 (market events)
// scenario. The in-process unit tests drive RunTradeEventCycle / the mean-reversion override / the
// impact mod directly with a scripted RNG; this proves the SAME pipeline end to end across THREE
// real processes (test process + lobbyd + realmd) against the dev Redis/MySQL — i.e. that the realmd
// CRON actually wires the event task in:
//
//	realmd's scheduled job fires (a FAST "@every 1s" cron, with occurrence+retention forced to
//	100% via a temp cvar so the event task deterministically raises an event on every
//	(port≥2, goods) — events are otherwise a 0.1% dice that won't fire in a poll window) →
//	RunTradeEventCycle writes the (port,goods) event type into the REAL Redis hash
//	tradeEvents:{server}:{port}, and the SAME fire's mean-reversion override forces that goods'
//	시세 into the event's cvar band → realmd is killed to freeze → a docked kaiju bot's
//	trade/port_status reports BOTH the banded percent AND the active EventType on co.FPortGoods.
//
// What this catches that the unit tests can't: a cron that never calls RunTradeEventCycle, a wrong
// Redis key/encoding for the event hash, the override not consuming the per-fire event snapshot, or
// computePortGoods not surfacing EventType on the wire.
//
// RACE-FREE: realmd is KillNow'd before the port_status read, so no concurrent writer can move the
// percent or the event between realmd's write and lobbyd's read.
func TestJ2_TradeEventRealmdToPortStatus(t *testing.T) {
	h := harness.New(t)
	defer h.Teardown()

	// THIS-process runtime: cms + ocean + Redis (same bootstrap as J1; the test reads the event
	// hash + percent straight from the dev Redis the subprocesses share).
	if err := cms.Init("", "kr"); err != nil {
		t.Fatalf("cms.Init: %v", err)
	}
	genv.LoadOceanData()
	if err := wredis.Init(&wredis.FConfig{Addr: "localhost:6379"}); err != nil {
		t.Fatalf("wredis.Init: %v", err)
	}
	defer wredis.Close()

	ctx := context.Background()

	// Target: a buy-market-tradable goods at a port≥2 (settlement port 1 is event/mean-rev excluded)
	// with a valid band, reachable so the bot can dock. The event cycle uses the SAME port/goods guard
	// as the mean reversion, so this picker's preconditions match what realmd will event.
	port, goods, dockX, dockY, _, _ := j1FindMeanRevertingTradablePort(t)
	if port == nil {
		t.Skip("no reachable port≥2 with a buy-tradable goods having a non-degenerate 시세 band")
	}

	// spawn lobbyd (gatewayd not needed; cache off so the re-login reloads the DB-seeded dock — see J1).
	lobbydPort := harness.NextPort()
	gconf.RequiredVersions[cms.ClientPlatformBot] = [3]int{1, 0, 0}
	h.Spawn("lobbyd", bins(h).Lobbyd,
		[]string{
			fmt.Sprintf("LD_USER_BINDADDR=:%d", lobbydPort),
			"LD_SQFLAKE_NODEID=1",
			"LD_USER_CACHE_ENABLED=false",
		},
		fmt.Sprintf("http://127.0.0.1:%d/health", lobbydPort),
		20*time.Second,
	)
	lobbydURL := fmt.Sprintf("http://127.0.0.1:%d", lobbydPort)

	k, err := harness.PrepareDevToPlay(lobbydURL)
	if err != nil {
		t.Fatalf("PrepareDevToPlay: %v", err)
	}
	defer harness.RemoveKaijuFromDb(t, k)

	serverId := j1ReadUserServerId(t, k.NumUserId())
	// Keep the server population at CcuBase so realmd recomputes this server every fire (a fresh user
	// is population 1, which realmd's fan-out still recomputes, but CcuBase keeps parity with J1).
	j1UpsertServerPopulation(t, serverId, j1MeanReversionPopulation)

	// Dock the fleet at the target port (DIRECT MySQL UPDATE) + re-login so a fresh session reloads it.
	fleetIdx := j1FirstFleetIdx(t)
	j1DockFleet(t, k.NumUserId(), int32(fleetIdx), dockX, dockY)
	k.Logout()
	if err := k.GetLastErr(); err != nil {
		t.Fatalf("logout before re-login: %v", err)
	}
	k.DevLogin(k.DevAccount(), k.DevPassword())
	if err := k.GetLastErr(); err != nil {
		t.Fatalf("re-login: %v", err)
	}
	k.ReqStatus()
	if err := k.GetLastErr(); err != nil {
		t.Fatalf("ReqStatus after re-login: %v", err)
	}

	// Seed the percent at 100 — OUTSIDE every event band (Soar 130-200 / Slump 50-80 / Shortage
	// 110-180 / Glut 60-90), so once the override fires the percent MOVES into the active event's band,
	// detectable as "left 100 AND landed in the band".
	key := fmt.Sprintf("tradePricePercents:%d:%d", int(serverId), int(port.No))
	field := fmt.Sprintf("%d", int(goods.No))
	if err := wredis.HSet(ctx, key, field, "100"); err != nil {
		t.Fatalf("seed 시세 percent: %v", err)
	}
	evKey := fmt.Sprintf("tradeEvents:%d:%d", int(serverId), int(port.No))

	// Fast-cron cvar with occurrence + retention forced to 100% so the FIRST fire raises a (stable)
	// event on the target goods and the override forces its 시세 into the event band.
	cvarPath := j2WriteFastEventCvar(t)

	realmdPort := harness.NextPort()
	realmd := h.Spawn("realmd", bins(h).Realmd,
		[]string{
			fmt.Sprintf("RM_ADMIN_BINDADDR=:%d", realmdPort),
			fmt.Sprintf("RM_CVAR_FILE=%s", cvarPath),
			"RM_SCHEDULE_SERVERLISTREFRESHSEC=2",
		},
		fmt.Sprintf("http://127.0.0.1:%d/readyz", realmdPort),
		15*time.Second,
	)

	// Poll until the event task has (a) written a valid event type (1..4) to the event hash AND
	// (b) the override has forced the 시세 into THAT type's band. The type is RNG-picked (1/4), so the
	// test reads the stored type and checks the percent against its band — never a fixed type/value.
	var evType int
	var bandLo, bandHi int
	deadline := time.Now().Add(25 * time.Second)
	for time.Now().Before(deadline) {
		etRaw, etErr := wredis.HGet(ctx, evKey, field)
		if etErr == nil {
			if parsed, perr := strconv.Atoi(etRaw); perr == nil {
				if lo, hi, ok := j2EventBand(parsed); ok {
					pf := j1ReadPercentFloat(t, ctx, key, field)
					if pf != 100 && pf >= float64(lo) && pf <= float64(hi) {
						evType, bandLo, bandHi = parsed, lo, hi
						break
					}
				}
			}
		}
		time.Sleep(250 * time.Millisecond)
	}
	if evType == 0 {
		t.Fatalf("realmd did not raise an event at %s field %s and force the 시세 into its band within timeout", evKey, field)
	}

	// Freeze: kill realmd so nothing moves the event/percent between here and lobbyd's read.
	realmd.KillNow()

	pFloat := j1ReadPercentFloat(t, ctx, key, field)
	if pFloat < float64(bandLo) || pFloat > float64(bandHi) {
		t.Fatalf("post-freeze 시세 %v escaped the active event band [%d,%d] (type %d)", pFloat, bandLo, bandHi, evType)
	}
	pWire := int32(math.Round(pFloat))

	// lobbyd port_status must report the SAME banded percent AND the active EventType on the wire.
	k.ReqTradePortStatus(port.No)
	if err := k.GetLastErr(); err != nil {
		t.Fatalf("trade/port_status: %v", err)
	}
	resp, ok := k.LastL2cPacket().(*l2c.FTradePortStatus)
	if !ok {
		t.Fatal("trade/port_status: unexpected packet type")
	}
	var sawGoods bool
	for _, g := range resp.Goods {
		if g.GoodsNo != goods.No {
			continue
		}
		sawGoods = true
		if g.Percent != pWire {
			t.Fatalf("port_status percent for goods %d: want banded %d, got %d", int(goods.No), pWire, g.Percent)
		}
		if int(g.EventType) != evType {
			t.Fatalf("port_status EventType for goods %d: want stored type %d, got %d", int(goods.No), evType, int(g.EventType))
		}
	}
	if !sawGoods {
		t.Fatalf("goods %d missing from its own market port_status", int(goods.No))
	}

	_ = os.Remove(cvarPath)
}

// j2EventBand maps a stored trade-event type (1..4) to its 시세 band [lo,hi]. Mirrors the shipped
// default_cvar.yml tradeEvent bands (Soar/Slump/Shortage/Glut) — the same values cvar/
// trade_event_cvar_test.go pins, and the same J2 forces via the fast-event cvar (which rewrites only
// the probabilities + cron, NOT the bands). ok is false for an unknown/None type.
func j2EventBand(evType int) (lo, hi int, ok bool) {
	switch evType {
	case 1: // Soar (폭등)
		return 130, 200, true
	case 2: // Slump (폭락)
		return 50, 80, true
	case 3: // Shortage (품귀)
		return 110, 180, true
	case 4: // Glut (과잉)
		return 60, 90, true
	default:
		return 0, 0, false
	}
}

// j2WriteFastEventCvar copies lobbyd's default_cvar.yml and rewrites it for the phase-5 event pipeline
// test: (1) schedule.cron → "@every 1s" so realmd fires every second; (2) tradeEvent.occurProbBp →
// 10000 so the FIRST fire's event task raises an event on every eligible (port,goods) — events are a
// 0.1% dice in production and would not fire within a poll window; (3) tradeEvent.retainProbBp → 10000
// so once raised the event is KEPT every fire (stable type, so the band assertion is deterministic).
// Only these three values change; the event BANDS and the loader's other validations (clientCacheJsons
// vs cms enums) are preserved, so the stored type's band still matches j2EventBand. Each key is unique
// under tradePricePercent.schedule — assert exactly one match so a future rename fails loudly here.
func j2WriteFastEventCvar(t *testing.T) string {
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
		// Target the SCHEDULE cron specifically (`schedule:` immediately followed by `cron:`): phase 6
		// added a second cron under tradePricePercent.portLevelExpDecay, so a bare `cron:` match would
		// hit two keys and false-fail the "exactly 1" guard.
		{regexp.MustCompile(`(schedule:\s*cron:\s*)"[^"]*"`), `${1}"@every 1s"`},
		{regexp.MustCompile(`occurProbBp:\s*\d+`), "occurProbBp: 10000"},
		{regexp.MustCompile(`retainProbBp:\s*\d+`), "retainProbBp: 10000"},
	} {
		if n := len(sub.re.FindAll(out, -1)); n != 1 {
			t.Fatalf("expected exactly 1 %q match in default_cvar.yml, found %d — fast-event override ambiguous", sub.re.String(), n)
		}
		out = sub.re.ReplaceAll(out, []byte(sub.rep))
	}
	f, err := os.CreateTemp(t.TempDir(), "j2_cvar_*.yml")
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
