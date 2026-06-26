package main

import (
	"fs1/cms"
	"fs1/common/color"
	"fs1/lobbyd/world/wfleet"
	"fs1/proto/l2c"
	"fs1/serr"
	"testing"

	"fs1/botm/kaiju"
)

// seedCargoByBuy parks the FirstFleet at the port dock, funds gold, and buys
// `count` of `goods` so the bot's cargo holds it — the precondition for the sell
// tests. Returns the parked fleet idx. Gold is over-funded so a later sell's credit
// assertion measures only the sale, not the seed.
func seedCargoByBuy(t *testing.T, k *kaiju.FKaiju, port *cms.FPortRow, goods *cms.FGoodsRow,
	dx, dy int32, count int32) cms.FDefaultFleetNo {
	idx := firstFleetIdx(t, k)
	parkFleetAtDock(t, k, idx, dx, dy)

	buyTotal := serverBuyTotal(port, goods, count)
	k.CheatItem(cms.ItemNoGold, int(buyTotal)+1_000_000)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat gold failed: %v"), k.GetLastErr())
	}

	k.ReqTradeBuy(port.No, goods.No, buyTotal, count)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("seed buy failed: %v"), k.GetLastErr())
	}
	return idx
}

// cargoSlot returns (amount, averageCost, present) for goods.ItemNo in the parked
// fleet's cargo.
func cargoSlot(k *kaiju.FKaiju, idx cms.FDefaultFleetNo, itemNo cms.FItemNo) (int64, int32, bool) {
	parked := k.GetFleet().MapByIdx[idx]
	for i := range parked.Cargo {
		if parked.Cargo[i].ItemNo == itemNo {
			return parked.Cargo[i].Amount, parked.Cargo[i].AverageCost, true
		}
	}
	return 0, 0, false
}

// TestTradeSellHappy seeds cargo via a buy, sells part of it, and asserts: cargo
// decremented by exactly sellCount, the remaining slot's AverageCost PRESERVED,
// gold credited by exactly the seam's sell TOTAL for sellCount, the response carries
// the port's goods + port_no, and the ItemDiff carries the positive gold delta.
func TestTradeSellHappy(t *testing.T) {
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
	const buyCount int32 = 5
	const sellCount int32 = 3
	sellTotal := serverSellTotal(port, goods, sellCount)
	if sellTotal <= 0 {
		t.Skip("goods has no positive sell total — a 0-gold sale produces an empty diff")
	}

	idx := seedCargoByBuy(t, k, port, goods, dx, dy, buyCount)

	amtBefore, avgBefore, ok := cargoSlot(k, idx, goods.ItemNo)
	if !ok || amtBefore != int64(buyCount) {
		t.Fatalf(color.Red("seed cargo: want %d, got %d (present=%v)"), buyCount, amtBefore, ok)
	}
	goldBefore := k.CountItem(cms.ItemNoGold)

	k.ReqTradeSell(port.No, goods.No, sellTotal, sellCount)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("trade/sell failed: %v"), k.GetLastErr())
	}

	// (a) cargo decremented by exactly sellCount; (b) AverageCost preserved.
	amtAfter, avgAfter, ok := cargoSlot(k, idx, goods.ItemNo)
	if !ok || amtAfter != int64(buyCount-sellCount) {
		t.Fatalf(color.Red("cargo amount: want %d, got %d (present=%v)"), buyCount-sellCount, amtAfter, ok)
	}
	if avgAfter != avgBefore {
		t.Fatalf(color.Red("AverageCost not preserved: before %d, after %d"), avgBefore, avgAfter)
	}

	// (c) gold credited by exactly the seam's sell TOTAL for sellCount (credited as-is).
	credit := int(sellTotal)
	if got := k.CountItem(cms.ItemNoGold) - goldBefore; got != credit {
		t.Fatalf(color.Red("gold credit: want serverSellTotal=%d, got %d"), credit, got)
	}

	// (d) response carries port_no + goods; (e) ItemDiff has the positive gold delta.
	resp, ok := k.LastL2cPacket().(*l2c.FTradeSell)
	if !ok {
		t.Fatal(color.Red("trade/sell: unexpected packet type"))
	}
	if resp.PortNo != port.No {
		t.Fatalf(color.Red("resp.PortNo: want %d, got %d"), port.No, resp.PortNo)
	}
	if len(resp.Goods) == 0 {
		t.Fatal(color.Red("resp.Goods empty — port_goods not recomputed"))
	}
	var goldDelta int64
	for i := range resp.ItemDiff {
		if resp.ItemDiff[i].No == cms.ItemNoGold {
			goldDelta = int64(resp.ItemDiff[i].Amount)
		}
	}
	if goldDelta != int64(credit) {
		t.Fatalf(color.Red("ItemDiff gold delta: want +%d, got %d"), credit, goldDelta)
	}
}

// TestTradeSellFullStackRemovesSlot (MANDATORY, AC-S3): selling the ENTIRE cargo
// amount drops the slot from Cargo rather than leaving an Amount-0 slot. This is the
// divergent cargo-algebra edge (decrement + slot-drop is not a buy mirror).
func TestTradeSellFullStackRemovesSlot(t *testing.T) {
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
	const count int32 = 4
	sellTotal := serverSellTotal(port, goods, count)
	if sellTotal <= 0 {
		t.Skip("goods has no positive sell total — a 0-gold sale produces an empty diff")
	}

	idx := seedCargoByBuy(t, k, port, goods, dx, dy, count)

	k.ReqTradeSell(port.No, goods.No, sellTotal, count)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("full-stack trade/sell failed: %v"), k.GetLastErr())
	}

	if amt, _, present := cargoSlot(k, idx, goods.ItemNo); present {
		t.Fatalf(color.Red("slot not removed after full sell: amount=%d (want slot dropped)"), amt)
	}
}

// TestTradeSellPriceChanged: a sell whose TotalPrice != server total is rejected with
// CodeTradePriceChanged (toast); cargo and gold are unchanged.
func TestTradeSellPriceChanged(t *testing.T) {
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

	const count int32 = 3
	idx := seedCargoByBuy(t, k, port, goods, dx, dy, count)
	amtBefore, _, _ := cargoSlot(k, idx, goods.ItemNo)
	goldBefore := k.CountItem(cms.ItemNoGold)

	k.ReqTradeSell(port.No, goods.No, serverSellTotal(port, goods, 1)+1, 1)
	if k.GetLastSerr() != serr.CodeTradePriceChanged {
		t.Fatalf(color.Red("wrong total: want CodeTradePriceChanged, got %v"), k.GetLastSerr())
	}
	if amtAfter, _, _ := cargoSlot(k, idx, goods.ItemNo); amtAfter != amtBefore {
		t.Fatalf(color.Red("rejected sell mutated cargo: before %d, after %d"), amtBefore, amtAfter)
	}
	if got := k.CountItem(cms.ItemNoGold); got != goldBefore {
		t.Fatalf(color.Red("rejected sell mutated gold: before %d, after %d"), goldBefore, got)
	}
}

// TestTradeSellNoCargo: selling a goods absent from cargo, or selling more than the
// slot holds, is rejected with CodeTradeNoCargo (toast) with no cargo/gold mutation.
func TestTradeSellNoCargo(t *testing.T) {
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
	// The cargo gate precedes the price gate, so the sell TotalPrice value is
	// irrelevant to these rejections — sellTotal(1) is used purely as a well-formed arg.
	sellTotal1 := serverSellTotal(port, goods, 1)

	idx := firstFleetIdx(t, k)
	parkFleetAtDock(t, k, idx, dx, dy)
	goldBefore := k.CountItem(cms.ItemNoGold)

	// (a) goods not in cargo (empty cargo) → reject (cargo gate precedes price).
	k.ReqTradeSell(port.No, goods.No, sellTotal1, 1)
	if k.GetLastSerr() != serr.CodeTradeNoCargo {
		t.Fatalf(color.Red("empty cargo sell: want CodeTradeNoCargo, got %v"), k.GetLastSerr())
	}

	// (b) seed a small amount, then sell MORE than held → same reject.
	const seed int32 = 2
	buyTotal := serverBuyTotal(port, goods, seed)
	k.CheatItem(cms.ItemNoGold, int(buyTotal)+1_000_000)
	k.ReqTradeBuy(port.No, goods.No, buyTotal, seed)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("seed buy failed: %v"), k.GetLastErr())
	}
	amtBefore, _, _ := cargoSlot(k, idx, goods.ItemNo)
	goldBefore = k.CountItem(cms.ItemNoGold)

	k.ReqTradeSell(port.No, goods.No, serverSellTotal(port, goods, seed+1), seed+1)
	if k.GetLastSerr() != serr.CodeTradeNoCargo {
		t.Fatalf(color.Red("oversell: want CodeTradeNoCargo, got %v"), k.GetLastSerr())
	}
	if amtAfter, _, _ := cargoSlot(k, idx, goods.ItemNo); amtAfter != amtBefore {
		t.Fatalf(color.Red("rejected oversell mutated cargo: before %d, after %d"), amtBefore, amtAfter)
	}
	if got := k.CountItem(cms.ItemNoGold); got != goldBefore {
		t.Fatalf(color.Red("rejected oversell mutated gold: before %d, after %d"), goldBefore, got)
	}
}

// TestTradeSellPortTooFar: selling from the default (homestead) fleet position —
// beyond the trade entry gate — is rejected with CodePortTooFar (toast).
func TestTradeSellPortTooFar(t *testing.T) {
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

	k.ReqTradeSell(port.No, goods.No, goods.BasePrice, 1)
	if k.GetLastSerr() != serr.CodePortTooFar {
		t.Fatalf(color.Red("far sell: want CodePortTooFar, got %v"), k.GetLastSerr())
	}
}

// TestTradeBuyReturnsPortGoods (AC-1..AC-3): after a buy, the l2c.FTradeBuy carries
// the port's recomputed goods list + port_no; after port_status, port_no is set.
func TestTradeBuyReturnsPortGoods(t *testing.T) {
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

	buyTotal := serverBuyTotal(port, goods, 1)
	k.CheatItem(cms.ItemNoGold, int(buyTotal)+1_000_000)
	k.ReqTradeBuy(port.No, goods.No, buyTotal, 1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("trade/buy failed: %v"), k.GetLastErr())
	}
	buyResp, ok := k.LastL2cPacket().(*l2c.FTradeBuy)
	if !ok {
		t.Fatal(color.Red("trade/buy: unexpected packet type"))
	}
	if buyResp.PortNo != port.No {
		t.Fatalf(color.Red("buy resp.PortNo: want %d, got %d"), port.No, buyResp.PortNo)
	}
	if len(buyResp.Goods) == 0 {
		t.Fatal(color.Red("buy resp.Goods empty — port_goods not returned"))
	}

	k.ReqTradePortStatus(port.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("trade/port_status failed: %v"), k.GetLastErr())
	}
	psResp, ok := k.LastL2cPacket().(*l2c.FTradePortStatus)
	if !ok {
		t.Fatal(color.Red("trade/port_status: unexpected packet type"))
	}
	if psResp.PortNo != port.No {
		t.Fatalf(color.Red("port_status resp.PortNo: want %d, got %d"), port.No, psResp.PortNo)
	}
}
