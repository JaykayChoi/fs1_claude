package main

import (
	"context"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/wredis"
	"fs1/cvar"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/fleet"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfleet"
	"fs1/proto/l2c"
	"fs1/serr"
	"testing"
	"time"

	"fs1/botm/kaiju"
)

// Trade tests note on session teardown: an `invalid_param` rejection is
// handle:close, which logs the server session out (LogoutReasonHandler), so any
// request AFTER such a rejection on the same bot gets 401. Tests therefore keep
// each close-handle rejection as the LAST request a bot makes (toast-handle
// rejections — port_too_far / trade_price_changed / fleet_cargo_full /
// insufficient_item — do not log out, so they can be chained freely).

// findTradablePortGoods returns the first (port, goods) pair where the port's
// market sells a TRADABLE goods, walking the Market ex-map exactly as the handler
// does. No reachability guarantee (used by read/param tests).
func findTradablePortGoods() (*cms.FPortRow, *cms.FGoodsRow) {
	for _, port := range cms.PortArr {
		for _, marketRow := range cms.MarketByPortItem[port.No] {
			if marketRow == nil || marketRow.ItemNoRow == nil {
				continue
			}
			for _, goods := range marketRow.ItemNoRow.GoodsNoRows {
				if goods != nil && goods.IsTradable {
					return port, goods
				}
			}
		}
	}
	return nil, nil
}

// findReachableTradablePort returns a (port, goods) pair PLUS a navigable dock
// tile (dockX,dockY) within the trade entry gate of the port marker, so a fleet
// parked at the dock can buy. The dock is the nearest navigable tile to the port
// marker (markers may sit on land), found via the server's own pathfinder.
func findReachableTradablePort(t *testing.T) (*cms.FPortRow, *cms.FGoodsRow, int32, int32) {
	tilemap := genv.GOceanTilemap
	if tilemap == nil {
		t.Skip("ocean tilemap not loaded in this test env")
	}
	for _, port := range cms.PortArr {
		var goods *cms.FGoodsRow
		for _, marketRow := range cms.MarketByPortItem[port.No] {
			if marketRow == nil || marketRow.ItemNoRow == nil {
				continue
			}
			for _, g := range marketRow.ItemNoRow.GoodsNoRows {
				if g != nil && g.IsTradable {
					goods = g
					break
				}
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
			return port, goods, dx, dy
		}
	}
	return nil, nil, 0, 0
}

// findReachableTradablePortWithBand is findReachableTradablePort plus the trade-impact
// precondition: the goods must have a NON-DEGENERATE 시세 band (lower>0, upper>lower) so
// ApplyImpact actually moves it (its band guard skips a degenerate band). Not every CMS
// goods has a band set, so the impact-wiring test needs this stricter pick.
func findReachableTradablePortWithBand(t *testing.T) (*cms.FPortRow, *cms.FGoodsRow, int32, int32) {
	tilemap := genv.GOceanTilemap
	if tilemap == nil {
		t.Skip("ocean tilemap not loaded in this test env")
	}
	for _, port := range cms.PortArr {
		var goods *cms.FGoodsRow
		for _, marketRow := range cms.MarketByPortItem[port.No] {
			if marketRow == nil || marketRow.ItemNoRow == nil {
				continue
			}
			for _, g := range marketRow.ItemNoRow.GoodsNoRows {
				// Band must STRADDLE the default pivot 100 (lower<100<upper) so a buy AND a sell
				// both have room at the default percent — otherwise ApplyImpact's room check
				// (side>0 ? upper-p : p-lower) is non-positive at p=100 and no-ops.
				if g != nil && g.IsTradable &&
					g.LowerLimitPricePercent > 0 &&
					g.LowerLimitPricePercent < 100 && g.UpperLimitPricePercent > 100 {
					goods = g
					break
				}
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
			return port, goods, dx, dy
		}
	}
	return nil, nil, 0, 0
}

// anotherTradableGoodsAtPort returns a SECOND tradable goods buyable at the port, distinct
// from `exclude`, or nil if the port's market stocks only one tradable goods. Phase-3
// buyableCount couples a single goods' per-window stock 1:1 with the FLEET_CARGO_MAX
// boundary (BaseBuyableAmount 100 == cargo max), so a cargo-overflow test must fill the
// hold with one goods and overflow with a DIFFERENT one whose own stock is untouched —
// otherwise the stock gate (out of THIS goods) shadows the capacity gate.
func anotherTradableGoodsAtPort(port *cms.FPortRow, exclude *cms.FGoodsRow) *cms.FGoodsRow {
	for _, marketRow := range cms.MarketByPortItem[port.No] {
		if marketRow == nil || marketRow.ItemNoRow == nil {
			continue
		}
		for _, g := range marketRow.ItemNoRow.GoodsNoRows {
			if g != nil && g.IsTradable && g.No != exclude.No {
				return g
			}
		}
	}
	return nil
}

// serverBuyTotal / serverSellTotal return the seam's authoritative TAX-INCLUDED TOTAL
// for `count` — the value the client must echo back in trade_buy/trade_sell.TotalPrice
// (NOT a per-unit price). In-process tests have no Redis, so the 시세 percent defaults to
// 100 AND the 총독 tax defaults to 0 (untaxed); the total depends only on CMS modifiers +
// count. serverId therefore does not matter (the Redis hashes it selects are absent), so
// we pass 1. The handlers compute the same value via s.ServerId().
func serverBuyTotal(port *cms.FPortRow, goods *cms.FGoodsRow, count int32) int32 {
	return genv.TradeWorldStore.GetBuyTotal(context.Background(), cms.FServerId(1), port.No, goods.No, count)
}

func serverSellTotal(port *cms.FPortRow, goods *cms.FGoodsRow, count int32) int32 {
	return genv.TradeWorldStore.GetSellTotal(context.Background(), cms.FServerId(1), port.No, goods.No, count)
}

// serverBuyPrice is the PRE-TAX per-unit buy price (genv.GetBuyPrice) — used only to
// assert the cargo AverageCost cost basis, NOT for the request TotalPrice.
func serverBuyPrice(port *cms.FPortRow, goods *cms.FGoodsRow) int32 {
	return genv.TradeWorldStore.GetBuyPrice(context.Background(), cms.FServerId(1), port.No, goods.No)
}

// firstFleetIdx returns the bot's FirstFleet idx (cms.DefaultFleetArr[0].No),
// matching the server's wfleet.FirstFleet resolution.
func firstFleetIdx(t *testing.T, k *kaiju.FKaiju) cms.FDefaultFleetNo {
	if len(cms.DefaultFleetArr) == 0 {
		t.Skip("no DefaultFleet rows seeded")
	}
	idx := cms.DefaultFleetArr[0].No
	f := k.GetFleet()
	if f == nil || f.MapByIdx[idx] == nil {
		t.Skip("FirstFleet not seeded for this user")
	}
	return idx
}

// parkFleetAtDock drives the real fleet API to park the FirstFleet on the given
// navigable dock tile (target, then arrive after a large clock advance so the
// anti-hack elapsed guard passes). After arrival the server's fleet pos equals
// the dock, which is within the trade gate of the port marker.
func parkFleetAtDock(t *testing.T, k *kaiju.FKaiju, idx cms.FDefaultFleetNo, dockX, dockY int32) {
	k.ReqFleetStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/status failed: %v"), k.GetLastErr())
	}

	k.ReqFleetTarget(idx, dockX, dockY)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/target to dock (%d,%d) failed: %v"), dockX, dockY, k.GetLastErr())
	}

	t1 := time.Now().Add(1000 * time.Hour)
	fleet.SetNowFn(func() time.Time { return t1 })
	defer fleet.RestoreNowFn()

	k.ReqFleetArrive(idx)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/arrive failed: %v"), k.GetLastErr())
	}
}

// TestTradePortStatus verifies the read-only 시세 list: a market port returns one
// row per tradable goods with the placeholder economy values, an empty-market
// port returns an empty list (not an error), and an unknown port is rejected.
// The unknown-port (handle:close) call is LAST so the session teardown is harmless.
func TestTradePortStatus(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	port, goods := findTradablePortGoods()
	if port == nil {
		t.Skip("no tradable port goods in CMS")
	}

	// Happy — market port returns its tradable goods with placeholders.
	k.ReqTradePortStatus(port.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("trade/port_status failed: %v"), k.GetLastErr())
	}
	resp, ok := k.LastL2cPacket().(*l2c.FTradePortStatus)
	if !ok {
		t.Fatal(color.Red("trade/port_status: unexpected packet type"))
	}
	// port_status now sends RAW INPUTS only (no computed prices): the per-goods 시세
	// Percent (default 100 with no Redis) + BuyableCount, plus the per-port TaxPermille
	// (default 0 with no Redis) on the response. The client computes prices from these;
	// the price FORMULA is covered exhaustively by genv/trade_test.go + the parity fixture.
	if resp.TaxPermille != 0 {
		t.Fatalf(color.Red("port_status taxPermille: want 0 (no Redis tax), got %d"), resp.TaxPermille)
	}
	var found bool
	for _, g := range resp.Goods {
		if g.GoodsNo == goods.No {
			found = true
			if g.Percent != 100 {
				t.Fatalf(color.Red("percent: want 100, got %d"), g.Percent)
			}
			if g.BuyableCount != 100 {
				t.Fatalf(color.Red("buyableCount: want 100, got %d"), g.BuyableCount)
			}
		}
	}
	if !found {
		t.Fatalf(color.Red("goods %d missing from its own market port response"), goods.No)
	}

	// Empty-market port → empty list, no error (toast/none handle, session OK).
	for _, p := range cms.PortArr {
		if len(cms.MarketByPortItem[p.No]) == 0 {
			k.ReqTradePortStatus(p.No)
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("empty-market port: unexpected error: %v"), k.GetLastErr())
			}
			empty, ok := k.LastL2cPacket().(*l2c.FTradePortStatus)
			if !ok || len(empty.Goods) != 0 {
				t.Fatal(color.Red("empty-market port: expected 0 goods"))
			}
			break
		}
	}

	// Unknown port → InvalidParam (handle:close → logs out; keep LAST).
	k.ReqTradePortStatus(cms.FPortNo(999999))
	if k.GetLastSerr() != serr.CodeInvalidParam {
		t.Fatalf(color.Red("unknown port: want CodeInvalidParam, got %v"), k.GetLastSerr())
	}
}

// TestTradeBuyUnknownPort: an unknown port id is rejected with InvalidParam.
func TestTradeBuyUnknownPort(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	_, goods := findTradablePortGoods()
	if goods == nil {
		t.Skip("no tradable port goods in CMS")
	}
	k.ReqTradeBuy(cms.FPortNo(999999), goods.No, goods.BasePrice, 1)
	if k.GetLastSerr() != serr.CodeInvalidParam {
		t.Fatalf(color.Red("unknown port: want CodeInvalidParam, got %v"), k.GetLastSerr())
	}
}

// TestTradeBuyBadCount: a non-positive count is rejected with InvalidParam.
func TestTradeBuyBadCount(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	port, goods := findTradablePortGoods()
	if port == nil {
		t.Skip("no tradable port goods in CMS")
	}
	k.ReqTradeBuy(port.No, goods.No, goods.BasePrice, 0)
	if k.GetLastSerr() != serr.CodeInvalidParam {
		t.Fatalf(color.Red("count<=0: want CodeInvalidParam, got %v"), k.GetLastSerr())
	}
}

// TestTradeBuyPortTooFar verifies the distance gate: buying at a market port from
// the default (homestead) fleet position is rejected with CodePortTooFar (toast).
func TestTradeBuyPortTooFar(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	port, goods := findTradablePortGoods()
	if port == nil {
		t.Skip("no tradable port goods in CMS")
	}

	k.ReqFleetStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/status failed: %v"), k.GetLastErr())
	}
	idx := firstFleetIdx(t, k)
	if wfleet.RoughPortDistance(k.GetFleet().MapByIdx[idx], port) <= wfleet.FLEET_PORT_ENTER_MAX_TILES {
		t.Skip("default fleet already within trade range of the market port")
	}

	k.ReqTradeBuy(port.No, goods.No, goods.BasePrice, 1)
	if k.GetLastSerr() != serr.CodePortTooFar {
		t.Fatalf(color.Red("far buy: want CodePortTooFar, got %v"), k.GetLastSerr())
	}
}

// TestTradeBuyMovingFleet verifies the docked-only rule: a buy issued while the
// FirstFleet is mid-voyage (MoveStartTime set) is rejected with CodePortTooFar,
// even though the leg targets the port's own dock. Closes the leg-start trust gap
// — a moving fleet's stored leg-start must not be trusted as "at the port".
func TestTradeBuyMovingFleet(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	port, goods, dx, dy := findReachableTradablePort(t)
	if port == nil {
		t.Skip("no reachable tradable port within the trade gate")
	}
	idx := firstFleetIdx(t, k)

	// Start a voyage to the dock but do NOT arrive — the fleet is now moving.
	k.ReqFleetStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/status failed: %v"), k.GetLastErr())
	}
	k.ReqFleetTarget(idx, dx, dy)
	if k.GetLastErr() != nil {
		t.Skipf("cannot target dock (%d,%d): %v", dx, dy, k.GetLastErr())
	}

	k.ReqTradeBuy(port.No, goods.No, goods.BasePrice, 1)
	if k.GetLastSerr() != serr.CodePortTooFar {
		t.Fatalf(color.Red("moving-fleet buy: want CodePortTooFar, got %v"), k.GetLastSerr())
	}
}

// TestTradeBuyHappy parks the fleet at a market port's dock, funds gold, buys,
// and asserts: gold debited by exactly price*count, cargo credited by exactly
// count at AverageCost == price, and the bought goods are NOT in the inventory.
func TestTradeBuyHappy(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	port, goods, dx, dy := findReachableTradablePort(t)
	if port == nil {
		t.Skip("no reachable tradable port within the trade gate")
	}
	idx := firstFleetIdx(t, k)
	parkFleetAtDock(t, k, idx, dx, dy)

	const count int32 = 5
	buyTotal := serverBuyTotal(port, goods, count)
	k.CheatItem(cms.ItemNoGold, int(buyTotal)+1000)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat gold failed: %v"), k.GetLastErr())
	}

	goldBefore := k.CountItem(cms.ItemNoGold)
	goodsItemBefore := k.CountItem(goods.ItemNo)

	k.ReqTradeBuy(port.No, goods.No, buyTotal, count)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("trade/buy failed: %v"), k.GetLastErr())
	}

	// Gold debit == the tax-included total for `count` (NOT a per-unit price × count).
	if got := goldBefore - k.CountItem(cms.ItemNoGold); got != int(buyTotal) {
		t.Fatalf(color.Red("gold debit: want buyTotal %d, got %d"), int(buyTotal), got)
	}
	if got := k.CountItem(goods.ItemNo); got != goodsItemBefore {
		t.Fatalf(color.Red("goods leaked into inventory: before %d, after %d"), goodsItemBefore, got)
	}

	parked := k.GetFleet().MapByIdx[idx]
	var amount int64
	var avg int32
	var inCargo bool
	for i := range parked.Cargo {
		if parked.Cargo[i].ItemNo == goods.ItemNo {
			inCargo = true
			amount = parked.Cargo[i].Amount
			avg = parked.Cargo[i].AverageCost
		}
	}
	if !inCargo {
		t.Fatalf(color.Red("cargo: bought goods item %d not in fleet cargo"), goods.ItemNo)
	}
	if amount != int64(count) {
		t.Fatalf(color.Red("cargo amount: want %d, got %d"), count, amount)
	}
	// AverageCost is the PRE-TAX per-unit buy price (cost basis), not the total.
	wantAvg := serverBuyPrice(port, goods)
	if avg != wantAvg {
		t.Fatalf(color.Red("cargo AverageCost: want pre-tax unit %d, got %d"), wantAvg, avg)
	}
}

// TestTradeImpactMovesSise verifies the phase-4 거래량 즉시 반영 WIRING through the real
// handlers (handleBuy / handleSell), not just the genv ApplyImpact unit: a buy RAISES the
// (port, goods) 시세 and a sell LOWERS it, the move is persisted to the 시세 hash under the
// bot's OWN serverId, and the buy response carries the moved (rounded) percent. An in-memory
// hash backend captures the write so the assertion does not need a live Redis (and is
// deterministic). This catches a handler-level regression the genv/wredis unit tests cannot —
// e.g. handleBuy not calling ApplyImpact, passing the wrong side, or omitting an arg — which
// is exactly the class of bug that made the impact a silent no-op once before.
func TestTradeImpactMovesSise(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	port, goods, dx, dy := findReachableTradablePortWithBand(t)
	if port == nil {
		t.Skip("no reachable tradable port with a non-degenerate 시세 band")
	}
	idx := firstFleetIdx(t, k)
	parkFleetAtDock(t, k, idx, dx, dy)

	// Capture the 시세 hash writes in-memory so the move is observable + deterministic without a
	// live Redis. Installed AFTER boot/login so only the trade hash ops route here; the bot's
	// real serverId keys the hash, so reads below use k.ServerId(), not a hardcoded 1.
	defer wredis.UseInMemoryHashBackendForTest()()

	// ApplyImpact reads its tuning from cvar; the in-process harness does not load the cvar file,
	// so install the saved-config values (same as default_cvar.yml) for the duration. Without
	// this cvar.Var() is nil and ApplyImpact no-ops.
	prevCvar := cvar.Var()
	cvar.SetVar(&cvar.FConfigVar{
		TradePricePercent: cvar.FTradePricePercentCvar{
			CommerceWeight: 60, TradePowerWeight: 40, SynLinWeight: 70, SynSynWeight: 30,
			CcuBase: 1000, CcuSlopeBp: 10000, CcuMinFactorBp: 5000, CcuMaxFactorBp: 20000,
			Impact: cvar.FTradeImpactCvar{
				DevSpreadBp: 30000, DevImpactWeightBp: 7000, VolBp: 10000, CoinDepth: 100000,
				EdgeStartPercent: 20, ShapeScale: 5,
			},
		},
	})
	defer cvar.SetVar(prevCvar)

	ctx := context.Background()
	// The handler keys the 시세 hash by the session's s.ServerId(); the bot mirror's k.ServerId() is
	// not populated in-process, so read the user's real server_id straight from MySQL (the same row
	// the session loads) to read back what the handler wrote.
	var sidRaw int
	if err := wdb.GetDbe().QueryRow(
		"SELECT server_id FROM users WHERE user_id = ?", k.NumUserId()).Scan(&sidRaw); err != nil {
		t.Fatalf(color.Red("read user server_id: %v"), err)
	}
	sid := cms.FServerId(sidRaw)

	// Baseline: no 시세 written yet ⇒ the default 100.
	if before := genv.TradeWorldStore.GetPercentRaw(ctx, sid, port.No, goods.No); before != 100 {
		t.Fatalf(color.Red("baseline 시세: want 100, got %v"), before)
	}

	// --- BUY raises the 시세 (priced at the bot's own serverId so the drift gate passes). ---
	const buyCount int32 = 5
	buyTotal := genv.TradeWorldStore.GetBuyTotal(ctx, sid, port.No, goods.No, buyCount)
	k.CheatItem(cms.ItemNoGold, int(buyTotal)+1000)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat gold failed: %v"), k.GetLastErr())
	}
	k.ReqTradeBuy(port.No, goods.No, buyTotal, buyCount)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("trade/buy failed: %v"), k.GetLastErr())
	}
	afterBuy := genv.TradeWorldStore.GetPercentRaw(ctx, sid, port.No, goods.No)
	if afterBuy <= 100 {
		t.Fatalf(color.Red("buy did not raise the 시세: 100 -> %v (handler not applying impact?)"), afterBuy)
	}

	// The buy response must carry the MOVED 시세 (computePortGoods reads it fresh post-impact):
	// the wire percent equals the rounded stored value.
	if resp, ok := k.LastL2cPacket().(*l2c.FTradeBuy); ok {
		wantWire := genv.TradeWorldStore.GetPercent(ctx, sid, port.No, goods.No)
		var saw bool
		for _, g := range resp.Goods {
			if g.GoodsNo == goods.No {
				saw = true
				if g.Percent != wantWire {
					t.Fatalf(color.Red("buy response 시세: want moved %d, got %d"), wantWire, g.Percent)
				}
			}
		}
		if !saw {
			t.Fatalf(color.Red("buy response missing goods %d"), int(goods.No))
		}
	} else {
		t.Fatal(color.Red("buy response: unexpected packet type"))
	}

	// --- SELL lowers the 시세 from its post-buy level (priced at the current moved percent). ---
	const sellCount int32 = 2
	sellTotal := genv.TradeWorldStore.GetSellTotal(ctx, sid, port.No, goods.No, sellCount)
	k.ReqTradeSell(port.No, goods.No, sellTotal, sellCount)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("trade/sell failed: %v"), k.GetLastErr())
	}
	afterSell := genv.TradeWorldStore.GetPercentRaw(ctx, sid, port.No, goods.No)
	if afterSell >= afterBuy {
		t.Fatalf(color.Red("sell did not lower the 시세: %v -> %v"), afterBuy, afterSell)
	}
	// The move stays within the goods' band at all times (the atomic clamp).
	if afterSell < float64(goods.LowerLimitPricePercent) || afterSell > float64(goods.UpperLimitPricePercent) {
		t.Fatalf(color.Red("post-sell 시세 %v escaped band [%d,%d]"),
			afterSell, goods.LowerLimitPricePercent, goods.UpperLimitPricePercent)
	}
}

// TestTradeBuyPriceChanged verifies the price-match gate: a buy whose TotalPrice does
// not equal the server total is rejected with CodeTradePriceChanged (toast).
func TestTradeBuyPriceChanged(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	port, goods, dx, dy := findReachableTradablePort(t)
	if port == nil {
		t.Skip("no reachable tradable port within the trade gate")
	}
	idx := firstFleetIdx(t, k)
	parkFleetAtDock(t, k, idx, dx, dy)

	k.CheatItem(cms.ItemNoGold, 1000000)
	k.ReqTradeBuy(port.No, goods.No, serverBuyTotal(port, goods, 1)+1, 1)
	if k.GetLastSerr() != serr.CodeTradePriceChanged {
		t.Fatalf(color.Red("wrong total: want CodeTradePriceChanged, got %v"), k.GetLastSerr())
	}
}

// TestTradeBuyInsufficientGold verifies the gold gate: with gold drained to zero,
// a buy is rejected with CodeInsufficientItem (toast).
func TestTradeBuyInsufficientGold(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	port, goods, dx, dy := findReachableTradablePort(t)
	if port == nil {
		t.Skip("no reachable tradable port within the trade gate")
	}
	buyTotal := serverBuyTotal(port, goods, 1)
	if buyTotal <= 0 {
		t.Skip("goods has no positive buy total — cannot force insufficient gold")
	}
	idx := firstFleetIdx(t, k)
	parkFleetAtDock(t, k, idx, dx, dy)

	if cur := k.CountItem(cms.ItemNoGold); cur > 0 {
		k.CheatItem(cms.ItemNoGold, -cur)
	}

	k.ReqTradeBuy(port.No, goods.No, buyTotal, 1)
	if k.GetLastSerr() != serr.CodeInsufficientItem {
		t.Fatalf(color.Red("no gold: want CodeInsufficientItem, got %v"), k.GetLastSerr())
	}
}

// TestTradeBuyCargoFull verifies the capacity gate at the int64 boundary: filling
// cargo to exactly FLEET_CARGO_MAX (100) succeeds, and one more unit is rejected
// with CodeFleetCargoFull (toast) without mutating cargo.
func TestTradeBuyCargoFull(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	port, goods, dx, dy := findReachableTradablePort(t)
	if port == nil {
		t.Skip("no reachable tradable port within the trade gate")
	}
	// The overflow unit must be a DIFFERENT goods so the phase-3 stock gate (which caps a
	// single base-100 goods at exactly FLEET_CARGO_MAX) does not shadow the capacity gate —
	// see anotherTradableGoodsAtPort.
	goods2 := anotherTradableGoodsAtPort(port, goods)
	if goods2 == nil {
		t.Skip("port has only one tradable goods; cannot isolate the capacity gate from the stock gate")
	}
	idx := firstFleetIdx(t, k)
	parkFleetAtDock(t, k, idx, dx, dy)

	k.CheatItem(cms.ItemNoGold, 100000000)

	// Fill cargo to exactly the cap (100) — the boundary is allowed. The total for 100
	// units is computed once via the seam (count INSIDE the rounding, so it is the
	// authoritative total, not a per-unit price × 100).
	k.ReqTradeBuy(port.No, goods.No, serverBuyTotal(port, goods, 100), 100)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("buy to cap (100) should succeed: %v"), k.GetLastErr())
	}

	parked := k.GetFleet().MapByIdx[idx]
	var before int64
	for i := range parked.Cargo {
		before += parked.Cargo[i].Amount
	}

	// One more unit of a SECOND goods (→101 total cargo) overflows → reject, cargo unchanged.
	// goods2's own per-window stock is full (nothing bought), so only the capacity gate fires.
	k.ReqTradeBuy(port.No, goods2.No, serverBuyTotal(port, goods2, 1), 1)
	if k.GetLastSerr() != serr.CodeFleetCargoFull {
		t.Fatalf(color.Red("over cap: want CodeFleetCargoFull, got %v"), k.GetLastSerr())
	}
	parked = k.GetFleet().MapByIdx[idx]
	var after int64
	for i := range parked.Cargo {
		after += parked.Cargo[i].Amount
	}
	if after != before {
		t.Fatalf(color.Red("rejected buy mutated cargo: before %d, after %d"), before, after)
	}
}

// TestTradeBuyStockGate exercises the phase-3 buyableCount gate END-TO-END through the buy
// handler + the real Redis bought-cache: buying a goods' whole per-window stock drives its
// BuyableCount to 0 (visible in the authoritative port_status response), and one more unit
// is rejected with CodeTradeNotEnoughStock — the STOCK gate (3.3), which sits BEFORE the
// capacity gate, so it fires first even when the cargo is also full. CodeTradeNotEnoughStock
// is handle:toast (no logout), so it can be the bot's chained last request. Covers the gate
// READ + the post-commit AddBought round-trip that the genv unit test cannot reach.
func TestTradeBuyStockGate(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	port, goods, dx, dy := findReachableTradablePort(t)
	if port == nil {
		t.Skip("no reachable tradable port within the trade gate")
	}
	idx := firstFleetIdx(t, k)
	parkFleetAtDock(t, k, idx, dx, dy)
	k.CheatItem(cms.ItemNoGold, 100000000)

	// The port's fresh (nothing bought) per-window stock for this goods, read from the
	// authoritative port_status response. Must be in [1, fleetCapacity] so the whole stock
	// fits one cargo-bounded buy that isolates the stock gate from the capacity gate.
	// fleetCapacity is the fleet's Σ member-ship CargoCapacity (the same value the buy
	// handler's capacity gate uses); the bot's ships were loaded by prepareDevToPlay's status sweep.
	fleetCapacity := k.GetFleet().Ships.FleetCargoCapacity(int32(idx))
	stock := buyableCountInPortStatus(t, k, port.No, goods.No)
	if stock < 1 || int64(stock) > fleetCapacity {
		t.Skipf("goods stock %d not in [1, %d]; cannot isolate the stock gate", stock, fleetCapacity)
	}

	// Buy the WHOLE window stock — allowed (remaining == stock).
	k.ReqTradeBuy(port.No, goods.No, serverBuyTotal(port, goods, stock), stock)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("buy of full stock (%d) should succeed: %v"), stock, k.GetLastErr())
	}

	// port_status now reports the goods sold out for this user this window.
	if got := buyableCountInPortStatus(t, k, port.No, goods.No); got != 0 {
		t.Fatalf(color.Red("after buying the whole stock: want BuyableCount 0, got %d"), got)
	}

	// One more unit → the stock gate rejects (remaining 0 < 1), before the capacity gate.
	k.ReqTradeBuy(port.No, goods.No, serverBuyTotal(port, goods, 1), 1)
	if k.GetLastSerr() != serr.CodeTradeNotEnoughStock {
		t.Fatalf(color.Red("over stock: want CodeTradeNotEnoughStock, got %v"), k.GetLastSerr())
	}
}

// buyableCountInPortStatus fetches /trade/port_status and returns the goods' server-computed
// BuyableCount (the phase-3 remaining-this-window allowance), failing if the goods is absent.
func buyableCountInPortStatus(t *testing.T, k *kaiju.FKaiju, portNo cms.FPortNo, goodsNo cms.FGoodsNo) int32 {
	t.Helper()
	k.ReqTradePortStatus(portNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("port_status: %v"), k.GetLastErr())
	}
	ps, ok := k.LastL2cPacket().(*l2c.FTradePortStatus)
	if !ok {
		t.Fatalf(color.Red("port_status: unexpected packet type %T"), k.LastL2cPacket())
	}
	for i := range ps.Goods {
		if ps.Goods[i].GoodsNo == goodsNo {
			return ps.Goods[i].BuyableCount
		}
	}
	t.Fatalf(color.Red("goods %d not in the port_status goods list"), goodsNo)
	return 0
}

// TestTradeBuy_PriceFromMarketModifier verifies the charged gold equals the seam's
// authoritative buy TOTAL for count (the per-port Market.BuyPricePercent modifier, not
// BasePrice, drives the charge). The total is charged AS-IS (NOT per-unit × count).
func TestTradeBuy_PriceFromMarketModifier(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	port, goods, dx, dy := findReachableTradablePort(t)
	if port == nil {
		t.Skip("no reachable tradable port within the trade gate")
	}
	idx := firstFleetIdx(t, k)
	parkFleetAtDock(t, k, idx, dx, dy)

	const count int32 = 3
	buyTotal := serverBuyTotal(port, goods, count)
	if buyTotal <= 0 {
		t.Skip("goods has no positive buy total")
	}
	k.CheatItem(cms.ItemNoGold, int(buyTotal)+1000)
	goldBefore := k.CountItem(cms.ItemNoGold)

	k.ReqTradeBuy(port.No, goods.No, buyTotal, count)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("trade/buy failed: %v"), k.GetLastErr())
	}
	if got := goldBefore - k.CountItem(cms.ItemNoGold); got != int(buyTotal) {
		t.Fatalf(color.Red("gold debit: want serverBuyTotal=%d, got %d"), int(buyTotal), got)
	}
}

// TestTradeBuy_NotInMarket_InvalidParam buys a tradable goods that is NOT in the
// docked port's Market ⇒ CodeInvalidParam, with no gold/cargo change. The buy is
// the LAST request (CodeInvalidParam is handle:close → logs the bot out).
func TestTradeBuy_NotInMarket_InvalidParam(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	port, _, dx, dy := findReachableTradablePort(t)
	if port == nil {
		t.Skip("no reachable tradable port within the trade gate")
	}

	// Find a tradable goods NOT offered at this port's market.
	var foreign *cms.FGoodsRow
	byItem := cms.MarketByPortItem[port.No]
	for _, g := range cms.GoodsArr {
		if g == nil || !g.IsTradable {
			continue
		}
		if byItem == nil || byItem[g.ItemNo] == nil {
			foreign = g
			break
		}
	}
	if foreign == nil {
		t.Skip("no tradable goods outside this port's market")
	}

	idx := firstFleetIdx(t, k)
	parkFleetAtDock(t, k, idx, dx, dy)
	k.CheatItem(cms.ItemNoGold, 1000000)
	goldBefore := k.CountItem(cms.ItemNoGold)

	k.ReqTradeBuy(port.No, foreign.No, serverBuyTotal(port, foreign, 1), 1)
	if k.GetLastSerr() != serr.CodeInvalidParam {
		t.Fatalf(color.Red("not-in-market buy: want CodeInvalidParam, got %v"), k.GetLastSerr())
	}
	if got := k.CountItem(cms.ItemNoGold); got != goldBefore {
		t.Fatalf(color.Red("rejected buy changed gold: before %d, after %d"), goldBefore, got)
	}
}

// TestTradeSell_BuybackAtHomePort buys then sells at the goods' home port (the
// port whose Market offers it) and asserts the gold credit equals the seam's sell
// TOTAL for count, where the seam has already applied the ×buyback at the home port.
// The total is credited AS-IS (NOT a per-unit price × count).
func TestTradeSell_BuybackAtHomePort(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	port, goods, dx, dy := findReachableTradablePort(t)
	if port == nil {
		t.Skip("no reachable tradable port within the trade gate")
	}
	idx := firstFleetIdx(t, k)
	parkFleetAtDock(t, k, idx, dx, dy)

	const count int32 = 4
	buyTotal := serverBuyTotal(port, goods, count)
	k.CheatItem(cms.ItemNoGold, int(buyTotal)+1000)
	k.ReqTradeBuy(port.No, goods.No, buyTotal, count)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("setup buy failed: %v"), k.GetLastErr())
	}

	sellTotal := serverSellTotal(port, goods, count)
	goldBefore := k.CountItem(cms.ItemNoGold)
	k.ReqTradeSell(port.No, goods.No, sellTotal, count)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("trade/sell at home port failed: %v"), k.GetLastErr())
	}
	if got := k.CountItem(cms.ItemNoGold) - goldBefore; got != int(sellTotal) {
		t.Fatalf(color.Red("sell credit: want serverSellTotal=%d, got %d"), int(sellTotal), got)
	}
}

// TestTradeSell_NotMarketRestricted sells a tradable goods at a docked port that
// does NOT buy-offer it (the goods is in cargo from its home port) ⇒ success.
// Selling is deliberately not port-restricted. Requires two reachable ports.
func TestTradeSell_NotMarketRestricted(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	homePort, goods, hx, hy := findReachableTradablePort(t)
	if homePort == nil {
		t.Skip("no reachable tradable port within the trade gate")
	}

	// A second reachable port that does NOT offer this goods in its market.
	var otherPort *cms.FPortRow
	var ox, oy int32
	tilemap := genv.GOceanTilemap
	if tilemap == nil {
		t.Skip("ocean tilemap not loaded in this test env")
	}
	for _, p := range cms.PortArr {
		if p.No == homePort.No {
			continue
		}
		byItem := cms.MarketByPortItem[p.No]
		if byItem != nil && byItem[goods.ItemNo] != nil {
			continue // this port also offers the goods — not a "not-restricted" case
		}
		dx, dy, ok := genv.OceanPathfinder.TrySnapToNavigable(p.PosX, p.PosY, 20, tilemap)
		if !ok {
			continue
		}
		probe := &genv.FFleetItem{PosX: dx, PosY: dy}
		if wfleet.RoughPortDistance(probe, p) <= wfleet.FLEET_PORT_ENTER_MAX_TILES {
			otherPort, ox, oy = p, dx, dy
			break
		}
	}
	if otherPort == nil {
		t.Skip("no second reachable port lacking this goods' market")
	}

	idx := firstFleetIdx(t, k)
	// Buy at the home port.
	parkFleetAtDock(t, k, idx, hx, hy)
	const count int32 = 2
	buyTotal := serverBuyTotal(homePort, goods, count)
	k.CheatItem(cms.ItemNoGold, int(buyTotal)+1000)
	k.ReqTradeBuy(homePort.No, goods.No, buyTotal, count)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("setup buy failed: %v"), k.GetLastErr())
	}

	// Sail to the other port and sell there (it does NOT buy-offer the goods).
	parkFleetAtDock(t, k, idx, ox, oy)
	sellTotal := serverSellTotal(otherPort, goods, count)
	k.ReqTradeSell(otherPort.No, goods.No, sellTotal, count)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("sell at non-market port should succeed: %v"), k.GetLastErr())
	}
}

// TestTradeSell_PriceDrift_Rejected sells with a price that disagrees with the
// seam ⇒ CodeTradePriceChanged, no state change.
func TestTradeSell_PriceDrift_Rejected(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	port, goods, dx, dy := findReachableTradablePort(t)
	if port == nil {
		t.Skip("no reachable tradable port within the trade gate")
	}
	idx := firstFleetIdx(t, k)
	parkFleetAtDock(t, k, idx, dx, dy)

	const count int32 = 2
	buyTotal := serverBuyTotal(port, goods, count)
	k.CheatItem(cms.ItemNoGold, int(buyTotal)+1000)
	k.ReqTradeBuy(port.No, goods.No, buyTotal, count)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("setup buy failed: %v"), k.GetLastErr())
	}

	goldBefore := k.CountItem(cms.ItemNoGold)
	k.ReqTradeSell(port.No, goods.No, serverSellTotal(port, goods, count)+1, count)
	if k.GetLastSerr() != serr.CodeTradePriceChanged {
		t.Fatalf(color.Red("sell drift: want CodeTradePriceChanged, got %v"), k.GetLastSerr())
	}
	if got := k.CountItem(cms.ItemNoGold); got != goldBefore {
		t.Fatalf(color.Red("rejected sell changed gold: before %d, after %d"), goldBefore, got)
	}
}

// TestTradePortStatus_GoodsFromMarket verifies port_status returns goods sourced
// from the port's Market rows (one entry per tradable goods).
func TestTradePortStatus_GoodsFromMarket(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	port, _ := findTradablePortGoods()
	if port == nil {
		t.Skip("no tradable port goods in CMS")
	}

	// Expected goods set: fan out every Market row for the port to its tradable goods.
	want := map[cms.FGoodsNo]bool{}
	for _, m := range cms.MarketByPortItem[port.No] {
		if m == nil || m.ItemNoRow == nil {
			continue
		}
		for _, g := range m.ItemNoRow.GoodsNoRows {
			if g != nil && g.IsTradable {
				want[g.No] = true
			}
		}
	}

	k.ReqTradePortStatus(port.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("trade/port_status failed: %v"), k.GetLastErr())
	}
	resp, ok := k.LastL2cPacket().(*l2c.FTradePortStatus)
	if !ok {
		t.Fatal(color.Red("trade/port_status: unexpected packet type"))
	}
	got := map[cms.FGoodsNo]bool{}
	for _, g := range resp.Goods {
		got[g.GoodsNo] = true
	}
	if len(got) != len(want) {
		t.Fatalf(color.Red("port_status goods count: want %d, got %d"), len(want), len(got))
	}
	for no := range want {
		if !got[no] {
			t.Fatalf(color.Red("port_status missing market goods %d"), no)
		}
	}
}

// TestComputePortGoods_MultiGoodsItem_FansOutAll is the CRITICAL 1:N fan-out test:
// a Market item resolving (via ItemNoRow.GoodsNoRows) to ≥2 TRADABLE goods must
// yield one co.FPortGoods per tradable goods (count == #tradable GoodsNoRows, NOT
// #Market rows). It drives the real port_status handler over HTTP (the bot), so the
// production fan-out double-loop is exercised end-to-end. If the real CMS has no
// multi-goods market item, the test seeds a synthetic CMS graph (port_status needs
// no docking, only that cms.Port[portNo] exists) so the test is NEVER vacuous.
func TestComputePortGoods_MultiGoodsItem_FansOutAll(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// Look for a real multi-goods market item first.
	for _, port := range cms.PortArr {
		for _, m := range cms.MarketByPortItem[port.No] {
			if m == nil || m.ItemNoRow == nil {
				continue
			}
			var tradable []cms.FGoodsNo
			for _, g := range m.ItemNoRow.GoodsNoRows {
				if g != nil && g.IsTradable {
					tradable = append(tradable, g.No)
				}
			}
			if len(tradable) >= 2 {
				assertFanOut(t, k, port.No, m.ItemNo, tradable)
				return
			}
		}
	}

	// None in real CMS — synthesize one and restore the maps afterward. port_status
	// only requires cms.Port[portNo] to exist (no docking), so the bot can query it.
	const synthPort cms.FPortNo = 990001
	const synthItem cms.FItemNo = 990002
	g1 := &cms.FGoodsRow{No: 990010, ItemNo: synthItem, IsTradable: true, BasePrice: 100}
	g2 := &cms.FGoodsRow{No: 990011, ItemNo: synthItem, IsTradable: true, BasePrice: 200}
	gUntradable := &cms.FGoodsRow{No: 990012, ItemNo: synthItem, IsTradable: false, BasePrice: 300}
	item := &cms.FItemRow{No: synthItem, GoodsNoRows: []*cms.FGoodsRow{g1, g2, gUntradable}}
	market := &cms.FMarketRow{No: 990020, PortNo: synthPort, ItemNo: synthItem, BuyPricePercent: 100, ItemNoRow: item}
	port := &cms.FPortRow{No: synthPort}

	// Seed the CMS tables/ex-maps the seam + handler read, with restore.
	cms.Port[synthPort] = port
	cms.Goods[g1.No] = g1
	cms.Goods[g2.No] = g2
	cms.Goods[gUntradable.No] = gUntradable
	prevByPort := cms.MarketByPortItem[synthPort]
	cms.MarketByPortItem[synthPort] = map[cms.FItemNo]*cms.FMarketRow{synthItem: market}
	defer func() {
		delete(cms.Port, synthPort)
		delete(cms.Goods, g1.No)
		delete(cms.Goods, g2.No)
		delete(cms.Goods, gUntradable.No)
		if prevByPort == nil {
			delete(cms.MarketByPortItem, synthPort)
		} else {
			cms.MarketByPortItem[synthPort] = prevByPort
		}
	}()

	assertFanOut(t, k, synthPort, synthItem, []cms.FGoodsNo{g1.No, g2.No})
}

// assertFanOut drives the real port_status handler (over the bot) and checks that
// the goods belonging to itemNo in the response set exactly equal wantGoods (the
// untradable sibling goods must NOT appear). The port may offer other market items
// too — we assert the fan-out of THIS item is complete by filtering on item.
func assertFanOut(t *testing.T, k *kaiju.FKaiju, portNo cms.FPortNo, itemNo cms.FItemNo, wantGoods []cms.FGoodsNo) {
	t.Helper()
	k.ReqTradePortStatus(portNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("trade/port_status failed: %v"), k.GetLastErr())
	}
	resp, ok := k.LastL2cPacket().(*l2c.FTradePortStatus)
	if !ok {
		t.Fatal(color.Red("trade/port_status: unexpected packet type"))
	}
	want := map[cms.FGoodsNo]bool{}
	for _, no := range wantGoods {
		want[no] = true
	}
	seen := map[cms.FGoodsNo]bool{}
	for _, pg := range resp.Goods {
		if g := cms.Goods[pg.GoodsNo]; g != nil && g.ItemNo == itemNo {
			seen[pg.GoodsNo] = true
		}
	}
	if len(seen) != len(want) {
		t.Fatalf(color.Red("fan-out: item %d should emit %d tradable goods, got %d"), itemNo, len(want), len(seen))
	}
	for no := range want {
		if !seen[no] {
			t.Fatalf(color.Red("fan-out: missing goods %d for item %d"), no, itemNo)
		}
	}
}
