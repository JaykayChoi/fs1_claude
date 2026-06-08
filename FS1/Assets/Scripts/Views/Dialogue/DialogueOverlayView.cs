using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Core.Assets;
using FS1.Core.UI;
using FS1.ViewModels.Dialogue;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Views.Dialogue
{
    /// <summary>
    /// Render-only persistent-HUD overlay for the dialogue feature, modeled on
    /// <c>PrologueOverlay</c> (DontDestroyOnLoad UIDocument, eager-resolved hidden at boot,
    /// sortingOrder 170). It implements <see cref="IDialogueView"/>; the DialogueService
    /// drives it through that port and hands it an advance <see cref="Action"/>. This class
    /// owns NO state machine and NO gameplay-input blocker — only rendering and input capture.
    ///
    /// Input: the root has default Position picking (full-screen click catcher = both the
    /// modal HUD-click swallower and the click-to-advance source) plus a KeyDown handler for
    /// Space/Enter. Both funnel through <see cref="RaiseAdvance"/>, which coalesces a
    /// same-frame click+key to a single advance (Time.frameCount guard) so the Service never
    /// sees a double-advance for one user action and stays frame-agnostic/unit-testable.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class DialogueOverlayView : MonoBehaviour, IDialogueView
    {
        // Chevron bob amplitude (px under the 1920x1080 panel ref) and toggle period (ms).
        private const float ChevronBobPixels = 8f;
        private const long ChevronBobPeriodMs = 525;

        // Active side renders at full color; the non-speaker side is strongly darkened
        // (0.3 brightness) via -unity-background-image-tint-color so the active speaker
        // clearly stands out.
        private static readonly Color ActiveTint = new Color(1f, 1f, 1f, 1f);
        // non speaker 의 딤드(회색) 처리 강도.
        private static readonly Color DimTint = new Color(0.3f, 0.3f, 0.3f, 1f);

        private IAssetLoader assetLoader;

        private VisualElement root;
        private VisualElement portraitLeft;
        private VisualElement portraitRight;
        private VisualElement nameTab;
        private Label nameLabel;
        private Label text;
        private VisualElement chevron;
        private VisualElement scrim;

        // Runtime scrim gradient texture (USS has no gradient); destroyed in OnDestroy.
        private Texture2D scrimTexture;

        private Action onAdvance;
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

        [Inject]
        public void Construct(IAssetLoader assetLoader)
        {
            this.assetLoader = assetLoader;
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

        public void Show(Action onAdvance, DialogueViewModel firstRow)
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
            if (text != null)
            {
                text.text = vm.Content ?? string.Empty;
            }

            Color leftTint = vm.IsSpeakerLeft ? ActiveTint : DimTint;
            Color rightTint = vm.IsSpeakerLeft ? DimTint : ActiveTint;
            ApplySide(portraitLeft, ref leftAddress, vm.LeftPortraitAddress, leftTint);
            ApplySide(portraitRight, ref rightAddress, vm.RightPortraitAddress, rightTint);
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

            // Clear the advance delegate so any late input cannot fire into a closed overlay
            // (complements DialogueService's own closedFired/isOpen guards).
            onAdvance = null;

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

        // Coalesces a click and a key delivered in the SAME frame to a single advance, so the
        // frame-agnostic DialogueService never advances twice (or closes early) for one input.
        private void RaiseAdvance()
        {
            if (Time.frameCount == lastAdvanceFrame)
            {
                return;
            }
            lastAdvanceFrame = Time.frameCount;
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
    }
}
