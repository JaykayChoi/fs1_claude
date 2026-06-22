using System;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace FS1.Models.Application
{
    /// <summary>
    /// The single arbitration point between the WORLD / UGUI input pipelines and the UI Toolkit
    /// pipeline. The world handlers poll the OS pointer (Input System) and UGUI uses the EventSystem;
    /// both consume the SAME physical pointer that UI Toolkit's runtime panel ALSO processes. When a
    /// world/UGUI gesture is consumed and opens UI Toolkit UI synchronously in the same frame, that
    /// one gesture's still-in-flight pointer-up/click leaks into the freshly-shown subtree (a world
    /// tap that opens a popup also activates an element inside it — most visible on touch, where the
    /// click target resolves at the up). There is no native Unity mechanism that arbitrates a polled
    /// world pipeline against the UI Toolkit panel, so this service owns that boundary explicitly:
    /// every "world/UGUI gesture caused screen UI to open" path routes through here, not each popup.
    /// </summary>
    public interface IInputBoundaryService
    {
        /// <summary>
        /// Called by a WORLD / UGUI input handler at the instant it consumes a pointer gesture
        /// (release) that may cause UI to open. Marks the current frame so the defensive panel-root
        /// guard (installed by PopupManager) can swallow that gesture's residual up/click for any
        /// opener that still shows UI synchronously this frame. Harmless when no UI opens: the
        /// handlers only consume a gesture whose press was NOT over UI, so there is no legitimate UI
        /// tail to suppress that frame.
        /// </summary>
        void ClaimWorldReleaseGesture();

        /// <summary>
        /// PRIMARY fix: defer a world/UGUI-triggered UI Toolkit open to the NEXT frame, so the
        /// opening gesture's pointer-up/click fully dispatch against the CURRENT UI tree (no popup
        /// yet) before the new UI becomes an eligible event target. Removes the cross-pipeline
        /// overlap rather than suppressing it; device-agnostic (keyed on the gesture cycle, not on
        /// mouse vs touch, and not on a UI-Toolkit-vs-Input-System pointer-id mapping).
        /// </summary>
        void OpenUiAfterInputFlush(Action open);

        /// <summary>
        /// True only during the frame a world/UGUI gesture was claimed — the window in which that
        /// gesture's residual up/click could still leak into newly-shown UI. The panel-root guard
        /// consults this. With <see cref="OpenUiAfterInputFlush"/> in use the popup appears a frame
        /// later, so this is essentially never true while a popup is visible: the guard is a backstop
        /// that should rarely fire. If it fires often, some opener is showing UI synchronously
        /// instead of routing through <see cref="OpenUiAfterInputFlush"/>.
        /// </summary>
        bool ShouldSuppressOpeningGestureTail();
    }

    public sealed class InputBoundaryService : IInputBoundaryService
    {
        // Time.frameCount of the most recently claimed world/UGUI gesture. -1 = none.
        private int claimedFrame = -1;

        public void ClaimWorldReleaseGesture()
        {
            claimedFrame = Time.frameCount;
        }

        public void OpenUiAfterInputFlush(Action open)
        {
            if (open == null)
            {
                return;
            }
            DeferToNextFrameAsync(open).Forget();
        }

        public bool ShouldSuppressOpeningGestureTail()
        {
            return Time.frameCount == claimedFrame;
        }

        // Opens on the NEXT frame's Update timing — after the current frame's UI event dispatch has
        // fully drained the opening gesture. A bare next-frame wait is deliberate: it is the
        // conservative, dispatch-order-independent form (not LateUpdate, not a same-frame schedule
        // that would still race the in-flight up/click). The captured factory call targets a
        // persistent (DontDestroyOnLoad) singleton, so the open stays valid across the one-frame hop
        // even if a scene swap begins in between.
        private static async UniTaskVoid DeferToNextFrameAsync(Action open)
        {
            await UniTask.NextFrame();
            open();
        }
    }
}
