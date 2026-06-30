package trade

// Unit test for computePortGoods' cargo-goods inclusion (the UWO-parity behavior that
// lets the client price a SELL of a goods NOT in the docked port's market). DB-free,
// Redis-free: it seeds the cms package maps directly and relies on GetPercent defaulting
// to 100 with no wredis client. The 1:N market fan-out itself is covered end-to-end by
// lobbyd.TestComputePortGoods_MultiGoodsItem_FansOutAll (over the bot); this isolates the
// cargo union + dedup.

import (
	"context"
	"testing"

	"fs1/cms"
	"fs1/common/wredis"
	"fs1/lobbyd/genv"
)

// TestComputePortGoods_IncludesCargoGoods — a tradable goods held in the fleet cargo but
// NOT in the port's market MUST appear in the 시세 list (so the client gets its real 시세
// for a sell), and a goods that is in BOTH the market and the cargo appears exactly once.
func TestComputePortGoods_IncludesCargoGoods(t *testing.T) {
	const (
		portNo    cms.FPortNo = 991001
		itemMkt   cms.FItemNo = 991002 // offered by the port's market
		itemCargo cms.FItemNo = 991003 // only in the fleet cargo, NOT the market
	)
	gMkt := &cms.FGoodsRow{No: 991010, ItemNo: itemMkt, IsTradable: true, BasePrice: 100}
	gCargo := &cms.FGoodsRow{No: 991011, ItemNo: itemCargo, IsTradable: true, BasePrice: 200}
	itemMktRow := &cms.FItemRow{No: itemMkt, GoodsNoRows: []*cms.FGoodsRow{gMkt}}
	itemCargoRow := &cms.FItemRow{No: itemCargo, GoodsNoRows: []*cms.FGoodsRow{gCargo}}
	market := &cms.FMarketRow{No: 991020, PortNo: portNo, ItemNo: itemMkt, BuyPricePercent: 100, ItemNoRow: itemMktRow}

	cms.Goods[gMkt.No] = gMkt
	cms.Goods[gCargo.No] = gCargo
	cms.Item[itemMkt] = itemMktRow
	cms.Item[itemCargo] = itemCargoRow
	// MarketByPortItem is a CmsEx map that is nil until cms.Init/postLoad runs (unlike the
	// init-make'd Goods/Item tables), so replace the whole map and restore it wholesale.
	prevMByPort := cms.MarketByPortItem
	cms.MarketByPortItem = map[cms.FPortNo]map[cms.FItemNo]*cms.FMarketRow{
		portNo: {itemMkt: market},
	}
	defer func() {
		delete(cms.Goods, gMkt.No)
		delete(cms.Goods, gCargo.No)
		delete(cms.Item, itemMkt)
		delete(cms.Item, itemCargo)
		cms.MarketByPortItem = prevMByPort
	}()

	ctx := context.Background()

	// Cargo holds the non-market goods → it must be in the 시세 list alongside the market goods.
	cargo := []genv.FFleetCargo{{ItemNo: itemCargo, Amount: 5}}
	out := computePortGoods(ctx, 1, 1, portNo, cargo, 0)
	got := map[cms.FGoodsNo]int{}
	for _, pg := range out {
		got[pg.GoodsNo]++
	}
	if got[gMkt.No] != 1 {
		t.Fatalf("market goods %d: want 1 entry, got %d", gMkt.No, got[gMkt.No])
	}
	if got[gCargo.No] != 1 {
		t.Fatalf("cargo-only goods %d: must be included for sell, got %d entries", gCargo.No, got[gCargo.No])
	}

	// A goods in BOTH the market and the cargo appears exactly once (dedup).
	both := []genv.FFleetCargo{{ItemNo: itemMkt, Amount: 3}}
	out2 := computePortGoods(ctx, 1, 1, portNo, both, 0)
	count := 0
	for _, pg := range out2 {
		if pg.GoodsNo == gMkt.No {
			count++
		}
	}
	if count != 1 {
		t.Fatalf("goods in both market and cargo: want 1 (deduped), got %d", count)
	}

	// Empty cargo → only the market goods (cargo union is purely additive).
	out3 := computePortGoods(ctx, 1, 1, portNo, nil, 0)
	for _, pg := range out3 {
		if pg.GoodsNo == gCargo.No {
			t.Fatalf("cargo-only goods %d leaked into an empty-cargo result", gCargo.No)
		}
	}
}

// TestComputePortGoods_CarriesEventType — an active 교역 이벤트(phase 5) at a (port, goods) is
// surfaced on co.FPortGoods.EventType for the client indicator; a goods with no event reads None.
func TestComputePortGoods_CarriesEventType(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	const (
		serverId cms.FServerId = 1
		portNo   cms.FPortNo   = 992001
		itemA    cms.FItemNo   = 992002
		itemB    cms.FItemNo   = 992003
	)
	gEvt := &cms.FGoodsRow{No: 992010, ItemNo: itemA, IsTradable: true, BasePrice: 100}
	gNone := &cms.FGoodsRow{No: 992011, ItemNo: itemB, IsTradable: true, BasePrice: 100}
	itemARow := &cms.FItemRow{No: itemA, GoodsNoRows: []*cms.FGoodsRow{gEvt}}
	itemBRow := &cms.FItemRow{No: itemB, GoodsNoRows: []*cms.FGoodsRow{gNone}}

	cms.Goods[gEvt.No] = gEvt
	cms.Goods[gNone.No] = gNone
	cms.Item[itemA] = itemARow
	cms.Item[itemB] = itemBRow
	prevMByPort := cms.MarketByPortItem
	cms.MarketByPortItem = map[cms.FPortNo]map[cms.FItemNo]*cms.FMarketRow{
		portNo: {
			itemA: {No: 992020, PortNo: portNo, ItemNo: itemA, ItemNoRow: itemARow},
			itemB: {No: 992021, PortNo: portNo, ItemNo: itemB, ItemNoRow: itemBRow},
		},
	}
	defer func() {
		delete(cms.Goods, gEvt.No)
		delete(cms.Goods, gNone.No)
		delete(cms.Item, itemA)
		delete(cms.Item, itemB)
		cms.MarketByPortItem = prevMByPort
	}()

	ctx := context.Background()
	if err := genv.TradeWorldStore.SetEvent(ctx, serverId, portNo, gEvt.No, cms.TradeEventTypeShortage); err != nil {
		t.Fatalf("seed event: %v", err)
	}

	out := computePortGoods(ctx, serverId, 1, portNo, nil, 0)
	byGoods := map[cms.FGoodsNo]cms.ETradeEventType{}
	for _, pg := range out {
		byGoods[pg.GoodsNo] = pg.EventType
	}
	if byGoods[gEvt.No] != cms.TradeEventTypeShortage {
		t.Fatalf("evented goods: want EventType Shortage on the wire, got %d", byGoods[gEvt.No])
	}
	if byGoods[gNone.No] != cms.TradeEventTypeNone {
		t.Fatalf("non-evented goods: want EventType None, got %d", byGoods[gNone.No])
	}
}
