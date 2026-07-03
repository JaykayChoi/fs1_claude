using System;
using FS1.Cms;
using UnityEngine;
using UnityEngine.UIElements;

namespace FS1.Core.UI
{
    /// <summary>
    /// Reusable item-icon widget: a rarity-bordered square showing an item (or
    /// facility) icon, with an optional rarity dot, a stack-quantity badge, and an
    /// enhancement ("+N") badge. Built imperatively as a <see cref="VisualElement"/>
    /// subclass — the established pattern for composite widgets in this project (the
    /// bottom-tray cards, production items, and quest chips are all C#-built; only the
    /// leaf <c>StrokeFillLabel</c> is a UXML custom control). All styling lives in
    /// <c>UI/Common/common.uss</c> (the <c>.item-icon*</c> rules); this class only
    /// assigns the background image, swaps the <c>.item-icon--grade-*</c> modifier, and
    /// toggles the two badges.
    ///
    /// The component never loads textures: callers resolve a <see cref="Texture2D"/>
    /// through <c>IItemIconService</c> (whose Addressables handle cache owns the
    /// texture lifetime) and pass it to <see cref="Bind"/>; this view only references
    /// it and never destroys it — identical to the quest-reward ownership rule.
    ///
    /// Consumers only size the root (a fixed-1920 px slot — large storage cell, 88px quest
    /// chip, etc.); the icon AUTO-FITS that slot. The grade bar + badge positions are
    /// %-based in USS, and the count/enh font is scaled to the slot in a GeometryChanged
    /// handler (UI Toolkit has no %-based font-size). There is no "compact size" — the
    /// <c>compact</c> Bind flag now only abbreviates the count number ("1.2K" vs "1,234").
    ///
    /// Grade is shown as a colored bar pinned to the bottom edge (the reference design),
    /// NOT as a border — the C# only swaps the <c>.item-icon--grade-*</c> modifier and the
    /// USS paints both the bar and the optional rarity glow from that one class. The glow
    /// (a soft grade-tinted fill behind the icon) is opt-in via the <c>item-icon--bg</c>
    /// class: the reward popup adds it; the storage grid leaves it off because its grid
    /// cell already supplies the dark backing.
    /// </summary>
    public sealed class ItemIconView : VisualElement
    {
        private const string RootClass = "item-icon";
        private const string GlowClass = "item-icon__glow";
        private const string ImgClass = "item-icon__img";
        private const string GradeBarClass = "item-icon__grade-bar";
        private const string QtyClass = "item-icon__qty";
        private const string EnhClass = "item-icon__enh";
        private const string GradeClassPrefix = "item-icon--grade-";
        private const string SelectedClass = "item-icon--selected";
        // Opt-in modifier that recolors the count badge red (warehouse + docked 선창 stock can't
        // cover the required amount). Defaults off; only the production-popup material slots set it.
        private const string CountInsufficientClass = "item-icon--count-insufficient";

        // The count + enhancement font scale with the icon's own assigned size (UI Toolkit
        // has no %-based font-size, so this is done in C#). Ratios = font as a fraction of
        // the slot height (122px storage cell → ~24px count / ~19px enh).
        private const float QtyFontRatio = 0.20f;
        private const float EnhFontRatio = 0.155f;

        // Soft grade-tinted fill behind the icon, revealed only when the consumer adds
        // `item-icon--bg` (reward popup). Added first so it sits behind the image.
        private readonly VisualElement glow;
        private readonly VisualElement img;
        // Grade color bar pinned to the bottom edge — the reference design's rarity cue.
        private readonly VisualElement gradeBar;
        // The stack-quantity count. StrokeFillLabel (8-direction stroke + fill) so the
        // number reads over any icon, matching the reference's outlined count.
        private readonly StrokeFillLabel qtyLabel;
        private readonly Label enhLabel;

        // The grade modifier currently applied to the root, so Bind can remove exactly
        // the previous one before adding the new (a VisualElement may otherwise
        // accumulate stale modifier classes across re-binds when cells are reused).
        private string currentGradeClass;

        // Last slot height the count/enh fonts were scaled for; skips redundant work when
        // the geometry event re-fires without a real size change.
        private float lastSizedHeight = -1f;

        // Last-bound visuals, remembered so the click-anchored tooltip can render the same
        // icon (texture + rarity + count) the cell currently shows — the texture often
        // arrives via a later async re-Bind than the EnableTooltip call.
        private Texture2D lastIcon;
        private EItemGrade lastGrade;
        private long lastQuantity;
        private int lastEnhance;

        // Tooltip text, set via EnableTooltip. When enabled the icon becomes clickable
        // (pickingMode Position) and a press opens the shared ItemTooltip at the click.
        private bool tooltipEnabled;
        private string tooltipName;
        private string tooltipType;
        private string tooltipDescription;
        // Optional action button (label + callback) rendered in the tooltip — e.g. the storage
        // popup's 선적/하역. Null for the common no-action tooltip.
        private string tooltipActionLabel;
        private Action tooltipOnAction;
        private bool tooltipCallbacksRegistered;

        public ItemIconView()
        {
            AddToClassList(RootClass);
            // The icon box is purely presentational; let clicks fall through to the
            // host cell/button (the storage cell wires the tooltip click, the quest
            // chip is non-interactive).
            pickingMode = PickingMode.Ignore;

            glow = new VisualElement { pickingMode = PickingMode.Ignore };
            glow.AddToClassList(GlowClass);
            Add(glow);

            img = new VisualElement { pickingMode = PickingMode.Ignore };
            img.AddToClassList(ImgClass);
            Add(img);

            gradeBar = new VisualElement { pickingMode = PickingMode.Ignore };
            gradeBar.AddToClassList(GradeBarClass);
            Add(gradeBar);

            qtyLabel = new StrokeFillLabel { strokeOffset = 2f };
            qtyLabel.AddToClassList(QtyClass);
            Add(qtyLabel);

            enhLabel = new Label { pickingMode = PickingMode.Ignore };
            enhLabel.AddToClassList(EnhClass);
            Add(enhLabel);

            // The icon auto-fits its slot: %-based USS scales the bar + badge positions; this
            // scales the count/enh font (no %-based font-size in UI Toolkit) to the icon's
            // own assigned size — so callers size the slot and never pass a "compact" flag.
            RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
        }

        // Scale the count + enhancement font to this icon's current (fixed-1920-authored)
        // size. Reads only THIS element's size to style its own internals — not the screen
        // or a parent — so it is the sanctioned self-sizing control pattern (UI_TOOLKIT.md),
        // not runtime responsive layout.
        private void OnGeometryChanged(GeometryChangedEvent evt)
        {
            float h = evt.newRect.height;
            if (h < 1f || Mathf.Abs(h - lastSizedHeight) < 0.5f)
            {
                return;
            }
            lastSizedHeight = h;

            float qtyPx = h * QtyFontRatio;
            qtyLabel.style.fontSize = qtyPx;
            qtyLabel.strokeOffset = Mathf.Clamp(qtyPx * 0.1f, 1.5f, 3f);
            enhLabel.style.fontSize = h * EnhFontRatio;
        }

        /// <summary>
        /// Render one entry. <paramref name="icon"/> may be null (shows an empty
        /// bordered box). <paramref name="quantity"/> is shown bottom-right whenever
        /// <paramref name="showQuantity"/> is true and the value is &gt;= 1 (the count is
        /// shown even for a single item). <paramref name="enhanceLevel"/> &gt; 0 shows a
        /// green "+N" badge bottom-left.
        ///
        /// <paramref name="showZero"/> lowers that threshold to &gt;= 0 so a genuine 0 renders
        /// as "0" instead of no badge — for slots where 0 is a meaningful state the player must
        /// see (the 교역소 buy row when the port's stock is bought out). Default off: inventory /
        /// reward / production icons never want a "0" badge (a 0-count entry simply isn't listed).
        /// </summary>
        public void Bind(
            Texture2D icon, EItemGrade grade, long quantity, int enhanceLevel, bool showQuantity,
            bool compact = false, bool showZero = false)
        {
            img.style.backgroundImage = icon != null
                ? new StyleBackground(icon)
                : new StyleBackground(StyleKeyword.None);

            string nextGradeClass = GradeClassPrefix + GradeSuffix(grade);
            if (currentGradeClass != nextGradeClass)
            {
                if (currentGradeClass != null)
                {
                    RemoveFromClassList(currentGradeClass);
                }
                AddToClassList(nextGradeClass);
                currentGradeClass = nextGradeClass;
            }

            // Remember the resolved visuals so a later tooltip renders this exact state.
            lastIcon = icon;
            lastGrade = grade;
            lastQuantity = quantity;
            lastEnhance = enhanceLevel;

            bool showQty = showQuantity && quantity >= (showZero ? 0 : 1);
            qtyLabel.style.display = showQty ? DisplayStyle.Flex : DisplayStyle.None;
            if (showQty)
            {
                // `compact` now controls only the NUMBER FORMAT (abbreviated "1.2K" vs full
                // "1,234") — the icon/bar/count SIZE auto-fits the slot, no compact sizing.
                qtyLabel.text = compact
                    ? NumberFormatter.FormatCompact(quantity, 0)
                    : NumberFormatter.FormatThousands(quantity);
            }

            bool showEnh = enhanceLevel > 0;
            enhLabel.style.display = showEnh ? DisplayStyle.Flex : DisplayStyle.None;
            if (showEnh)
            {
                enhLabel.text = "+" + enhanceLevel;
            }
        }

        /// <summary>
        /// Make this icon show a click-anchored tooltip (name / type / description + the
        /// icon) when pressed, via the shared <see cref="ItemTooltip"/>. Safe to call
        /// repeatedly (e.g. on re-bind) — it just refreshes the text. The icon's children
        /// stay non-pickable so the click targets the root and the tooltip anchors at the
        /// exact press point; press handling does not capture the pointer, so a parent
        /// ScrollView's drag-to-scroll keeps working.
        /// </summary>
        public void EnableTooltip(string name, string typeText, string description)
        {
            EnableTooltip(name, typeText, description, null, null);
        }

        /// <summary>
        /// Tooltip overload that ALSO renders an action button (label + callback) in the card —
        /// e.g. the storage popup's 선적/하역. A null/empty <paramref name="actionLabel"/> shows no
        /// button (identical to the no-action overload). Safe to call repeatedly (re-bind) — it
        /// just refreshes the text + action.
        /// </summary>
        public void EnableTooltip(
            string name, string typeText, string description, string actionLabel, Action onAction)
        {
            tooltipName = name;
            tooltipType = typeText;
            tooltipDescription = description;
            tooltipActionLabel = actionLabel;
            tooltipOnAction = onAction;
            tooltipEnabled = true;
            pickingMode = PickingMode.Position;
            if (!tooltipCallbacksRegistered)
            {
                RegisterCallback<ClickEvent>(OnTooltipClick);
                // If the icon leaves the panel (list rebuild / popup teardown) while its
                // tooltip is open, dismiss it so no orphaned card lingers.
                RegisterCallback<DetachFromPanelEvent>(OnTooltipDetach);
                tooltipCallbacksRegistered = true;
            }
        }

        // Toggle the "currently-open tooltip" highlight on this icon. Driven by ItemTooltip
        // so only the icon whose tooltip is showing is highlighted.
        internal void SetSelected(bool selected)
        {
            EnableInClassList(SelectedClass, selected);
        }

        /// <summary>
        /// Display-only: recolor the count badge red to flag that the player cannot afford this
        /// required amount (warehouse stock + docked 선창 hold combined). Opt-in — callers that
        /// don't set it keep the default badge color. Used by the production-popup recipe
        /// materials; the USS rule lives in common.uss (the count fill under this modifier).
        /// </summary>
        public void SetCountInsufficient(bool insufficient)
        {
            EnableInClassList(CountInsufficientClass, insufficient);
        }

        private void OnTooltipClick(ClickEvent evt)
        {
            if (!tooltipEnabled)
            {
                return;
            }
            ItemTooltip.Show(
                this, lastIcon, lastGrade, lastQuantity, lastEnhance,
                tooltipName, tooltipType, tooltipDescription, evt.position,
                tooltipActionLabel, tooltipOnAction);
            evt.StopPropagation();
        }

        private void OnTooltipDetach(DetachFromPanelEvent evt)
        {
            ItemTooltip.NotifyOwnerDetached(this);
        }

        // Maps an EItemGrade to its USS modifier suffix. Out-of-range / Max values fall
        // back to "common" so an unexpected grade still renders a neutral bar.
        private static string GradeSuffix(EItemGrade grade)
        {
            switch (grade)
            {
                case EItemGrade.Common: return "common";
                case EItemGrade.Uncommon: return "uncommon";
                case EItemGrade.Rare: return "rare";
                case EItemGrade.Epic: return "epic";
                case EItemGrade.Legendary: return "legendary";
                case EItemGrade.Mythic: return "mythic";
                default: return "common";
            }
        }
    }
}
