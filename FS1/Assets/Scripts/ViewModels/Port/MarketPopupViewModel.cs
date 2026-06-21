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
    // goods_no (item_no → goods is 1:N), each carrying the server-authoritative
    // price / percent / buyable_count plus the CMS display fields (name / icon / grade).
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

        // Buy `count` of `goodsNo` at the price the row displayed. The server re-validates
        // the price (trade_price_changed toast on mismatch), distance, capacity and gold.
        public UniTask BuyAsync(GoodsNo goodsNo, int displayedPrice, int count)
        {
            return tradeBackend.BuyAsync(CurrentPortNo, goodsNo, displayedPrice, count);
        }

        // Current per-goods rows from the TradeStore cache, joined with CMS display data.
        // Empty before any fetch / after Clear(); rows whose goods/item CMS row is missing
        // are skipped (defensive — a server goods_no with no client CMS row can't render).
        public List<MarketGoodsRow> BuildRows()
        {
            var result = new List<MarketGoodsRow>();
            IReadOnlyList<PortGoods> goods = tradeStore.Goods;
            if (goods == null)
            {
                return result;
            }

            foreach (PortGoods pg in goods)
            {
                CmsGoodsRow goodsRow = cms.GetGoods(pg.GoodsNo);
                CmsItemRow itemRow = goodsRow?.ItemNoRow;
                if (goodsRow == null || itemRow == null)
                {
                    continue;
                }

                result.Add(new MarketGoodsRow(pg.GoodsNo, pg.Price, pg.Percent,
                    pg.BuyableCount, itemRow));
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
        // Price/percent come straight from CMS (BasePrice / 100 baseline) — the byte-identical
        // mirror of what the server's economy seam validates against today (genv.TradeStore.GetPrice
        // == goods.BasePrice, GetPercent == 100). This is the future-swap point: when a dynamic 시세
        // lands the client must read the same per-port/per-time price the server will validate, but
        // until then a CMS read keeps the displayed price in lockstep with the sell-side price gate.
        public List<MarketSellRow> BuildSellRows()
        {
            var result = new List<MarketSellRow>();

            Fleet fleet = fleetStore.FirstFleet;
            if (fleet?.Cargos == null)
            {
                return result;
            }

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

                    result.Add(new MarketSellRow(
                        goodsRow.GetCmsType(), goodsRow.BasePrice, 100, held, itemRow));
                }
            }

            return result;
        }
    }

    // One displayable market row: the server-authoritative 시세 (price / percent /
    // buyable_count) for a goods_no plus its CMS item row (name / image / grade /
    // tooltip). Built by MarketPopupViewModel.BuildRows from ITradeStore + ICmsProvider.
    public readonly struct MarketGoodsRow
    {
        public GoodsNo GoodsNo { get; }
        public int Price { get; }
        public int Percent { get; }
        public int BuyableCount { get; }
        public CmsItemRow Item { get; }

        public MarketGoodsRow(GoodsNo goodsNo, int price, int percent, int buyableCount,
            CmsItemRow item)
        {
            GoodsNo = goodsNo;
            Price = price;
            Percent = percent;
            BuyableCount = buyableCount;
            Item = item;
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

        public MarketSellRow(GoodsNo goodsNo, int price, int percent, long cargoAmount,
            CmsItemRow item)
        {
            GoodsNo = goodsNo;
            Price = price;
            Percent = percent;
            CargoAmount = cargoAmount;
            Item = item;
        }
    }
}
