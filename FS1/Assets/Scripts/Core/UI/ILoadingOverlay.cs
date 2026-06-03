namespace FS1.Core.UI
{
    /// <summary>
    /// A persistent, full-screen opaque cover shown while a destination scene
    /// additively loads behind the current scene. The transition coordinator
    /// (GameSceneService) depends on this interface — never the concrete
    /// LoadingOverlay — so the in-game cover is injectable and mockable like
    /// every other DI dependency. Distinct from the login flow, which keeps the
    /// LoginScene itself as the cover and therefore passes overlay no-ops.
    /// </summary>
    public interface ILoadingOverlay
    {
        /// <summary>
        /// Reveal the opaque cover (and start the spinner). Idempotent — calling
        /// Show twice while already visible is harmless. Called by the coordinator
        /// BEFORE the additive load so the two-scene/two-camera overlap is occluded.
        /// </summary>
        void Show();

        /// <summary>
        /// Hide the cover (and stop the spinner). Driven by the coordinator's
        /// always-run finally so it hides on success AND failure — the overlay is
        /// never stranded (AC9). Idempotent.
        /// </summary>
        void Hide();
    }
}
