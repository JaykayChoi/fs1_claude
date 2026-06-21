using System;
using FS1.Cms;
using UnityEngine;
using UnityEngine.UIElements;

namespace FS1.Core.UI
{
    /// <summary>
    /// Shared, click-anchored item tooltip used by <see cref="ItemIconView"/>. A single
    /// card is visible at a time (app-wide), built lazily into the clicked icon's panel
    /// root so it overlays whatever popup the icon lives in. The card's nearest corner is
    /// pinned at the press point and the card extends toward screen center; a diamond arrow
    /// at that corner points back at the item. This is the storage popup's old tooltip
    /// behavior, generalized so any item icon gets it.
    ///
    /// Static like <c>ToastMsg</c> — it is transient global UI chrome (only one tooltip
    /// shows at once), not gameplay state. Callers never construct it; they call
    /// <see cref="ItemIconView.EnableTooltip"/> and presses drive <see cref="Show"/>.
    /// Dismissal is automatic: a press outside the card, or the owning icon detaching from
    /// its panel; popups also call <see cref="Hide"/> on close to cover keyboard dismissal.
    /// </summary>
    public static class ItemTooltip
    {
        // Card width must match .item-tooltip in common.uss; the arrow is the rotated
        // square (.item-tooltip__arrow). Gap nudges the card off the exact press point so
        // the arrow has room.
        private const float CardWidth = 640f;
        private const float Gap = 12f;
        private const float ArrowSize = 32f;
        // Height assumed for the first Position() pass before the card's real (content-driven)
        // height resolves; OnGeometryChanged re-anchors with the true height immediately after.
        private const float EstimatedCardHeight = 400f;

        private static VisualElement card;
        private static ItemIconView iconView;
        private static Label nameLabel;
        private static Label typeLabel;
        private static Label descLabel;
        private static VisualElement arrow;
        // Optional action button (e.g. the storage popup's 선적 / 하역). Shown only when a caller
        // passes an actionLabel + callback to Show; hidden for plain tooltips. pendingAction holds
        // the current callback, swapped on every Show and cleared on Hide so no stale action fires.
        private static Button actionButton;
        private static Action pendingAction;

        // The panel root the card is currently parented to (and where the outside-press
        // dismiss handler is registered). The card migrates between roots as icons in
        // different popups are clicked.
        private static VisualElement registeredRoot;
        // The icon whose tooltip is currently shown — highlighted while open.
        private static ItemIconView activeOwner;

        // The press point (panel/world coords) the card is anchored to, kept so the card
        // can re-anchor once its real height resolves.
        private static Vector2 lastClickWorld;
        private static float lastHeight = -1f;

        public static void Show(
            ItemIconView owner, Texture2D icon, EItemGrade grade, long quantity, int enhance,
            string name, string typeText, string description, Vector2 clickWorldPos,
            string actionLabel = null, Action onAction = null)
        {
            // Attach to the owning icon's UIDocument root (the element whose parent is the
            // panel's visualTree), NOT panel.visualTree itself: the UXML <Style> sheets
            // (common.uss with the .item-tooltip rules) live on the document root and
            // cascade to its descendants. A card parented above that root would render
            // unstyled — zero-size and invisible.
            VisualElement documentRoot = ResolveDocumentRoot(owner);
            if (documentRoot == null)
            {
                return;
            }

            EnsureCard();
            AttachTo(documentRoot);
            SetOwner(owner);

            iconView.Bind(icon, grade, quantity, enhance, showQuantity: false);
            nameLabel.text = name ?? string.Empty;

            bool hasAction = !string.IsNullOrEmpty(actionLabel) && onAction != null;
            pendingAction = hasAction ? onAction : null;
            actionButton.style.display = hasAction ? DisplayStyle.Flex : DisplayStyle.None;
            if (hasAction)
            {
                actionButton.text = actionLabel;
            }

            bool hasType = !string.IsNullOrEmpty(typeText);
            typeLabel.style.display = hasType ? DisplayStyle.Flex : DisplayStyle.None;
            if (hasType)
            {
                typeLabel.text = typeText;
            }

            bool hasDesc = !string.IsNullOrEmpty(description);
            descLabel.style.display = hasDesc ? DisplayStyle.Flex : DisplayStyle.None;
            if (hasDesc)
            {
                descLabel.text = description;
            }

            lastClickWorld = clickWorldPos;
            lastHeight = -1f;                 // force a re-anchor once height resolves
            card.RemoveFromClassList("hidden");
            Position(clickWorldPos);
        }

        public static void Hide()
        {
            if (card != null && !card.ClassListContains("hidden"))
            {
                card.AddToClassList("hidden");
            }
            pendingAction = null;
            SetOwner(null);
        }

        // The optional action button (storage 선적/하역) was pressed: dismiss the tooltip first,
        // then run the action (which typically opens another popup). Snapshot the callback before
        // Hide clears pendingAction so the dismiss order can't drop it.
        private static void OnActionClicked()
        {
            Action action = pendingAction;
            Hide();
            action?.Invoke();
        }

        // Called by an icon when it detaches from its panel; if it owned the open tooltip,
        // dismiss it so no orphaned card is left behind.
        //
        // The detach may be a list rebuild (root still alive) or a panel teardown (root being
        // destroyed). We can't distinguish them cheaply, so always fully detach the card and
        // the outside-press handler from the current root: this keeps the static state from
        // pinning a dead VisualElement when a NON-DontDestroyOnLoad consumer adopts
        // EnableTooltip, and the next Show() simply re-attaches to a live root via AttachTo.
        public static void NotifyOwnerDetached(ItemIconView owner)
        {
            if (owner != activeOwner)
            {
                return;
            }
            Hide();
            card?.RemoveFromHierarchy();
            if (registeredRoot != null)
            {
                registeredRoot.UnregisterCallback<PointerDownEvent>(
                    OnRootPointerDown, TrickleDown.TrickleDown);
                registeredRoot = null;
            }
        }

        private static void EnsureCard()
        {
            if (card != null)
            {
                return;
            }

            card = new VisualElement { name = "item-tooltip" };
            card.AddToClassList("item-tooltip");
            card.AddToClassList("hidden");

            var header = new VisualElement();
            header.AddToClassList("item-tooltip__header");

            var iconSlot = new VisualElement();
            iconSlot.AddToClassList("item-tooltip__icon");
            iconView = new ItemIconView();
            iconView.AddToClassList("item-icon--tile");
            iconSlot.Add(iconView);
            header.Add(iconSlot);

            var headtext = new VisualElement();
            headtext.AddToClassList("item-tooltip__headtext");
            nameLabel = new Label();
            nameLabel.AddToClassList("item-tooltip__name");
            typeLabel = new Label();
            typeLabel.AddToClassList("item-tooltip__type");
            headtext.Add(nameLabel);
            headtext.Add(typeLabel);
            header.Add(headtext);

            card.Add(header);

            descLabel = new Label();
            descLabel.AddToClassList("item-tooltip__desc");
            card.Add(descLabel);

            // Optional action button (storage 선적/하역). Hidden unless a Show passes a label.
            actionButton = new Button(OnActionClicked);
            actionButton.AddToClassList("item-tooltip__action");
            actionButton.style.display = DisplayStyle.None;
            card.Add(actionButton);

            arrow = new VisualElement();
            arrow.AddToClassList("item-tooltip__arrow");
            card.Add(arrow);

            // Re-anchor once the card's real (content-driven) height is known.
            card.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
        }

        // The UIDocument root for an element = the highest ancestor still inside the panel
        // (its parent is the panel's visualTree). That element carries the UXML stylesheets
        // that must cascade to the tooltip card, and is full-screen so it works as the
        // positioning frame.
        private static VisualElement ResolveDocumentRoot(VisualElement element)
        {
            if (element?.panel == null)
            {
                return null;
            }
            VisualElement tree = element.panel.visualTree;
            VisualElement node = element;
            while (node.parent != null && node.parent != tree)
            {
                node = node.parent;
            }
            return node;
        }

        // Parent the card to the clicked icon's document root (so it overlays that popup and
        // inherits its stylesheets) and move the outside-press dismiss handler to that root.
        private static void AttachTo(VisualElement documentRoot)
        {
            if (card.parent == documentRoot)
            {
                return;
            }
            card.RemoveFromHierarchy();
            documentRoot.Add(card);

            if (registeredRoot != null)
            {
                registeredRoot.UnregisterCallback<PointerDownEvent>(
                    OnRootPointerDown, TrickleDown.TrickleDown);
            }
            documentRoot.RegisterCallback<PointerDownEvent>(
                OnRootPointerDown, TrickleDown.TrickleDown);
            registeredRoot = documentRoot;
        }

        private static void SetOwner(ItemIconView owner)
        {
            if (activeOwner == owner)
            {
                return;
            }
            activeOwner?.SetSelected(false);
            activeOwner = owner;
            activeOwner?.SetSelected(true);
        }

        // A press anywhere that is not inside the card dismisses it. Registered in the
        // capture (trickle-down) phase so it runs before a ScrollView drag manipulator can
        // swallow the press; the containment check keeps presses on the card itself from
        // closing it. PointerDown fires before a click, so tapping another icon closes the
        // current tooltip first, then that icon's click opens the new one.
        private static void OnRootPointerDown(PointerDownEvent evt)
        {
            if (card == null || card.ClassListContains("hidden"))
            {
                return;
            }
            VisualElement target = evt.target as VisualElement;
            if (target != null && (target == card || card.Contains(target)))
            {
                return;
            }
            Hide();
        }

        private static void OnGeometryChanged(GeometryChangedEvent evt)
        {
            if (card == null || card.ClassListContains("hidden"))
            {
                return;
            }
            float h = card.resolvedStyle.height;
            if (Mathf.Abs(h - lastHeight) < 0.5f)
            {
                return;
            }
            lastHeight = h;
            Position(lastClickWorld);
        }

        // Anchor the card's corner nearest the press at the press point and extend it
        // toward screen center so it stays on-screen; place the arrow at that corner.
        // Coordinates are local to the card's parent (the panel root).
        private static void Position(Vector2 clickWorldPos)
        {
            VisualElement parent = card.parent;
            if (parent == null)
            {
                return;
            }

            Vector2 p = parent.WorldToLocal(clickWorldPos);
            float parentWidth = parent.layout.width;
            float parentHeight = parent.layout.height;
            float cardHeight = card.resolvedStyle.height > 1f
                ? card.resolvedStyle.height
                : EstimatedCardHeight;

            bool clickLeftHalf = p.x < parentWidth * 0.5f;
            bool clickTopHalf = p.y < parentHeight * 0.5f;

            float left = clickLeftHalf ? p.x : p.x - CardWidth;
            float top = clickTopHalf ? p.y + Gap : p.y - cardHeight - Gap;

            left = Mathf.Clamp(left, 8f, Mathf.Max(8f, parentWidth - CardWidth - 8f));
            top = Mathf.Clamp(top, 8f, Mathf.Max(8f, parentHeight - cardHeight - 8f));

            card.style.left = left;
            card.style.top = top;

            PositionArrow(p, left, clickTopHalf, cardHeight);
        }

        private static void PositionArrow(Vector2 clickLocal, float cardLeft, bool clickTopHalf, float cardHeight)
        {
            if (arrow == null)
            {
                return;
            }
            arrow.style.display = DisplayStyle.Flex;
            float ax = Mathf.Clamp(
                clickLocal.x - cardLeft - ArrowSize * 0.5f,
                -ArrowSize * 0.5f,
                CardWidth - ArrowSize * 0.5f);
            arrow.style.left = ax;
            arrow.style.top = clickTopHalf
                ? -(ArrowSize * 0.5f)                 // top edge → tip points up at the item
                : cardHeight - ArrowSize * 0.5f;      // bottom edge → tip points down
        }
    }
}
