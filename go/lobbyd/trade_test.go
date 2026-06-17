package main

import (
	"fs1/cms"
	"fs1/common/color"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/fleet"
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
// market sells a TRADABLE goods, walking the CMS link chain exactly as the
// handler does. No reachability guarantee (used by read/param tests).
func findTradablePortGoods() (*cms.FPortRow, *cms.FGoodsRow) {
	for _, port := range cms.PortArr {
		for _, itemRow := range port.MarketItemNosRows {
			if itemRow == nil {
				continue
			}
			for _, goods := range itemRow.GoodsNoRows {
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
		for _, itemRow := range port.MarketItemNosRows {
			if itemRow == nil {
				continue
			}
			for _, g := range itemRow.GoodsNoRows {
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
	var found bool
	for _, g := range resp.Goods {
		if g.GoodsNo == goods.No {
			found = true
			if g.Price != goods.BasePrice {
				t.Fatalf(color.Red("price: want BasePrice %d, got %d"), goods.BasePrice, g.Price)
			}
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
		if len(p.MarketItemNos) == 0 {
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
	cost := goods.BasePrice * count
	k.CheatItem(cms.ItemNoGold, int(cost)+1000)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat gold failed: %v"), k.GetLastErr())
	}

	goldBefore := k.CountItem(cms.ItemNoGold)
	goodsItemBefore := k.CountItem(goods.ItemNo)

	k.ReqTradeBuy(port.No, goods.No, goods.BasePrice, count)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("trade/buy failed: %v"), k.GetLastErr())
	}

	if got := goldBefore - k.CountItem(cms.ItemNoGold); got != int(cost) {
		t.Fatalf(color.Red("gold debit: want %d, got %d"), int(cost), got)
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
	if avg != goods.BasePrice {
		t.Fatalf(color.Red("cargo AverageCost: want %d, got %d"), goods.BasePrice, avg)
	}
}

// TestTradeBuyPriceChanged verifies the price-match gate: a buy whose price does
// not equal the server price is rejected with CodeTradePriceChanged (toast).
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
	k.ReqTradeBuy(port.No, goods.No, goods.BasePrice+1, 1)
	if k.GetLastSerr() != serr.CodeTradePriceChanged {
		t.Fatalf(color.Red("wrong price: want CodeTradePriceChanged, got %v"), k.GetLastSerr())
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
	if goods.BasePrice <= 0 {
		t.Skip("goods has no positive price — cannot force insufficient gold")
	}
	idx := firstFleetIdx(t, k)
	parkFleetAtDock(t, k, idx, dx, dy)

	if cur := k.CountItem(cms.ItemNoGold); cur > 0 {
		k.CheatItem(cms.ItemNoGold, -cur)
	}

	k.ReqTradeBuy(port.No, goods.No, goods.BasePrice, 1)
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
	idx := firstFleetIdx(t, k)
	parkFleetAtDock(t, k, idx, dx, dy)

	k.CheatItem(cms.ItemNoGold, 100000000)

	// Fill cargo to exactly the cap (100) — the boundary is allowed.
	k.ReqTradeBuy(port.No, goods.No, goods.BasePrice, 100)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("buy to cap (100) should succeed: %v"), k.GetLastErr())
	}

	parked := k.GetFleet().MapByIdx[idx]
	var before int64
	for i := range parked.Cargo {
		before += parked.Cargo[i].Amount
	}

	// One more unit (→101) overflows → reject, cargo unchanged.
	k.ReqTradeBuy(port.No, goods.No, goods.BasePrice, 1)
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
