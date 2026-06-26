using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network;
using FS1.Views.Port;

namespace FS1.ViewModels.Port
{
    // 구매 수량 (buy-quantity) popup ViewModel — pure C#, no UI Toolkit types. Opened from
    // MarketPopupView's per-goods 구매 button with a MarketGoodsRow (goods_no + the displayed
    // price/percent/buyable_count + the CMS item). The View picks a quantity; Confirm() sends
    // the buy for that quantity through ITradeBackend, mirroring the reference design's gating
    // (gold affordability, remaining cargo capacity, buyable_count cap).
    //
    // Created per-open by MarketBuyPopupViewModelFactory (factory-created, NOT a DI singleton),
    // so the View owns its disposal. Holds no event subscriptions — every value is read live from
    // the injected stores on each Snapshot()/recompute call, so a balance change between opens (or
    // a locale refresh re-populate) always reflects the current state.
    //
    // Now also serves as the market-side params builder for the shared ItemQuantityPopupView: the
    // market call site creates a fresh VM per 구매 click and calls BuildParams() to emit an
    // ItemQuantityPopupParams snapshot (reading the live stores ONCE at build time). The popup is
    // VM-less; the gating math the View used to call here now lives on the params struct (the VM's
    // own TotalFor/CanBuy/IsCapFull/ClampQty/CapLeft are kept for BuildParams' reads + zero-risk
    // parity, and may be pruned in a later cleanup).
    public sealed class MarketBuyPopupViewModel
    {
        // Cargo total capacity is hardcoded on the client this pass; the server uses a
        // FLEET_CARGO_MAX placeholder of the same value (user-approved). When real fleet
        // capacity lands, derive this from the fleet's ship cargo stats instead.
        // TODO trade: 함대 적재량 구현
        public const int CargoCap = 100;

        private readonly ITradeBackend tradeBackend;
        private readonly IItemStore itemStore;
        private readonly IFleetStore fleetStore;
        private readonly IReadOnlyPortHudState portHudState;
        private readonly ICmsProvider cms;
        private readonly ITradeStore tradeStore;

        // The goods this popup is buying — set by the factory via Initialize before the View opens.
        private MarketGoodsRow goods;

        public MarketBuyPopupViewModel(
            ITradeBackend tradeBackend,
            IItemStore itemStore,
            IFleetStore fleetStore,
            IReadOnlyPortHudState portHudState,
            ICmsProvider cms,
            ITradeStore tradeStore)
        {
            this.tradeBackend = tradeBackend;
            this.itemStore = itemStore;
            this.fleetStore = fleetStore;
            this.portHudState = portHudState;
            this.cms = cms;
            this.tradeStore = tradeStore;
        }

        public void Initialize(MarketGoodsRow row)
        {
            goods = row;
        }

        public CmsItemRow Item => goods.Item;

        public GoodsNo GoodsNo => goods.GoodsNo;

        // The displayed PRE-TAX per-unit BUY price (MarketGoodsRow.Price is client-computed in
        // MarketPopupViewModel.BuildRows via TradePriceCalculator.BuyUnitPreTax — the go server no
        // longer sends a price; PortGoods carries only the raw 시세 percent). This drives the popup's
        // unit display; the request carries the TAX-INCLUDED total (TotalPriceFor), not this value.
        public int Price => goods.Price;

        public int Percent => goods.Percent;

        public int BuyableCount => goods.BuyableCount;

        // Current gold balance (item_no = ItemNoGold). Same source as the TopBar.
        public long Gold => itemStore.GetItemAmount(ItemNoGold.Value);

        // Cargo amount already used = sum of the primary fleet's cargo amounts. Reads the
        // primary fleet via FirstFleet (matched by fleet No, not list index — the canonical
        // accessor); a missing fleet or empty cargo list reads as 0 used. The cache is kept
        // current by FleetStore's TradeBuy subscription, so re-opening this popup after a buy
        // sees the post-purchase cargo (no stale capacity → no server capacity reject).
        public int CargoUsed
        {
            get
            {
                Fleet fleet = fleetStore.FirstFleet;
                if (fleet?.Cargos == null)
                {
                    return 0;
                }
                long used = 0;
                foreach (FleetCargo cargo in fleet.Cargos)
                {
                    used += cargo.Amount;
                }
                return (int)used;
            }
        }

        // Remaining cargo room before the cap. Clamped at 0 so a full hold reads as no space.
        public int CapLeft
        {
            get
            {
                int left = CargoCap - CargoUsed;
                return left < 0 ? 0 : left;
            }
        }

        // Largest quantity the user could buy: limited by gold affordability, remaining cargo
        // room, and the goods' buyable_count — never below 1 so the stepper/slider always have a
        // valid range (the 구매 button is what gets disabled when CapLeft < 1 or total > gold).
        // price <= 0 → affordability is unbounded (guard the div-by-zero).
        public int MaxQty
        {
            get
            {
                int affordable = Price > 0 ? (int)(Gold / Price) : int.MaxValue;
                int limit = affordable;
                if (CapLeft < limit)
                {
                    limit = CapLeft;
                }
                if (BuyableCount < limit)
                {
                    limit = BuyableCount;
                }
                return limit < 1 ? 1 : limit;
            }
        }

        // Clamp an arbitrary requested quantity into [1, MaxQty].
        public int ClampQty(int qty)
        {
            int max = MaxQty;
            if (qty < 1)
            {
                return 1;
            }
            return qty > max ? max : qty;
        }

        // Payment for `qty` units at the displayed price.
        public long TotalFor(int qty)
        {
            return (long)qty * Price;
        }

        // True when the cargo hold is full (no room for even one unit) — the 구매 button shows
        // "용량 부족" and stays disabled.
        public bool IsCapFull => CapLeft < 1;

        // The buy is allowed only when there is cargo room and the payment fits the gold balance.
        public bool CanBuy(int qty)
        {
            return !IsCapFull && TotalFor(qty) <= Gold;
        }

        // The TAX-INCLUDED total the buy request carries for `qty` — TradePriceCalculator.BuyTotal over
        // CMS (BasePrice × Market.BuyPricePercent) + the row's 시세 percent + the port's TaxPermille
        // (from TradeStore). This is what the server/localbackend validates against its GetBuyTotal and
        // charges AS-IS (the quantity is INSIDE the pre-tax rounding + tax once on the total), so it can
        // DIFFER from the displayed pre-tax unit × qty. A missing CMS goods (defensive) falls back to
        // the pre-tax unit × qty.
        public int TotalPriceFor(int qty)
        {
            CmsGoodsRow goodsRow = cms.GetGoods(goods.GoodsNo);
            CmsPortRow port = portHudState.CurrentPort;
            if (goodsRow == null)
            {
                return (int)((long)goods.Price * qty);
            }
            int buyPricePercent = BuyPricePercentOf(port, goodsRow.ItemNo);
            int taxPermille = tradeStore.GetTaxPermilleForPort(port?.No ?? -1);
            return TradePriceCalculator.BuyTotal(
                goodsRow.BasePrice, goods.Percent, buyPricePercent, taxPermille, qty);
        }

        // Send the buy for `qty`. Fire-and-forget at the call site: the L2C.TradeBuy response carries
        // the gold cost diff + updated fleet, which route through ItemStore/FleetStore and refresh the
        // MarketPopup's balances. The server re-validates the TAX-INCLUDED total/capacity/gold (rejects
        // surface via the standard error/toast path). The displayed amounts stay PRE-TAX; the request
        // carries the tax-included total.
        public UniTask BuyAsync(int qty)
        {
            CmsPortRow port = portHudState.CurrentPort;
            var portNo = new PortNo(port?.No ?? -1);
            return tradeBackend.BuyAsync(portNo, goods.GoodsNo, TotalPriceFor(qty), qty);
        }

        // Market.BuyPricePercent for (port, item), or 100 when not offered — mirror of the economy
        // seam's BuyPricePercentOf. The buy row only lists in-market goods, so this normally hits.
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

        // Build the open-time snapshot for the shared ItemQuantityPopupView. Reads every live
        // store value ONCE here (the modal does not change them while open). The popup is VM-less
        // and self-computes total/gating from this snapshot. Button labels are passed as
        // (key, fallback) pairs — NOT resolved strings — so the popup relocalizes on a locale flip.
        public ItemQuantityPopupParams BuildParams()
        {
            return new ItemQuantityPopupParams
            {
                Sections = ItemQuantityPopupSections.All,
                Max = MaxQty,
                HeaderName = Item.Name,
                Percent = Percent,
                UnitPrice = Price,
                HeaderIconAddress = Item.Image,
                IconGrade = Item.ItemGrade,
                IconCount = BuyableCount,
                CapUsed = CargoUsed,
                CapMax = CargoCap,
                Gold = Gold,
                ConfirmKey = "Loc_Trade_Buy",
                ConfirmFallback = "구매",
                CancelKey = "Loc_Common_Cancel",
                CancelFallback = "취소",
                OnConfirm = qty => BuyAsync(qty).Forget(),
            };
        }
    }
}
