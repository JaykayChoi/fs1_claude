using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network;

namespace FS1.ViewModels.Port
{
    // Market (교역소) popup ViewModel — buy + 시세. Reads the active port from
    // IReadOnlyPortHudState.CurrentPort (GameSceneService.LoadPortAsync seeds it before
    // PortScene roots the Port HUD), fetches the port's 시세 through ITradeBackend, and
    // exposes the cached per-goods rows from ITradeStore to the View. One row per
    // goods_no (item_no → goods is 1:N): the per-unit price is CLIENT-COMPUTED (BuildRows
    // via TradePriceCalculator — the go server sends only the raw 시세 percent + buyable_count,
    // not a price) plus the CMS display fields (name / icon / grade).
    //
    // The View calls GetPortStatusAsync() from OnPopupOpened() as fire-and-forget
    // (PopupFactory.Open() is synchronous and never calls InitializeAsync); TradeStore
    // raises GoodsChanged when the response lands, and the View re-reads BuildRows().
    public sealed class MarketPopupViewModel : ViewModelBase
    {
        private readonly ITradeBackend tradeBackend;
        private readonly ITradeStore tradeStore;
        private readonly IFleetStore fleetStore;
        private readonly IReadOnlyPortHudState portHudState;
        private readonly ICmsProvider cms;

        public MarketPopupViewModel(
            ITradeBackend tradeBackend,
            ITradeStore tradeStore,
            IFleetStore fleetStore,
            IReadOnlyPortHudState portHudState,
            ICmsProvider cms)
        {
            this.tradeBackend = tradeBackend;
            this.tradeStore = tradeStore;
            this.fleetStore = fleetStore;
            this.portHudState = portHudState;
            this.cms = cms;
        }

        // Raised when TradeStore replaces its goods cache (a fresh port_status landed).
        public event System.Action GoodsChanged
        {
            add => tradeStore.GoodsChanged += value;
            remove => tradeStore.GoodsChanged -= value;
        }

        // No active port → -1 (defensive; the popup is only reachable from within a port).
        public PortNo CurrentPortNo
        {
            get
            {
                CmsPortRow port = portHudState.CurrentPort;
                return new PortNo(port?.No ?? -1);
            }
        }

        // Fire the read-only 시세 fetch for the current port. Fire-and-forget at the call
        // site (the View Forget()s it); the response publishes L2C.TradePortStatus →
        // TradeStore caches it → GoodsChanged fires → the View re-reads BuildRows().
        public UniTask GetPortStatusAsync()
        {
            return tradeBackend.GetPortStatusAsync(CurrentPortNo);
        }

        // Current per-goods buy rows in CMS Market.No ascending order. Items are ordered by
        // CmsEx.PortMarketGoods (built once from Market rows sorted by No) so the buy list
        // reflects the designer-assigned CMS order rather than the server's 시세 arrival order.
        //
        // The displayed BUY price is the PRE-TAX per-unit price the client computes from CMS
        // (BasePrice × Market.BuyPricePercent) + the port_status 시세 pg.Percent via
        // TradePriceCalculator.BuyUnitPreTax — the go server no longer sends a computed price (it
        // sends only the raw 시세 percent + per-port tax). The total the buy popup sends carries the
        // tax; this display value stays pre-tax.
        //
        // An item_no in PortMarketGoods with no matching PortGoods in TradeStore is skipped
        // (port_status not yet fetched, or the goods is absent from this port's 시세 — defensive).
        public List<MarketGoodsRow> BuildRows()
        {
            var result = new List<MarketGoodsRow>();

            IReadOnlyList<PortGoods> portGoods = tradeStore.Goods;
            if (portGoods == null)
            {
                return result;
            }

            CmsPortRow port = portHudState.CurrentPort;
            int portNo = port?.No ?? -1;

            if (!CmsEx.PortMarketGoods.TryGetValue(portNo, out List<int> orderedItemNos))
            {
                return result;
            }

            foreach (int itemNo in orderedItemNos)
            {
                CmsItemRow itemRow = cms.GetItem(itemNo);
                if (itemRow?.GoodsNoRows == null)
                {
                    continue;
                }

                foreach (CmsGoodsRow goodsRow in itemRow.GoodsNoRows)
                {
                    if (goodsRow == null)
                    {
                        continue;
                    }

                    GoodsNo goodsNo = goodsRow.GetCmsType();
                    PortGoods pg = FindPortGoods(portGoods, goodsNo);
                    if (pg == null)
                    {
                        continue;
                    }

                    int unitPreTax = ComputeBuyUnitPreTax(port, goodsRow, pg.Percent);
                    result.Add(new MarketGoodsRow(goodsNo, unitPreTax, pg.Percent,
                        pg.BuyableCount, itemRow, pg.EventType));
                }
            }

            return result;
        }

        // Current SELL rows: EVERY tradable goods the first fleet holds in cargo — NOT restricted
        // to this port's market. Selling is port-agnostic (trade/sell drops the port-market gate
        // buy keeps): a fleet may sell any tradable cargo at any docked port, so we walk the
        // FLEET'S CARGO rather than the port's 시세. For each held cargo item we walk its goods rows
        // (one item_no maps to MULTIPLE goods, 1:N) and emit one sell row PER TRADABLE goods,
        // carrying that goods' price + the held cargo amount; the goods_no sent to trade/sell is
        // thus unambiguous. "Tradable" is the GOODS row's IsTradable (CmsItemRow has no IsTradable);
        // an item with no tradable goods row is simply omitted. Empty when the fleet holds no
        // tradable cargo.
        //
        // The displayed sell price is the PRE-TAX per-unit SELL price the client computes from CMS
        // (BasePrice × Port.SellPricePercents × home-port buyback) + the port_status 시세 percent via
        // TradePriceCalculator.SellUnitPreTax — it MUST equal the server's pre-tax unit so the
        // tax-included total the sell popup sends matches the server's GetSellTotal (a wrong value
        // would drift and every sell would be rejected with trade_price_changed). The port_status
        // cache (TradeStore goods for this port) carries the 시세 percent per goods, read by goods_no.
        //
        // 시세 PERCENT SOURCE: port_status now sends the UNION of the port's market goods AND the first
        // fleet's cargo goods, so a held cargo goods — even one this port does NOT stock — arrives in
        // the port_status cache with its real 시세 (computePortGoods fans the cargo out too). The percent
        // therefore ALWAYS comes from port_status (FindPortGoods finds it) on the normal flow; the
        // percent = 100 below is only a true last-resort defensive fallback (port_status somehow missing
        // the goods, e.g. a fetch race), matching the server's GetPercent default for an absent 시세. The
        // SellPricePercent / buyback always come from CMS for THIS port, so the pre-tax unit stays exact.
        public List<MarketSellRow> BuildSellRows()
        {
            var result = new List<MarketSellRow>();

            Fleet fleet = fleetStore.FirstFleet;
            if (fleet?.Cargos == null)
            {
                return result;
            }

            CmsPortRow port = portHudState.CurrentPort;
            IReadOnlyList<PortGoods> portGoods = tradeStore.GoodsForPort(CurrentPortNo.Value);

            foreach (FleetCargo cargo in fleet.Cargos)
            {
                long held = cargo.Amount;
                if (held <= 0)
                {
                    continue;
                }

                CmsItemRow itemRow = cms.GetItem(cargo.ItemNo);
                if (itemRow?.GoodsNoRows == null)
                {
                    continue;
                }

                foreach (CmsGoodsRow goodsRow in itemRow.GoodsNoRows)
                {
                    if (goodsRow == null || !goodsRow.IsTradable)
                    {
                        continue;
                    }

                    GoodsNo goodsNo = goodsRow.GetCmsType();
                    // percent = the port_status 시세 for this goods. port_status sends cargo goods too
                    // (the union), so a held goods normally arrives here even when this port does not
                    // stock it; the 100 is only a last-resort fallback for the goods being absent from
                    // port_status (a fetch race), matching the server's absent-시세 default.
                    PortGoods pg = FindPortGoods(portGoods, goodsNo);
                    int percent = pg != null ? pg.Percent : 100;
                    ETradeEventType eventType = pg != null ? pg.EventType : ETradeEventType.None;
                    int sellPrice = ComputeSellUnitPreTax(port, goodsRow, percent);

                    result.Add(new MarketSellRow(goodsNo, sellPrice, percent, held, itemRow, eventType));
                }
            }

            return result;
        }

        // PRE-TAX per-unit BUY price for (port, goods) at the given 시세 percent — the displayed value
        // the buy drift gate (via the tax-included total) validates against. Mirrors the economy seam's
        // GetBuyPrice: BasePrice × percent × Market.BuyPricePercent, ceil. BuyPricePercent defaults to
        // 100 when the goods is not offered at the port (defensive — buy rows only list in-market goods).
        private int ComputeBuyUnitPreTax(CmsPortRow port, CmsGoodsRow goods, int percent)
        {
            int buyPricePercent = BuyPricePercentOf(port, goods.ItemNo);
            return TradePriceCalculator.BuyUnitPreTax(goods.BasePrice, percent, buyPricePercent);
        }

        // PRE-TAX per-unit SELL price for (port, goods) at the given 시세 percent — mirrors the economy
        // seam's GetSellPrice: BasePrice × percent × SellPricePercent (floor), then × buyback when the
        // docked port is the goods' home/buying market. SellPricePercent is clamped to 100 BEFORE the
        // buyback (empty/out-of-range matrix).
        private int ComputeSellUnitPreTax(CmsPortRow port, CmsGoodsRow goods, int percent)
        {
            int sellPricePercent = SellPricePercentOf(port, goods);
            bool isHome = IsHomeMarket(port, goods.ItemNo);
            return TradePriceCalculator.SellUnitPreTax(
                goods.BasePrice, percent, sellPricePercent, isHome,
                TradeLocalGoodsBuybackPermille.Value);
        }

        // Market.BuyPricePercent for (port, item), or 100 when the item is not in the port's market —
        // mirror of go buyPricePercentOf / the economy seam's BuyPricePercentOf.
        private static int BuyPricePercentOf(CmsPortRow port, int itemNo)
        {
            if (port != null
                && CmsEx.MarketByPortItem.TryGetValue(port.No, out var byItem)
                && byItem.TryGetValue(itemNo, out CmsMarketRow row)
                && row != null)
            {
                return row.BuyPricePercent;
            }
            return 100;
        }

        // Port.SellPricePercents[GoodsIndexByNo[goods]], clamped to 100 when the port has no matrix,
        // the goods has no index, or the index is out of range — mirror of go sellPricePercentOf.
        private static int SellPricePercentOf(CmsPortRow port, CmsGoodsRow goods)
        {
            if (port?.SellPricePercents == null || port.SellPricePercents.Count == 0)
            {
                return 100;
            }
            if (!CmsEx.GoodsIndexByNo.TryGetValue(goods.No, out int idx)
                || idx < 0 || idx >= port.SellPricePercents.Count)
            {
                return 100;
            }
            return port.SellPricePercents[idx];
        }

        // Whether (port, item) is a Market membership pair (the docked port is the goods' home/buying
        // port) — the sell buyback gate, mirror of go homeMarketRow's ok.
        private static bool IsHomeMarket(CmsPortRow port, int itemNo)
        {
            return port != null
                && CmsEx.MarketByPortItem.TryGetValue(port.No, out var byItem)
                && byItem.ContainsKey(itemNo);
        }

        // The cached PortGoods for a goods_no at this port (the port_status Percent source), or null
        // when the port's 시세 list does not include it. port_status now sends the port's market goods
        // AND the first fleet's cargo goods, so a held cargo goods normally IS present (even when this
        // port does not stock it); null is the defensive last-resort case (e.g. port_status not yet
        // fetched for this goods).
        private static PortGoods FindPortGoods(IReadOnlyList<PortGoods> portGoods, GoodsNo goodsNo)
        {
            if (portGoods == null)
            {
                return null;
            }
            foreach (PortGoods pg in portGoods)
            {
                if (pg.GoodsNo == goodsNo)
                {
                    return pg;
                }
            }
            return null;
        }
    }

    // One displayable market row for a goods_no: the CLIENT-COMPUTED pre-tax unit Price
    // (BuildRows via TradePriceCalculator) + the server-sent raw 시세 Percent / buyable_count,
    // plus its CMS item row (name / image / grade / tooltip). Built by
    // MarketPopupViewModel.BuildRows from ITradeStore + ICmsProvider.
    public readonly struct MarketGoodsRow
    {
        public GoodsNo GoodsNo { get; }
        public int Price { get; }
        public int Percent { get; }
        public int BuyableCount { get; }
        public CmsItemRow Item { get; }

        // The active 교역 이벤트(phase 5) at this (port, goods), or None. Display-only: the View shows a
        // per-goods badge; the price is already in Percent (an active event forces the 시세 into its band).
        public ETradeEventType EventType { get; }

        public MarketGoodsRow(GoodsNo goodsNo, int price, int percent, int buyableCount,
            CmsItemRow item, ETradeEventType eventType)
        {
            GoodsNo = goodsNo;
            Price = price;
            Percent = percent;
            BuyableCount = buyableCount;
            Item = item;
            EventType = eventType;
        }
    }

    // One displayable SELL row: the sell price + percent for a goods_no, the amount the first
    // fleet currently HOLDS in cargo (the sell-quantity upper bound), and the CMS item row
    // (name / image / grade / tooltip). Built by BuildSellRows by walking the fleet's cargo and
    // emitting one row per TRADABLE goods backing a held item (sell is not port-restricted).
    public readonly struct MarketSellRow
    {
        public GoodsNo GoodsNo { get; }
        public int Price { get; }
        public int Percent { get; }
        public long CargoAmount { get; }
        public CmsItemRow Item { get; }

        // The active 교역 이벤트(phase 5) at this (port, goods), or None — same display-only badge as the buy row.
        public ETradeEventType EventType { get; }

        public MarketSellRow(GoodsNo goodsNo, int price, int percent, long cargoAmount,
            CmsItemRow item, ETradeEventType eventType)
        {
            GoodsNo = goodsNo;
            Price = price;
            Percent = percent;
            CargoAmount = cargoAmount;
            Item = item;
            EventType = eventType;
        }
    }
}
