//go:build integration

package integration

import (
	"context"
	"database/sql"
	"fmt"
	"math"
	"os"
	"path/filepath"
	"regexp"
	"strconv"
	"testing"
	"time"

	_ "github.com/go-sql-driver/mysql"

	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/wredis"
	"fs1/integration/harness"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/world/wfleet"
	"fs1/proto/l2c"
)

// j1DSN — the dev MySQL DSN for this scenario's direct probes/seeds. Mirrors the
// constant in harness/cleanup.go + db_helper_test.go (harness keeps it unexported);
// integration tests are gated to the local dev `localhost:3306` by the build tag.
const j1DSN = "root:sq123$@tcp(localhost:3306)/fs1_game?parseTime=true&loc=Local&clientFoundRows=true&timeout=2s"

// j1MeanReversionPopulation — the CCU we force onto the bot's servers.population row so realmd's
// per-server 시세 mean reversion runs at the cvar CcuBase (1000 ⇒ ccuFactor ×1.0, baseline step
// probability). A fresh user only bumps population to 1, which would clamp ccuFactor to
// its floor and shrink the per-tick movement — overwriting to CcuBase keeps the mean reversion lively
// so a (port,goods) percent reliably moves within the fast-cron poll window.
const j1MeanReversionPopulation = 1000

// TestJ1_TradePricePercentMeanReversion_RealmdToBuySell is the FIRST cross-process trade scenario: it
// proves the full Phase-2 시세 flow end to end across THREE real processes (the test
// process + lobbyd + realmd) against the dev Redis/MySQL:
//
//	realmd's scheduled job fires (overridden to a FAST "@every 1s" cron via a temp cvar
//	file + RM_CVAR_FILE) → it moves a (port≥2, goods) 시세 percent in REAL Redis → realmd
//	is killed to freeze the percent → a kaiju bot, docked at that port by DIRECT MySQL
//	seed, BUYS and SELLS the goods through lobbyd, and the charged/credited gold totals
//	equal the authoritative totals computed in THIS process via genv.TradeWorldStore (reading
//	the SAME Redis) at the moved percent.
//
// RACE-FREE: realmd is KillNow'd before the buy/sell, so no concurrent writer can move the
// percent between lobbyd's read and the test's GetBuyTotal/GetSellTotal read — both see the
// one frozen value P.
//
// DOCKING: the in-process trade tests park the fleet via the real fleet API
// (parkFleetAtDock → fleet.SetNowFn), but SetNowFn is IN-PROCESS only and cannot reach a
// subprocess lobbyd. So the fleet is docked by a DIRECT MySQL UPDATE of its row, and a
// RE-LOGIN forces lobbyd to reload the fleet from that row (a fresh login's session store
// is empty, so /fleet/status loads from DB; the SAME session would keep the cached
// homestead fleet and never see the seed — handleStatus only loads when Store().Fleet==nil).
func TestJ1_TradePricePercentMeanReversion_RealmdToBuySell(t *testing.T) {
	h := harness.New(t)
	defer h.Teardown()

	// --- THIS-process runtime: cms + ocean + Redis. genv.TradeWorldStore (the authoritative
	//     total calculator) reads the percent from the wredis singleton, so the test
	//     process must Init it to the same dev Redis lobbyd/realmd use. cms + ocean back
	//     findReachableTradablePort (port/goods/dock pick). ---
	if err := cms.Init("", "kr"); err != nil {
		t.Fatalf("cms.Init: %v", err)
	}
	genv.LoadOceanData()
	if err := wredis.Init(&wredis.FConfig{Addr: "localhost:6379"}); err != nil {
		t.Fatalf("wredis.Init: %v", err)
	}
	defer wredis.Close()

	ctx := context.Background()

	// --- Pick a target: a BUY-market-tradable goods at a port≥2 (settlement port 1 is
	//     excluded from the mean reversion), reachable so a docked fleet can trade, with a VALID,
	//     NON-DEGENERATE 시세 band (lower>0, upper>lower) so the mean reversion can actually move it
	//     and a non-100 seed exists inside the band. ---
	port, goods, dockX, dockY, lower, upper := j1FindMeanRevertingTradablePort(t)
	if port == nil {
		t.Skip("no reachable port≥2 with a buy-tradable goods having a non-degenerate 시세 band")
	}

	// Seed STRICTLY INSIDE the band (the midpoint), off the pivot 100 — NOT at a band edge.
	// WHY (was flaky at the upper edge): the mean reversion pulls toward the pivot 100, and at a
	// band edge an away-from-pivot roll CLAMPS in place (reads as "no move"). Worse, a goods whose
	// band is entirely BELOW 100 (e.g. [50,80]) reverts UPWARD, so a seed at the UPPER edge is
	// pulled straight into the clamp and never moves at all — a systematic (not flaky) stall. The
	// midpoint always has room to move in EITHER direction, so any single cycle produces a
	// detectable change, regardless of whether the band sits above or below the pivot.
	seedPercent := (lower + upper) / 2
	if seedPercent == 100 {
		// Symmetric band around the pivot (lower+upper == 200): at exactly 100 the mean reversion
		// only adds tiny ± noise (can round to no move). Bias halfway toward the upper edge — still
		// strictly inside (upper > 100 here, so this is in (100, upper)).
		seedPercent = 100 + (upper-100)/2
	}

	// --- spawn lobbyd (gatewayd not needed: PrepareDevToPlay hits lobbyd directly, per a1). ---
	lobbydPort := harness.NextPort()
	gconf.RequiredVersions[cms.ClientPlatformBot] = [3]int{1, 0, 0} // before the first kaiju call (a1 pattern)
	h.Spawn("lobbyd", bins(h).Lobbyd,
		[]string{
			fmt.Sprintf("LD_USER_BINDADDR=:%d", lobbydPort),
			"LD_SQFLAKE_NODEID=1",
			// Disable the cross-session per-account store cache (config key user.cache.enabled).
			// onLogin reattaches the cached store by AccountId, so WITHOUT this the re-login below
			// reuses the first login's in-memory homestead fleet and never reloads the DB-seeded
			// dock → the buy fails PortTooFar. With the cache off, GetStore returns a fresh store on
			// re-login, so /fleet/status loads the seeded docked fleet from DB. A supported env
			// override (not a production-code change); the DB-seed dock is the only practical way to
			// place a fleet at a far port for a SUBPROCESS lobbyd (fleet.SetNowFn is in-process only,
			// and at the fleet's per-fleet sea speed sailing there via the real fleet API takes minutes).
			"LD_USER_CACHE_ENABLED=false",
		},
		fmt.Sprintf("http://127.0.0.1:%d/health", lobbydPort),
		20*time.Second,
	)
	lobbydURL := fmt.Sprintf("http://127.0.0.1:%d", lobbydPort)

	// --- bot: devLogin + nickname + status (creates user + default fleet at homestead). ---
	k, err := harness.PrepareDevToPlay(lobbydURL)
	if err != nil {
		t.Fatalf("PrepareDevToPlay: %v", err)
	}
	defer harness.RemoveKaijuFromDb(t, k)

	// The user's server_id is the authority for every 시세 read (lobbyd uses s.ServerId();
	// the test must use the SAME id for the Redis key + GetBuyTotal). Read it straight from
	// the row rather than trusting an in-memory mirror.
	serverId := j1ReadUserServerId(t, k.NumUserId())

	// Force the bot's servers row population to CcuBase so realmd's per-server mean reversion runs at
	// ccuFactor ×1.0 (a fresh user is population 1). realmd fans out over the servers table,
	// so this row must exist with a live population for the target server to be recomputed.
	j1UpsertServerPopulation(t, serverId, j1MeanReversionPopulation)

	// --- Dock the FirstFleet at the target port by DIRECT MySQL UPDATE, then RE-LOGIN so a
	//     fresh (empty-store) session reloads the docked fleet from DB. pos==target makes the
	//     fleet stationary (IsFleetDockedAtPort: not moving + within FLEET_PORT_ENTER_MAX_TILES
	//     of the marker); the dock tile is navigable (TrySnapToNavigable) so the on-load
	//     repair snap is a no-op. ---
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
	k.ReqStatus() // fresh session ⇒ /fleet/status loads the docked fleet from the seeded row
	if err := k.GetLastErr(); err != nil {
		t.Fatalf("ReqStatus after re-login: %v", err)
	}

	// Sanity: confirm lobbyd actually loaded the seeded dock (not a stale cached homestead
	// fleet). A mismatch here is the precise diagnosis for a later PortTooFar on buy.
	if parked := k.GetFleet().MapByIdx[fleetIdx]; parked == nil {
		t.Fatalf("fleet idx %d missing after re-login reload", int(fleetIdx))
	} else if parked.PosX != dockX || parked.PosY != dockY {
		t.Fatalf("fleet not at seeded dock after re-login: want (%d,%d), lobbyd loaded (%d,%d) — store cache masking the DB seed?",
			dockX, dockY, parked.PosX, parked.PosY)
	}

	// Fund gold generously via the dev cheat route (HTTP) — updates lobbyd's session store +
	// DB together, so no reload is needed. Covers any buyTotal at the recomputed percent.
	k.CheatItem(cms.ItemNoGold, 100_000_000)
	if err := k.GetLastErr(); err != nil {
		t.Fatalf("cheat gold: %v", err)
	}

	// --- Seed the STARTING percent in REAL Redis (the value realmd's mean reversion will move). ---
	key := fmt.Sprintf("tradePricePercents:%d:%d", int(serverId), int(port.No))
	field := fmt.Sprintf("%d", int(goods.No))
	if err := wredis.HSet(ctx, key, field, fmt.Sprintf("%d", seedPercent)); err != nil {
		t.Fatalf("seed 시세 percent: %v", err)
	}

	// --- Write a temp cvar file = a copy of lobbyd's default_cvar.yml with ONLY the schedule.cron
	//     replaced by "@every 1s" (robfig cron v3 default parser supports @every; other fields,
	//     incl. clientCacheJsons which the loader validates against cms enums, are preserved). ---
	cvarPath := j1WriteFastCronCvar(t)

	// --- spawn realmd pointed at the fast cvar (RM_CVAR_FILE, absolute ⇒ used as-is) with a
	//     fast server-list refresh so the seeded population is picked up quickly. realmd runs
	//     from its SourceDir so cms (../cms/data) loads normally; /readyz proves wredis+wdb. ---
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

	// --- Wait for the mean reversion to MOVE the seeded percent (RNG ⇒ assert MOVEMENT, not a value).
	//     The job fires ~1/s; over the poll window a step is overwhelmingly likely. ---
	// 45s window: realmd processes ALL servers sequentially per fire (runPerServer loops the whole
	// servers snapshot), and under the fast cvar each server's cycle moves ~every (port,goods) — a
	// few seconds of Redis writes. As the dev `servers` table accumulates rows across test runs, the
	// bot's server (processed in turn) gets fewer cycles per fire, so a tight window could miss it.
	// 45s comfortably covers several full fan-out rounds; the inner -test.timeout is 900s.
	moved := j1WaitPercentMoved(t, ctx, key, field, seedPercent, 45*time.Second)
	if !moved {
		t.Fatalf("시세 percent at %s field %s did not move from seed %d within timeout", key, field, seedPercent)
	}

	// --- Freeze it: kill realmd so no writer can move the percent between lobbyd's read and
	//     the test's authoritative read (race-free), then snapshot the FINAL percent P. ---
	realmd.KillNow()
	// The stored percent is a FLOAT (the mean reversion accumulates fractional moves); parse it
	// as a float and derive the WIRE int the way lobbyd's GetPercent does (half-away-from-zero
	// round) for the port_status compare below.
	pFloat := j1ReadPercentFloat(t, ctx, key, field)
	pWire := int32(math.Round(pFloat))
	if pFloat == float64(seedPercent) {
		t.Fatalf("final percent %v unexpectedly equals seed (movement lost)", pFloat)
	}
	if pFloat < float64(lower) || pFloat > float64(upper) {
		t.Fatalf("recomputed percent %v escaped band [%d,%d]", pFloat, lower, upper)
	}

	// --- lobbyd must report the SAME recomputed percent P through port_status. ---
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
		if g.GoodsNo == goods.No {
			sawGoods = true
			if g.Percent != pWire {
				t.Fatalf("port_status percent for goods %d: want recomputed %d, got %d", int(goods.No), pWire, g.Percent)
			}
		}
	}
	if !sawGoods {
		t.Fatalf("goods %d missing from its own market port_status", int(goods.No))
	}

	const count int32 = 3

	// --- BUY at the mean-reverted 시세: the authoritative total is computed HERE from the same Redis
	//     P (GetBuyTotal reads it), so it equals what lobbyd will charge. ---
	buyTotal := genv.TradeWorldStore.GetBuyTotal(ctx, serverId, port.No, goods.No, count)
	if buyTotal <= 0 {
		t.Skip("goods has no positive buy total at the recomputed percent")
	}
	goldBeforeBuy := k.CountItem(cms.ItemNoGold)
	cargoBeforeBuy := j1CargoAmount(k, fleetIdx, goods.ItemNo)

	k.ReqTradeBuy(port.No, goods.No, buyTotal, count)
	if err := k.GetLastErr(); err != nil {
		t.Fatalf("trade/buy at mean-reverted 시세: %v", err)
	}
	if got := goldBeforeBuy - k.CountItem(cms.ItemNoGold); got != int(buyTotal) {
		t.Fatalf("gold debit: want buyTotal %d (mean-reverted 시세), got %d", int(buyTotal), got)
	}
	if got := j1CargoAmount(k, fleetIdx, goods.ItemNo); got != cargoBeforeBuy+int64(count) {
		t.Fatalf("cargo after buy: want %d, got %d", cargoBeforeBuy+int64(count), got)
	}

	// Phase-4 trade impact: the buy must have RAISED the (port,goods) 시세 in REAL Redis
	// (best-effort post-commit, applied via the atomic Lua). realmd is dead so nothing else
	// moves it. The raw move can be sub-1%p, so assert the unrounded float. Guard on room
	// (pFloat < upper) so a percent already pinned at the band ceiling — where edge-damp
	// legitimately yields no move — does not false-fail. This assertion is what catches a
	// silently-no-op impact writer (e.g. a Go↔Lua ARGV mismatch).
	afterBuyRaw := j1ReadPercentFloat(t, ctx, key, field)
	if pFloat < float64(upper) && afterBuyRaw <= pFloat {
		t.Fatalf("trade impact: buy did not raise 시세 (room existed): %v -> %v", pFloat, afterBuyRaw)
	}
	if afterBuyRaw < float64(lower) || afterBuyRaw > float64(upper) {
		t.Fatalf("trade impact: post-buy 시세 %v escaped band [%d,%d]", afterBuyRaw, lower, upper)
	}

	// --- SELL at the mean-reverted 시세: credit must equal the authoritative GetSellTotal at P. ---
	sellTotal := genv.TradeWorldStore.GetSellTotal(ctx, serverId, port.No, goods.No, count)
	goldBeforeSell := k.CountItem(cms.ItemNoGold)
	cargoBeforeSell := j1CargoAmount(k, fleetIdx, goods.ItemNo)

	k.ReqTradeSell(port.No, goods.No, sellTotal, count)
	if err := k.GetLastErr(); err != nil {
		t.Fatalf("trade/sell at mean-reverted 시세: %v", err)
	}
	if got := k.CountItem(cms.ItemNoGold) - goldBeforeSell; got != int(sellTotal) {
		t.Fatalf("gold credit: want sellTotal %d (mean-reverted 시세), got %d", int(sellTotal), got)
	}
	if got := j1CargoAmount(k, fleetIdx, goods.ItemNo); got != cargoBeforeSell-int64(count) {
		t.Fatalf("cargo after sell: want %d, got %d", cargoBeforeSell-int64(count), got)
	}

	// Phase-4 trade impact: the sell must have LOWERED the 시세 from its post-buy level
	// (room guarded against the lower band edge, mirroring the buy assertion).
	afterSellRaw := j1ReadPercentFloat(t, ctx, key, field)
	if afterBuyRaw > float64(lower) && afterSellRaw >= afterBuyRaw {
		t.Fatalf("trade impact: sell did not lower 시세 (room existed): %v -> %v", afterBuyRaw, afterSellRaw)
	}
	if afterSellRaw < float64(lower) || afterSellRaw > float64(upper) {
		t.Fatalf("trade impact: post-sell 시세 %v escaped band [%d,%d]", afterSellRaw, lower, upper)
	}

	// Clean up the temp cvar file (Teardown drains the Redis 시세 keys + kills procs).
	_ = os.Remove(cvarPath)
}

// bins is a tiny readability wrapper over h.Binaries().
func bins(h *harness.FHarness) *harness.BinarySet { return h.Binaries() }

// j1FindMeanRevertingTradablePort mirrors lobbyd/trade_test.go's findReachableTradablePort but
// adds the mean reversion's preconditions: portNo≥2 (settlement port 1 is reversion-excluded) AND the goods
// has a non-degenerate band (lower>0, upper>lower) so RunMeanReversionCycle will not skip it and
// a non-100 in-band seed exists. Returns (port, goods, dockX, dockY, lower, upper) or nils.
func j1FindMeanRevertingTradablePort(t *testing.T) (*cms.FPortRow, *cms.FGoodsRow, int32, int32, int32, int32) {
	t.Helper()
	tilemap := genv.GOceanTilemap
	if tilemap == nil {
		t.Skip("ocean tilemap not loaded")
	}
	for _, port := range cms.PortArr {
		if int(port.No) < 2 {
			continue // settlement port 1 is excluded from the mean reversion
		}
		var goods *cms.FGoodsRow
		for _, marketRow := range cms.MarketByPortItem[port.No] {
			if marketRow == nil || marketRow.ItemNoRow == nil {
				continue
			}
			for _, g := range marketRow.ItemNoRow.GoodsNoRows {
				if g == nil || !g.IsTradable {
					continue
				}
				// Same band guard RunMeanReversionCycle applies, plus upper>lower so a
				// non-100 in-band seed and post-reversion room both exist.
				if g.LowerLimitPricePercent <= 0 || g.UpperLimitPricePercent <= g.LowerLimitPricePercent {
					continue
				}
				goods = g
				break
			}
			if goods != nil {
				break
			}
		}
		if goods == nil {
			continue
		}
		dx, dy, ok := genv.OceanPathfinder.TrySnapToNavigable(port.PosX, port.PosY, 20, tilemap)
		if !ok {
			continue
		}
		probe := &genv.FFleetItem{PosX: dx, PosY: dy}
		if wfleet.RoughPortDistance(probe, port) <= wfleet.FLEET_PORT_ENTER_MAX_TILES {
			return port, goods, dx, dy, goods.LowerLimitPricePercent, goods.UpperLimitPricePercent
		}
	}
	return nil, nil, 0, 0, 0, 0
}

// j1FirstFleetIdx resolves the user's FirstFleet idx (cms.DefaultFleetArr[0].No), the same
// fleet_idx the default-fleet seed writes and wfleet.FirstFleet resolves.
func j1FirstFleetIdx(t *testing.T) cms.FDefaultFleetNo {
	t.Helper()
	if len(cms.DefaultFleetArr) == 0 {
		t.Skip("no DefaultFleet rows in CMS")
	}
	return cms.DefaultFleetArr[0].No
}

// j1ReadUserServerId reads users.server_id directly — the authoritative server the bot's
// user belongs to (lobbyd's s.ServerId() resolves to this), used for the 시세 Redis key and
// the authoritative GetBuyTotal/GetSellTotal reads.
func j1ReadUserServerId(t *testing.T, userId int) cms.FServerId {
	t.Helper()
	db := j1OpenDB(t)
	defer db.Close()
	var serverId int
	if err := db.QueryRow(`SELECT server_id FROM users WHERE user_id = ?`, userId).Scan(&serverId); err != nil {
		t.Fatalf("read user server_id (user_id=%d): %v", userId, err)
	}
	return cms.FServerId(serverId)
}

// j1UpsertServerPopulation guarantees a servers row for serverId exists with the given
// population so realmd's server-list fan-out recomputes it at the desired CCU. cluster_id=1 is
// only used on first INSERT (a fresh user already created the row via IncPopulation).
func j1UpsertServerPopulation(t *testing.T, serverId cms.FServerId, population int) {
	t.Helper()
	db := j1OpenDB(t)
	defer db.Close()
	_, err := db.Exec(`
		INSERT INTO servers (server_id, cluster_id, population) VALUES (?, 1, ?)
		ON DUPLICATE KEY UPDATE population = VALUES(population)`,
		int(serverId), population)
	if err != nil {
		t.Fatalf("upsert servers row (server_id=%d): %v", int(serverId), err)
	}
}

// j1DockFleet parks the fleet's row at (dockX,dockY): pos == target makes it stationary, so
// IsFleetDockedAtPort treats it as docked at the port marker (within FLEET_PORT_ENTER_MAX_TILES).
// cargo is cleared to NULL for a clean start (the buy seeds it). The fleet is reloaded from
// this row only after the subsequent re-login (the caller's fresh session).
func j1DockFleet(t *testing.T, userId int, fleetIdx, dockX, dockY int32) {
	t.Helper()
	db := j1OpenDB(t)
	defer db.Close()
	res, err := db.Exec(`
		UPDATE fleets
		SET pos_x = ?, pos_y = ?, target_pos_x = ?, target_pos_y = ?, move_start_dt = NOW(), cargo = NULL
		WHERE user_id = ? AND fleet_idx = ?`,
		dockX, dockY, dockX, dockY, userId, fleetIdx)
	if err != nil {
		t.Fatalf("dock fleet (user_id=%d fleet_idx=%d): %v", userId, fleetIdx, err)
	}
	n, err := res.RowsAffected()
	if err != nil {
		t.Fatalf("dock fleet RowsAffected: %v", err)
	}
	if n == 0 {
		t.Fatalf("dock fleet updated 0 rows — fleet row missing (user_id=%d fleet_idx=%d)", userId, fleetIdx)
	}
}

// j1CargoAmount returns the bot mirror's cargo amount for itemNo in the given fleet (the bot
// replaces its cargo from each buy/sell response, so this reflects post-trade state).
func j1CargoAmount(k *kaiju.FKaiju, fleetIdx cms.FDefaultFleetNo, itemNo cms.FItemNo) int64 {
	fleet := k.GetFleet()
	if fleet == nil {
		return 0
	}
	item := fleet.MapByIdx[fleetIdx]
	if item == nil {
		return 0
	}
	var total int64
	for i := range item.Cargo {
		if item.Cargo[i].ItemNo == itemNo {
			total += item.Cargo[i].Amount
		}
	}
	return total
}

// j1WriteFastCronCvar copies lobbyd's default_cvar.yml and rewrites THREE mean-reversion fields for
// the test: (1) schedule.cron → "@every 1s" so realmd fires every second; (2) stepSize → a large
// value and (3) probPCap → ~certain, so a SINGLE recompute cycle moves the seeded percent decisively.
// WHY (2)/(3): this test verifies the realmd→Redis→buy/sell PIPELINE, not the shipped tuning magnitude
// (that is the MC equivalence test's job). The shipped scaled stepSize (2, tuned for the 10-min
// cadence) moves a single cycle too little to reliably register at this "@every 1s" fast cadence within
// the poll window — and the seed sits at the band EDGE where away-steps clamp (no move). A strong
// stepSize + high probPCap make the toward-100 pull dominate and move the seed each cycle, decoupling
// the pipeline test from the cadence-scaled tuning values. Only these values change so the loader's
// other validations (clientCacheJsons vs cms enums) still pass. Test runs from go/integration, so
// lobbyd's cvar is at ../lobbyd/config.
func j1WriteFastCronCvar(t *testing.T) string {
	t.Helper()
	src, err := os.ReadFile("../lobbyd/config/default_cvar.yml")
	if err != nil {
		t.Fatalf("read default_cvar.yml: %v", err)
	}
	// Target the SCHEDULE cron specifically (`schedule:` immediately followed by `cron:`), NOT every
	// cron: key — phase 6 added a second cron under tradePricePercent.portLevelExpDecay, so a bare
	// `cron:` match would be ambiguous (and the old "exactly 1" guard would false-fail). Anchoring on
	// `schedule:\s*cron:` keeps this override scoped to the mean-reversion job's cron only.
	re := regexp.MustCompile(`(schedule:\s*cron:\s*)"[^"]*"`)
	if n := len(re.FindAll(src, -1)); n != 1 {
		t.Fatalf("expected exactly 1 schedule.cron in default_cvar.yml, found %d — fast-cron override ambiguous", n)
	}
	out := re.ReplaceAll(src, []byte(`${1}"@every 1s"`))
	if string(out) == string(src) {
		t.Fatal("schedule.cron not found in default_cvar.yml — fast-cron override failed")
	}
	// Strong, reliable per-cycle movement for the pipeline assertion (see doc above). Each is a unique
	// key under schedule.meanReversion; assert exactly one match so a future rename fails loudly.
	for _, sub := range []struct {
		re  *regexp.Regexp
		rep string
	}{
		{regexp.MustCompile(`stepSize:\s*\d+`), "stepSize: 80"},
		{regexp.MustCompile(`probPCap:\s*\d+`), "probPCap: 99"},
	} {
		if n := len(sub.re.FindAll(out, -1)); n != 1 {
			t.Fatalf("expected exactly 1 %q match in default_cvar.yml, found %d", sub.re.String(), n)
		}
		out = sub.re.ReplaceAll(out, []byte(sub.rep))
	}
	f, err := os.CreateTemp(t.TempDir(), "j1_cvar_*.yml")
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

// j1WaitPercentMoved polls the Redis hash field until it differs from the seeded value
// (movement detected) or the timeout elapses. The mean reversion is RNG-driven, so the test asserts
// that the percent CHANGED, never a specific value.
func j1WaitPercentMoved(t *testing.T, ctx context.Context, key, field string, seed int32, timeout time.Duration) bool {
	t.Helper()
	deadline := time.Now().Add(timeout)
	want := fmt.Sprintf("%d", seed)
	for time.Now().Before(deadline) {
		raw, err := wredis.HGet(ctx, key, field)
		if err == nil && raw != want {
			return true
		}
		time.Sleep(250 * time.Millisecond)
	}
	return false
}

// j1ReadPercentFloat reads the (port,goods) 시세 from REAL Redis and parses it as a float —
// the stored value is unrounded (the mean reversion + trade impact accumulate fractional
// moves), so reads use ParseFloat, never an int scan.
func j1ReadPercentFloat(t *testing.T, ctx context.Context, key, field string) float64 {
	t.Helper()
	raw, err := wredis.HGet(ctx, key, field)
	if err != nil {
		t.Fatalf("read percent %s/%s: %v", key, field, err)
	}
	v, perr := strconv.ParseFloat(raw, 64)
	if perr != nil {
		t.Fatalf("parse percent %q: %v", raw, perr)
	}
	return v
}

func j1OpenDB(t *testing.T) *sql.DB {
	t.Helper()
	db, err := sql.Open("mysql", j1DSN)
	if err != nil {
		t.Fatalf("sql.Open: %v", err)
	}
	return db
}
