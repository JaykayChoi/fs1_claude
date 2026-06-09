using System;
using FS1.Game.World.Homestead;
using UnityEngine;
using UnityEngine.UIElements;

namespace FS1.Views.World
{
    /// <summary>
    /// Screen-space fixed action bar shown while editing a facility (move / rotate / store /
    /// confirm / cancel). Replaces the world-space radial <c>FacilityEditCircularUI</c>.
    ///
    /// Why screen-space: the radial UI was anchored to the facility's world position, so a
    /// facility near a territory edge pushed its buttons (incl. OK) off-screen, and the ring
    /// grew/shrank with camera zoom. A fixed bottom-center bar never clips and stays a constant
    /// size — the Hay Day / Clash of Clans building-edit pattern (building drags in the world;
    /// action buttons stay put on screen).
    ///
    /// Input: clicks are delivered by UI Toolkit's own panel (no UGUI EventSystem needed —
    /// MainView's buttons prove the panel path works in this scene). The bar registers its
    /// UIDocument with <see cref="FacilityClickHandler"/> so a tap on a button reports
    /// "over UI" and suppresses world facility drag / click-through; the world drag region
    /// (edit circle) still follows the facility, owned by FacilityEditController.
    ///
    /// No DI: unlike the old radial UI this needs no injected state, so it is a plain
    /// MonoBehaviour referenced by FacilityEditController via SerializeField (not registered
    /// in HomesteadLifetimeScope).
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class FacilityEditActionBar : MonoBehaviour
    {
        [SerializeField]
        private Sprite backIcon;

        [SerializeField]
        private Sprite rotationIcon;

        [SerializeField]
        private Sprite keepIcon;

        [SerializeField]
        private Sprite keepInactiveIcon;

        [SerializeField]
        private Sprite okIcon;

        // Sell is a disabled placeholder (no action wired yet) — shown greyed, never clickable.
        [SerializeField]
        private Sprite sellIcon;

        public Action OnOkClicked;
        public Action OnKeepClicked;
        public Action OnBackClicked;
        public Action OnRotationClicked;

        private UIDocument document;
        private VisualElement root;
        private Button backButton;
        private Button rotationButton;
        private Button keepButton;
        private Button okButton;
        private Button sellButton;

        // Mirrors FacilityEditCircularUI: Keep is greyed + ignored for non-keepable facilities.
        private bool keepInteractable = true;
        private bool built;

        private void Awake()
        {
            document = GetComponent<UIDocument>();
        }

        private void OnEnable()
        {
            // Register so IsPointerOverUIToolkit treats taps on this bar as "over UI".
            // Registration is independent of root readiness, so it is safe here even though
            // the visual tree (Build) is wired in Start (after UIDocument has built its root).
            if (document != null)
            {
                FacilityClickHandler.RegisterUIDocument(document);
            }
        }

        private void Start()
        {
            Build();
            Hide();
        }

        private void OnDisable()
        {
            if (document != null)
            {
                FacilityClickHandler.UnregisterUIDocument(document);
            }
        }

        private void OnDestroy()
        {
            OnOkClicked = null;
            OnKeepClicked = null;
            OnBackClicked = null;
            OnRotationClicked = null;
        }

        public void Show()
        {
            Build();
            if (root != null)
            {
                root.style.display = DisplayStyle.Flex;
            }
        }

        public void Hide()
        {
            // display:none removes the bar from layout, so panel.Pick misses it and the bar
            // stops reporting "over UI" while hidden — no need to unregister the document.
            if (root != null)
            {
                root.style.display = DisplayStyle.None;
            }
        }

        // Enable/disable the Keep button for the currently-edited facility. Disabled = greyed
        // (USS :disabled) + swapped to the inactive icon + ignored by the click handler.
        public void SetKeepInteractable(bool value)
        {
            keepInteractable = value;
            if (keepButton != null)
            {
                keepButton.SetEnabled(value);
                SetIcon(keepButton, value ? keepIcon : keepInactiveIcon);
            }
        }

        // Builds the visual tree once. Called from Start (root guaranteed after UIDocument's
        // own OnEnable) and defensively from Show in case an edit begins before Start.
        private void Build()
        {
            if (built)
            {
                return;
            }
            if (document == null)
            {
                document = GetComponent<UIDocument>();
            }
            root = document != null ? document.rootVisualElement : null;
            if (root == null)
            {
                return;
            }

            backButton = root.Q<Button>("facility-edit-actionbar__back");
            rotationButton = root.Q<Button>("facility-edit-actionbar__rotation");
            keepButton = root.Q<Button>("facility-edit-actionbar__keep");
            okButton = root.Q<Button>("facility-edit-actionbar__ok");
            sellButton = root.Q<Button>("facility-edit-actionbar__sell");

            SetIcon(backButton, backIcon);
            SetIcon(rotationButton, rotationIcon);
            SetIcon(keepButton, keepInteractable ? keepIcon : keepInactiveIcon);
            SetIcon(okButton, okIcon);

            // Sell is a permanent placeholder for now: show the icon but keep it disabled
            // (greyed via USS :disabled) and wire no click action.
            SetIcon(sellButton, sellIcon);
            sellButton?.SetEnabled(false);

            backButton?.RegisterCallback<ClickEvent>(_ => OnBackClicked?.Invoke());
            rotationButton?.RegisterCallback<ClickEvent>(_ => OnRotationClicked?.Invoke());
            keepButton?.RegisterCallback<ClickEvent>(_ =>
            {
                if (keepInteractable)
                {
                    OnKeepClicked?.Invoke();
                }
            });
            okButton?.RegisterCallback<ClickEvent>(_ => OnOkClicked?.Invoke());

            built = true;
        }

        private static void SetIcon(Button button, Sprite sprite)
        {
            if (button == null || sprite == null)
            {
                return;
            }
            button.style.backgroundImage = new StyleBackground(sprite);
        }
    }
}
