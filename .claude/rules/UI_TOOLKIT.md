---
paths:
  - "**/*.uxml"
  - "**/*.uss"
  - "FS1/Assets/Scripts/Views/**/*.cs"
  - "FS1/Assets/Scripts/UI/**/*.cs"
---

# UI Toolkit Rules

## 1. Resolution & Screen Setup

- **Reference resolution**: 1920×1080 (16:9, landscape). Landscape auto-rotation only; portrait disabled.
- **Safe area**: apply insets to the root `VisualElement` on mobile.

### PanelSettings

| Property | Value |
|---|---|
| Scale Mode | Scale With Screen Size |
| Reference Resolution | 1920 × 1080 |
| Screen Match Mode | Match Width Or Height |
| Match | 0.5 |

Use a single shared `PanelSettings` asset across all UIDocuments unless an override is genuinely needed.

### Aspect-ratio support

| Ratio | Example | Note |
|---|---|---|
| 16:9 | 1920×1080 | Primary target |
| 16:10 | 1920×1200 | Slightly taller |
| 21:9 | 2560×1080 | Ultra-wide — add side margins |
| 18:9 | 2160×1080 | Mobile landscape |

Use `flex-grow`, `flex-shrink`, and `%`-based sizing. Critical gameplay UI must remain visible at every supported ratio. Test at minimum 16:9 and 21:9.

---

## 2. UXML & USS Guidelines

### UXML — minimal example

```xml
<ui:UXML xmlns:ui="UnityEngine.UIElements">
    <ui:VisualElement name="inventory" class="screen">
        <ui:VisualElement name="inventory__header" class="header">
            <ui:Label name="inventory__title" text="Inventory" class="header__title" />
        </ui:VisualElement>
    </ui:VisualElement>
</ui:UXML>
```

Naming: BEM `block__element--modifier`.
- `name` attribute → BEM `block__element` (used by `Q<>()`).
- `class` attribute → BEM with modifier (used by USS).

**Never write `--` inside a UXML `<!-- -->` comment** (XML forbids it; BEM modifier
names contain it — refer to those by description, not verbatim). Unity imports the
ill-formed file as an **empty VisualTreeAsset with NO console error**, so the
document silently renders nothing at runtime.

### USS rules

- One `.uss` per matching `.uxml` (same file name). Shared styles in `UI/Common/common.uss`.
- Prefer `flex` layout; avoid `position: absolute` outside popups/overlays.
- Use USS variables for theme tokens (color, spacing, font size, radius).
- Units: `px` for fixed sizes, `%` for responsive sizes.

### USS variables (theme tokens, defined in `UI/Common/common.uss`)

`--color-primary/secondary/bg/text/text-dim`, `--font-size-s/m/l/xl`, `--spacing-s/m/l/xl`, `--radius-s/m/l`.

### USS vs CSS gotchas

- **Pill shape**: do not use `border-radius: 9999px` (renders as ellipse). Use exact `border-radius: height/2`.
- **No `linear-gradient()`**: USS does not support gradients. Apply `Texture2D` via `style.backgroundImage`.
- **Button defaults**: when overriding, reset with `.unity-button { border-width: 0; background-image: none; }`.
- **`gap` unstable on `Button`**: use `margin-left` on children instead.

### Transitions via USS classes (GPU-accelerated)

Screen push/pop: 0.25–0.35s. Popup open/close: 0.2–0.3s. Toast: 0.26s enter / duration / 0.26s exit.

```css
.screen--entering { opacity: 0; translate: 50px 0;
    transition: opacity 0.3s ease-out, translate 0.3s ease-out; }
.screen--visible  { opacity: 1; translate: 0 0; }
.screen--exiting  { opacity: 0; translate: -50px 0;
    transition: opacity 0.2s ease-in, translate 0.2s ease-in; }
```

---

## 3. ScrollView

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

---

## 4. Performance

### UI Toolkit

- Avoid deep nesting (>5 levels).
- Use `display: none` / `.hidden` instead of removing/re-adding elements.
- Cache `Q<>()` results when `UIDocument.rootVisualElement` is available; otherwise initialize lazily in `Start()` / `OnEnable()`.
- Prefer USS transitions over C# tweens for opacity/translate/scale (GPU).

### ListView virtualization

```csharp
itemList.makeItem = () => itemTemplate.Instantiate();
itemList.bindItem = (element, index) =>
{
    var item = viewModel.Items.Value[index];
    element.Q<Label>("item__name").text = item.Name;
    element.Q<Label>("item__count").text = item.Count.ToString();
};
itemList.itemsSource = viewModel.Items.Value;
itemList.fixedItemHeight = 80;
itemList.selectionType = SelectionType.Single;
```

- Always set `fixedItemHeight` for consistent virtualization.
- Keep the `makeItem` template simple (<20 elements).
- Minimize allocations in `bindItem`.
- Test scrolling at 500+ items.

### Sprite atlases

- Group by feature (1 atlas per major feature). Max 2048×2048.

### UGUI world space

- Pool spawned UI. Disable `Raycast Target` on non-interactive elements. Separate dynamic/static onto different canvases.

---

## 5. Verification via unity-cli

`unity-cli screenshot` does not capture UI Toolkit (separate overlay). In Play mode, use `unity-cli exec` to query `resolvedStyle`:

```bash
unity-cli exec --usings "UnityEngine.UIElements" "
var root = GameObject.Find(\"UI\").GetComponent<UIDocument>().rootVisualElement;
var btn = root.Q<Button>(\"main-hud__menu-button\");
return $\"{btn?.resolvedStyle.width}x{btn?.resolvedStyle.height}\";"
```

Verify position, size, color, backgroundImage, opacity, display, visibility.

---

## 6. Checklist — New UI Feature

- [ ] Choose framework (UI Toolkit by default; UGUI for world space).
- [ ] Create UXML + matching USS under `UI/{Feature}/`.
- [ ] Create ViewModel under `ViewModels/{Feature}/` (pure C#, interface-based dependencies).
- [ ] Create View Controller under `Views/{Feature}/` (MonoBehaviour + UIDocument). Use `[Inject] Construct(...)`. Do not use `FindAnyObjectByType`, `Container.Resolve`, or `Object.Instantiate`.
- [ ] If the feature affects gameplay state: add `IReadOnlyXxxState` + `IXxxState` + `IXxxService` in `Models/Application/`. Reuse `IGameplayInputBlockState` blocker keys.
- [ ] If the feature has scene-bound side effects: add a `XxxBinder` MonoBehaviour to the relevant scene and register it via `RegisterComponentInHierarchy<T>()`.
- [ ] Register ViewModel/factories in `ProjectLifetimeScope`. Persistent Views: prefab + `RegisterComponentInNewPrefab(...).DontDestroyOnLoad()`. Popup prefabs: `RegisterInstance(prefab)` + Factory.
- [ ] If the feature has a new scene: create `{Scene}LifetimeScope`, set `parentReference.TypeName = "FS1.Core.DI.ProjectLifetimeScope"`.
- [ ] Bind in `Awake()` / `Start()`, unbind in `OnDestroy()`.
- [ ] Never call `Dispose()` on VContainer-managed ViewModels from a View.
- [ ] Dispose factory-created ViewModels when rebinding, closing, or destroying the owning View.
- [ ] Override `OnLocaleChanged()` if the View uses CMS text.
- [ ] Use BEM in UXML names + USS classes.
- [ ] Test at 16:9 + 21:9.
- [ ] Verify ListView virtualization with 500+ items where applicable.
