using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FS1.Views.Cinematic
{
    /// <summary>
    /// Skip-button overlay for the MQ1 fleet-arrival cinematic. A scene-scoped overlay on its
    /// OWN UIDocument (registered in <c>HomesteadLifetimeScope</c> via
    /// <c>RegisterComponentInNewPrefab(..., Lifetime.Scoped)</c> WITHOUT DontDestroyOnLoad — so it
    /// is destroyed on the Home→Ocean scene unload and never leaks). It hosts a single skip button
    /// visually/positionally identical to the prologue skip button, but on an independent document
    /// so the button still receives clicks while the cinematic locks all 6 gameplay input blockers.
    ///
    /// It is a dumb view: it owns no cinematic state and runs no completion logic. The
    /// <c>HomesteadMq1ArrivalCinematicRunner</c> drives it — sets <see cref="SkipRequested"/> to its
    /// success-completion callback, calls <see cref="Show"/> for the PlayAsync slide window, and
    /// <see cref="Hide"/> in PlayAsync's finally (skip / natural / cancel / scene exit), so the
    /// button is never visible outside an active cinematic.
    ///
    /// SORT ORDER: the prefab's UIDocument sortingOrder is 160 (the prologue band) so the button
    /// draws above the persistent HUD (0) / TopBar (1). It only ever shows during the cinematic
    /// (HUD is deferred then), so it never overlaps live HUD.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class CinematicSkipOverlayView : MonoBehaviour
    {
        private VisualElement root;
        private Button skipButton;

        /// <summary>
        /// Invoked when the skip button is clicked. The runner sets this to its success-completion
        /// path (instant dock + TrySetResult + input-lock release). Null when no cinematic owns the
        /// overlay; the handler null-checks so a stray click is a no-op.
        /// </summary>
        public Action SkipRequested { get; set; }

        private void Start()
        {
            // Cache elements + start hidden (the persistent-overlay shape — same as PrologueOverlay).
            root = GetComponent<UIDocument>().rootVisualElement;
            skipButton = root.Q<Button>("cinematic-skip-overlay__skip");

            if (skipButton != null)
            {
                // The click fires the runner's success-completion callback (set in Show). Hidden
                // until Show() reveals it for the cinematic playback window.
                skipButton.clicked += OnSkipClicked;
                skipButton.style.display = DisplayStyle.None;
            }

            root.style.display = DisplayStyle.None;
        }

        /// <summary>
        /// Reveals the skip button and binds its click to <paramref name="onSkip"/>. Called by the
        /// runner at the start of the PlayAsync slide window (only when the config flag is on).
        /// </summary>
        public void Show(Action onSkip)
        {
            SkipRequested = onSkip;
            if (root != null)
            {
                root.style.display = DisplayStyle.Flex;
            }
            if (skipButton != null)
            {
                skipButton.style.display = DisplayStyle.Flex;
            }
        }

        /// <summary>
        /// Hides the skip button and clears the callback. Called by the runner in PlayAsync's
        /// finally — so the button disappears on skip, natural completion, cancel, or scene exit.
        /// Idempotent.
        /// </summary>
        public void Hide()
        {
            SkipRequested = null;
            if (skipButton != null)
            {
                skipButton.style.display = DisplayStyle.None;
            }
            if (root != null)
            {
                root.style.display = DisplayStyle.None;
            }
        }

#if UNITY_EDITOR
        /// <summary>
        /// Editor/CLI test helper: fires the skip path without a real UI click (clicking a UI
        /// Toolkit button via unity-cli is unreliable — mirrors PrologueOverlay.SkipForCliTest).
        /// </summary>
        public void SkipForCliTest()
        {
            OnSkipClicked();
        }
#endif

        private void OnSkipClicked()
        {
            SkipRequested?.Invoke();
        }

        private void OnDestroy()
        {
            if (skipButton != null)
            {
                skipButton.clicked -= OnSkipClicked;
            }
        }
    }
}
