using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Core.Popup;
using FS1.Core.UI;
using FS1.ViewModels.Port;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Views.Port
{
    // Market (교역소) popup, opened from PortHudView's 교역소 building tile via
    // PopupFactory<MarketPopupView>. Inherits PopupViewBase (backdrop dim + click-to-
    // close, PopupManager registration, ESC routing through HudInputDriver).
    //
    // The 구매 (BUY) tab renders one row PER goods_no (item_no → goods is 1:N) from the
    // server 시세: MarketPopupViewModel fetches trade/port_status on open and the rows
    // bind the real price / percent / buyable_count from ITradeStore, with the buy button
    // wired to trade/buy at the displayed price. The 판매 (SELL) tab is an empty
    // placeholder until server inventory integration lands.
    [RequireComponent(typeof(UIDocument))]
    public sealed class MarketPopupView : PopupViewBase
    {
        private MarketPopupViewModel viewModel;
        private IItemIconService iconService;
        private FS1.Factories.ItemQuantityPopupFactory itemQuantityPopupFactory;
        private MarketBuyPopupViewModelFactory vmFactory;

        private Button tabBuy;
        private Button tabSell;
        private ScrollView buyList;
        private ScrollView sellList;
        private Button closeButton;

        // Cancels in-flight icon loads for the current open; replaced on each open so a
        // close (or re-open) can never bind a stale texture to a reused row element.
        private CancellationTokenSource iconCts;

        // The cached prefab instance keeps stable element references, so the element
        // query + one-time click/drag registration runs only on the first open.
        private bool elementsQueried;
        private bool scrollEnabled;

        // True only while the popup is open — guards the GoodsChanged callback (the
        // TradeStore subscription outlives a single open) from rebuilding a closed popup.
        private bool isMarketOpen;

        [Inject]
        public void Construct(MarketPopupViewModel viewModel, IItemIconService iconService,
            FS1.Factories.ItemQuantityPopupFactory itemQuantityPopupFactory,
            MarketBuyPopupViewModelFactory vmFactory)
        {
            this.viewModel = viewModel;
            this.iconService = iconService;
            this.itemQuantityPopupFactory = itemQuantityPopupFactory;
            this.vmFactory = vmFactory;
        }

        protected override void OnPopupOpened()
        {
            base.OnPopupOpened();

            QueryElements();

            isMarketOpen = true;

            // PopupFactory.Open() is synchronous and never calls InitializeAsync, so the
            // per-open 시세 fetch fires here as fire-and-forget. TradeStore raises
            // GoodsChanged when the response lands → OnGoodsChanged re-populates.
            viewModel.GetPortStatusAsync().Forget();

            // Render whatever the cache already holds (last fetch / empty) immediately so
            // the list is never blank-then-pop; the fetch above refreshes it on arrival.
            PopulateBuyItems();

            // Always open on the 구매 tab; reset both lists to the top (the cached popup
            // would otherwise keep a prior open's scroll offset — UI_TOOLKIT.md §3).
            SwitchTab(buyActive: true);
            if (buyList != null) buyList.scrollOffset = Vector2.zero;
            if (sellList != null) sellList.scrollOffset = Vector2.zero;
        }

        protected override void OnPopupClosed()
        {
            base.OnPopupClosed();
            isMarketOpen = false;
            CancelIconLoading();
        }

        // PopupViewBase fires this only while the popup is open. Rebuild the rows so the
        // CMS-text-derived names stay in sync on a KR↔EN swap (price/percent unchanged).
        protected override void OnLocaleChanged()
        {
            PopulateBuyItems();
        }

        private void QueryElements()
        {
            if (elementsQueried)
            {
                return;
            }

            tabBuy = root.Q<Button>("market-popup__tab--buy");
            tabSell = root.Q<Button>("market-popup__tab--sell");
            buyList = root.Q<ScrollView>("market-popup__buy-list");
            sellList = root.Q<ScrollView>("market-popup__sell-list");
            closeButton = root.Q<Button>("market-popup__close");

            if (tabBuy != null) tabBuy.clicked += OnTabBuyClicked;
            if (tabSell != null) tabSell.clicked += OnTabSellClicked;
            if (closeButton != null) closeButton.clicked += RequestClose;

            // Re-populate whenever a fresh port_status lands (subscribed once; the guard
            // in OnGoodsChanged keeps it inert while the popup is closed).
            viewModel.GoodsChanged += OnGoodsChanged;

            // No visible scrollbar — drag + wheel still scroll (ScrollViewDragScroll below).
            if (buyList != null)
            {
                buyList.verticalScrollerVisibility = ScrollerVisibility.Hidden;
                buyList.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            }
            if (sellList != null)
            {
                sellList.verticalScrollerVisibility = ScrollerVisibility.Hidden;
                sellList.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            }

            if (!scrollEnabled)
            {
                if (buyList != null) ScrollViewDragScroll.Enable(buyList, ScrollAxis.Vertical);
                if (sellList != null) ScrollViewDragScroll.Enable(sellList, ScrollAxis.Vertical);
                scrollEnabled = true;
            }

            elementsQueried = true;
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            if (viewModel != null && elementsQueried)
            {
                viewModel.GoodsChanged -= OnGoodsChanged;
            }
        }

        private void OnGoodsChanged()
        {
            if (!isMarketOpen)
            {
                return;
            }
            PopulateBuyItems();
        }

        private void OnTabBuyClicked() => SwitchTab(buyActive: true);

        private void OnTabSellClicked() => SwitchTab(buyActive: false);

        // Toggles which list renders + the active-tab underline. The 판매 list is empty
        // today, so the 판매 tab simply shows an empty scroll area (placeholder).
        private void SwitchTab(bool buyActive)
        {
            tabBuy?.EnableInClassList("market-popup__tab--active", buyActive);
            tabSell?.EnableInClassList("market-popup__tab--active", !buyActive);
            buyList?.EnableInClassList("hidden", !buyActive);
            sellList?.EnableInClassList("hidden", buyActive);
        }

        // ── 구매 (BUY) item population ──

        private void PopulateBuyItems()
        {
            CancelIconLoading();

            if (buyList == null || viewModel == null)
            {
                return;
            }

            buyList.Clear();

            List<MarketGoodsRow> rows = viewModel.BuildRows();

            iconCts = new CancellationTokenSource();
            CancellationToken ct = iconCts.Token;

            foreach (MarketGoodsRow data in rows)
            {
                VisualElement row = CreateBuyItemRow(data);
                buyList.Add(row);

                ItemIconView icon = row.Q<ItemIconView>();
                if (icon != null && !string.IsNullOrEmpty(data.Item.Image))
                {
                    LoadItemIconAsync(icon, data.Item.Image, data.Item.ItemGrade,
                        data.BuyableCount, ct).Forget();
                }
            }
        }

        // Instance method (was static) so the buy button can capture goods_no + the
        // displayed price and route the click to trade/buy through the ViewModel.
        private VisualElement CreateBuyItemRow(MarketGoodsRow data)
        {
            CmsItemRow item = data.Item;

            var row = new VisualElement();
            row.AddToClassList("market-popup__item");

            // Shared item icon (FS1.Core.UI.ItemIconView): rarity grade bar, async texture,
            // stack-count badge (the buyable_count this pass), and a click-anchored tooltip.
            var iconSlot = new VisualElement();
            iconSlot.AddToClassList("market-popup__item-ico-slot");

            var icon = new ItemIconView();
            icon.AddToClassList("item-icon--tile");
            icon.Bind(null, item.ItemGrade, data.BuyableCount, 0, showQuantity: true);
            icon.EnableTooltip(item.Name, ResolveTypeText(item), ResolveDescription(item));
            iconSlot.Add(icon);

            row.Add(iconSlot);

            // Name + category (category empty — no per-item category data today).
            var main = new VisualElement();
            main.AddToClassList("market-popup__item-main");
            main.pickingMode = PickingMode.Ignore;

            var nameLabel = new Label { text = item.Name };
            nameLabel.AddToClassList("market-popup__item-name");
            main.Add(nameLabel);

            var catLabel = new Label { text = "" };
            catLabel.AddToClassList("market-popup__item-cat");
            main.Add(catLabel);

            row.Add(main);

            // Trend — real percent from the server 시세 (100 = baseline this pass).
            var meta = new VisualElement();
            meta.AddToClassList("market-popup__item-meta");
            meta.pickingMode = PickingMode.Ignore;

            var trend = new Label { text = $"{data.Percent}%" };
            trend.AddToClassList("market-popup__trend");
            meta.Add(trend);

            row.Add(meta);

            // Price — real server price.
            var priceWrap = new VisualElement();
            priceWrap.AddToClassList("market-popup__item-price");
            priceWrap.pickingMode = PickingMode.Ignore;

            var goldIco = new VisualElement();
            goldIco.AddToClassList("market-popup__gold-ico");
            goldIco.pickingMode = PickingMode.Ignore;
            priceWrap.Add(goldIco);

            var priceVal = new Label { text = data.Price.ToString() };
            priceVal.AddToClassList("market-popup__price-val");
            priceWrap.Add(priceVal);

            row.Add(priceWrap);

            // Buy button — opens the shared item-quantity popup for this row. A fresh per-click VM
            // builds the open-time params snapshot (goods_no + the displayed price so the server can
            // still reject a stale price, trade_price_changed; plus gold/cargo/buyable for gating).
            // The VM is transient with no subscriptions to dispose, so building params and discarding
            // it is safe. The captured MarketGoodsRow is a small immutable struct.
            MarketGoodsRow rowData = data;
            var buyBtn = new Button { text = CmsLocalization.Get("CommonUI", "Loc_Trade_Buy", "구매") };
            buyBtn.AddToClassList("market-popup__act-btn");
            buyBtn.clicked += () =>
            {
                MarketBuyPopupViewModel vm = vmFactory.Create(rowData);
                itemQuantityPopupFactory.Open(vm.BuildParams());
            };
            row.Add(buyBtn);

            return row;
        }

        // Localized inventory category, shown as the tooltip's type subtitle (same source
        // the storage / production tooltips use).
        private static string ResolveTypeText(CmsItemRow item)
        {
            return CmsEx.GetLocalizedEnumText(
                nameof(EInventoryCategory), (int)item.InventoryCategory);
        }

        // Prefer the dedicated tooltip description, then the plain item description, then
        // empty — the same precedence the storage / production tooltips use.
        private static string ResolveDescription(CmsItemRow item)
        {
            if (!string.IsNullOrEmpty(item.TooltipDescriptionTextSource))
            {
                return item.TooltipDescriptionText;
            }
            if (!string.IsNullOrEmpty(item.DescriptionTextSource))
            {
                return item.DescriptionText;
            }
            return string.Empty;
        }

        private async UniTaskVoid LoadItemIconAsync(ItemIconView icon, string address,
            EItemGrade grade, int count, CancellationToken ct)
        {
            try
            {
                Texture2D tex = await iconService.LoadIconAsync(address, ct);
                if (ct.IsCancellationRequested || tex == null) return;

                // Re-bind with the resolved texture, keeping the buyable-count + grade.
                icon.Bind(tex, grade, count, 0, showQuantity: true);
            }
            catch (OperationCanceledException)
            {
                // Expected when the popup closes mid-load.
            }
        }

        private void CancelIconLoading()
        {
            if (iconCts != null)
            {
                iconCts.Cancel();
                iconCts.Dispose();
                iconCts = null;
            }
        }
    }
}
