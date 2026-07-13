using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core;
using FS1.Core.Assets;
using FS1.Core.Popup;
using FS1.Core.UI;
using FS1.Models.Application;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Views.Port
{
    // Shared item-quantity popup view — a GLOBAL, VM-less, callback popup modeled on
    // ConfirmPopupView/ConfirmPopupFactory. Opened via ItemQuantityPopupFactory.Open with an
    // ItemQuantityPopupParams snapshot; which UI sections render is driven by the snapshot's
    // [Flags] ItemQuantityPopupSections (header / quantity / capacity / gold / payment / buttons).
    //
    // Two callers share it:
    //   - Market 구매 opens Sections = All and OnConfirm = qty => BuyAsync(qty).Forget().
    //   - Storage load/unload opens Quantity | Capacity | Buttons and OnConfirm = qty => ExecuteMove.
    //
    // The popup owns ONLY the quantity UI. It holds NO business logic: the payment total and the
    // confirm gating come from the pure methods on the params snapshot (p.TotalFor / p.CanConfirm /
    // p.IsCapFull / p.ClampQty / p.CapFillFraction / p.CapWouldOverflow) — see ItemQuantityPopupParams.
    // All domain actions run in the caller via the Action<int> OnConfirm callback.
    //
    // PopupViewBase gives backdrop dim + click-to-close, PopupManager registration, ESC routing.
    // All quantity state lives in the single `qty` field; every control routes through SetQty →
    // Render. OnLocaleChanged re-resolves the localized labels (including the caller-supplied
    // confirm/cancel labels, which arrive as (key, fallback) pairs) and re-renders.
    [RequireComponent(typeof(UIDocument))]
    public sealed class ItemQuantityPopupView : PopupViewBase
    {
        private const string LocTable = "CommonUI";

        // Quest-tracking visibility seam (CLIENT_RULE §13 / EUiView): publish this shared popup's
        // open/close to PopupVisibilityState so the MQ8 guide can resolve its quantity-popup-open stage
        // from App State. Shared with the storage load/unload flow, but the MQ8 step only reads this in
        // its Port + MQ8-active context (storage is Homestead), so the shared key never collides there.
        protected override EUiView? ViewKey => EUiView.ItemQuantity;

        private IItemIconService iconService;

        // The whole open-time snapshot: sections, max, header/capacity/payment values, the
        // button label keys, the gating methods, and OnConfirm. Replaced on each OpenPopup.
        private ItemQuantityPopupParams p;

        // The current selected quantity (always clamped to [1, max(1, Max)] via SetQty).
        private int qty = 1;

        // Element queries run once on the cached prefab's stable root (first open only).
        private bool elementsQueried;

        // Header
        private VisualElement headerEl;
        private VisualElement iconSlot;
        private Label nameLabel;
        private Label trendLabel;
        private Label unitLabel;
        private Label unitPrice;

        // Quantity box
        private VisualElement qtyboxEl;
        private Label qtyTitle;
        private Label maxLabel;
        private Button minusButton;
        private Button plusButton;
        private Label qnumLabel;
        private Label qnumUnit;
        private SliderInt slider;
        private VisualElement chipsRow;

        // Summary (each row toggled individually by section flag)
        private VisualElement capRowEl;
        private Label capLabel;
        private VisualElement capFill;
        private Label capValue;
        private VisualElement goldRowEl;
        private Label goldLabel;
        private Label goldValue;
        private VisualElement dividerEl;
        private VisualElement totalRowEl;
        private Label totalLabel;
        private Label totalValue;

        // Actions
        private VisualElement actionsEl;
        private Button cancelButton;
        private Button confirmButton;

        // Guards the slider's ValueChanged callback while Render writes slider.value, so a
        // programmatic value set does not re-enter SetQty.
        private bool suppressSliderCallback;

        // Cancels the in-flight header-icon load for the current open; replaced on each open.
        private CancellationTokenSource iconCts;

        // The preset chips' base quantities (최대 resolves to Max at click/render time).
        private static readonly int[] PresetBaseQtys = { 1, 10, 30, -1 };

        [Inject]
        public void Construct(IItemIconService iconService)
        {
            this.iconService = iconService;
        }

        // Entry point used by ItemQuantityPopupFactory. Stores the snapshot, resets the quantity
        // to 1 (market parity — see note below), and opens the popup.
        public void OpenPopup(ItemQuantityPopupParams open)
        {
            p = open;
            // Default qty = 1 for both callers. The old storage QuantityPrompt defaulted to "max"
            // (move-all); the unified popup matches market and defaults to 1. This is a DELIBERATE,
            // user-vetoable change to the storage default (a one-line `qty = p.Max` branch would
            // restore move-all) — surfaced in the plan, not buried.
            qty = 1;
            base.OpenPopup();
        }

        protected override void OnPopupOpened()
        {
            QueryElements();
            iconCts = new CancellationTokenSource();

            ApplySectionVisibility();

            // Static localized labels (re-read on each open so a locale change between opens shows).
            PopulateStaticText();
            BuildChips();
            LoadHeaderIcon();

            // Clamp the reset qty (1) against the snapshot max, then render everything.
            SetQty(qty);
        }

        protected override void OnPopupClosed()
        {
            iconCts?.Cancel();
            iconCts?.Dispose();
            iconCts = null;
            // p.OnConfirm is harmless once closed (the popup won't re-invoke it); no VM to null.
        }

        // CMS/locale change while open — re-resolve every localized label (including the
        // caller-supplied confirm/cancel labels, passed as key+fallback) and re-render.
        protected override void OnLocaleChanged()
        {
            if (p == null)
            {
                return;
            }
            PopulateStaticText();
            BuildChips();
            ApplySectionVisibility();
            Render();
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            iconCts?.Cancel();
            iconCts?.Dispose();
            iconCts = null;
        }

        private void QueryElements()
        {
            if (elementsQueried)
            {
                return;
            }

            headerEl = root.Q<VisualElement>("item-quantity-popup__header");
            iconSlot = root.Q<VisualElement>("item-quantity-popup__icon-slot");
            nameLabel = root.Q<Label>("item-quantity-popup__name");
            trendLabel = root.Q<Label>("item-quantity-popup__trend");
            unitLabel = root.Q<Label>("item-quantity-popup__unit-label");
            unitPrice = root.Q<Label>("item-quantity-popup__unit-price");

            qtyboxEl = root.Q<VisualElement>("item-quantity-popup__qtybox");
            qtyTitle = root.Q<Label>("item-quantity-popup__qty-title");
            maxLabel = root.Q<Label>("item-quantity-popup__max-label");
            minusButton = root.Q<Button>("item-quantity-popup__minus");
            plusButton = root.Q<Button>("item-quantity-popup__plus");
            qnumLabel = root.Q<Label>("item-quantity-popup__qnum");
            qnumUnit = root.Q<Label>("item-quantity-popup__qnum-unit");
            slider = root.Q<SliderInt>("item-quantity-popup__slider");
            chipsRow = root.Q<VisualElement>("item-quantity-popup__chips");

            capRowEl = root.Q<VisualElement>("item-quantity-popup__cap-row");
            capLabel = root.Q<Label>("item-quantity-popup__cap-label");
            capFill = root.Q<VisualElement>("item-quantity-popup__cap-fill");
            capValue = root.Q<Label>("item-quantity-popup__cap-value");
            goldRowEl = root.Q<VisualElement>("item-quantity-popup__gold-row");
            goldLabel = root.Q<Label>("item-quantity-popup__gold-label");
            goldValue = root.Q<Label>("item-quantity-popup__gold-value");
            dividerEl = root.Q<VisualElement>("item-quantity-popup__divider");
            totalRowEl = root.Q<VisualElement>("item-quantity-popup__total-row");
            totalLabel = root.Q<Label>("item-quantity-popup__total-label");
            totalValue = root.Q<Label>("item-quantity-popup__total-value");

            actionsEl = root.Q<VisualElement>("item-quantity-popup__actions");
            cancelButton = root.Q<Button>("item-quantity-popup__cancel");
            confirmButton = root.Q<Button>("item-quantity-popup__buy");

            if (minusButton != null) minusButton.clicked += OnMinusClicked;
            if (plusButton != null) plusButton.clicked += OnPlusClicked;
            if (cancelButton != null) cancelButton.clicked += RequestClose;
            if (confirmButton != null) confirmButton.clicked += OnConfirmClicked;
            if (slider != null) slider.RegisterValueChangedCallback(OnSliderChanged);

            elementsQueried = true;
        }

        // ── Per-section visibility (AC10) ──

        // Toggle each section root's .hidden class by its flag. Done per-row (cap / gold /
        // divider+total / actions) rather than toggling the whole __summary container, so a
        // caller can show e.g. Capacity without Gold/Payment (the storage case).
        private void ApplySectionVisibility()
        {
            SetSectionHidden(headerEl, ItemQuantityPopupSections.Header);
            SetSectionHidden(qtyboxEl, ItemQuantityPopupSections.Quantity);
            SetSectionHidden(capRowEl, ItemQuantityPopupSections.Capacity);
            SetSectionHidden(goldRowEl, ItemQuantityPopupSections.Gold);
            // The divider sits above the total row; both belong to the Payment section.
            SetSectionHidden(dividerEl, ItemQuantityPopupSections.Payment);
            SetSectionHidden(totalRowEl, ItemQuantityPopupSections.Payment);
            SetSectionHidden(actionsEl, ItemQuantityPopupSections.Buttons);
        }

        private void SetSectionHidden(VisualElement el, ItemQuantityPopupSections flag)
        {
            if (el == null)
            {
                return;
            }
            bool off = (p.Sections & flag) == 0;
            el.EnableInClassList("hidden", off);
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
            // Cancel/confirm come from the caller-supplied (key, fallback) pairs so storage and
            // market each label their own confirm action and both relocalize on a locale flip.
            if (cancelButton != null) cancelButton.text = L(p.CancelKey, p.CancelFallback);
            // Header name/trend/price are driven from the snapshot (only meaningful when Header on).
            if (nameLabel != null) nameLabel.text = p.HeaderName ?? string.Empty;
            // Trend writes the __trend label as "{Percent}%" (there is NO __percent element).
            if (trendLabel != null) trendLabel.text = $"{p.Percent}%";
            if (unitPrice != null) unitPrice.text = NumberFormatter.FormatThousands(p.UnitPrice);
        }

        // ── Preset chips (×1 / ×10 / ×30 / 최대) ──

        // Rebuilt on open + locale change. Each chip's effective target is clamped to Max;
        // the active chip is highlighted in Render. 최대 (the -1 sentinel) resolves to Max.
        private void BuildChips()
        {
            if (chipsRow == null || p == null)
            {
                return;
            }
            chipsRow.Clear();

            foreach (int baseQty in PresetBaseQtys)
            {
                bool isMax = baseQty < 0;
                var chip = new Button();
                chip.AddToClassList("item-quantity-popup__chip");
                // Name each preset chip so the MQ8 guide overlay can resolve the ×10 chip panel-wide
                // (item-quantity-popup__chip-10; the 최대 sentinel becomes …-max). The overlay reads the
                // chip's --on modifier to know when qty==10 and advance the highlight to 구매(confirm).
                chip.name = "item-quantity-popup__chip-" + (isMax ? "max" : baseQty.ToString());
                chip.text = isMax ? L("Loc_Trade_Max", "최대") : "×" + baseQty;
                int captured = baseQty;
                chip.clicked += () => OnChipClicked(captured);
                chipsRow.Add(chip);
            }
        }

        private void OnChipClicked(int baseQty)
        {
            if (p == null)
            {
                return;
            }
            int target = baseQty < 0 ? p.Max : baseQty;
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

        // Single funnel for every quantity change: clamp to [1, max(1, Max)] then re-render.
        private void SetQty(int requested)
        {
            if (p == null)
            {
                return;
            }
            qty = p.ClampQty(requested);
            Render();
        }

        // ── Render ──

        private void Render()
        {
            if (p == null)
            {
                return;
            }

            int max = Mathf.Max(1, p.Max);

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

            // Capacity row: used+qty / cap, red + at the cap, fill bar proportional. All cap math
            // is on the params snapshot, which guards CapMax <= 0 (no NaN width when no storage).
            if (capValue != null)
            {
                capValue.text = $"{p.CapUsed + qty} / {p.CapMax}";
                capValue.EnableInClassList(
                    "item-quantity-popup__cap-value--full", p.CapWouldOverflow(qty));
            }
            if (capFill != null)
            {
                capFill.style.width = Length.Percent(p.CapFillFraction(qty) * 100f);
            }

            // Gold balance.
            if (goldValue != null) goldValue.text = NumberFormatter.FormatThousands(p.Gold);

            // Payment total — red when it exceeds the gold balance.
            long total = p.TotalFor(qty);
            if (totalValue != null)
            {
                totalValue.text = NumberFormatter.FormatThousands(total);
                totalValue.EnableInClassList(
                    "item-quantity-popup__total-value--over", total > p.Gold);
            }

            // Confirm button: disabled + "용량 부족" when the Capacity section is shown AND the
            // target hold is full (market reaches this; storage's Max is capacity-clamped upstream
            // so the disable is structurally unreachable there). Otherwise the caller's confirm
            // label + CanConfirm gating (affordability when Payment is shown).
            if (confirmButton != null)
            {
                bool capShown = (p.Sections & ItemQuantityPopupSections.Capacity) != 0;
                if (capShown && p.IsCapFull)
                {
                    confirmButton.text = L("Loc_Trade_CapFull", "용량 부족");
                    confirmButton.SetEnabled(false);
                }
                else
                {
                    confirmButton.text = L(p.ConfirmKey, p.ConfirmFallback);
                    confirmButton.SetEnabled(p.CanConfirm(qty));
                }
            }
        }

        // Highlight the preset chip whose clamped target equals the current qty.
        private void RenderChipsActive(int max)
        {
            if (chipsRow == null || p == null)
            {
                return;
            }
            int childCount = chipsRow.childCount;
            for (int i = 0; i < childCount && i < PresetBaseQtys.Length; i++)
            {
                int baseQty = PresetBaseQtys[i];
                int target = baseQty < 0 ? max : p.ClampQty(baseQty);
                chipsRow[i].EnableInClassList("item-quantity-popup__chip--on", qty == target);
            }
        }

        // ── Confirm ──

        private void OnConfirmClicked()
        {
            if (p == null || !p.CanConfirm(qty))
            {
                return;
            }
            // Snapshot the callback into a local before invoking — the caller may close/rebind
            // synchronously inside OnConfirm. Close FIRST, then fire (fire-and-forget lives in the
            // caller's delegate: market .Forget(), storage ExecuteMove).
            Action<int> cb = p.OnConfirm;
            int confirmedQty = qty;
            RequestClose();
            cb?.Invoke(confirmedQty);
        }

        // ── Header icon (market only — guarded by the Header flag + a non-empty address) ──

        private void LoadHeaderIcon()
        {
            if (iconSlot == null || p == null)
            {
                return;
            }
            iconSlot.Clear();

            bool headerShown = (p.Sections & ItemQuantityPopupSections.Header) != 0;
            if (!headerShown || string.IsNullOrEmpty(p.HeaderIconAddress))
            {
                return;
            }

            var icon = new ItemIconView();
            icon.AddToClassList("item-icon--tile");
            // Show the count on the icon, same as the MarketPopup rows (showQuantity).
            icon.Bind(null, p.IconGrade, p.IconCount, 0, showQuantity: true);
            iconSlot.Add(icon);

            LoadIconAsync(icon, p.HeaderIconAddress, p.IconGrade, p.IconCount, iconCts.Token)
                .Forget();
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
