using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FS1.Views.Storage
{
    /// <summary>
    /// A lightweight, self-contained quantity-input overlay used by
    /// <see cref="StoragePopupView"/> when a goods cell is dragged across the
    /// warehouse↔ship-hold boundary. It is built entirely in code (no UXML/USS) so the
    /// StoragePopup owns it without a second asset: a dim backdrop fills the popup root and
    /// a centered card holds a title, the item name, a 1..max integer selector (slider +
    /// minus/plus + a MAX shortcut), and confirm/cancel buttons.
    ///
    /// Lifecycle: constructed once by the View and added to the popup root; reused across
    /// every move. <see cref="Show"/> rebinds the title/name/max/callback and reveals it;
    /// <see cref="Hide"/> (and a backdrop / cancel click) conceal it. Confirm invokes the
    /// callback with the chosen count; the View is responsible for hiding on confirm (it
    /// also guards against a second in-flight move), so confirm here does NOT auto-hide —
    /// it only reports the value, keeping the prompt's policy decisions in the View.
    /// </summary>
    public sealed class QuantityPrompt
    {
        // Inline-styled card metrics (this overlay carries no USS). Authored against the
        // 1920×1080 reference like all fixed UI sizes (UI_TOOLKIT §1).
        private const int PanelWidth = 360;
        private const int Padding = 20;

        private readonly VisualElement root;
        private readonly Label titleLabel;
        private readonly Label itemLabel;
        private readonly Label valueLabel;
        private readonly SliderInt slider;
        private readonly Button confirmButton;
        private readonly Button cancelButton;

        private int max = 1;
        private int value = 1;
        private Action<int> onConfirm;

        public QuantityPrompt()
        {
            // Backdrop — absolute fill over the whole popup document, dim, click = cancel.
            root = new VisualElement { name = "quantity-prompt__backdrop" };
            root.style.position = Position.Absolute;
            root.style.left = 0;
            root.style.right = 0;
            root.style.top = 0;
            root.style.bottom = 0;
            root.style.alignItems = Align.Center;
            root.style.justifyContent = Justify.Center;
            root.style.backgroundColor = new Color(0f, 0f, 0f, 0.55f);
            root.style.display = DisplayStyle.None; // hidden until Show()
            root.RegisterCallback<PointerDownEvent>(OnBackdropPointerDown);

            // Card panel — stops backdrop clicks from closing when the user taps inside it.
            VisualElement panel = new VisualElement { name = "quantity-prompt__panel" };
            panel.style.width = PanelWidth;
            panel.style.paddingLeft = Padding;
            panel.style.paddingRight = Padding;
            panel.style.paddingTop = Padding;
            panel.style.paddingBottom = Padding;
            panel.style.backgroundColor = new Color(0.12f, 0.10f, 0.08f, 0.98f);
            panel.style.borderTopLeftRadius = 10;
            panel.style.borderTopRightRadius = 10;
            panel.style.borderBottomLeftRadius = 10;
            panel.style.borderBottomRightRadius = 10;
            SetBorder(panel, new Color(0.45f, 0.36f, 0.22f, 1f), 2);
            panel.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            root.Add(panel);

            titleLabel = new Label { name = "quantity-prompt__title" };
            titleLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            titleLabel.style.fontSize = 20;
            titleLabel.style.color = new Color(0.96f, 0.92f, 0.82f, 1f);
            titleLabel.style.marginBottom = 6;
            panel.Add(titleLabel);

            itemLabel = new Label { name = "quantity-prompt__item" };
            itemLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            itemLabel.style.fontSize = 15;
            itemLabel.style.color = new Color(0.78f, 0.72f, 0.60f, 1f);
            itemLabel.style.marginBottom = 14;
            panel.Add(itemLabel);

            // Value row: [ − ] [ value/max ] [ + ] [ MAX ]
            VisualElement valueRow = new VisualElement();
            valueRow.style.flexDirection = FlexDirection.Row;
            valueRow.style.alignItems = Align.Center;
            valueRow.style.justifyContent = Justify.Center;
            valueRow.style.marginBottom = 10;
            panel.Add(valueRow);

            Button minusButton = MakeStepButton("−", -1);
            valueRow.Add(minusButton);

            valueLabel = new Label();
            valueLabel.style.minWidth = 110;
            valueLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            valueLabel.style.fontSize = 18;
            valueLabel.style.color = new Color(1f, 1f, 1f, 1f);
            valueRow.Add(valueLabel);

            Button plusButton = MakeStepButton("+", 1);
            valueRow.Add(plusButton);

            Button maxButton = new Button(() => SetValue(max)) { text = "MAX" };
            StyleSmallButton(maxButton);
            maxButton.style.marginLeft = 8;
            valueRow.Add(maxButton);

            // Slider for fast coarse selection (integer steps 1..max).
            slider = new SliderInt(1, 1) { lowValue = 1, highValue = 1 };
            slider.style.marginBottom = 16;
            slider.RegisterValueChangedCallback(e => SetValue(e.newValue));
            panel.Add(slider);

            // Action buttons: [ Cancel ] [ Confirm ]
            VisualElement actionRow = new VisualElement();
            actionRow.style.flexDirection = FlexDirection.Row;
            actionRow.style.justifyContent = Justify.SpaceBetween;
            panel.Add(actionRow);

            cancelButton = new Button(Hide);
            StyleActionButton(cancelButton, new Color(0.30f, 0.26f, 0.22f, 1f));
            actionRow.Add(cancelButton);

            confirmButton = new Button(OnConfirmClicked);
            StyleActionButton(confirmButton, new Color(0.55f, 0.42f, 0.20f, 1f));
            actionRow.Add(confirmButton);
        }

        // The overlay element the owner adds to the popup root.
        public VisualElement Root => root;

        /// <summary>
        /// Reveal the prompt for a move of up to <paramref name="max"/> units. The selector
        /// is clamped to 1..max and defaults to max (the common "move all of this stack"
        /// intent). <paramref name="onConfirm"/> receives the chosen count on confirm.
        /// </summary>
        public void Show(string title, string itemName, int max, Action<int> onConfirm,
            string confirmText, string cancelText)
        {
            this.max = max < 1 ? 1 : max;
            this.onConfirm = onConfirm;

            titleLabel.text = title;
            itemLabel.text = itemName;
            confirmButton.text = confirmText;
            cancelButton.text = cancelText;

            slider.lowValue = 1;
            slider.highValue = this.max;
            SetValue(this.max);

            root.style.display = DisplayStyle.Flex;
            root.BringToFront();
        }

        // Conceal the prompt and drop the callback so a stale confirm can never fire.
        public void Hide()
        {
            onConfirm = null;
            root.style.display = DisplayStyle.None;
        }

        private void OnBackdropPointerDown(PointerDownEvent e)
        {
            // A press on the dim area (not the card, which stops propagation) cancels.
            Hide();
            e.StopPropagation();
        }

        private void OnConfirmClicked()
        {
            // Snapshot the callback BEFORE invoking: the owner's handler may call Hide()
            // (which nulls onConfirm) synchronously, so read it first.
            Action<int> callback = onConfirm;
            callback?.Invoke(value);
        }

        private void SetValue(int next)
        {
            int clamped = Mathf.Clamp(next, 1, max);
            value = clamped;
            valueLabel.text = $"{clamped} / {max}";
            // Keep the slider in sync without re-entering SetValue (SetValueWithoutNotify).
            slider.SetValueWithoutNotify(clamped);
        }

        private Button MakeStepButton(string label, int delta)
        {
            Button button = new Button(() => SetValue(value + delta)) { text = label };
            StyleSmallButton(button);
            return button;
        }

        private static void StyleSmallButton(Button button)
        {
            button.style.width = 40;
            button.style.height = 36;
            button.style.fontSize = 20;
            button.style.marginLeft = 4;
            button.style.marginRight = 4;
        }

        private static void StyleActionButton(Button button, Color bg)
        {
            button.style.flexGrow = 1;
            button.style.height = 42;
            button.style.fontSize = 16;
            button.style.marginLeft = 4;
            button.style.marginRight = 4;
            button.style.backgroundColor = bg;
            button.style.color = new Color(0.98f, 0.95f, 0.88f, 1f);
        }

        private static void SetBorder(VisualElement element, Color color, int width)
        {
            element.style.borderTopColor = color;
            element.style.borderBottomColor = color;
            element.style.borderLeftColor = color;
            element.style.borderRightColor = color;
            element.style.borderTopWidth = width;
            element.style.borderBottomWidth = width;
            element.style.borderLeftWidth = width;
            element.style.borderRightWidth = width;
        }
    }
}
