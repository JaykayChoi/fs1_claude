using System;
using FS1.Cms;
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

        [Inject]
        public void Construct(PortPopupViewModelFactory vmFactory)
        {
            this.vmFactory = vmFactory;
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
        }

        protected override void OnPopupOpened()
        {
            QueryElements();
            SetupHandlers();
            RefreshHeader();
            RefreshEta();
            RefreshActionButton();
            SwitchTab("trade");

            // Reset scroll positions — popup is cached and reused.
            ResetScroll(bodyTrade);
            ResetScroll(bodyInfo);
            ResetScroll(bodyInvest);
        }

        protected override void OnPopupClosed()
        {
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
