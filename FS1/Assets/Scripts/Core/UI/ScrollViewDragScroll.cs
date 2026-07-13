using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FS1.Core.UI
{
    public enum ScrollAxis
    {
        Vertical,
        Horizontal,
    }

    /// <summary>
    /// Mouse drag-to-scroll for UI Toolkit ScrollView. UI Toolkit's native
    /// ScrollView only handles scrollbar/wheel/touch; this matches the
    /// legacy UGUI ScrollRect behavior of "click on content and drag"
    /// on desktop. Touch input keeps using the ScrollView's native elastic
    /// scrolling (set `touch-scroll-type="Elastic"` in UXML).
    ///
    /// Behavior contract (every project ScrollView relies on these — do not weaken):
    /// - The four pointer-position callbacks (Down/Move/Up/Cancel) register at
    ///   TrickleDown.TrickleDown so drag tracking sees pointer events before child
    ///   elements (buttons inside the list) can consume them in the bubble phase. A
    ///   fifth callback, PointerCaptureOut, registers in the default (bubble) phase —
    ///   it only syncs internal flags, it never intercepts.
    /// - `pointerType == touch` is skipped entirely so the ScrollView's native
    ///   elastic touch scrolling keeps working untouched.
    /// - The pointer is captured once the drag threshold is crossed, keeping
    ///   subsequent events on the ScrollView even if the pointer leaves the panel.
    /// - Offsets are always clamped (see SetOffset) — raw unclamped values are
    ///   never written.
    /// - e.StopPropagation() is called while dragging so popup backdrops never
    ///   receive a trailing ClickEvent that closes the popup.
    /// - Capture release is keyed on the ACTUAL panel capture state
    ///   (HasPointerCapture), NOT on the mutable `dragging` flag: PointerUp/Cancel
    ///   release whenever the pointer is still captured, PointerDown clears a stale
    ///   capture left by a gesture that did not unwind cleanly, and PointerCaptureOut
    ///   resyncs the flags. (Gating release on `dragging` alone stranded the capture
    ///   when a re-entrant PointerDown or a mid-gesture list rebuild reset the flag —
    ///   the dead-input bug this contract now prevents.)
    /// - All gesture state is per-pointer (activePointerId), so a second pointer
    ///   cannot drive or reset the in-flight gesture.
    /// - An optional `isLocked` predicate lets a consumer temporarily SUSPEND drag
    ///   scrolling without tearing down the helper: while it returns true, PointerMove
    ///   does nothing (no threshold cross, no pointer capture, no offset write, no
    ///   StopPropagation), so a plain tap still passes straight through to the child
    ///   element under the pointer. This is a GENERIC capability (the helper never
    ///   knows WHY it is locked) — the guided-build tutorial uses it to keep the
    ///   highlighted facility/port card from being scrolled out of its mask hole, but
    ///   any consumer that must pin the offset for a moment can pass the predicate.
    ///
    /// Do NOT modify or fork this helper for view-specific side effects (e.g.
    /// blocking gameplay shortcuts while the ScrollView is interacted with) —
    /// register separate PointerDown/Up/Cancel callbacks after Enable(...);
    /// see BottomTraySection.RegisterBottomTrayInteractionTracking. (Generic
    /// correctness fixes to the capture lifecycle, like the above, ARE in scope —
    /// they benefit every consumer; view-specific behavior is what stays out.)
    /// </summary>
    public static class ScrollViewDragScroll
    {
        private const float DragThreshold = 8f;

        public static void Enable(
            ScrollView scrollView, ScrollAxis axis, Func<bool> isLocked = null)
        {
            Vector2 pointerStart = Vector2.zero;
            float scrollStart = 0f;
            bool tracking = false;
            bool dragging = false;
            // The pointer id of the gesture currently being tracked (-1 = none). Guards the
            // Move/Up/Cancel/CaptureOut handlers so a second pointer can't reset this gesture's
            // state mid-flight.
            int activePointerId = -1;

            float MaxScroll()
            {
                if (axis == ScrollAxis.Horizontal)
                {
                    return Mathf.Max(0f, scrollView.contentContainer.layout.width - scrollView.contentViewport.layout.width);
                }
                return Mathf.Max(0f, scrollView.contentContainer.layout.height - scrollView.contentViewport.layout.height);
            }

            float Delta(Vector2 start, Vector2 current)
            {
                return axis == ScrollAxis.Horizontal
                    ? start.x - current.x
                    : start.y - current.y;
            }

            float CurrentOffset()
            {
                return axis == ScrollAxis.Horizontal
                    ? scrollView.scrollOffset.x
                    : scrollView.scrollOffset.y;
            }

            // Always clamp to [0, contentContainer - contentViewport]. Never write a
            // raw unclamped scrollOffset: an under-filled ScrollView (content smaller
            // than viewport) has MaxScroll() == 0, and an unclamped value would
            // accumulate past the edge forever with no way to drag the content back.
            void SetOffset(float target)
            {
                float clamped = Mathf.Clamp(target, 0f, MaxScroll());
                scrollView.scrollOffset = axis == ScrollAxis.Horizontal
                    ? new Vector2(clamped, scrollView.scrollOffset.y)
                    : new Vector2(scrollView.scrollOffset.x, clamped);
            }

            // Reset the gesture's local state. Kept separate so every termination path
            // (Up / Cancel / CaptureOut) ends in exactly the same clean state.
            void ResetGesture()
            {
                tracking = false;
                dragging = false;
                activePointerId = -1;
            }

            scrollView.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.pointerType == UnityEngine.UIElements.PointerType.touch)
                {
                    return;
                }
                // A capture still held at the start of a fresh press is STALE — left over from
                // a prior gesture whose release path did not run (see the PointerUp note). Clear
                // it so the release decision below can never be gated-shut over a live capture.
                // NOTE: this does not retarget THIS PointerDown to the element under the pointer
                // (event routing was already decided); it breaks the self-sustaining stuck loop
                // so the NEXT press lands normally.
                if (scrollView.HasPointerCapture(e.pointerId))
                {
                    scrollView.ReleasePointer(e.pointerId);
                }
                pointerStart = e.position;
                scrollStart = CurrentOffset();
                activePointerId = e.pointerId;
                tracking = true;
                dragging = false;
            }, TrickleDown.TrickleDown);

            scrollView.RegisterCallback<PointerMoveEvent>(e =>
            {
                // Locked: suspend all drag work this move. Bail BEFORE the threshold cross
                // so no capture is taken and no offset is written — the offset is pinned and
                // a stationary tap still reaches the child (we never StopPropagation here).
                if (isLocked != null && isLocked())
                {
                    return;
                }
                if (!tracking || e.pointerId != activePointerId)
                {
                    return;
                }
                float d = Delta(pointerStart, e.position);
                if (!dragging && Mathf.Abs(d) > DragThreshold)
                {
                    dragging = true;
                    // Capture so PointerUp is delivered here even if the pointer
                    // leaves the panel — prevents trailing ClickEvent on a popup
                    // backdrop from firing close.
                    scrollView.CapturePointer(e.pointerId);
                }
                if (dragging)
                {
                    SetOffset(scrollStart + d);
                    // Swallow the move while dragging so a popup backdrop never
                    // receives a trailing ClickEvent that would close the popup.
                    e.StopPropagation();
                }
            }, TrickleDown.TrickleDown);

            scrollView.RegisterCallback<PointerUpEvent>(e =>
            {
                // Release by the ACTUAL capture state, NOT by the mutable `dragging` flag. The
                // old `if (dragging) { release }` gate stranded the capture whenever a re-entrant
                // PointerDown (or a list rebuild that disrupted the gesture) reset `dragging` to
                // false while the panel still held the capture — every later click was then routed
                // to this captured ScrollView and the buttons went dead.
                bool wasDragging = dragging;
                if (scrollView.HasPointerCapture(e.pointerId))
                {
                    scrollView.ReleasePointer(e.pointerId);
                }
                if (wasDragging)
                {
                    SetOffset(CurrentOffset());
                    e.StopPropagation();
                }
                if (e.pointerId == activePointerId)
                {
                    ResetGesture();
                }
            }, TrickleDown.TrickleDown);

            scrollView.RegisterCallback<PointerCancelEvent>(e =>
            {
                if (scrollView.HasPointerCapture(e.pointerId))
                {
                    scrollView.ReleasePointer(e.pointerId);
                }
                if (e.pointerId == activePointerId)
                {
                    ResetGesture();
                }
            }, TrickleDown.TrickleDown);

            // Capture lost for ANY reason (explicit release, element removed/disabled, framework
            // steal). Sync the local flags to the framework's capture lifecycle so `dragging`
            // can never linger true after the capture is gone. Bubble phase (default) is fine —
            // this is a notification, not an interception.
            scrollView.RegisterCallback<PointerCaptureOutEvent>(e =>
            {
                if (e.pointerId == activePointerId)
                {
                    ResetGesture();
                }
            });
        }
    }
}
