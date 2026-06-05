using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Core.Assets;
using FS1.Core.Config;
using FS1.Core.UI;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Views.Prologue
{
    /// <summary>
    /// Persistent, DontDestroyOnLoad fullscreen prologue cutscene overlay — the
    /// LoadingOverlay ownership pattern (RegisterComponentInNewPrefab on
    /// ProjectLifetimeScope, eager-resolved hidden at boot; no scene asset, no
    /// Build Settings entry, no child LifetimeScope). Sequence/timing/styling are
    /// 100% data-driven from <see cref="IPrologueConfig"/> (the PRD values);
    /// nothing is hardcoded here.
    ///
    /// SORT ORDER (the one gate the overlay flip introduced): this prefab's
    /// UIDocument sortingOrder MUST sit ABOVE the persistent HUD (MainView /
    /// TopBar, default 0) — the HUD is created at the Homestead reveal BEFORE the
    /// overlay fades out, so a lower order would pop the HUD over the cutscene's
    /// final black frame. The prefab uses 160: above LoadingOverlay (150, so a
    /// prologue never hides behind a transition cover) and below ToastMsg (200,
    /// so an error toast stays visible over the cutscene).
    ///
    /// TIME: all delays/fades run on UNSCALED time (UniTask DelayType.UnscaledDeltaTime
    /// / Time.unscaledDeltaTime) so a future gameplay pause can never freeze the
    /// cutscene. INPUT: the root swallows clicks (PickingMode.Position) and every
    /// child ignores them EXCEPT the skip button — the one sanctioned input
    /// (owner-approved deviation from PRD §9's original no-skip rule), which
    /// fast-forwards the whole sequence to its retained-black end state.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class PrologueOverlay : MonoBehaviour, FS1.Core.UI.IPrologueOverlay
    {
        // Post-reveal cover fade-out duration. NOT a PRD value — the PRD sequence
        // ends at the cut-5 end fade (config); this is the overlay's own exit fade
        // after the Homestead reveal, kept short so the player sees the new scene
        // promptly.
        private const float CoverFadeOutSeconds = 0.35f;

        // Skip button art (Assets/Content/Prologue/Art/prologue-skip.png, the
        // alpha-trimmed reference/ai_img/prologue/skip.png — auto-registered by
        // the Addressables folder rule) and its on-screen height under the
        // 1920×1080 panel reference (source is 87×27; width follows the aspect).
        private const string SkipImageAddress = "prologue-skip";
        private const float SkipButtonHeight = 40f;

        private IAssetLoader assetLoader;
        private IPrologueConfig config;

        private VisualElement root;
        private VisualElement imageA;
        private VisualElement imageB;
        private StrokeFillLabel title;
        private StrokeFillLabel subtitle;
        private Button skipButton;

        // Linked (outer ct + skip) source for the CURRENT playback; the skip
        // button cancels it to fast-forward the whole sequence to its end state.
        // Null outside PlayAsync.
        private CancellationTokenSource skipCts;

        // Addresses loaded by the current playback, released on teardown. Tracked
        // explicitly (not "all cuts") so a preload that failed halfway still
        // releases exactly what it loaded.
        private readonly List<string> loadedAddresses = new List<string>();

        [Inject]
        public void Construct(IAssetLoader assetLoader, IPrologueConfig config)
        {
            this.assetLoader = assetLoader;
            this.config = config;
        }

        private void Start()
        {
            // Cache elements + start hidden (the LoadingOverlay shape). Styling
            // values are applied from config here, once — the overlay can replay
            // (mid-quit → next login) without re-applying.
            root = GetComponent<UIDocument>().rootVisualElement;
            imageA = root.Q<VisualElement>("prologue-overlay__image-a");
            imageB = root.Q<VisualElement>("prologue-overlay__image-b");
            title = root.Q<StrokeFillLabel>("prologue-overlay__title");
            subtitle = root.Q<StrokeFillLabel>("prologue-overlay__subtitle");
            skipButton = root.Q<Button>("prologue-overlay__skip");

            if (skipButton != null)
            {
                // Skip fast-forwards the WHOLE prologue to its end state by
                // cancelling the playback-local linked CTS (never the outer
                // login ct). Hidden until a playback shows it with its art.
                skipButton.clicked += () => skipCts?.Cancel();
                skipButton.style.display = DisplayStyle.None;
            }

            if (config != null && title != null && subtitle != null)
            {
                title.style.fontSize = config.TitleFontSize;
                subtitle.style.fontSize = config.SubtitleFontSize;
                subtitle.strokeOffset = config.SubtitleStrokeWidth;
                // Shared reference point under the 1920×1080 panel reference
                // (bottom-center; the exact coords come from the config —
                // SubtitleReferenceX/Y). Owner decision: ALL prologue
                // text — title cards and subtitles — appears at the SAME
                // position, so both labels anchor here. Centering is done in
                // PIXELS from GeometryChangedEvent (below), NOT USS
                // translate(-50%,-50%): percentage translate resolves against
                // the box size of a PREVIOUS layout pass, so every text change
                // (each card/cut) would render offset by the prior text's
                // width — verified empirically (title off by 38px mid-playback).
                title.style.left = config.SubtitleReferenceX;
                title.style.top = config.SubtitleReferenceY;
                subtitle.style.left = config.SubtitleReferenceX;
                subtitle.style.top = config.SubtitleReferenceY;
                title.RegisterCallback<GeometryChangedEvent>(CenterOnReferencePoint);
                subtitle.RegisterCallback<GeometryChangedEvent>(CenterOnReferencePoint);
            }

            root.style.display = DisplayStyle.None;
        }

        /// <inheritdoc/>
        public async UniTask PlayAsync(CancellationToken ct)
        {
            Debug.Log("[PrologueOverlay] playback start");

            // How many entries actually play: PlayLength truncates the authored
            // timeline front-to-back (<= 0 means "all") — e.g. 6 with 7 authored
            // entries plays entries 1-6 then ends.
            int entryCount = config.PlayLength <= 0
                ? config.Entries.Count
                : Mathf.Min(config.PlayLength, config.Entries.Count);

            // Resolve -1 / Inherit entry fields against the timeline-level
            // defaults ONCE, up front — the playback loop only ever sees
            // effective values.
            var entries = new List<PrologueEntry>(entryCount);
            for (int i = 0; i < entryCount; i++)
            {
                entries.Add(ResolveEntry(config.Entries[i], config.EntryDefaults));
            }

            // The skip button cancels this linked source — never the caller's
            // ct — so a skip fast-forwards to the end state while an outer
            // cancellation still propagates as a real cancellation.
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            skipCts = linked;
            try
            {
                await ShowSkipButtonAsync(linked.Token);
                await RunSequenceAsync(entries, linked.Token);
                Debug.Log("[PrologueOverlay] playback complete (final black frame retained)");
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // Skip pressed mid-sequence (possibly mid-preload): fall through
                // to the end-state normalization below and return normally, so
                // the caller proceeds exactly as after a full watch (completion
                // is reported, the flag is persisted).
                Debug.Log("[PrologueOverlay] playback skipped");
            }
            finally
            {
                skipCts = null;
                if (skipButton != null)
                {
                    skipButton.style.display = DisplayStyle.None;
                }
            }

            // Normalize to the retained final black frame — identical to a full
            // run's natural end state (texts/images hidden, opaque black root
            // still covering until FadeOutAndHideAsync), and the state a skip
            // jumps to from wherever it interrupted.
            ResetVisuals();
            root.style.display = DisplayStyle.Flex;
            root.style.opacity = 1f;
        }

        // Loads the skip art (refcounted with the cut textures; released by
        // Teardown) and shows the button top-right, sized from the texture so
        // the tight-cropped art keeps its aspect at the configured height.
        private async UniTask ShowSkipButtonAsync(CancellationToken ct)
        {
            if (skipButton == null)
            {
                return;
            }

            Texture2D skipTexture =
                await assetLoader.LoadCachedAsync<Texture2D>(SkipImageAddress, ct);
            loadedAddresses.Add(SkipImageAddress);
            skipButton.style.backgroundImage = new StyleBackground(skipTexture);
            skipButton.style.height = SkipButtonHeight;
            skipButton.style.width =
                skipTexture.width * (SkipButtonHeight / skipTexture.height);
            skipButton.style.display = DisplayStyle.Flex;
        }

        // The actual cutscene sequence — runs on the playback-local token so a
        // skip cancels every delay/fade inside.
        private async UniTask RunSequenceAsync(List<PrologueEntry> entries, CancellationToken ct)
        {
            int entryCount = entries.Count;

            // Preload every PLAYED image texture BEFORE the sequence starts so a
            // slow Addressables open can never stall mid-sequence (the PRD
            // timings are authored as a continuous piece). Title cards (empty
            // address) and truncated-away entries are never loaded. Indexed by
            // entry so the playback loop can address them directly.
            var textures = new Texture2D[entryCount];
            for (int i = 0; i < entryCount; i++)
            {
                PrologueEntry preloadEntry = entries[i];
                if (preloadEntry.IsTitleCard)
                {
                    continue;
                }
                textures[i] = await assetLoader.LoadCachedAsync<Texture2D>(
                    preloadEntry.ImageAddress, ct);
                loadedAddresses.Add(preloadEntry.ImageAddress);
            }

            // Reset the replayable visual state (a prior mid-quit replay may have
            // left opacities mid-fade), then show the black root at opacity 0 —
            // the first entry's reveal below doubles as the overlay's own fade-in
            // over the still-loaded LoginScene.
            ResetVisuals();
            root.style.display = DisplayStyle.Flex;
            root.style.opacity = 0f;

            // ── Unified timeline (PRD §5 title cards + §7 image cuts) ───────
            // One loop plays both kinds; entry.IsTitleCard (empty ImageAddress)
            // selects black-card vs image behavior. Two stacked image layers
            // alternate so a crossfade can blend one image into the next.
            VisualElement current = null;
            bool useLayerA = true;
            for (int i = 0; i < entryCount; i++)
            {
                PrologueEntry entry = entries[i];
                PrologueEntry previous = i > 0 ? entries[i - 1] : null;

                // ── Visual hand-over from the previous entry ────────────────
                if (!entry.IsTitleCard)
                {
                    // Alternate layers only on image entries — guarantees the
                    // incoming image never lands on the still-visible layer.
                    VisualElement layer = useLayerA ? imageA : imageB;
                    useLayerA = !useLayerA;
                    layer.style.backgroundImage = new StyleBackground(textures[i]);

                    if (previous != null
                        && previous.TransitionType == PrologueTransitionType.Crossfade)
                    {
                        // Crossfade: the new image fades in for the PREVIOUS
                        // entry's transition duration — over the old image, or
                        // over plain black when coming from a title card.
                        layer.style.opacity = 0f;
                        layer.style.display = DisplayStyle.Flex;
                        await FadeAsync(layer, 0f, 1f, previous.TransitionSeconds, ct);
                        if (current != null)
                        {
                            current.style.display = DisplayStyle.None;
                        }
                    }
                    else
                    {
                        // Hard cut (or sequence start): instant swap — the
                        // previous entry's transition slot already elapsed as a
                        // plain delay (Cut) or faded to black (EndFade).
                        layer.style.opacity = 1f;
                        layer.style.display = DisplayStyle.Flex;
                        if (current != null)
                        {
                            current.style.display = DisplayStyle.None;
                        }
                    }

                    current = layer;
                }
                else if (current != null)
                {
                    // Image → black card. EndFade already faded the image out at
                    // the previous entry's exit (current would be null); a
                    // Crossfade INTO black degrades to a fade-out; a Cut hides
                    // the image instantly.
                    if (previous != null
                        && previous.TransitionType == PrologueTransitionType.Crossfade)
                    {
                        await FadeAsync(current, 1f, 0f, previous.TransitionSeconds, ct);
                    }
                    current.style.display = DisplayStyle.None;
                    current = null;
                }

                // Sequence start: reveal the root FIRST — fading over the first
                // entry's TextFadeInSeconds (instant when 0, the image-cut
                // default) — so the per-entry text timing below runs ON the
                // already-visible card/image. Running the text delay before
                // this reveal would swallow it into invisible time (verified:
                // TextDelaySeconds=3 on entry 0 showed the text TOGETHER with
                // the card 3s late, instead of the card first and the text 3s
                // after it).
                if (i == 0)
                {
                    await FadeAsync(root, 0f, 1f, entry.TextFadeInSeconds, ct);
                }

                // ── Text (shared bottom-center anchor; per-kind label) ──────
                // Uniform for EVERY entry: delay → fade in → hold → fade out.
                // 0-duration fades resolve instantly (FadeAsync fast path) —
                // the classic instant show/hide subtitle is FadeIn/Out 0.
                StrokeFillLabel label = entry.IsTitleCard ? title : subtitle;
                label.text = Localize(entry.LocalizationKey);

                await DelayAsync(entry.TextDelaySeconds, ct);
                await FadeAsync(label, 0f, 1f, entry.TextFadeInSeconds, ct);
                await DelayAsync(entry.TextHoldSeconds, ct);
                await FadeAsync(label, 1f, 0f, entry.TextFadeOutSeconds, ct);
                await DelayAsync(entry.PostTextHoldSeconds, ct);

                // ── Exit transition ─────────────────────────────────────────
                // The FINAL played entry always exits into the retained black
                // frame — even when PlayLength truncated the list and its
                // authored type is Cut/Crossfade (there is no next entry, and
                // PlayAsync's contract is to return covering black). Otherwise:
                // Crossfade is performed by the NEXT iteration (it needs the
                // next texture); Cut resolves here; EndFade fades out now.
                bool isLastPlayedEntry = (i == entryCount - 1);
                if (isLastPlayedEntry
                    || entry.TransitionType == PrologueTransitionType.EndFade)
                {
                    if (current != null)
                    {
                        await FadeAsync(current, 1f, 0f, entry.TransitionSeconds, ct);
                        current.style.display = DisplayStyle.None;
                        current = null;
                    }
                    // A black card needs no fade — the root is already the
                    // retained black frame.
                }
                else if (entry.TransitionType == PrologueTransitionType.Cut)
                {
                    await DelayAsync(entry.TransitionSeconds, ct);
                }
                // Crossfade: handled at the start of the next iteration.
            }
        }

        /// <inheritdoc/>
        public async UniTask FadeOutAndHideAsync()
        {
            if (root == null || root.style.display == DisplayStyle.None)
            {
                return;
            }

            await FadeAsync(root, 1f, 0f, CoverFadeOutSeconds, CancellationToken.None);
            Teardown();
        }

        /// <inheritdoc/>
        public void HideImmediate()
        {
            Teardown();
        }

        // Releases everything prologue-owned: the 5 cut textures (Addressables
        // refcount), the backgroundImage references that would otherwise keep
        // them GPU-resident, and the root visibility. Nothing prologue-owned may
        // stay resident after game entry (plan §3.3 teardown gate).
        private void Teardown()
        {
            if (root != null)
            {
                root.style.display = DisplayStyle.None;
            }
            ResetVisuals();

            if (imageA != null)
            {
                imageA.style.backgroundImage = StyleKeyword.Null;
            }
            if (imageB != null)
            {
                imageB.style.backgroundImage = StyleKeyword.Null;
            }

            foreach (string address in loadedAddresses)
            {
                assetLoader?.ReleaseCached(address);
            }
            loadedAddresses.Clear();
        }

        // Materializes an entry's EFFECTIVE values: every -1 timing field (and
        // an Inherit transition type) is replaced by the timeline-level default.
        // Returns a copy — the authored config asset is never mutated.
        private static PrologueEntry ResolveEntry(
            PrologueEntry entry, PrologueEntryDefaults defaults)
        {
            return new PrologueEntry
            {
                ImageAddress = entry.ImageAddress,
                LocalizationKey = entry.LocalizationKey,
                TextDelaySeconds = ResolveTime(entry.TextDelaySeconds, defaults.TextDelaySeconds),
                TextFadeInSeconds = ResolveTime(entry.TextFadeInSeconds, defaults.TextFadeInSeconds),
                TextHoldSeconds = ResolveTime(entry.TextHoldSeconds, defaults.TextHoldSeconds),
                TextFadeOutSeconds = ResolveTime(entry.TextFadeOutSeconds, defaults.TextFadeOutSeconds),
                PostTextHoldSeconds = ResolveTime(entry.PostTextHoldSeconds, defaults.PostTextHoldSeconds),
                TransitionSeconds = ResolveTime(entry.TransitionSeconds, defaults.TransitionSeconds),
                TransitionType = entry.TransitionType == PrologueTransitionType.Inherit
                    ? defaults.TransitionType
                    : entry.TransitionType,
            };
        }

        // -1 (any negative) = "inherit the shared default"; 0 is a real value
        // (instant fade / no delay), so the sentinel test is strictly < 0.
        private static float ResolveTime(float value, float defaultValue)
        {
            return value < 0f ? defaultValue : value;
        }

        // Re-centers a text label's box ON its left/top reference point after
        // every size change (i.e. after each text assignment lays out). Pixel
        // translate from the freshly resolved size — runs inside the layout
        // pass, so the transform is correct before the frame renders (no
        // one-frame pop). Replaces USS translate(-50%,-50%), whose percentage
        // resolves against a stale (previous-text) box size.
        private static void CenterOnReferencePoint(GeometryChangedEvent e)
        {
            var element = (VisualElement)e.target;
            element.style.translate = new Translate(
                -e.newRect.width / 2f, -e.newRect.height / 2f);
        }

        // Resets per-playback visual state so a replay starts clean.
        private void ResetVisuals()
        {
            if (title != null)
            {
                title.style.opacity = 0f;
            }
            if (subtitle != null)
            {
                subtitle.style.opacity = 0f;
            }
            if (imageA != null)
            {
                imageA.style.display = DisplayStyle.None;
                imageA.style.opacity = 0f;
            }
            if (imageB != null)
            {
                imageB.style.display = DisplayStyle.None;
                imageB.style.opacity = 0f;
            }
        }

        // One-shot StringTable lookup. All prologue keys live in the `Prologue`
        // table (config.LocalizationTable); a one-shot read is correct here
        // because the locale cannot change mid-cutscene (the only accepted
        // input is the skip button).
        private string Localize(string key)
        {
            return LocalizationSettings.StringDatabase.GetLocalizedString(
                config.LocalizationTable, key);
        }

        // Unscaled-time opacity lerp. Manual loop (not USS transitions) so the
        // exact PRD durations are honored, cancellation aborts cleanly, and time
        // scale can never distort the cutscene.
        private static async UniTask FadeAsync(
            VisualElement element, float from, float to, float seconds, CancellationToken ct)
        {
            if (seconds <= 0f)
            {
                element.style.opacity = to;
                return;
            }

            float elapsed = 0f;
            element.style.opacity = from;
            while (elapsed < seconds)
            {
                await UniTask.Yield(PlayerLoopTiming.Update, ct);
                elapsed += Time.unscaledDeltaTime;
                element.style.opacity = Mathf.Lerp(from, to, Mathf.Clamp01(elapsed / seconds));
            }
            element.style.opacity = to;
        }

        private static UniTask DelayAsync(float seconds, CancellationToken ct)
        {
            if (seconds <= 0f)
            {
                return UniTask.CompletedTask;
            }
            return UniTask.Delay(
                TimeSpan.FromSeconds(seconds), DelayType.UnscaledDeltaTime,
                PlayerLoopTiming.Update, ct);
        }
    }
}
