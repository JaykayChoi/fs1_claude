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
    /// - All four pointer callbacks register at TrickleDown.TrickleDown so drag
    ///   tracking sees pointer events before child elements (buttons inside the
    ///   list) can consume them in the bubble phase.
    /// - `pointerType == touch` is skipped entirely so the ScrollView's native
    ///   elastic touch scrolling keeps working untouched.
    /// - The pointer is captured once the drag threshold is crossed, keeping
    ///   subsequent events on the ScrollView even if the pointer leaves the panel.
    /// - Offsets are always clamped (see SetOffset) — raw unclamped values are
    ///   never written.
    /// - e.StopPropagation() is called while dragging so popup backdrops never
    ///   receive a trailing ClickEvent that closes the popup.
    /// - PointerUp/PointerCancel release the capture and reset tracking flags.
    ///
    /// Do NOT modify or fork this helper for view-specific side effects (e.g.
    /// blocking gameplay shortcuts while the ScrollView is interacted with) —
    /// register separate PointerDown/Up/Cancel callbacks after Enable(...);
    /// see BuildCatalogSection.RegisterBuildCatalogInteractionTracking.
    /// </summary>
    public static class ScrollViewDragScroll
    {
        private const float DragThreshold = 8f;

        public static void Enable(ScrollView scrollView, ScrollAxis axis)
        {
            Vector2 pointerStart = Vector2.zero;
            float scrollStart = 0f;
            bool tracking = false;
            bool dragging = false;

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

            scrollView.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.pointerType == UnityEngine.UIElements.PointerType.touch)
                {
                    return;
                }
                pointerStart = e.position;
                scrollStart = CurrentOffset();
                tracking = true;
                dragging = false;
            }, TrickleDown.TrickleDown);

            scrollView.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!tracking)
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
                if (dragging)
                {
                    if (scrollView.HasPointerCapture(e.pointerId))
                    {
                        scrollView.ReleasePointer(e.pointerId);
                    }
                    SetOffset(CurrentOffset());
                    e.StopPropagation();
                }
                tracking = false;
                dragging = false;
            }, TrickleDown.TrickleDown);

            scrollView.RegisterCallback<PointerCancelEvent>(e =>
            {
                if (scrollView.HasPointerCapture(e.pointerId))
                {
                    scrollView.ReleasePointer(e.pointerId);
                }
                tracking = false;
                dragging = false;
            }, TrickleDown.TrickleDown);
        }
    }
}
