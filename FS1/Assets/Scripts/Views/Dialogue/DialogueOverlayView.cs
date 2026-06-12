using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Core.Assets;
using FS1.Core.Config;
using FS1.Core.UI;
using FS1.ViewModels.Dialogue;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Views.Dialogue
{
    /// <summary>
    /// Persistent-HUD overlay for the dialogue feature, modeled on
    /// <c>PrologueOverlay</c> (DontDestroyOnLoad UIDocument, eager-resolved hidden at boot,
    /// sortingOrder 170). It implements <see cref="IDialogueView"/>; the DialogueService
    /// drives it through that port and hands it an advance <see cref="Action"/>. This class
    /// owns NO dialogue state machine and NO gameplay-input blocker — only rendering, input
    /// capture, and per-row PRESENTATION animation (typewriter reveal + portrait shake), which
    /// stays View-internal so the Service remains frame-agnostic/unit-testable.
    ///
    /// Input: the root has default Position picking (full-screen click catcher = both the
    /// modal HUD-click swallower and the click-to-advance source) plus a KeyDown handler for
    /// Space/Enter. Both funnel through <see cref="RaiseAdvance"/>, which coalesces a
    /// same-frame click+key to a single action (Time.frameCount guard), then applies the
    /// genre-standard typewriter contract: input while a line is typing COMPLETES the line
    /// instead of advancing; the next input advances.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class DialogueOverlayView : MonoBehaviour, IDialogueView
    {
        // Chevron bob amplitude (px under the 1920x1080 panel ref) and toggle period (ms).
        private const float ChevronBobPixels = 8f;
        private const long ChevronBobPeriodMs = 525;

        // Scheduler tick rates (ms) for the typewriter and shake loops. Implementation
        // details, NOT tuning: both animations compute from the elapsed wall clock, so the
        // tick only samples — speed/duration are not tied to it. The designer-facing tuning
        // (chars/sec, shake duration/amplitude/frequency) lives in DialogueConfig.asset,
        // injected as IDialogueConfig.
        private const long TypewriterTickMs = 16;
        private const long ShakeTickMs = 16;

        // Active side renders at full color; the non-speaker side is strongly darkened
        // (0.3 brightness) via -unity-background-image-tint-color so the active speaker
        // clearly stands out.
        private static readonly Color ActiveTint = new Color(1f, 1f, 1f, 1f);
        // non speaker 의 딤드(회색) 처리 강도.
        private static readonly Color DimTint = new Color(0.3f, 0.3f, 0.3f, 1f);

        private IAssetLoader assetLoader;
        private IDialogueConfig dialogueConfig;

        private VisualElement root;
        private VisualElement portraitLeft;
        private VisualElement portraitRight;
        private VisualElement nameTab;
        private Label nameLabel;
        private Label text;
        private VisualElement chevron;
        private VisualElement scrim;
        private Button skipButton;

        // Runtime scrim gradient texture (USS has no gradient); destroyed in OnDestroy.
        private Texture2D scrimTexture;

        private Action onAdvance;
        // Invoked by the skip button to close the dialogue (fires the session onClosed).
        private Action onSkip;
        private int lastAdvanceFrame = -1;

        // Currently-DISPLAYED portrait address per side. Used to (a) skip redundant reloads
        // when a row keeps the same crew on a side, and (b) abort a late async load whose
        // side has since moved to another address (or been cleared on Hide).
        private string leftAddress;
        private string rightAddress;

        // Portrait textures loaded for this overlay, keyed by ADDRESS (not by side) — so a crew
        // moving left↔right across rows is a cache hit, never a reload. Load-once-keep: each
        // address loads from disk at most once and stays resident; released only at OnDestroy
        // (app shutdown). The overlay deliberately does NOT ReleaseCached on close: the shared
        // IAssetLoader cached handle is app-wide and presence-based (not refcounted), so a
        // per-close release would unload the texture for any future shared consumer AND defeat
        // the cache on every reopen (the dialogue art is ~2 small portraits, kept resident cheaply).
        private readonly Dictionary<string, Texture2D> sessionTextures =
            new Dictionary<string, Texture2D>();

        private bool chevronUp;
        private IVisualElementScheduledItem chevronBob;

        // Typewriter state (View-internal; the Service never knows about it). Both scheduled
        // items below are create-once + Pause()/Resume(): they restart every ROW, so recreating
        // them per row would accumulate paused items in the panel scheduler (chevronBob is
        // different — it is recreated once per dialogue SESSION).
        private string fullText = string.Empty;
        private bool isTyping;
        private int visibleChars;
        private float typewriterStartTime;
        private IVisualElementScheduledItem typewriterItem;

        // Portrait shake state for the current row: which sides move, and the wall-clock time
        // the shake BEGINS (line start + ShakeStartDelaySeconds — ticks before it hold still).
        private bool shakeAffectsLeft;
        private bool shakeAffectsRight;
        private float shakeStartTime;
        private IVisualElementScheduledItem shakeItem;

        [Inject]
        public void Construct(IAssetLoader assetLoader, IDialogueConfig dialogueConfig)
        {
            this.assetLoader = assetLoader;
            this.dialogueConfig = dialogueConfig;
        }

        private void Start()
        {
            CacheElements();
        }

        // Caches the root + child elements and builds the scrim gradient. Idempotent (no-ops once
        // root is cached). Show() also calls this, so Open() is order-independent: it works even
        // if a caller (e.g. a boot-time IInitializable quest trigger) opens the overlay before
        // this Start() has run.
        private void CacheElements()
        {
            if (root != null)
            {
                return;
            }

            root = GetComponent<UIDocument>().rootVisualElement;
            if (root == null)
            {
                // UIDocument not yet built its visual tree — leave uncached; Show() throws and
                // DialogueService rolls the modal block back rather than soft-locking.
                return;
            }

            portraitLeft = root.Q<VisualElement>("dialogue-overlay__portrait-left");
            portraitRight = root.Q<VisualElement>("dialogue-overlay__portrait-right");
            nameTab = root.Q<VisualElement>("dialogue-overlay__name-tab");
            nameLabel = root.Q<Label>("dialogue-overlay__name-label");
            text = root.Q<Label>("dialogue-overlay__text");
            chevron = root.Q<VisualElement>("dialogue-overlay__chevron");
            scrim = root.Q<VisualElement>("dialogue-overlay__scrim");

            skipButton = root.Q<Button>("dialogue-overlay__skip");
            if (skipButton != null)
            {
                // StopPropagation so the skip click does not also bubble to the root
                // click-catcher (which would advance). Invokes the per-session skip
                // delegate set in Show (DialogueService.Close → fires onClosed).
                skipButton.RegisterCallback<ClickEvent>(e =>
                {
                    e.StopPropagation();
                    onSkip?.Invoke();
                });
            }

            // Vertical scrim gradient: transparent at the top, ~0.45 black at the bottom.
            scrimTexture = UssGradient.CreateVertical(
                new Color(0f, 0f, 0f, 0f),
                new Color(0f, 0f, 0f, 0.45f));
            if (scrim != null)
            {
                scrim.style.backgroundImage = new StyleBackground(scrimTexture);
            }

            // Root must be focusable so KeyDown (Space/Enter) arrives while open.
            root.focusable = true;

            // Start hidden — eager-resolved at boot so this runs early (caching root in every
            // scene including Login), then revealed by Show().
            root.style.display = DisplayStyle.None;
        }

        private void OnDestroy()
        {
            if (scrimTexture != null)
            {
                UnityEngine.Object.Destroy(scrimTexture);
            }
            ReleaseSessionTextures();
        }

        public void Show(Action onAdvance, Action onSkip, DialogueViewModel firstRow)
        {
            // Order-independence: cache elements now if a caller opened before Start() ran. If
            // the root still isn't available, throw so DialogueService.Open rolls back the modal
            // block (rather than this no-op'ing and leaving the player soft-locked).
            CacheElements();
            if (root == null)
            {
                throw new InvalidOperationException(
                    "DialogueOverlayView.Show: UIDocument root unavailable (View not initialized).");
            }

            this.onAdvance = onAdvance;
            this.onSkip = onSkip;
            root.style.display = DisplayStyle.Flex;

            Render(firstRow);

            root.RegisterCallback<ClickEvent>(OnClick);
            root.RegisterCallback<KeyDownEvent>(OnKeyDown);
            root.Focus();

            StartChevronBob();
        }

        public void Render(DialogueViewModel vm)
        {
            if (nameLabel != null)
            {
                nameLabel.text = vm.ActiveName ?? string.Empty;
            }
            if (nameTab != null)
            {
                // No name (1-person row's non-named side) → hide the whole tab.
                nameTab.style.display = string.IsNullOrEmpty(vm.ActiveName)
                    ? DisplayStyle.None
                    : DisplayStyle.Flex;
            }
            Color leftTint = vm.IsSpeakerLeft ? ActiveTint : DimTint;
            Color rightTint = vm.IsSpeakerLeft ? DimTint : ActiveTint;
            ApplySide(portraitLeft, ref leftAddress, vm.LeftPortraitAddress, leftTint);
            ApplySide(portraitRight, ref rightAddress, vm.RightPortraitAddress, rightTint);

            // Per-row presentation effects: the typewriter owns the text label content from
            // here on (this method no longer assigns vm.Content directly); the shake — if the
            // row requests one — kicks in ShakeStartDelaySeconds later, so the text visibly
            // starts first and the shake lands as a follow-up beat.
            StartTypewriter(vm.Content);
            StartShake(vm);
        }

        public void Hide()
        {
            if (root != null)
            {
                root.style.display = DisplayStyle.None;
                root.UnregisterCallback<ClickEvent>(OnClick);
                root.UnregisterCallback<KeyDownEvent>(OnKeyDown);
            }

            StopChevronBob();
            StopTypewriter();
            StopShake();

            // Clear the advance + skip delegates so any late input cannot fire into a closed
            // overlay (complements DialogueService's own closedFired/isOpen guards).
            onAdvance = null;
            onSkip = null;

            // Reset displayed addresses so an in-flight load aborts its paint (its side-address
            // compare fails) and a reopen re-renders fresh. Portrait textures are NOT released
            // here — they stay cached (load-once-keep, see sessionTextures) so reopen / left-right
            // swaps never reload; they are freed only at OnDestroy (app shutdown).
            leftAddress = null;
            rightAddress = null;
            if (portraitLeft != null)
            {
                portraitLeft.style.backgroundImage = StyleKeyword.Null;
            }
            if (portraitRight != null)
            {
                portraitRight.style.backgroundImage = StyleKeyword.Null;
            }
        }

        // Synchronous per-side update: always retint, then reload only when the address
        // actually changed (kicking off the async load). ref currentAddr is the displayed
        // address for this side; it is read back by the async load to detect staleness.
        private void ApplySide(VisualElement element, ref string currentAddr, string newAddr, Color tint)
        {
            if (element == null)
            {
                return;
            }

            element.style.unityBackgroundImageTintColor = tint;

            if (currentAddr == newAddr)
            {
                // Same portrait already shown on this side — only the tint may have flipped.
                return;
            }

            currentAddr = newAddr;

            if (string.IsNullOrEmpty(newAddr))
            {
                // No crew on this side (0/missing) → render nothing (1-person row support).
                element.style.display = DisplayStyle.None;
                element.style.backgroundImage = StyleKeyword.Null;
                return;
            }

            element.style.display = DisplayStyle.Flex;
            LoadPortraitAsync(element, newAddr).Forget();
        }

        // Loads (or reuses) a portrait texture and paints it, unless the side has since moved
        // to a different address or the overlay closed while the load was in flight.
        private async UniTaskVoid LoadPortraitAsync(VisualElement element, string address)
        {
            try
            {
                if (!sessionTextures.TryGetValue(address, out Texture2D tex))
                {
                    tex = await assetLoader.LoadCachedAsync<Texture2D>(
                        address, this.GetCancellationTokenOnDestroy());
                    sessionTextures[address] = tex;
                }

                // Late-load guard: abort if this side advanced to another address, or Hide ran.
                if (element == portraitLeft && leftAddress != address)
                {
                    return;
                }
                if (element == portraitRight && rightAddress != address)
                {
                    return;
                }
                if (root == null || root.style.display == DisplayStyle.None)
                {
                    return;
                }

                element.style.backgroundImage = new StyleBackground(tex);
            }
            catch (OperationCanceledException)
            {
                // Overlay destroyed mid-load — nothing to paint.
            }
            catch (Exception e)
            {
                Debug.LogError($"[DialogueOverlayView] portrait load failed ('{address}'): {e.Message}");
            }
        }

        private void ReleaseSessionTextures()
        {
            foreach (string address in sessionTextures.Keys)
            {
                assetLoader?.ReleaseCached(address);
            }
            sessionTextures.Clear();
        }

        private void OnClick(ClickEvent e)
        {
            RaiseAdvance();
        }

        private void OnKeyDown(KeyDownEvent e)
        {
            if (e.keyCode == KeyCode.Space
                || e.keyCode == KeyCode.Return
                || e.keyCode == KeyCode.KeypadEnter)
            {
                RaiseAdvance();
                e.StopPropagation();
            }
        }

        // Coalesces a click and a key delivered in the SAME frame to a single action, so the
        // frame-agnostic DialogueService never advances twice (or closes early) for one input.
        private void RaiseAdvance()
        {
            if (Time.frameCount == lastAdvanceFrame)
            {
                return;
            }
            lastAdvanceFrame = Time.frameCount;

            // Genre-standard typewriter contract: input while the line is typing COMPLETES it
            // instead of advancing; the next input advances. The completing input consumes the
            // frame guard above, so one physical input can never both complete and advance.
            // View-internal by design — the Service/IDialogueView contract is untouched.
            if (isTyping)
            {
                CompleteTypewriter();
                return;
            }
            onAdvance?.Invoke();
        }

        // Chevron bob: toggle a small vertical translate on a scheduler; the USS transition on
        // the element makes each toggle a smooth glide (no @keyframes).
        private void StartChevronBob()
        {
            if (chevron == null)
            {
                return;
            }
            chevronUp = false;
            chevronBob?.Pause();
            chevronBob = root.schedule.Execute(ToggleChevron).Every(ChevronBobPeriodMs);
        }

        private void ToggleChevron()
        {
            chevronUp = !chevronUp;
            chevron.style.translate = new Translate(0, chevronUp ? ChevronBobPixels : 0f);
        }

        private void StopChevronBob()
        {
            chevronBob?.Pause();
            chevronBob = null;
            if (chevron != null)
            {
                chevron.style.translate = new Translate(0, 0);
            }
        }

        // Begins the character-by-character reveal for one row. Owns the text label content
        // from here on (Render no longer assigns vm.Content directly). Empty/null content
        // completes immediately so the chevron shows and the first input advances.
        private void StartTypewriter(string content)
        {
            fullText = content ?? string.Empty;
            if (text == null || fullText.Length == 0)
            {
                CompleteTypewriter();
                return;
            }

            // Assign ALL state before resuming — schedule.Execute starts active immediately.
            visibleChars = 0;
            text.text = string.Empty;
            typewriterStartTime = Time.unscaledTime;
            isTyping = true;
            SetChevronShown(false);
            if (typewriterItem == null)
            {
                typewriterItem = root.schedule.Execute(TickTypewriter).Every(TypewriterTickMs);
            }
            else
            {
                typewriterItem.Resume();
            }
        }

        // Elapsed-wall-clock based (NOT per-tick increment) so frame hitches skip ahead instead
        // of slowing the reveal. The substring is only re-assigned when the count changed.
        // Plain char indexing: a surrogate pair would render split for one tick (self-heals on
        // the next); KR/EN dialogue content contains none, and Content has no rich-text markup.
        private void TickTypewriter()
        {
            float elapsed = Time.unscaledTime - typewriterStartTime;
            int target = Mathf.Min(
                fullText.Length, (int)(elapsed * dialogueConfig.TypewriterCharsPerSecond));
            if (target >= fullText.Length)
            {
                CompleteTypewriter();
                return;
            }
            if (target != visibleChars)
            {
                visibleChars = target;
                text.text = fullText.Substring(0, target);
            }
        }

        // Reveals the full line (natural finish OR input-to-complete) and shows the chevron.
        private void CompleteTypewriter()
        {
            isTyping = false;
            typewriterItem?.Pause();
            if (text != null)
            {
                text.text = fullText;
                visibleChars = fullText.Length;
            }
            SetChevronShown(true);
        }

        // Hide-path teardown: stop ticking WITHOUT touching the label or chevron (the overlay
        // is hidden; the next Show -> Render re-initializes both).
        private void StopTypewriter()
        {
            isTyping = false;
            typewriterItem?.Pause();
        }

        // visibility (not display) so the bob scheduler keeps toggling translate on the hidden
        // element with no pause/restart ordering bugs; the chevron is absolutely positioned so
        // neither property affects layout. Bob cost while hidden: ~2 no-op style writes/sec.
        private void SetChevronShown(bool shown)
        {
            if (chevron != null)
            {
                chevron.style.visibility = shown ? Visibility.Visible : Visibility.Hidden;
            }
        }

        // Arms the shock-shake for the row that was just rendered (CMS shake column:
        // 0 = none, 1 = left, 2 = right, 3 = both). The shake itself begins
        // ShakeStartDelaySeconds AFTER line start (shakeStartTime is set in the future and
        // TickShake holds still while elapsed is negative) — sequencing "text first, then
        // shake". Always resets any prior shake first so a no-shake row after a shaking row
        // lands at translate (0,0). A side only shakes when it actually renders a portrait;
        // shaking while its texture is still async-loading is harmless (the art pops in
        // mid-shake).
        private void StartShake(DialogueViewModel vm)
        {
            StopShake();
            shakeAffectsLeft = (vm.Shake == 1 || vm.Shake == 3)
                && vm.LeftCrewNo != 0 && !string.IsNullOrEmpty(vm.LeftPortraitAddress);
            shakeAffectsRight = (vm.Shake == 2 || vm.Shake == 3)
                && vm.RightCrewNo != 0 && !string.IsNullOrEmpty(vm.RightPortraitAddress);
            if (!shakeAffectsLeft && !shakeAffectsRight)
            {
                return;
            }

            shakeStartTime = Time.unscaledTime + dialogueConfig.ShakeStartDelaySeconds;
            if (shakeItem == null)
            {
                shakeItem = root.schedule.Execute(TickShake).Every(ShakeTickMs);
            }
            else
            {
                shakeItem.Resume();
            }
        }

        // Damped sine, computed from elapsed wall clock (frame-rate independent, deterministic,
        // always decays back through center — unlike random jitter, which can end off-center):
        //   decay = (1 - t/D)^2            (quadratic ease-out: violent start, soft settle)
        //   x = sin(t * f * 2pi) * A * decay
        //   y = sin(t * f * 2pi * 2.3) * A * 0.3 * decay   (incommensurate -> organic wobble)
        // Portraits deliberately have NO USS translate transition — a transition would lag and
        // smooth the 16 ms jitter into mush (the chevron is the only element with one).
        private void TickShake()
        {
            float elapsed = Time.unscaledTime - shakeStartTime;
            if (elapsed < 0f)
            {
                // Still inside the start delay — keep ticking but hold position.
                return;
            }
            if (elapsed >= dialogueConfig.ShakeDurationSeconds)
            {
                StopShake();
                return;
            }

            float progress = elapsed / dialogueConfig.ShakeDurationSeconds;
            float decay = (1f - progress) * (1f - progress);
            float angle = elapsed * dialogueConfig.ShakeFrequencyHz * 2f * Mathf.PI;
            float x = Mathf.Sin(angle) * dialogueConfig.ShakeAmplitudePixels * decay;
            float y = Mathf.Sin(angle * 2.3f)
                * dialogueConfig.ShakeAmplitudePixels * dialogueConfig.ShakeVerticalFactor
                * decay;
            var offset = new Translate(x, y);
            if (shakeAffectsLeft && portraitLeft != null)
            {
                portraitLeft.style.translate = offset;
            }
            if (shakeAffectsRight && portraitRight != null)
            {
                portraitRight.style.translate = offset;
            }
        }

        // Stops ticking and zeroes BOTH portraits' translate unconditionally (cheap, and covers
        // the affected-set changing between rows, e.g. a shake=3 row followed by shake=1).
        private void StopShake()
        {
            shakeItem?.Pause();
            if (portraitLeft != null)
            {
                portraitLeft.style.translate = new Translate(0f, 0f);
            }
            if (portraitRight != null)
            {
                portraitRight.style.translate = new Translate(0f, 0f);
            }
        }
    }
}
