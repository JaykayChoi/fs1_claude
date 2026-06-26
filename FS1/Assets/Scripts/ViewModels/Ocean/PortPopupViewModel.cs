using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Core.Navigation;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network;

namespace FS1.ViewModels.Ocean
{
    public enum PortPopupButtonMode { Move, Enter, Disabled }

    public sealed class PortPopupViewModel : IDisposable
    {
        private readonly IFleetBackend fleetBackend;
        private readonly ITradeBackend tradeBackend;
        private readonly ITradeStore tradeStore;
        private readonly ICameraFollowService cameraFollowService;
        private readonly IGameSceneService gameScene;
        private readonly ICmsProvider cms;

        public CmsPortRow Port { get; private set; }
        public int? EtaSeconds { get; private set; }
        public PortPopupButtonMode ButtonMode { get; private set; }
        public ReactiveProperty<string> PortName { get; } = new ReactiveProperty<string>(string.Empty);

        // Navigable target the server can accept. Port.PosX/Y itself may sit on
        // a land tile (Seville, e.g.) — the server rejects raw land coords with
        // InvalidParam, so OceanSceneManager pre-snaps the port location to a
        // navigable dock tile via FindPortDockTile (PortDockTileResolver) before
        // opening this popup. MoveCommand sends this pre-snapped value instead of Port.PosX/Y.
        public int NavigableTargetX { get; private set; }
        public int NavigableTargetY { get; private set; }

        public event Action CloseRequested;

        public PortPopupViewModel(
            IFleetBackend fleetBackend,
            ITradeBackend tradeBackend,
            ITradeStore tradeStore,
            ICameraFollowService cameraFollowService,
            IGameSceneService gameScene,
            ICmsProvider cms)
        {
            this.fleetBackend = fleetBackend;
            this.tradeBackend = tradeBackend;
            this.tradeStore = tradeStore;
            this.cameraFollowService = cameraFollowService;
            this.gameScene = gameScene;
            this.cms = cms;
        }

        public void Initialize(CmsPortRow port, int? etaSeconds, PortPopupButtonMode mode,
            int navigableTargetX, int navigableTargetY)
        {
            Port = port;
            EtaSeconds = etaSeconds;
            ButtonMode = mode;
            NavigableTargetX = navigableTargetX;
            NavigableTargetY = navigableTargetY;
            PortName.Value = port.Name;
        }

        // Raised when TradeStore replaces its goods cache (a fresh port_status landed).
        public event Action GoodsChanged
        {
            add => tradeStore.GoodsChanged += value;
            remove => tradeStore.GoodsChanged -= value;
        }

        public void MoveCommand()
        {
            switch (ButtonMode)
            {
                case PortPopupButtonMode.Move:
                    // Server is now authoritative for the leg's start (derived
                    // from the previous leg's expected_pos). The client's live
                    // visual position is no longer part of the wire payload —
                    // the `fresh` closure is intentionally not invoked here.
                    //
                    // Send the navigable target — Port.PosX/Y itself can be land
                    // (e.g. Seville's port marker sits on a land tile); the server
                    // would reject that with InvalidParam. The pre-snap happens
                    // in OceanSceneManager.HandlePortClicked.
                    fleetBackend.TargetAsync(NavigableTargetX, NavigableTargetY).Forget();
                    // Re-focus the camera on the fleet so the user immediately
                    // sees the ship begin its journey toward the target port,
                    // matching the cur-pos nav button's behavior.
                    cameraFollowService?.FocusFleet();
                    CloseRequested?.Invoke();
                    break;
                case PortPopupButtonMode.Enter:
                    // Order matters: see plan R-PopupRace — do NOT swap these two
                    // lines. CloseRequested → PortPopupView.RequestClose →
                    // PopupManager.UnregisterPopup runs synchronously in this
                    // call frame. The popup MUST be unregistered before the scene
                    // transition, otherwise the ESC chain (Popup → Hud → Menu)
                    // routes ESC into the stale popup.
                    // Non-homestead port entry now SWAPS to the dedicated PortScene
                    // (Port HUD as its root) instead of opening the Port HUD overlay.
                    CloseRequested?.Invoke();
                    gameScene.LoadPortAsync(Port).Forget();
                    break;
            }
        }

        // Fire the read-only 시세 fetch for this port. The Ocean port-click popup is
        // DISPLAY-ONLY (no buy) — buying requires being docked, which only holds inside
        // the Port HUD popup after entering. This still fires even in Move/too-far mode so
        // the player previews real prices before sailing. Fire-and-forget at the call site.
        public UniTask GetPortStatusAsync()
        {
            int portNo = Port?.No ?? -1;
            return tradeBackend.GetPortStatusAsync(new PortNo(portNo));
        }

        // Current per-goods 시세 rows from the TradeStore cache, joined with CMS display
        // data. One row per goods_no (item_no → goods is 1:N); rows with a missing CMS row
        // are skipped. Empty before any fetch / after Clear(). Display-only — no buy data.
        public List<PortGoodsRow> BuildGoodsRows()
        {
            var result = new List<PortGoodsRow>();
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

                // Ocean port-click preview is buy-context (you sail there to purchase), so the
                // single displayed price is the PRE-TAX BUY price; the sell price rides the same row
                // for completeness. Both are computed client-side via TradePriceCalculator from CMS
                // (BasePrice × Market.BuyPricePercent / Port.SellPricePercents × buyback) + the
                // port_status 시세 pg.Percent — the go server no longer sends computed prices.
                int buyPrice = TradePriceCalculator.BuyUnitPreTax(
                    goodsRow.BasePrice, pg.Percent, BuyPricePercentOf(Port, goodsRow.ItemNo));
                int sellPrice = TradePriceCalculator.SellUnitPreTax(
                    goodsRow.BasePrice, pg.Percent, SellPricePercentOf(Port, goodsRow),
                    IsHomeMarket(Port, goodsRow.ItemNo), TradeLocalGoodsBuybackPermille.Value);
                result.Add(new PortGoodsRow(
                    buyPrice, sellPrice, pg.Percent, pg.BuyableCount, itemRow));
            }

            return result;
        }

        // Market.BuyPricePercent for (port, item), or 100 when not offered — mirror of the economy
        // seam's BuyPricePercentOf.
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

        public void RefreshLocalizedName()
        {
            if (Port != null)
            {
                PortName.Value = Port.Name;
            }
        }

        public void Dispose()
        {
            PortName.Dispose();
        }
    }

    // One display-only 시세 row for the Ocean port-click popup: the server buy/sell prices +
    // percent for a goods_no plus its CMS item row (name / image). Preview-only (the fleet is out of
    // trade range when it shows). Price is the BUY price (the View renders a single price label in a
    // buy-context preview); SellPrice rides along for any caller that shows both.
    public readonly struct PortGoodsRow
    {
        public int Price { get; }
        public int SellPrice { get; }
        public int Percent { get; }
        public int BuyableCount { get; }
        public CmsItemRow Item { get; }

        public PortGoodsRow(int price, int sellPrice, int percent, int buyableCount, CmsItemRow item)
        {
            Price = price;
            SellPrice = sellPrice;
            Percent = percent;
            BuyableCount = buyableCount;
            Item = item;
        }
    }
}
