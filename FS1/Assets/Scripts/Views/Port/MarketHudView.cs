using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Core.Navigation;
using FS1.Core.UI;
using FS1.Models.Application;
using FS1.ViewModels.Port;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Views.Port
{
    // Full-screen Trade HUD opened from PortHudView's 교역소 building tile.
    // BUY items are populated dynamically from
    // CmsPortRow.MarketItemNosRows via MarketHudViewModel; SELL is empty
    // until server inventory integration lands.
    [RequireComponent(typeof(UIDocument))]
    public sealed class MarketHudView : HudViewBase
    {
        private MarketHudViewModel viewModel;
        private IMarketHudService marketHudService;
        private IItemIconService iconService;

        private ScrollView buyList;
        private ScrollView sellList;
        private Label buyCntLabel;
        private Label sellCntLabel;

        private CancellationTokenSource iconCts;

        [Inject]
        public void Construct(MarketHudViewModel viewModel, IMarketHudService marketHudService,
            IItemIconService iconService)
        {
            this.viewModel = viewModel;
            this.marketHudService = marketHudService;
            this.iconService = iconService;
        }

        // Hide the root in Awake (before UIDocument's first frame paint) to
        // avoid a one-frame flash at default display:Flex on the initial
        // gameplay-scene load.
        protected override void Awake()
        {
            base.Awake();
            root.style.display = DisplayStyle.None;
        }

        private void Start()
        {
            buyList = root.Q<ScrollView>("market-hud__buy-list");
            sellList = root.Q<ScrollView>("market-hud__sell-list");
            buyCntLabel = root.Q<Label>("market-hud__buy-cnt");
            sellCntLabel = root.Q<Label>("market-hud__sell-cnt");

            if (buyList != null)
            {
                ScrollViewDragScroll.Enable(buyList, ScrollAxis.Vertical);
            }
            if (sellList != null)
            {
                ScrollViewDragScroll.Enable(sellList, ScrollAxis.Vertical);
            }
        }

        protected override void OnEnterHud(object shortcut)
        {
            PopulateBuyItems();

            if (buyList != null) buyList.scrollOffset = Vector2.zero;
            if (sellList != null) sellList.scrollOffset = Vector2.zero;
        }

        protected override object OnLeaveHud()
        {
            CancelIconLoading();
            return null;
        }

        protected override void OnLocaleChanged()
        {
            PopulateBuyItems();
        }

        // ESC / system back routes through HudManager.HandleBackButton, which
        // calls OnBackRequested before falling through to GoBack. Closing
        // through MarketHudService keeps marketHudState.IsActive AND the
        // HudOverlayState stack in sync with the navigation stack.
        public override bool OnBackRequested()
        {
            marketHudService.Close();
            return true;
        }

        // ── BUY item population ──

        private void PopulateBuyItems()
        {
            CancelIconLoading();

            if (buyList == null) return;

            buyList.Clear();

            if (viewModel == null) return;

            List<CmsItemRow> items = viewModel.GetMarketItems();

            if (buyCntLabel != null)
            {
                buyCntLabel.text = $"{items.Count} 품목";
            }
            if (sellCntLabel != null)
            {
                sellCntLabel.text = "0 품목";
            }

            iconCts = new CancellationTokenSource();
            CancellationToken ct = iconCts.Token;

            foreach (CmsItemRow item in items)
            {
                VisualElement row = CreateBuyItemRow(item);
                buyList.Add(row);

                if (!string.IsNullOrEmpty(item.Image))
                {
                    LoadItemIconAsync(row, item.Image, ct).Forget();
                }
            }
        }

        private static VisualElement CreateBuyItemRow(CmsItemRow item)
        {
            var row = new VisualElement();
            row.AddToClassList("market-hud__item");

            // Icon
            var iconWrap = new VisualElement();
            iconWrap.AddToClassList("market-hud__item-ico");
            iconWrap.pickingMode = PickingMode.Ignore;

            var iconGlyph = new Label { text = "" };
            iconGlyph.AddToClassList("market-hud__item-ico-glyph");
            iconWrap.Add(iconGlyph);

            row.Add(iconWrap);

            // Name + category
            var main = new VisualElement();
            main.AddToClassList("market-hud__item-main");

            var nameLabel = new Label { text = item.Name };
            nameLabel.AddToClassList("market-hud__item-name");
            main.Add(nameLabel);

            var catLabel = new Label { text = "" };
            catLabel.AddToClassList("market-hud__item-cat");
            main.Add(catLabel);

            row.Add(main);

            // Trend + event (dummy)
            var meta = new VisualElement();
            meta.AddToClassList("market-hud__item-meta");

            var trend = new Label { text = "— 0%" };
            trend.AddToClassList("market-hud__trend");
            trend.AddToClassList("market-hud__trend--flat");
            meta.Add(trend);

            var evt = new Label { text = " " };
            evt.AddToClassList("market-hud__evt-empty");
            evt.pickingMode = PickingMode.Ignore;
            meta.Add(evt);

            row.Add(meta);

            // Price (dummy)
            var priceWrap = new VisualElement();
            priceWrap.AddToClassList("market-hud__item-price");

            var goldIco = new VisualElement();
            goldIco.AddToClassList("market-hud__gold-ico");
            goldIco.pickingMode = PickingMode.Ignore;
            priceWrap.Add(goldIco);

            var priceVal = new Label { text = "—" };
            priceVal.AddToClassList("market-hud__price-val");
            priceWrap.Add(priceVal);

            row.Add(priceWrap);

            // Buy button (dummy)
            var buyBtn = new Button { text = "구매" };
            buyBtn.AddToClassList("market-hud__act-btn");
            buyBtn.AddToClassList("market-hud__btn-buy");
            row.Add(buyBtn);

            return row;
        }

        private async UniTaskVoid LoadItemIconAsync(VisualElement row, string address,
            CancellationToken ct)
        {
            try
            {
                Texture2D tex = await iconService.LoadIconAsync(address, ct);
                if (ct.IsCancellationRequested || tex == null) return;

                VisualElement iconWrap = row.Q<VisualElement>(className: "market-hud__item-ico");
                if (iconWrap == null) return;

                iconWrap.style.backgroundImage = new StyleBackground(Background.FromTexture2D(tex));

                Label iconGlyph = iconWrap.Q<Label>(className: "market-hud__item-ico-glyph");
                if (iconGlyph != null)
                {
                    iconGlyph.style.display = DisplayStyle.None;
                }
            }
            catch (OperationCanceledException)
            {
                // Expected on HUD leave.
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
