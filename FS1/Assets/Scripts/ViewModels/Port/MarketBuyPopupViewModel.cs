using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network;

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

        // The goods this popup is buying — set by the factory via Initialize before the View opens.
        private MarketGoodsRow goods;

        public MarketBuyPopupViewModel(
            ITradeBackend tradeBackend,
            IItemStore itemStore,
            IFleetStore fleetStore,
            IReadOnlyPortHudState portHudState)
        {
            this.tradeBackend = tradeBackend;
            this.itemStore = itemStore;
            this.fleetStore = fleetStore;
            this.portHudState = portHudState;
        }

        public void Initialize(MarketGoodsRow row)
        {
            goods = row;
        }

        public CmsItemRow Item => goods.Item;

        public GoodsNo GoodsNo => goods.GoodsNo;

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

        // Send the buy for `qty` at the displayed price. Fire-and-forget at the call site: the
        // L2C.TradeBuy response carries the gold cost diff + updated fleet, which route through
        // ItemStore/FleetStore and refresh the MarketPopup's balances. The server re-validates
        // price/capacity/gold (rejects surface via the standard error/toast path).
        public UniTask BuyAsync(int qty)
        {
            CmsPortRow port = portHudState.CurrentPort;
            var portNo = new PortNo(port?.No ?? -1);
            return tradeBackend.BuyAsync(portNo, goods.GoodsNo, goods.Price, qty);
        }
    }
}
