---
paths:
  - "**/*.uxml"
  - "**/*.uss"
---

# UI Toolkit Rules

## ScrollView

This project requires **mouse drag-to-scroll** on every ScrollView (in addition to mouse wheel, scrollbar drag, and touch). UI Toolkit's `ScrollView` does not natively support mouse-drag-to-scroll — it follows web/HTML semantics where mouse interacts with scrollbars and wheel only, while touch drags content. UGUI's `ScrollRect` is the opposite (treats all pointers identically) — that legacy behavior is what we replicate via a small custom handler.

### When adding a ScrollView

**UXML — required:**

Add `touch-scroll-type="Elastic"` to every `<ui:ScrollView>` element.

```xml
<ui:ScrollView name="my-feature__list" class="my-feature__list" touch-scroll-type="Elastic" />
```

This enables native elastic bounce-back on touch input.

**C# — required:**

After querying the ScrollView, attach the drag-scroll handler in the View's setup code. The handler must:

1. Register `PointerDownEvent`, `PointerMoveEvent`, `PointerUpEvent`, `PointerCancelEvent` on the ScrollView at **`TrickleDown.TrickleDown`**.
2. First line of `PointerDownEvent` handler:
   ```csharp
   if (e.pointerType == UnityEngine.UIElements.PointerType.touch) return;
   ```
   Without this, the handler steals touch input from the native elastic scrolling.
3. On `PointerMoveEvent` once a drag threshold is crossed, call `scrollView.CapturePointer(e.pointerId)` so subsequent events route here even when the pointer leaves the panel.
4. Compute `scrollOffset` clamped to `[0, contentContainer.layout.height - contentViewport.layout.height]` (vertical) or the horizontal equivalent. **Never set raw unclamped values** — an under-filled ScrollView would allow infinite over-scroll that never recovers.
5. Call `e.StopPropagation()` on `PointerMoveEvent` and `PointerUpEvent` while dragging so a popup backdrop never receives a trailing `ClickEvent` that closes the popup.
6. Reset `tracking` / `dragging` flags on `PointerCancelEvent` and `PointerCaptureOutEvent`.

Reference implementations:

- Vertical: `FS1/Assets/Scripts/Views/Main/ProductionPopupView.cs` → `EnableDragScroll(ScrollView)`
- Horizontal: `FS1/Assets/Scripts/Views/Main/MainView.cs` → `SetupDragScroll(ScrollView)`

Copy the appropriate one and adapt; do not invent a new handler shape.

### When reopening a cached popup that contains a ScrollView

`ScrollView.scrollOffset` persists across open/close cycles because popups are cached prefab instances. In `OnPopupOpened()`, after rebuilding the content, reset:

```csharp
if (scrollView != null) scrollView.scrollOffset = Vector2.zero;
```

If the ScrollView is hidden by tab switching, reset on the panel after content is built but before display state changes.
