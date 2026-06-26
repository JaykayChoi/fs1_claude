using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network;
using FS1.Views.Port;

namespace FS1.ViewModels.Port
{
    // 판매 수량 (sell-quantity) popup ViewModel — the inverse of MarketBuyPopupViewModel, and
    // pure C# (no UI Toolkit types). Opened from MarketPopupView's per-cargo 판매 button with a
    // MarketSellRow (goods_no + the displayed sell price + the CMS item + the held cargo amount).
    // The View picks a quantity; Confirm() sends the sale for that quantity through ITradeBackend.
    //
    // Created per-open by MarketSellPopupViewModelFactory (factory-created, NOT a DI singleton),
    // so the owning popup disposes it; it holds no subscriptions. Every value is read LIVE from
    // the injected stores at BuildParams time, so a cargo change between opens is reflected.
    //
    // It serves the SAME shared ItemQuantityPopupView as buy, but composes a DIFFERENT section
    // set: Header | Quantity | Buttons. Selling neither costs gold nor fills cargo, so the
    // Payment (affordability) and Capacity gates that buy shows do NOT apply — including them
    // would wrongly block a sale whose proceeds exceed the current gold balance. The sell upper
    // bound is simply the amount held in cargo.
    public sealed class MarketSellPopupViewModel
    {
        private readonly ITradeBackend tradeBackend;
        private readonly IFleetStore fleetStore;
        private readonly IReadOnlyPortHudState portHudState;
        private readonly IRewardPresentationService rewardPresentationService;
        private readonly ICmsProvider cms;
        private readonly ITradeStore tradeStore;

        // The cargo goods this popup is selling — set by the factory via Initialize before open.
        private MarketSellRow goods;

        public MarketSellPopupViewModel(
            ITradeBackend tradeBackend,
            IFleetStore fleetStore,
            IReadOnlyPortHudState portHudState,
            IRewardPresentationService rewardPresentationService,
            ICmsProvider cms,
            ITradeStore tradeStore)
        {
            this.tradeBackend = tradeBackend;
            this.fleetStore = fleetStore;
            this.portHudState = portHudState;
            this.rewardPresentationService = rewardPresentationService;
            this.cms = cms;
            this.tradeStore = tradeStore;
        }

        public void Initialize(MarketSellRow row)
        {
            goods = row;
        }

        public CmsItemRow Item => goods.Item;

        public GoodsNo GoodsNo => goods.GoodsNo;

        // The displayed SELL price (MarketSellRow.Price is populated from the port_status
        // PortGoods.SellPrice). This is the value sent as the sell-drift price — it MUST be the SELL
        // price so the server's sell-price gate accepts it (a BuyPrice here would drift every sell).
        public int Price => goods.Price;

        public int Percent => goods.Percent;

        // Amount of this goods' backing item the first fleet currently holds — read LIVE from the
        // FleetStore (kept current by its TradeBuy/TradeSell subscription) so a re-open after a
        // partial sale sees the post-sale amount. A missing fleet / empty cargo reads as 0.
        public int HeldAmount
        {
            get
            {
                Fleet fleet = fleetStore.FirstFleet;
                if (fleet?.Cargos == null)
                {
                    return 0;
                }
                foreach (FleetCargo cargo in fleet.Cargos)
                {
                    if (cargo.ItemNo.Value == goods.Item.No)
                    {
                        return (int)cargo.Amount;
                    }
                }
                return 0;
            }
        }

        // Largest sellable quantity = the held amount, never below 1 so the stepper/slider always
        // have a valid range (the row is only shown when held > 0).
        public int MaxQty
        {
            get
            {
                int held = HeldAmount;
                return held < 1 ? 1 : held;
            }
        }

        // Send the sale for `qty` at the displayed price. Fire-and-forget at the call site (mirror
        // buy): the L2C.TradeSell response carries the gold credit diff + updated fleet, which route
        // through ItemStore/FleetStore, plus the recomputed port goods for TradeStore. The server
        // re-validates price/cargo/distance; rejects (incl. trade_price_changed) surface via the
        // standard auto error/toast path — NO explicit ToastMsg here (a hardcoded string + a double
        // toast would result; the toast text lives in the ServerError localization table).
        //
        // On success we open the 보상 획득 popup from the response's ItemDiff (the gold credit) — the
        // per-call-site open mandated by CLIENT_RULE (the transport never opens UI; the DECISION to
        // pop lives here). The shared IRewardPresentationService maps the diff→entries and shows the
        // gold gain; an empty/non-positive diff (e.g. a 0-price goods) opens nothing. TradeSell is
        // classified in RewardPopupClassification.ShowsRewardPopup to match this open.
        public UniTask SellAsync(int qty)
        {
            CmsPortRow port = portHudState.CurrentPort;
            var portNo = new PortNo(port?.No ?? -1);
            // The request carries the TAX-INCLUDED total (the server validates it against GetSellTotal
            // and credits it AS-IS); the displayed amounts stay PRE-TAX.
            return tradeBackend.SellAsync(portNo, goods.GoodsNo, TotalPriceFor(qty), qty,
                onSuccess: res => rewardPresentationService.ShowFromDiff(res.ItemDiff));
        }

        // The TAX-INCLUDED total the sell request carries for `qty` — TradePriceCalculator.SellTotal
        // over CMS (BasePrice × Port.SellPricePercents × home-port buyback) + the row's 시세 percent +
        // the customs factor + the port's TaxPermille (from TradeStore). This is what the server/
        // localbackend validates against its GetSellTotal and credits AS-IS (quantity INSIDE the pre-tax
        // floor, customs once on the total), so it can DIFFER from the displayed pre-tax unit × qty. A
        // missing CMS goods (defensive) falls back to the pre-tax unit × qty.
        public int TotalPriceFor(int qty)
        {
            CmsGoodsRow goodsRow = cms.GetGoods(goods.GoodsNo);
            CmsPortRow port = portHudState.CurrentPort;
            if (goodsRow == null)
            {
                return (int)((long)goods.Price * qty);
            }
            int sellPricePercent = SellPricePercentOf(port, goodsRow);
            bool isHome = IsHomeMarket(port, goodsRow.ItemNo);
            int taxPermille = tradeStore.GetTaxPermilleForPort(port?.No ?? -1);
            return TradePriceCalculator.SellTotal(
                goodsRow.BasePrice, goods.Percent, sellPricePercent, isHome,
                TradeLocalGoodsBuybackPermille.Value, TradeSellCustomsValueFactorPermille.Value,
                taxPermille, qty);
        }

        // Port.SellPricePercents[GoodsIndexByNo[goods]], clamped to 100 when empty/out-of-range —
        // mirror of the economy seam's SellPricePercentOf.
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

        // Build the open-time snapshot for the shared ItemQuantityPopupView. Header + Quantity +
        // Buttons only (no Gold/Payment/Capacity — see the class header). Button labels are passed
        // as (key, fallback) pairs so the popup relocalizes on a KR↔EN flip.
        public ItemQuantityPopupParams BuildParams()
        {
            return new ItemQuantityPopupParams
            {
                Sections = ItemQuantityPopupSections.Header
                    | ItemQuantityPopupSections.Quantity
                    | ItemQuantityPopupSections.Buttons,
                Max = MaxQty,
                HeaderName = Item.Name,
                Percent = Percent,
                UnitPrice = Price,
                HeaderIconAddress = Item.Image,
                IconGrade = Item.ItemGrade,
                IconCount = HeldAmount,
                ConfirmKey = "Loc_Trade_Sell",
                ConfirmFallback = "판매",
                CancelKey = "Loc_Common_Cancel",
                CancelFallback = "취소",
                OnConfirm = qty => SellAsync(qty).Forget(),
            };
        }
    }
}
