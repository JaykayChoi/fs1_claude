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
