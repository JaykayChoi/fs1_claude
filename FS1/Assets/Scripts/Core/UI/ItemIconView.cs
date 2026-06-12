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
    /// Consumers size the root: the storage grid gives each cell a large square and
    /// adds the <c>item-icon--tile</c> class (dark fill + visible rarity dot); the
    /// quest-reward chips reuse it at 22px with no tile class, so only the border and
    /// image show.
    /// </summary>
    public sealed class ItemIconView : VisualElement
    {
        private const string RootClass = "item-icon";
        private const string ImgClass = "item-icon__img";
        private const string QtyClass = "item-icon__qty";
        private const string EnhClass = "item-icon__enh";
        private const string GradeClassPrefix = "item-icon--grade-";

        private const string SelectedClass = "item-icon--selected";

        private readonly VisualElement img;
        private readonly Label qtyLabel;
        private readonly Label enhLabel;

        // The grade modifier currently applied to the root, so Bind can remove exactly
        // the previous one before adding the new (a VisualElement may otherwise
        // accumulate stale modifier classes across re-binds when cells are reused).
        private string currentGradeClass;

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
        private bool tooltipCallbacksRegistered;

        public ItemIconView()
        {
            AddToClassList(RootClass);
            // The icon box is purely presentational; let clicks fall through to the
            // host cell/button (the storage cell wires the tooltip click, the quest
            // chip is non-interactive).
            pickingMode = PickingMode.Ignore;

            img = new VisualElement { pickingMode = PickingMode.Ignore };
            img.AddToClassList(ImgClass);
            Add(img);

            qtyLabel = new Label { pickingMode = PickingMode.Ignore };
            qtyLabel.AddToClassList(QtyClass);
            Add(qtyLabel);

            enhLabel = new Label { pickingMode = PickingMode.Ignore };
            enhLabel.AddToClassList(EnhClass);
            Add(enhLabel);
        }

        /// <summary>
        /// Render one entry. <paramref name="icon"/> may be null (shows an empty
        /// bordered box). <paramref name="quantity"/> is shown bottom-right whenever
        /// <paramref name="showQuantity"/> is true and the value is &gt;= 1 (the count is
        /// shown even for a single item). <paramref name="enhanceLevel"/> &gt; 0 shows a
        /// green "+N" badge bottom-left.
        /// </summary>
        public void Bind(
            Texture2D icon, EItemGrade grade, long quantity, int enhanceLevel, bool showQuantity,
            bool compact = false)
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

            bool showQty = showQuantity && quantity >= 1;
            qtyLabel.style.display = showQty ? DisplayStyle.Flex : DisplayStyle.None;
            if (showQty)
            {
                // Compact (1,234 → "1K") for tight spots like the quest reward icon;
                // full thousands-separated count elsewhere (storage cells).
                qtyLabel.text = compact
                    ? NumberFormatter.FormatCompact(quantity, 0)
                    : quantity.ToString("N0");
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
            tooltipName = name;
            tooltipType = typeText;
            tooltipDescription = description;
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

        private void OnTooltipClick(ClickEvent evt)
        {
            if (!tooltipEnabled)
            {
                return;
            }
            ItemTooltip.Show(
                this, lastIcon, lastGrade, lastQuantity, lastEnhance,
                tooltipName, tooltipType, tooltipDescription, evt.position);
            evt.StopPropagation();
        }

        private void OnTooltipDetach(DetachFromPanelEvent evt)
        {
            ItemTooltip.NotifyOwnerDetached(this);
        }

        // Maps an EItemGrade to its USS modifier suffix. Out-of-range / Max values fall
        // back to "common" so an unexpected grade still renders a neutral border.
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
                case EItemGrade.Relic: return "relic";
                case EItemGrade.Ancient: return "ancient";
                case EItemGrade.Ultimate: return "ultimate";
                case EItemGrade.Eternal: return "eternal";
                case EItemGrade.Divine: return "divine";
                default: return "common";
            }
        }
    }
}
