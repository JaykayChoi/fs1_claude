using System;

namespace FS1.Core.UI
{
    /// <summary>
    /// The translucent, request-driven input-blocking overlay (a sibling of
    /// <see cref="ILoadingOverlay"/>, not a reuse — that one is opaque and
    /// scene-transition-bound). <see cref="ServerRequestBlockService"/> is the
    /// sole caller; it drives this from its single side-effect writer so the
    /// overlay never holds state the service doesn't own.
    ///
    /// The concrete <c>InputBlockOverlay</c> mounts as a persistent
    /// DontDestroyOnLoad UIDocument at sortingOrder 190 (above HUD/popups/
    /// dialogue/tutorial, below Toast 200).
    /// </summary>
    public interface IInputBlockOverlay
    {
        /// <summary>
        /// Raise (true) or drop (false) the block. On true the input-eating
        /// picking cover goes up IMMEDIATELY (transparent) and the dim + spinner
        /// fade in after the show-delay. On false the picking cover drops the
        /// INSTANT this is called (picking-mode Ignore) and only the dim fades
        /// out — so there is no post-request input micro-lock. Idempotent.
        /// </summary>
        void SetBlocking(bool blocking);

        /// <summary>
        /// Show (true) or hide (false) the Stage-2 manual force-release ("취소")
        /// affordance. The service surfaces it once a request has been pending
        /// past the Stage-2 mark (~5s) and hides it otherwise. The button is read
        /// by the overlay directly (NOT through the HudInputDriver ESC chain,
        /// which the block makes inert).
        /// </summary>
        void SetForceReleaseVisible(bool visible);

        /// <summary>
        /// Raised when the player taps the Stage-2 force-release button. The
        /// service responds by setting its manuallyReleased latch.
        /// </summary>
        event Action ForceReleaseRequested;
    }
}
