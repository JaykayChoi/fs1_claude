using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Core.Popup;
using FS1.Core.UI;
using FS1.Models.Application;
using FS1.ViewModels.Ocean;
using FS1.Views.Ocean.Format;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Views.Ocean
{
    public sealed class PortPopupView : PopupViewBase
    {
        // 퀘스트 추적용 식별자 — 이 팝업이 열리고 닫힐 때 PopupViewBase 가 PopupVisibilityState 에
        // 기록한다(MQ3 가이드가 IsOpen(EUiView.PortPopup) 로 "항구 팝업 열림"을 판정). 어느 항구인지는
        // portPopupState.PortNo 로 따로 본다(아래 SetOpenPort/Clear).
        protected override EUiView? ViewKey => EUiView.PortPopup;

        private PortPopupViewModelFactory vmFactory;
        private IItemIconService iconService;
        // 열린 항구의 No 를 기록하는 App State (MQ3 가이드가 타깃 항구 일치 판정에 사용). 이 뷰가
        // 단일 writer — OpenPopup 에서 항구 No 세팅, OnPopupClosed 에서 0 으로 클리어.
        private IPortPopupState portPopupState;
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
        public void Construct(PortPopupViewModelFactory vmFactory, IItemIconService iconService,
            IPortPopupState portPopupState)
        {
            this.vmFactory = vmFactory;
            this.iconService = iconService;
            this.portPopupState = portPopupState;
        }

        public void OpenPopup(CmsPortRow port, int? etaSeconds, PortPopupButtonMode mode,
            int navigableTargetX, int navigableTargetY)
        {
            viewModel?.Dispose();
            viewModel = vmFactory.Create(port, etaSeconds, mode, navigableTargetX, navigableTargetY);

            // Record the open port's No BEFORE base.OpenPopup so the open transition lands with a
            // consistent (open=true, portNo=N) state. base.OpenPopup → ReportVisibility(true) sets
            // IsOpen(EUiView.PortPopup); this sets the matching identity the MQ3 guide reads.
            portPopupState?.SetOpenPort(port.No);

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
            // Elements + button handlers are wired once in OnFirstOpen. A NEW VM is created each
            // open, so its events bind here and unbind in OnPopupClosed.
            AttachViewModel();
            RefreshHeader();
            RefreshEta();
            RefreshActionButton();

            // Fire the read-only 시세 fetch for this port (display-only — no buy here;
            // see PortPopupViewModel.GetPortStatusAsync). Fires even in Move/too-far mode
            // so the player previews real prices before sailing. Fire-and-forget: TradeStore
            // raises GoodsChanged on arrival → OnGoodsChanged re-populates the 화물 rows.
            viewModel.GetPortStatusAsync().Forget();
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
            // Detach the per-open VM events BEFORE disposing/nulling the VM (detach is VM-guarded).
            DetachViewModel();
            viewModel?.Dispose();
            viewModel = null;
            // Clear the open-port identity on every close path (RequestClose / backdrop / back /
            // factory Close all route through here), symmetric with the SetOpenPort on open. The
            // ViewKey visibility (open=false) is dropped by PopupViewBase in the same close call.
            portPopupState?.Clear();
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

        // Element queries + element-bound (instance-lifetime) handler wiring. Runs exactly once per
        // cached instance (PopupViewBase gates this before the first OnPopupOpened), so the button
        // `.clicked` subscriptions cannot stack when an already-open popup is re-opened — e.g.
        // tapping another port marker while this popup is up, which previously stacked
        // actionButton.clicked and fired a double move/enter command (PortPopupFactory.Open does
        // not guard re-open). The per-open VM events live in AttachViewModel/DetachViewModel.
        protected override void OnFirstOpen()
        {
            QueryElements();
            // once-per-instance (OnFirstOpen) — wired via OnClick (RegisterCallback) so a stray
            // re-wire cannot stack the way `.clicked +=` would.
            if (closeButton != null) closeButton.OnClick(RequestClose);
            if (actionButton != null) actionButton.OnClick(OnActionClicked);
            if (tabTrade != null) tabTrade.OnClick(OnTabTrade);
            if (tabInfo != null) tabInfo.OnClick(OnTabInfo);
            if (tabInvest != null) tabInvest.OnClick(OnTabInvest);

            if (bodyTrade is ScrollView svTrade) ScrollViewDragScroll.Enable(svTrade, ScrollAxis.Vertical);
            if (bodyInfo is ScrollView svInfo) ScrollViewDragScroll.Enable(svInfo, ScrollAxis.Vertical);
            if (bodyInvest is ScrollView svInvest) ScrollViewDragScroll.Enable(svInvest, ScrollAxis.Vertical);
        }

        // Per-open ViewModel-event wiring. A NEW VM is created on every OpenPopup(...), so these
        // bind in OnPopupOpened and unbind in OnPopupClosed (before the VM is disposed/nulled).
        private void AttachViewModel()
        {
            if (viewModel == null) return;
            viewModel.PortName.ValueChanged += OnPortNameChanged;
            viewModel.CloseRequested += RequestClose;
            viewModel.GoodsChanged += OnGoodsChanged;
        }

        private void DetachViewModel()
        {
            if (viewModel == null) return;
            viewModel.PortName.ValueChanged -= OnPortNameChanged;
            viewModel.CloseRequested -= RequestClose;
            viewModel.GoodsChanged -= OnGoodsChanged;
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

        // ── Trade item population (display-only 시세) ──

        // Re-populate whenever a fresh port_status lands. SetupHandlers subscribes this to
        // viewModel.GoodsChanged for the current open; RemoveHandlers unsubscribes on close.
        private void OnGoodsChanged()
        {
            PopulateTradeItems();
        }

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

            List<PortGoodsRow> rows = viewModel.BuildGoodsRows();

            iconCts = new CancellationTokenSource();
            CancellationToken ct = iconCts.Token;

            foreach (PortGoodsRow data in rows)
            {
                VisualElement row = CreateTradeItemRow(data);
                buyContainer?.Add(row);

                if (!string.IsNullOrEmpty(data.Item.Image))
                {
                    LoadTradeItemIconAsync(row, data.Item.Image, ct).Forget();
                }
            }
        }

        // Display-only row: real server price + percent, no buy button (buying requires
        // being docked — that lives in the Port HUD MarketPopup after entering).
        private static VisualElement CreateTradeItemRow(PortGoodsRow data)
        {
            CmsItemRow item = data.Item;

            var row = new VisualElement();
            row.AddToClassList("port-popup__trade-item");

            // Icon container
            var iconWrap = new VisualElement();
            iconWrap.AddToClassList("port-popup__item-icon");

            var iconLabel = new Label { text = "" };
            iconLabel.AddToClassList("port-popup__item-icon-label");
            iconWrap.Add(iconLabel);

            // Buyable count on the icon — server-authoritative (100 placeholder this
            // pass via TradeStore.GetBuyableCount; real per-user allowance later).
            var cntBadge = new Label { text = data.BuyableCount.ToString() };
            cntBadge.AddToClassList("port-popup__cnt-badge");
            iconWrap.Add(cntBadge);

            row.Add(iconWrap);

            // Item name
            var nameLabel = new Label { text = item.Name };
            nameLabel.AddToClassList("port-popup__item-name");
            row.Add(nameLabel);

            // Price — real server price.
            var priceLabel = new Label { text = data.Price.ToString() };
            priceLabel.AddToClassList("port-popup__item-price");
            row.Add(priceLabel);

            // Change % — real server percent (100 = baseline this pass).
            var changeLabel = new Label { text = $"{data.Percent}%" };
            changeLabel.AddToClassList("port-popup__item-change");
            changeLabel.AddToClassList("port-popup__item-change--eq");
            row.Add(changeLabel);

            // Market badge (dummy grade — no per-goods market grade data yet).
            var badge = new Label { text = CmsLocalization.Get("CommonUI", "Loc_Trade_GradeNormal", "일반") };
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
