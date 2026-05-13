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

Use the shared helper `FS1.Core.UI.ScrollViewDragScroll.Enable(scrollView, axis)` after querying the ScrollView. The helper handles pointer capture, threshold, clamping, `StopPropagation`, and reset — do not roll your own.

```csharp
using FS1.Core.UI;
// ...
ScrollViewDragScroll.Enable(myScrollView, ScrollAxis.Horizontal); // or Vertical
```

Reference call sites:
- Vertical: `FS1/Assets/Scripts/Views/Main/ProductionPopupView.cs` (`panelRecipes`, `panelCompanions`)
- Horizontal: `FS1/Assets/Scripts/Views/Main/Sections/BuildCatalogSection.cs` (`buildCatalogItemScroll`)

If you need view-specific side effects (e.g. blocking gameplay shortcuts while the ScrollView is being interacted with), register **separate** PointerDown/Up/Cancel callbacks after `Enable(...)`. Do not modify the helper or fork it. See `BuildCatalogSection.RegisterBuildCatalogInteractionTracking` for the pattern.

The helper's behavior:

1. Registers `PointerDownEvent`, `PointerMoveEvent`, `PointerUpEvent`, `PointerCancelEvent` at `TrickleDown.TrickleDown`.
2. Skips `pointerType == touch` so native elastic touch scrolling keeps working.
3. Captures the pointer once a drag threshold is crossed — keeps subsequent events on the ScrollView even if the pointer leaves the panel.
4. Clamps `scrollOffset` to `[0, contentContainer.size - contentViewport.size]`. Never sets raw unclamped values (an under-filled ScrollView would over-scroll forever).
5. Calls `e.StopPropagation()` while dragging so popup backdrops never receive a trailing `ClickEvent` that closes the popup.
6. Releases the pointer and resets tracking flags on `PointerUpEvent`/`PointerCancelEvent`.

### When reopening a cached popup that contains a ScrollView

`ScrollView.scrollOffset` persists across open/close cycles because popups are cached prefab instances. In `OnPopupOpened()`, after rebuilding the content, reset:

```csharp
if (scrollView != null) scrollView.scrollOffset = Vector2.zero;
```

If the ScrollView is hidden by tab switching, reset on the panel after content is built but before display state changes.
