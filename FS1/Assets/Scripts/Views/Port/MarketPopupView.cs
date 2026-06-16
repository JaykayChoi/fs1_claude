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
    // close, PopupManager registration, ESC routing through HudInputDriver) — it is no
    // longer a full-screen HUD navigated through HudManager, so it pushes nothing onto
    // HudOverlayState and never touches the TopBar.
    //
    // Internal data behavior is identical to the former Market HUD: the 구매 (BUY) tab is
    // populated from CmsPortRow.MarketItemNosRows (via MarketPopupViewModel) with item
    // icons resolved async by IItemIconService; the 판매 (SELL) tab is an empty placeholder
    // until server inventory integration lands; the per-row action buttons are non-
    // functional dummies (no purchase/transaction). Layout from
    // reference/claude_design/FS1-market-2 via market-popup.uxml/uss.
    [RequireComponent(typeof(UIDocument))]
    public sealed class MarketPopupView : PopupViewBase
    {
        // Temporary owned-count shown on every item icon until real inventory-count data
        // is wired (the buy flow itself is still a dummy).
        private const long PlaceholderQuantity = 100;

        private MarketPopupViewModel viewModel;
        private IItemIconService iconService;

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

        [Inject]
        public void Construct(MarketPopupViewModel viewModel, IItemIconService iconService)
        {
            this.viewModel = viewModel;
            this.iconService = iconService;
        }

        protected override void OnPopupOpened()
        {
            base.OnPopupOpened();

            QueryElements();

            // PopulateBuyItems owns the icon CTS (cancel-old-then-new), so no CTS is
            // created here — it would just be cancelled/disposed unused on the next line.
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
            CancelIconLoading();
        }

        // PopupViewBase fires this only while the popup is open. Rebuild the CMS-text-
        // derived 구매 rows so KR↔EN swaps stay in sync.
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

            List<CmsItemRow> items = viewModel.GetMarketItems();

            iconCts = new CancellationTokenSource();
            CancellationToken ct = iconCts.Token;

            foreach (CmsItemRow item in items)
            {
                VisualElement row = CreateBuyItemRow(item);
                buyList.Add(row);

                ItemIconView icon = row.Q<ItemIconView>();
                if (icon != null && !string.IsNullOrEmpty(item.Image))
                {
                    LoadItemIconAsync(icon, item.Image, item.ItemGrade, ct).Forget();
                }
            }
        }

        private static VisualElement CreateBuyItemRow(CmsItemRow item)
        {
            var row = new VisualElement();
            row.AddToClassList("market-popup__item");

            // Shared item icon (FS1.Core.UI.ItemIconView): rarity grade bar, async texture,
            // stack-count badge, and a click-anchored tooltip. It fills a fixed-size slot.
            // The count is a temporary placeholder (PlaceholderQuantity) until real owned-
            // count data is wired; the texture is re-bound when IItemIconService resolves.
            var iconSlot = new VisualElement();
            iconSlot.AddToClassList("market-popup__item-ico-slot");

            var icon = new ItemIconView();
            icon.AddToClassList("item-icon--tile");
            icon.Bind(null, item.ItemGrade, PlaceholderQuantity, 0, showQuantity: true);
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

            // Trend placeholder (no live price/trend data — dummy, as in the old HUD).
            var meta = new VisualElement();
            meta.AddToClassList("market-popup__item-meta");
            meta.pickingMode = PickingMode.Ignore;

            var trend = new Label { text = "— 0%" };
            trend.AddToClassList("market-popup__trend");
            meta.Add(trend);

            row.Add(meta);

            // Price placeholder.
            var priceWrap = new VisualElement();
            priceWrap.AddToClassList("market-popup__item-price");
            priceWrap.pickingMode = PickingMode.Ignore;

            var goldIco = new VisualElement();
            goldIco.AddToClassList("market-popup__gold-ico");
            goldIco.pickingMode = PickingMode.Ignore;
            priceWrap.Add(goldIco);

            var priceVal = new Label { text = "—" };
            priceVal.AddToClassList("market-popup__price-val");
            priceWrap.Add(priceVal);

            row.Add(priceWrap);

            // Buy button — dummy (no handler, no transaction).
            var buyBtn = new Button { text = "구매" };
            buyBtn.AddToClassList("market-popup__act-btn");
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
            EItemGrade grade, CancellationToken ct)
        {
            try
            {
                Texture2D tex = await iconService.LoadIconAsync(address, ct);
                if (ct.IsCancellationRequested || tex == null) return;

                // Re-bind with the resolved texture, keeping the placeholder count + grade.
                icon.Bind(tex, grade, PlaceholderQuantity, 0, showQuantity: true);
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
