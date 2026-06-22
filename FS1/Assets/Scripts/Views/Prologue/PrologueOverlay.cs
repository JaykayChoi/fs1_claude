using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Core.Assets;
using FS1.Core.Config;
using FS1.Core.UI;
using FS1.Models.Application;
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

        private IAssetLoader assetLoader;
        private IPrologueConfig config;
        private IDialogueService dialogueService;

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
        public void Construct(
            IAssetLoader assetLoader, IPrologueConfig config, IDialogueService dialogueService)
        {
            this.assetLoader = assetLoader;
            this.config = config;
            this.dialogueService = dialogueService;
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

                // Re-anchor title/subtitle relative to the ACTUAL panel size (which is not
                // 1920x1080 on wide/edge devices), so the bottom-anchored text never drops onto
                // the physical bottom (curved) edge and stays horizontally centered. The centering
                // machinery above is untouched. Runs on root's GeometryChangedEvent, which fires
                // when the overlay becomes visible (laid out) and on any later resolution change.
                root.RegisterCallback<GeometryChangedEvent>(OnRootGeometryChanged);
            }

            root.style.display = DisplayStyle.None;
        }

#if UNITY_EDITOR
        /// <summary>
        /// Editor/CLI test helper: fast-forwards the prologue to its end state without a UI click
        /// (mirrors LoginView's *ForCliTest helpers — clicking a UI Toolkit button via unity-cli is
        /// unreliable). Cancels the same playback-local linked CTS the skip button cancels, so it is
        /// behaviorally identical to pressing Skip and never touches the outer login ct.
        /// </summary>
        public void SkipForCliTest()
        {
            skipCts?.Cancel();
        }
#endif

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

            // Entries are fully self-contained (no inheritance to resolve) — just
            // take the played slice front-to-back. These are SHARED references to the
            // ScriptableObject's own entry objects (no longer copies): the playback
            // loop MUST treat them read-only — writing any field here would mutate the
            // authored asset.
            var entries = new List<PrologueEntry>(entryCount);
            for (int i = 0; i < entryCount; i++)
            {
                entries.Add(config.Entries[i]);
            }

            // The skip button cancels this linked source — never the caller's
            // ct — so a skip fast-forwards to the end state while an outer
            // cancellation still propagates as a real cancellation.
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            skipCts = linked;
            try
            {
                // Skip button is opt-in (config.SkipButtonVisibility, default false).
                // When hidden, nothing cancels the linked CTS except the outer ct.
                // The button's content (StrokeFillLabel "Skip" + chevron icon)
                // is fully declared in UXML/USS — showing it is all that's left.
                if (config.SkipButtonVisibility && skipButton != null)
                {
                    skipButton.style.display = DisplayStyle.Flex;
                }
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
                        && (previous.TransitionType == PrologueTransitionType.Crossfade
                            || previous.TransitionType == PrologueTransitionType.FadeThroughBlack))
                    {
                        // Fade the new image IN over the PREVIOUS entry's transition
                        // duration. Two transition kinds share this fade-in path:
                        //  • Crossfade — blends over the still-visible old image
                        //    (current stays at opacity 1 underneath, hidden once the
                        //    blend completes). From a title card it degrades to a plain
                        //    fade-in over black.
                        //  • FadeThroughBlack — the old image ALREADY faded to black at
                        //    the previous entry's exit (current is null here), so this is
                        //    a plain fade-in up from black: the back half of the dip.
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
                // entry's SubtitlesFadeInSeconds (instant when 0, the image-cut and
                // dialogue default) — so the per-entry content below runs ON the
                // already-visible card/image. Revealing AFTER the content's delay
                // would swallow that delay into invisible time (verified: a 3s delay
                // on entry 0 showed the text TOGETHER with the card 3s late, instead
                // of the card first and the text 3s after it).
                // NOTE: this reuses SubtitlesFadeInSeconds as the overlay reveal fade
                // for ANY first entry, including a Dialogue-type one (where the field is
                // otherwise ignored) — intentional: 0 = instant reveal is the sane
                // default, and entry 0 is a Subtitles card today.
                if (i == 0)
                {
                    await FadeAsync(root, 0f, 1f, entry.SubtitlesFadeInSeconds, ct);
                }

                // ── Content: subtitle timeline vs dialogue UI (per Type) ────
                if (entry.Type == PrologueEntryType.Dialogue)
                {
                    await RunDialogueAsync(entry, ct);
                }
                else
                {
                    await RunSubtitlesAsync(entry, ct);
                }

                // ── Exit transition ─────────────────────────────────────────
                // The FINAL played entry always exits into the retained black
                // frame — even when PlayLength truncated the list and its
                // authored type is Cut/Crossfade (there is no next entry, and
                // PlayAsync's contract is to return covering black). Otherwise:
                // Crossfade — and the fade-IN half of FadeThroughBlack — are
                // performed by the NEXT iteration (they need the next texture);
                // Cut resolves here; EndFade and the fade-OUT half of
                // FadeThroughBlack fade the current image to black now.
                bool isLastPlayedEntry = (i == entryCount - 1);
                if (isLastPlayedEntry
                    || entry.TransitionType == PrologueTransitionType.EndFade
                    || entry.TransitionType == PrologueTransitionType.FadeThroughBlack)
                {
                    if (current != null)
                    {
                        await FadeAsync(current, 1f, 0f, entry.TransitionSeconds, ct);
                        current.style.display = DisplayStyle.None;
                        current = null;
                    }
                    // A black card needs no fade — the root is already the
                    // retained black frame.

                    // FadeThroughBlack: hold on FULL black before the next entry
                    // fades back in (the pause at the dip's bottom). Skipped for
                    // EndFade (which hard-cuts up to full brightness) and on the
                    // last played entry (nothing follows — it settles into the
                    // retained black frame, so a hold would just stall the reveal).
                    if (!isLastPlayedEntry
                        && entry.TransitionType == PrologueTransitionType.FadeThroughBlack)
                    {
                        await DelayAsync(entry.TransitionBlackHoldSeconds, ct);
                    }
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

        // Subtitles entry: the classic delay → fade in → hold → fade out → post-hold
        // timeline, run ONCE PER KEY in SubtitlesLocalizationKeys (multiple keys play
        // in sequence, each getting the full timing cycle), then the entry ends.
        // 0-duration fades resolve instantly (FadeAsync fast path) — the classic
        // instant show/hide subtitle is FadeIn/Out 0. The label is the title font on a
        // black card (IsTitleCard) or the subtitle font on an image cut.
        //
        // An EMPTY key list shows no text, but the entry STILL dwells for one
        // delay + hold + post-hold so the image/black stays on screen for the authored
        // duration before the exit transition.
        private async UniTask RunSubtitlesAsync(PrologueEntry entry, CancellationToken ct)
        {
            int keyCount = entry.SubtitlesLocalizationKeys?.Count ?? 0;
            if (keyCount == 0)
            {
                await DelayAsync(entry.SubtitlesDelaySeconds, ct);
                await DelayAsync(entry.SubtitlesHoldSeconds, ct);
                await DelayAsync(entry.PostSubtitlesHoldSeconds, ct);
                return;
            }

            // Same label across all keys (the card's font is fixed by IsTitleCard). Each
            // key's text is swapped in while the label is invisible (opacity 0 from the
            // previous key's fade-out or ResetVisuals), then faded in — so the swap is
            // never seen mid-fade.
            StrokeFillLabel label = entry.IsTitleCard ? title : subtitle;
            for (int i = 0; i < keyCount; i++)
            {
                label.text = Localize(entry.SubtitlesLocalizationKeys[i]);

                await DelayAsync(entry.SubtitlesDelaySeconds, ct);
                await FadeAsync(label, 0f, 1f, entry.SubtitlesFadeInSeconds, ct);
                await DelayAsync(entry.SubtitlesHoldSeconds, ct);
                await FadeAsync(label, 1f, 0f, entry.SubtitlesFadeOutSeconds, ct);
                await DelayAsync(entry.PostSubtitlesHoldSeconds, ct);
            }
        }

        // Dialogue entry: open the CMS dialogue overlay (sortingOrder 170, above this
        // overlay's 160 — so it draws over the entry's image/black background) and
        // wait for it to CLOSE, then fall through to the shared exit transition.
        //
        // IDialogueService.Open is fire-and-callback and holds movement+shortcut input
        // blockers while open. We bridge the callback to a UniTask and register
        // Close() on the playback token so BOTH a skip (linked token) and an outer
        // login-ct cancel tear the overlay down — releasing the blockers so it can
        // never leak. Close() is idempotent and fires onClosed exactly once (guarded
        // in the Service), so the normal-close and cancel paths can't double-fire.
        private async UniTask RunDialogueAsync(PrologueEntry entry, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();

            var tcs = new UniTaskCompletionSource();
            using (ct.Register(() => dialogueService.Close()))
            {
                dialogueService.Open(
                    entry.DialogueStartNo, entry.DialogueEndNo, () => tcs.TrySetResult());
                // AttachExternalCancellation throws OCE on cancel so the playback loop
                // aborts; the ct.Register above guarantees the overlay already closed.
                await tcs.Task.AttachExternalCancellation(ct);
            }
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

        // Re-applies the responsive reference point whenever the overlay root is (re)laid out.
        // Setting label left/top here changes the labels' position, not root's rect, so this does
        // not re-fire — no relayout loop.
        private void OnRootGeometryChanged(GeometryChangedEvent e)
        {
            ApplyResponsiveReferencePoint();
        }

        // Positions the title/subtitle reference point relative to the ACTUAL panel, not the
        // 1920x1080 reference the config coords assume. With ScaleWithScreenSize + Match 1.0 the
        // panel HEIGHT is always 1080, but the WIDTH grows on wide/edge devices — e.g. 2280 wide on
        // a 19:9 screen, NOT 1920 — so the authored absolute X=960 sits left-of-center. We still
        // anchor Y off the ACTUAL bottom so the text never jams onto the physical bottom (curved)
        // edge (the gap stays constant even if a device ever renders shorter than 1080).
        // Screen.safeArea does NOT report curved/waterfall edges (only the left camera cutout here),
        // so it cannot fix this; positioning relative to the panel does:
        //   X — proportional, so "center" stays center on any width.
        //   Y — a FIXED gap above the ACTUAL bottom (the authored gap referenceH - SubtitleReferenceY),
        //       so the text sits a consistent distance above the physical bottom edge / curve.
        // On a 1920-wide, 1080-tall panel both reduce to the authored 960/990 exactly (no change).
        // The StrokeFillLabel + CenterOnReferencePoint centering is untouched — only the anchor moves.
        private void ApplyResponsiveReferencePoint()
        {
            if (config == null || title == null || subtitle == null)
            {
                return;
            }

            IPanel panel = root?.panel;
            if (panel == null)
            {
                return;
            }

            VisualElement visualTree = panel.visualTree;
            float panelW = visualTree.layout.width;
            float panelH = visualTree.layout.height;
            if (float.IsNaN(panelW) || float.IsNaN(panelH) || panelW <= 0f || panelH <= 0f)
            {
                // Panel not laid out yet — a later GeometryChangedEvent re-runs this.
                return;
            }

            PanelSettings panelSettings = GetComponent<UIDocument>().panelSettings;
            float refW = 1920f;
            float refH = 1080f;
            if (panelSettings != null)
            {
                Vector2Int reference = panelSettings.referenceResolution;
                if (reference.x > 0)
                {
                    refW = reference.x;
                }
                if (reference.y > 0)
                {
                    refH = reference.y;
                }
            }

            float bottomGap = refH - config.SubtitleReferenceY;
            float safeX = panelW * (config.SubtitleReferenceX / refW);
            float safeY = panelH - bottomGap;

            title.style.left = safeX;
            subtitle.style.left = safeX;
            title.style.top = safeY;
            subtitle.style.top = safeY;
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
