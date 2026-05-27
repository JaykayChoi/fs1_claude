using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Core.Popup;
using FS1.Core.UI;
using FS1.ViewModels.Ocean;
using FS1.Views.Ocean.Format;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Views.Ocean
{
    public sealed class PortPopupView : PopupViewBase
    {
        private PortPopupViewModelFactory vmFactory;
        private IItemIconService iconService;
        private PortPopupViewModel viewModel;

        // Fires after the popup is closed (via close button, backdrop, back
        // button, or factory-driven Close). Lets PortPopupFactory keep its
        // own `isOpen` state in sync with view-side close paths without the
        // factory polling or owning a flag the view independently invalidates.
        public event System.Action Closed;

        private Label nameLabel;
        private Label prodNameLabel;
        private Label etaLabel;
        private Button actionButton;
        private Button closeButton;
        private Button tabTrade;
        private Button tabInfo;
        private Button tabInvest;
        private VisualElement bodyTrade;
        private VisualElement bodyInfo;
        private VisualElement bodyInvest;

        // Dynamic trade-item containers inside the trade tab ScrollView.
        private VisualElement buyContainer;
        private VisualElement sellContainer;

        private CancellationTokenSource iconCts;

        [Inject]
        public void Construct(PortPopupViewModelFactory vmFactory, IItemIconService iconService)
        {
            this.vmFactory = vmFactory;
            this.iconService = iconService;
        }

        public void OpenPopup(CmsPortRow port, int? etaSeconds, PortPopupButtonMode mode,
            int navigableTargetX, int navigableTargetY)
        {
            viewModel?.Dispose();
            viewModel = vmFactory.Create(port, etaSeconds, mode, navigableTargetX, navigableTargetY);

            base.OpenPopup();

            Debug.Log($"[PortPopup] Open(portNo={port.No}, eta={(etaSeconds?.ToString() ?? "null")}, mode={mode}, " +
                $"navTarget=({navigableTargetX},{navigableTargetY}))");
        }

        protected override void OnLocaleChanged()
        {
            viewModel?.RefreshLocalizedName();
            RefreshHeader();
            PopulateTradeItems();
        }

        protected override void OnPopupOpened()
        {
            QueryElements();
            SetupHandlers();
            RefreshHeader();
            RefreshEta();
            RefreshActionButton();
            PopulateTradeItems();
            SwitchTab("trade");

            // Reset scroll positions — popup is cached and reused.
            ResetScroll(bodyTrade);
            ResetScroll(bodyInfo);
            ResetScroll(bodyInvest);
        }

        protected override void OnPopupClosed()
        {
            CancelIconLoading();
            RemoveHandlers();
            viewModel?.Dispose();
            viewModel = null;
            Closed?.Invoke();
        }

        private void QueryElements()
        {
            nameLabel = root.Q<Label>("port-popup__name");
            prodNameLabel = root.Q<Label>("port-popup__prod-name");
            etaLabel = root.Q<Label>("port-popup__prod-count");
            actionButton = root.Q<Button>("port-popup__action-button");
            closeButton = root.Q<Button>("port-popup__close-button");
            tabTrade = root.Q<Button>("port-popup__tab-trade");
            tabInfo = root.Q<Button>("port-popup__tab-info");
            tabInvest = root.Q<Button>("port-popup__tab-invest");
            bodyTrade = root.Q<VisualElement>("port-popup__body-trade");
            bodyInfo = root.Q<VisualElement>("port-popup__body-info");
            bodyInvest = root.Q<VisualElement>("port-popup__body-invest");
            buyContainer = root.Q<VisualElement>("port-popup__buy-container");
            sellContainer = root.Q<VisualElement>("port-popup__sell-container");

            ConfigureScrollView(bodyTrade);
            ConfigureScrollView(bodyInfo);
            ConfigureScrollView(bodyInvest);
        }

        private static void ConfigureScrollView(VisualElement body)
        {
            if (body is not ScrollView sv) return;
            sv.verticalScrollerVisibility = ScrollerVisibility.Auto;
            sv.contentContainer.style.paddingTop = 8;
            sv.contentContainer.style.paddingBottom = 10;
            sv.contentContainer.style.paddingLeft = 14;
            sv.contentContainer.style.paddingRight = 14;
        }

        private void SetupHandlers()
        {
            if (viewModel != null)
            {
                viewModel.PortName.ValueChanged += OnPortNameChanged;
                viewModel.CloseRequested += RequestClose;
            }
            if (closeButton != null) closeButton.clicked += RequestClose;
            if (actionButton != null) actionButton.clicked += OnActionClicked;
            if (tabTrade != null) tabTrade.clicked += OnTabTrade;
            if (tabInfo != null) tabInfo.clicked += OnTabInfo;
            if (tabInvest != null) tabInvest.clicked += OnTabInvest;

            if (bodyTrade is ScrollView svTrade) ScrollViewDragScroll.Enable(svTrade, ScrollAxis.Vertical);
            if (bodyInfo is ScrollView svInfo) ScrollViewDragScroll.Enable(svInfo, ScrollAxis.Vertical);
            if (bodyInvest is ScrollView svInvest) ScrollViewDragScroll.Enable(svInvest, ScrollAxis.Vertical);
        }

        private void RemoveHandlers()
        {
            if (viewModel != null)
            {
                viewModel.PortName.ValueChanged -= OnPortNameChanged;
                viewModel.CloseRequested -= RequestClose;
            }
            if (closeButton != null) closeButton.clicked -= RequestClose;
            if (actionButton != null) actionButton.clicked -= OnActionClicked;
            if (tabTrade != null) tabTrade.clicked -= OnTabTrade;
            if (tabInfo != null) tabInfo.clicked -= OnTabInfo;
            if (tabInvest != null) tabInvest.clicked -= OnTabInvest;
        }

        private void OnTabTrade()  => SwitchTab("trade");
        private void OnTabInfo()   => SwitchTab("info");
        private void OnTabInvest() => SwitchTab("invest");

        private void OnActionClicked()
        {
            viewModel?.MoveCommand();
        }

        private void OnPortNameChanged(string newName)
        {
            if (nameLabel != null) nameLabel.text = newName;
            if (prodNameLabel != null) prodNameLabel.text = newName;
        }

        private void RefreshHeader()
        {
            if (viewModel == null) return;
            string name = viewModel.PortName.Value;
            if (nameLabel != null) nameLabel.text = name;
            if (prodNameLabel != null) prodNameLabel.text = name;
        }

        private void RefreshEta()
        {
            if (etaLabel == null || viewModel == null) return;
            // Enter mode = ship is already at this port → ETA is 0 by
            // definition. Hide the label rather than showing "예상 항해 시간 -".
            if (viewModel.ButtonMode == PortPopupButtonMode.Enter)
            {
                etaLabel.style.display = DisplayStyle.None;
                return;
            }
            etaLabel.style.display = DisplayStyle.Flex;
            etaLabel.text = $"예상 항해 시간 {PortEtaFormatter.Format(viewModel.EtaSeconds)}";
        }

        private void RefreshActionButton()
        {
            if (actionButton == null || viewModel == null) return;

            // TODO(jaykay, 2026-05-15): LocalizedString migration when CommonUI table
            // is extended with port_popup.move / port_popup.enter keys.
            switch (viewModel.ButtonMode)
            {
                case PortPopupButtonMode.Enter:
                    actionButton.text = "입장";
                    actionButton.SetEnabled(true);
                    break;
                case PortPopupButtonMode.Move:
                    actionButton.text = "이동";
                    actionButton.SetEnabled(true);
                    break;
                default:
                    actionButton.text = "이동";
                    actionButton.SetEnabled(false);
                    break;
            }
        }

        // ── Trade item population ──

        private void PopulateTradeItems()
        {
            CancelIconLoading();

            if (buyContainer != null)
            {
                buyContainer.Clear();
            }
            if (sellContainer != null)
            {
                sellContainer.Clear();
            }

            if (viewModel == null) return;

            List<CmsItemRow> marketItems = viewModel.GetMarketItems();

            iconCts = new CancellationTokenSource();
            CancellationToken ct = iconCts.Token;

            foreach (CmsItemRow item in marketItems)
            {
                VisualElement row = CreateTradeItemRow(item);
                buyContainer?.Add(row);

                if (!string.IsNullOrEmpty(item.Image))
                {
                    LoadTradeItemIconAsync(row, item.Image, ct).Forget();
                }
            }
        }

        private static VisualElement CreateTradeItemRow(CmsItemRow item)
        {
            var row = new VisualElement();
            row.AddToClassList("port-popup__trade-item");

            // Icon container
            var iconWrap = new VisualElement();
            iconWrap.AddToClassList("port-popup__item-icon");

            var iconLabel = new Label { text = "" };
            iconLabel.AddToClassList("port-popup__item-icon-label");
            iconWrap.Add(iconLabel);

            var cntBadge = new Label { text = "—" };
            cntBadge.AddToClassList("port-popup__cnt-badge");
            iconWrap.Add(cntBadge);

            row.Add(iconWrap);

            // Item name
            var nameLabel = new Label { text = item.Name };
            nameLabel.AddToClassList("port-popup__item-name");
            row.Add(nameLabel);

            // Price (dummy)
            var priceLabel = new Label { text = "—" };
            priceLabel.AddToClassList("port-popup__item-price");
            row.Add(priceLabel);

            // Change % (dummy)
            var changeLabel = new Label { text = "100%" };
            changeLabel.AddToClassList("port-popup__item-change");
            changeLabel.AddToClassList("port-popup__item-change--eq");
            row.Add(changeLabel);

            // Market badge (dummy)
            var badge = new Label { text = "일반" };
            badge.AddToClassList("port-popup__market-badge");
            badge.AddToClassList("port-popup__market-badge--normal");
            row.Add(badge);

            return row;
        }

        private async UniTaskVoid LoadTradeItemIconAsync(VisualElement row, string address,
            CancellationToken ct)
        {
            try
            {
                Texture2D tex = await iconService.LoadIconAsync(address, ct);
                if (ct.IsCancellationRequested || tex == null) return;

                // Set the icon container's background image instead of the
                // emoji label. Hide the label so the texture is visible.
                VisualElement iconWrap = row.Q<VisualElement>(className: "port-popup__item-icon");
                if (iconWrap == null) return;

                iconWrap.style.backgroundImage = new StyleBackground(Background.FromTexture2D(tex));

                Label iconLabel = iconWrap.Q<Label>(className: "port-popup__item-icon-label");
                if (iconLabel != null)
                {
                    iconLabel.style.display = DisplayStyle.None;
                }
            }
            catch (OperationCanceledException)
            {
                // Expected on popup close.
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

        // ── Tab / scroll helpers ──

        private void SwitchTab(string which)
        {
            bool isTrade  = which == "trade";
            bool isInfo   = which == "info";
            bool isInvest = which == "invest";

            tabTrade?.EnableInClassList("port-popup__tab--active", isTrade);
            tabInfo?.EnableInClassList("port-popup__tab--active", isInfo);
            tabInvest?.EnableInClassList("port-popup__tab--active", isInvest);

            bodyTrade?.EnableInClassList("hidden", !isTrade);
            bodyInfo?.EnableInClassList("hidden", !isInfo);
            bodyInvest?.EnableInClassList("hidden", !isInvest);
        }

        private static void ResetScroll(VisualElement body)
        {
            if (body is ScrollView sv) sv.scrollOffset = Vector2.zero;
        }
    }
}
