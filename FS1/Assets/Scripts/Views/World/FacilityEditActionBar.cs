using System;
using System.Linq;
using FS1.Core.UI;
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
    /// UIDocument with <see cref="UIToolkitHitTest"/> so a tap on a button reports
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

        // True while the bar is shown (display:flex). Gates the outside-press dismiss so the
        // panel-wide capture handler only acts during an active edit.
        private bool isShown;

        // Panel-wide capture (TrickleDown) pointer-down hook used to implement
        // "press outside the bar = press the back/close button". Installed lazily on the first
        // Show (the runtime panel exists only after the UIDocument has laid out) and kept for
        // the component's lifetime — NEVER toggled per Show/Hide, because Hide runs synchronously
        // inside the very dismiss this hook triggers and unregistering a callback mid-dispatch is
        // unsafe. The visibility gate (isShown) does the per-edit gating instead. panelRoot is the
        // shared runtime panel root (all HUD UIDocuments share one PanelSettings), so the hook
        // sees presses across every document.
        private bool panelHookInstalled;
        private VisualElement panelRoot;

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
                UIToolkitHitTest.RegisterUIDocument(document);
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
                UIToolkitHitTest.UnregisterUIDocument(document);
            }
            RemovePanelHook();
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
                isShown = true;
                TryInstallPanelHook();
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
            isShown = false;
        }

        // Install the panel-wide capture pointer-down hook so that, while the bar is shown,
        // pressing ANY other on-screen UI first acts as the back/close press (see
        // OnPanelPointerDownCapture). Lazy + idempotent: the runtime panel is available only
        // after the UIDocument has laid out, so this is retried on each Show until it sticks,
        // then kept for the component's lifetime.
        private void TryInstallPanelHook()
        {
            if (panelHookInstalled || root?.panel == null)
            {
                return;
            }
            panelRoot = root.panel.visualTree;
            panelRoot.RegisterCallback<PointerDownEvent>(
                OnPanelPointerDownCapture, TrickleDown.TrickleDown);
            panelHookInstalled = true;
        }

        private void RemovePanelHook()
        {
            if (!panelHookInstalled || panelRoot == null)
            {
                return;
            }
            panelRoot.UnregisterCallback<PointerDownEvent>(
                OnPanelPointerDownCapture, TrickleDown.TrickleDown);
            panelRoot = null;
            panelHookInstalled = false;
        }

        // While the bar is shown, a press anywhere OTHER than the bar itself acts as the
        // back/close press — exactly the user-facing rule "press a non-edit button and the edit
        // closes first, then that button acts". Capture (TrickleDown) phase guarantees this runs
        // BEFORE the pressed button's own handler; we only invoke close here, never consume the
        // event, so the same press still reaches its button (close → then the pressed button).
        //
        // We treat it as a dismiss ONLY when the press lands on a real UI element (one carrying a
        // game-defined, non-"unity-" class), reusing UIToolkitHitTest's over-UI test: a press on
        // empty world or a picking-ignore overlay carries no such class and must NOT close edit
        // (the player may be starting a facility drag). A press inside the bar's own subtree is one
        // of its buttons and is left to that button.
        private void OnPanelPointerDownCapture(PointerDownEvent evt)
        {
            if (!isShown || OnBackClicked == null)
            {
                return;
            }
            if (!(evt.target is VisualElement target))
            {
                return;
            }

            bool overGameUi = false;
            for (VisualElement cursor = target; cursor != null; cursor = cursor.parent)
            {
                if (cursor == root)
                {
                    // Press is on the edit bar itself (one of its buttons) — not a dismiss.
                    return;
                }
                // A press on the guided-tutorial mask must NOT dismiss edit. The mask is a
                // BLOCKING overlay (its strips/patches swallow input), not a real button — but
                // they carry a game class ("tutorial-guide…") and would otherwise be read as an
                // "outside press", exiting edit on every masked tap. During the guided EditConfirm
                // stage the mask covers the whole screen except the OK + rotation holes, so treating
                // it as a dismiss made edit oscillate and let the mask act as the 닫기 button. The
                // real OK/rotation buttons sit in the mask holes and are handled by the `cursor ==
                // root` branch above, so they still work; everything else is intentionally inert.
                if (cursor.name == "tutorial-guide"
                    || cursor.GetClasses().Any(c => c.StartsWith("tutorial-guide")))
                {
                    return;
                }
                if (!overGameUi && cursor.GetClasses().Any(c => !c.StartsWith("unity-")))
                {
                    overGameUi = true;
                }
            }

            if (overGameUi)
            {
                OnBackClicked.Invoke();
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
