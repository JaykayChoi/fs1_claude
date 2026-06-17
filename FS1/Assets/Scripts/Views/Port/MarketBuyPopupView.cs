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
    // 구매 수량 (buy-quantity) popup view. Opened from MarketPopupView's per-goods 구매 button
    // via MarketBuyPopupFactory with the row's MarketGoodsRow. Ports
    // reference/claude_design/FS1-market-3/"구매 수량 팝업 (popup).html": a header (item icon +
    // name + trend + per-unit price), a quantity box (stepper + value + slider + ×1/×10/×30/최대
    // preset chips), a summary (cargo capacity / gold / total payment + a note), and 취소 / 구매.
    //
    // PopupViewBase (backdrop dim + click-to-close, PopupManager registration, ESC routing). The
    // VM is factory-created per open (MarketBuyPopupViewModelFactory) so this View owns its
    // lifetime: created in OpenPopup, dropped in OnPopupClosed. All quantity state lives in the
    // single `qty` field; every control routes through SetQty → Render, mirroring the reference's
    // setQty/render pair. OnLocaleChanged re-populates the localized labels in place.
    [RequireComponent(typeof(UIDocument))]
    public sealed class MarketBuyPopupView : PopupViewBase
    {
        private const string LocTable = "CommonUI";

        private MarketBuyPopupViewModelFactory vmFactory;
        private IItemIconService iconService;

        private MarketBuyPopupViewModel viewModel;

        // The current selected quantity (always clamped to [1, MaxQty] via SetQty).
        private int qty = 1;

        // Element queries run once on the cached prefab's stable root (first open only).
        private bool elementsQueried;

        // Header
        private VisualElement iconSlot;
        private Label nameLabel;
        private Label trendLabel;
        private Label unitLabel;
        private Label unitPrice;

        // Quantity box
        private Label qtyTitle;
        private Label maxLabel;
        private Button minusButton;
        private Button plusButton;
        private Label qnumLabel;
        private Label qnumUnit;
        private SliderInt slider;
        private VisualElement chipsRow;

        // Summary
        private Label capLabel;
        private VisualElement capFill;
        private Label capValue;
        private Label goldLabel;
        private Label goldValue;
        private Label totalLabel;
        private Label totalValue;

        // Actions
        private Button cancelButton;
        private Button buyButton;

        // Guards the slider's ValueChanged callback while Render writes slider.value, so a
        // programmatic value set does not re-enter SetQty (the reference relies on the same
        // "don't recurse on a code-driven slider update" behavior).
        private bool suppressSliderCallback;

        // Cancels the in-flight header-icon load for the current open; replaced on each open.
        private CancellationTokenSource iconCts;

        // The preset chips' base quantities (최대 resolves to MaxQty at click/render time).
        private static readonly int[] PresetBaseQtys = { 1, 10, 30, -1 };

        [Inject]
        public void Construct(MarketBuyPopupViewModelFactory vmFactory, IItemIconService iconService)
        {
            this.vmFactory = vmFactory;
            this.iconService = iconService;
        }

        // Entry point used by MarketBuyPopupFactory. Builds a fresh VM for the pressed goods,
        // resets the quantity to 1, and opens the popup.
        public void OpenPopup(MarketGoodsRow goods)
        {
            viewModel = vmFactory.Create(goods);
            qty = 1;
            base.OpenPopup();
        }

        protected override void OnPopupOpened()
        {
            QueryElements();
            iconCts = new CancellationTokenSource();

            // Static localized labels (re-read on each open so a locale change between opens shows).
            PopulateStaticText();
            BuildChips();
            LoadHeaderIcon();

            // Clamp the reset qty (1) against the freshly-computed max, then render everything.
            SetQty(qty);
        }

        protected override void OnPopupClosed()
        {
            iconCts?.Cancel();
            iconCts?.Dispose();
            iconCts = null;
            viewModel = null;
        }

        // CMS/locale change while open — re-read the localized labels and re-render (the VM's
        // CMS item name also re-resolves). Values stay correct because Render reads live VM state.
        protected override void OnLocaleChanged()
        {
            if (viewModel == null)
            {
                return;
            }
            PopulateStaticText();
            BuildChips();
            Render();
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            iconCts?.Cancel();
            iconCts?.Dispose();
            iconCts = null;
            viewModel = null;
        }

        private void QueryElements()
        {
            if (elementsQueried)
            {
                return;
            }

            iconSlot = root.Q<VisualElement>("market-buy-popup__icon-slot");
            nameLabel = root.Q<Label>("market-buy-popup__name");
            trendLabel = root.Q<Label>("market-buy-popup__trend");
            unitLabel = root.Q<Label>("market-buy-popup__unit-label");
            unitPrice = root.Q<Label>("market-buy-popup__unit-price");

            qtyTitle = root.Q<Label>("market-buy-popup__qty-title");
            maxLabel = root.Q<Label>("market-buy-popup__max-label");
            minusButton = root.Q<Button>("market-buy-popup__minus");
            plusButton = root.Q<Button>("market-buy-popup__plus");
            qnumLabel = root.Q<Label>("market-buy-popup__qnum");
            qnumUnit = root.Q<Label>("market-buy-popup__qnum-unit");
            slider = root.Q<SliderInt>("market-buy-popup__slider");
            chipsRow = root.Q<VisualElement>("market-buy-popup__chips");

            capLabel = root.Q<Label>("market-buy-popup__cap-label");
            capFill = root.Q<VisualElement>("market-buy-popup__cap-fill");
            capValue = root.Q<Label>("market-buy-popup__cap-value");
            goldLabel = root.Q<Label>("market-buy-popup__gold-label");
            goldValue = root.Q<Label>("market-buy-popup__gold-value");
            totalLabel = root.Q<Label>("market-buy-popup__total-label");
            totalValue = root.Q<Label>("market-buy-popup__total-value");

            cancelButton = root.Q<Button>("market-buy-popup__cancel");
            buyButton = root.Q<Button>("market-buy-popup__buy");

            if (minusButton != null) minusButton.clicked += OnMinusClicked;
            if (plusButton != null) plusButton.clicked += OnPlusClicked;
            if (cancelButton != null) cancelButton.clicked += RequestClose;
            if (buyButton != null) buyButton.clicked += OnBuyClicked;
            if (slider != null) slider.RegisterValueChangedCallback(OnSliderChanged);

            elementsQueried = true;
        }

        // ── Localized static text ──

        private void PopulateStaticText()
        {
            if (qtyTitle != null) qtyTitle.text = L("Loc_Trade_QtyTitle", "수량");
            if (qnumUnit != null) qnumUnit.text = L("Loc_Trade_Count", "개");
            if (unitLabel != null) unitLabel.text = L("Loc_Trade_Unit", "개당");
            if (capLabel != null) capLabel.text = L("Loc_Trade_Capacity", "적재 용량");
            if (goldLabel != null) goldLabel.text = L("Loc_Trade_Gold", "보유 금화");
            if (totalLabel != null) totalLabel.text = L("Loc_Trade_Total", "결제 금액");
            if (cancelButton != null) cancelButton.text = L("Loc_Common_Cancel", "취소");
            if (nameLabel != null && viewModel != null) nameLabel.text = viewModel.Item.Name;
            // Trend — plain percent (no fake 시세 event styling this pass).
            if (trendLabel != null && viewModel != null) trendLabel.text = $"{viewModel.Percent}%";
            if (unitPrice != null && viewModel != null) unitPrice.text = viewModel.Price.ToString("N0");
        }

        // ── Preset chips (×1 / ×10 / ×30 / 최대) ──

        // Rebuilt on open + locale change. Each chip's effective target is clamped to MaxQty;
        // the active chip is highlighted in Render. 최대 (the -1 sentinel) resolves to MaxQty.
        private void BuildChips()
        {
            if (chipsRow == null || viewModel == null)
            {
                return;
            }
            chipsRow.Clear();

            foreach (int baseQty in PresetBaseQtys)
            {
                bool isMax = baseQty < 0;
                var chip = new Button();
                chip.AddToClassList("market-buy-popup__chip");
                chip.text = isMax ? L("Loc_Trade_Max", "최대") : "×" + baseQty;
                int captured = baseQty;
                chip.clicked += () => OnChipClicked(captured);
                chipsRow.Add(chip);
            }
        }

        private void OnChipClicked(int baseQty)
        {
            if (viewModel == null)
            {
                return;
            }
            int target = baseQty < 0 ? viewModel.MaxQty : baseQty;
            SetQty(target);
        }

        // ── Quantity control ──

        private void OnMinusClicked() => SetQty(qty - 1);

        private void OnPlusClicked() => SetQty(qty + 1);

        private void OnSliderChanged(ChangeEvent<int> evt)
        {
            if (suppressSliderCallback)
            {
                return;
            }
            SetQty(evt.newValue);
        }

        // Single funnel for every quantity change: clamp to [1, MaxQty] then re-render.
        private void SetQty(int requested)
        {
            if (viewModel == null)
            {
                return;
            }
            qty = viewModel.ClampQty(requested);
            Render();
        }

        // ── Render (mirrors the reference render()) ──

        private void Render()
        {
            if (viewModel == null)
            {
                return;
            }

            int max = viewModel.MaxQty;

            if (qnumLabel != null) qnumLabel.text = qty.ToString();
            if (maxLabel != null) maxLabel.text = $"{L("Loc_Trade_Max", "최대")} {max}";

            // Slider range + value (suppress the value-changed re-entry while we set it in code).
            if (slider != null)
            {
                suppressSliderCallback = true;
                slider.lowValue = 1;
                slider.highValue = max;
                slider.SetValueWithoutNotify(qty);
                suppressSliderCallback = false;
            }

            RenderChipsActive(max);

            // Cargo capacity row: used+qty / cap, red + at the cap, fill bar proportional.
            int used = viewModel.CargoUsed;
            int capCurrent = used + qty;
            bool capFull = qty >= viewModel.CapLeft;
            if (capValue != null)
            {
                capValue.text = $"{capCurrent} / {MarketBuyPopupViewModel.CargoCap}";
                capValue.EnableInClassList("market-buy-popup__cap-value--full", capFull);
            }
            if (capFill != null)
            {
                float pct = Mathf.Clamp01(capCurrent / (float)MarketBuyPopupViewModel.CargoCap);
                capFill.style.width = Length.Percent(pct * 100f);
            }

            // Gold balance.
            if (goldValue != null) goldValue.text = viewModel.Gold.ToString("N0");

            // Payment total — red when it exceeds the gold balance.
            long total = viewModel.TotalFor(qty);
            if (totalValue != null)
            {
                totalValue.text = total.ToString("N0");
                totalValue.EnableInClassList("market-buy-popup__total-value--over", total > viewModel.Gold);
            }

            // 구매 button: disabled + "용량 부족" when no cargo room, else disabled when the
            // payment exceeds gold (the reference's gating).
            if (buyButton != null)
            {
                if (viewModel.IsCapFull)
                {
                    buyButton.text = L("Loc_Trade_CapFull", "용량 부족");
                    buyButton.SetEnabled(false);
                }
                else
                {
                    buyButton.text = L("Loc_Trade_Buy", "구매");
                    buyButton.SetEnabled(viewModel.CanBuy(qty));
                }
            }
        }

        // Highlight the preset chip whose clamped target equals the current qty (the reference
        // marks ×1/×10/×30/최대 active when the selection matches that preset's clamped value).
        private void RenderChipsActive(int max)
        {
            if (chipsRow == null || viewModel == null)
            {
                return;
            }
            int childCount = chipsRow.childCount;
            for (int i = 0; i < childCount && i < PresetBaseQtys.Length; i++)
            {
                int baseQty = PresetBaseQtys[i];
                int target = baseQty < 0 ? max : viewModel.ClampQty(baseQty);
                chipsRow[i].EnableInClassList("market-buy-popup__chip--on", qty == target);
            }
        }

        // ── Buy ──

        private void OnBuyClicked()
        {
            if (viewModel == null || viewModel.IsCapFull || !viewModel.CanBuy(qty))
            {
                return;
            }
            // Fire-and-forget the buy, then close — the MarketPopup's GoodsChanged/diff routing
            // refreshes the balances. The server re-validates price/capacity/gold.
            viewModel.BuyAsync(qty).Forget();
            RequestClose();
        }

        // ── Header icon ──

        private void LoadHeaderIcon()
        {
            if (iconSlot == null || viewModel == null)
            {
                return;
            }
            iconSlot.Clear();

            CmsItemRow item = viewModel.Item;
            var icon = new ItemIconView();
            icon.AddToClassList("item-icon--tile");
            // Show the buyable count on the icon, same as the MarketPopup rows
            // (showQuantity + the server-authoritative buyable_count this pass).
            icon.Bind(null, item.ItemGrade, viewModel.BuyableCount, 0, showQuantity: true);
            iconSlot.Add(icon);

            if (!string.IsNullOrEmpty(item.Image))
            {
                LoadIconAsync(icon, item.Image, item.ItemGrade, viewModel.BuyableCount, iconCts.Token)
                    .Forget();
            }
        }

        private async UniTaskVoid LoadIconAsync(
            ItemIconView icon, string address, EItemGrade grade, int count, CancellationToken ct)
        {
            try
            {
                Texture2D tex = await iconService.LoadIconAsync(address, ct);
                if (ct.IsCancellationRequested || tex == null)
                {
                    return;
                }
                icon.Bind(tex, grade, count, 0, showQuantity: true);
            }
            catch (OperationCanceledException)
            {
                // Expected when the popup closes mid-load.
            }
        }

        // One-shot CommonUI lookup for static UI text. Re-read on each populate (open + locale
        // change), so a KR↔EN swap refreshes. Falls back to the literal when the entry is missing.
        private static string L(string key, string fallback)
        {
            return CmsLocalization.Get(LocTable, key, fallback);
        }
    }
}
