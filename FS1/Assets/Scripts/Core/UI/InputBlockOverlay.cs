using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Assets;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Core.UI
{
    /// <summary>
    /// The translucent, request-driven input-blocking overlay — a SIBLING of
    /// <see cref="LoadingOverlay"/>, deliberately NOT a reuse: LoadingOverlay is
    /// fully opaque (--panel-bg) and scene-transition-bound, so it would fight a
    /// concurrent transition. This one dims (~36% via --scrim-bg) and is driven by
    /// <see cref="ServerRequestBlockService"/> around server round-trips.
    ///
    /// Mounted like LoadingOverlay/ToastMsg: a persistent DontDestroyOnLoad
    /// UIDocument prefab owned by ProjectLifetimeScope, eager-resolved hidden at
    /// boot. Its UIDocument sortingOrder is 190 — above HUD/popups/dialogue(170)/
    /// tutorial(165) but BELOW ToastMsg (200), so the orphan-timeout toast still
    /// renders above the dim.
    ///
    /// Timing is on the UNSCALED wall-clock throughout (spinner rotation +
    /// show-delay + fade), so a timeScale==0 state (pause / cutscene / MQ1
    /// cinematic) never freezes the compass or stalls the fade — the exact
    /// scenario the service's unscaled watchdog also covers. A verbatim clone of
    /// LoadingOverlay's Time.deltaTime would freeze at pause and read as a hang.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class InputBlockOverlay : MonoBehaviour, IInputBlockOverlay
    {
        // Reused verbatim from LoginView / LoadingOverlay — no new art.
        private const string CompassAddress = "loading-compass";
        private const float CompassDegreesPerSecond = 120f;

        // The dim + spinner appear only after the request has been pending this
        // long, so a fast (especially localbackend, sub-frame) response never
        // flashes the dim — but the input-eating cover is up from frame 0
        // regardless, so a same-frame double-tap is still absorbed.
        private const float ShowDelaySec = 0.3f;

        // The dim fades in/out over this duration. On unblock only the VISUAL
        // fades — the input-eating cover drops instantly (see SetBlocking).
        private const float FadeSec = 0.3f;

        // Stage-2 force-release button label. Not yet a CMS key (user-managed);
        // CmsLocalization.Get returns the fallback until it is added
        // (LOCALIZATION.md §B2 code-driven message convention).
        private const string CancelLabelTable = "ConstraintMessage";
        private const string CancelLabelKey = "Loc_ServerBlockCancel";
        private const string CancelLabelFallback = "취소";

        // The lifecycle of the visual. The picking cover (input eating) is bound
        // to (phase != Hidden && eating), tracked separately so it can drop the
        // instant SetBlocking(false) is called while the dim is still fading.
        private enum Phase
        {
            Hidden,
            ShowDelay,
            Visible,
            FadingOut,
        }

        private IAssetLoader assetLoader;

        private VisualElement root;
        private VisualElement compass;
        private Button releaseButton;

        private Phase phase = Phase.Hidden;
        private float phaseStartUnscaled;
        private float dimAlpha;
        private float compassAngle;

        public event Action ForceReleaseRequested;

        [Inject]
        public void Construct(IAssetLoader assetLoader)
        {
            this.assetLoader = assetLoader;
        }

        private async UniTaskVoid Start()
        {
            root = GetComponent<UIDocument>().rootVisualElement;
            compass = root.Q<VisualElement>("input-block-overlay__compass");
            releaseButton = root.Q<Button>("input-block-overlay__release");

            // Start fully hidden. opacity 0 (the dim) and display:None — the cover
            // only goes up on SetBlocking. Done in C# so the prefab needs no USS
            // edit to start hidden (mirrors LoadingOverlay).
            root.style.display = DisplayStyle.None;
            root.style.opacity = 0f;

            if (releaseButton != null)
            {
                releaseButton.text =
                    CmsLocalization.Get(CancelLabelTable, CancelLabelKey, CancelLabelFallback);
                // Hidden until Stage-2 arms.
                releaseButton.style.display = DisplayStyle.None;
                // Read the tap DIRECTLY here — the block raises SetShortcutBlocker,
                // which makes the HudInputDriver ESC/back chain inert, so routing
                // this through that chain would be dead. The button click is a UI
                // pointer event on the 190 overlay, always live.
                releaseButton.clicked += OnReleaseClicked;
            }

            // Load the spinner texture lazily, cancel-safe on destroy.
            CancellationToken ct = this.GetCancellationTokenOnDestroy();
            try
            {
                if (assetLoader != null && compass != null)
                {
                    var texture =
                        await assetLoader.LoadCachedAsync<Texture2D>(CompassAddress, ct);
                    if (texture != null)
                    {
                        compass.style.backgroundImage = new StyleBackground(texture);
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        private void OnDestroy()
        {
            if (releaseButton != null)
            {
                releaseButton.clicked -= OnReleaseClicked;
            }
        }

        private void Update()
        {
            if (phase == Phase.Hidden || root == null)
            {
                return;
            }

            float now = Time.unscaledTime;

            switch (phase)
            {
                case Phase.ShowDelay:
                    // Cover is up and eating input but the dim stays invisible
                    // until the delay elapses, hiding fast responses visually.
                    if (now - phaseStartUnscaled >= ShowDelaySec)
                    {
                        phase = Phase.Visible;
                    }

                    break;
                case Phase.Visible:
                    // Fade the dim + spinner in.
                    dimAlpha = Mathf.Min(1f, dimAlpha + Time.unscaledDeltaTime / FadeSec);
                    root.style.opacity = dimAlpha;
                    break;
                case Phase.FadingOut:
                    // Visual fade-out only; the cover already stopped eating input
                    // the instant SetBlocking(false) ran.
                    dimAlpha = Mathf.Max(0f, dimAlpha - Time.unscaledDeltaTime / FadeSec);
                    root.style.opacity = dimAlpha;
                    if (dimAlpha <= 0f)
                    {
                        phase = Phase.Hidden;
                        root.style.display = DisplayStyle.None;
                        return;
                    }

                    break;
            }

            // Rotate the compass while anything is on screen. Unscaled so it keeps
            // spinning at timeScale==0 (NOT LoadingOverlay's Time.deltaTime).
            if (compass != null && (phase == Phase.Visible || phase == Phase.ShowDelay
                || dimAlpha > 0f))
            {
                compassAngle += CompassDegreesPerSecond * Time.unscaledDeltaTime;
                if (compassAngle >= 360f)
                {
                    compassAngle -= 360f;
                }

                compass.style.rotate = new StyleRotate(new Rotate(compassAngle));
            }
        }

        public void SetBlocking(bool blocking)
        {
            if (root == null)
            {
                return;
            }

            if (blocking)
            {
                // Cover up + eating input IMMEDIATELY (independent of the show-
                // delay), so a same-frame double-tap is absorbed even before the
                // dim is visible.
                root.style.display = DisplayStyle.Flex;
                root.pickingMode = PickingMode.Position;

                // Idempotent: if already coming up / visible, leave the phase.
                if (phase == Phase.Hidden || phase == Phase.FadingOut)
                {
                    // Re-blocking mid-fade keeps whatever dim is already on screen
                    // (jump straight to Visible) instead of replaying the delay.
                    phase = dimAlpha > 0f ? Phase.Visible : Phase.ShowDelay;
                    phaseStartUnscaled = Time.unscaledTime;
                }
            }
            else
            {
                // INSTANT input release: stop eating pointer/scroll this frame.
                // Only the dim lingers, fading out via Update; picking-mode Ignore
                // means the lingering visual never blocks a click.
                root.pickingMode = PickingMode.Ignore;
                if (phase != Phase.Hidden)
                {
                    phase = Phase.FadingOut;
                    phaseStartUnscaled = Time.unscaledTime;
                }

                SetForceReleaseVisible(false);
            }
        }

        public void SetForceReleaseVisible(bool visible)
        {
            if (releaseButton == null)
            {
                return;
            }

            releaseButton.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void OnReleaseClicked()
        {
            ForceReleaseRequested?.Invoke();
        }
    }
}
