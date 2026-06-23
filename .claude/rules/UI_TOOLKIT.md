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
- **Safe area**: use `FS1.Core.UI.SafeArea`. `GetInsetsInPanelUnits(panel, …)` returns the `Screen.safeArea` insets converted to panel units (via `RuntimePanelUtils.ScreenToPanel` + manual Y-flip); `ApplyAsPadding(root, panel)` writes them as padding for flex-root HUDs. It is a pure calculator (no scheduler) — call it from the host's `GeometryChangedEvent`, and if you re-apply padding there, guard with a last-applied-insets cache to avoid a relayout loop (see `MainView`). Caveats:
  - `Screen.safeArea` reports display **cutouts** (notch / camera punch-hole), NOT curved/"waterfall" edges — on a curved-edge phone the bottom/side curve typically reports a **zero** inset, so safe-area cannot move content off a curve.
  - With Scale-With-Screen-Size + **Match 1.0 (height-match)** the panel coordinate space height is **always 1080**; the **width grows** with the aspect ratio (≈2280×1080 on a 19:9 screen, 2560×1080 on 21:9). Vertical layouts authored at 1080 (absolute `top`/`bottom`, fixed heights) are therefore pixel-stable on every device. For **horizontal** placement do **not** assume a 1920-wide panel — center, anchor with `right`/`left` to an edge, or read the actual panel width (`panel.visualTree.layout`); an element at absolute `left: 1700` sits far from the right edge on a wide screen (see `PrologueOverlay.ApplyResponsiveReferencePoint`).

### PanelSettings

| Property | Value |
|---|---|
| Scale Mode | Scale With Screen Size |
| Reference Resolution | 1920 × 1080 |
| Screen Match Mode | Match Width Or Height |
| Match | 1.0 (match height) |

**Why height-match (1.0):** the game is landscape-only with a 16:9 minimum aspect, and the whole UI is authored against the fixed 1080 design height. Locking the scale to height keeps every device on the exact 1080 vertical layout — absolute `top`/`bottom` positions and fixed heights stay pixel-identical across all aspect ratios (no drift, no overlap). Wider screens only gain horizontal side-room, which centered / edge-anchored layouts absorb. Because the minimum aspect is 16:9, the panel width never shrinks below 1920.

Use a single shared `PanelSettings` asset across all UIDocuments unless an override is genuinely needed.

### Aspect-ratio support

| Ratio | Example | Note |
|---|---|---|
| 16:9 | 1920×1080 | Primary target |
| 16:10 | 1920×1200 | Slightly taller |
| 21:9 | 2560×1080 | Ultra-wide — add side margins |
| 18:9 | 2160×1080 | Mobile landscape |

Use `flex-grow`, `flex-shrink`, and `%`-based sizing. Critical gameplay UI must remain visible at every supported ratio. Test at minimum 16:9 and 21:9.

### Sizing rules — author at 1920, never compute pixels at runtime

Element sizes are **authored against the 1920×1080 reference** (fixed `px` in USS, or `%`/flex). `PanelSettings` (Scale-With-Screen-Size, **Match 1.0** — height-locked to 1080) does the device scaling — that is the **only** thing that adapts size to the screen. Do not re-implement responsive sizing in C#.

**DON'T — compute an element's size from the screen/container at runtime:**

```csharp
// ❌ WRONG: reading a container/screen dimension to derive and SET element pixel sizes.
float w = container.contentRect.width;          // or resolvedStyle.width, Screen.width, worldBound
float cell = (w - chrome) / columns;            // "responsive" layout PanelSettings should handle
cell.style.width = cell; cell.style.height = cell;
```

This duplicates what PanelSettings already does, drifts from the 1920 design, and produces values that differ per resolution (a real bug we hit in the storage popup). If a panel/grid needs N columns, give the **panel a fixed width** and the **cells a fixed `px`** at 1920 — the math is done once, in USS, by you.

**Square elements** (no `aspect-ratio` in UI Toolkit): set a fixed `width` **and** `height` to the same `px` (e.g. `width: 122px; height: 122px;`). Never compute one from the other at runtime.

**DO — `resolvedStyle` / `contentRect` / `worldBound` are fine for *position / measurement / scroll / masking*, NOT for deciding an element's size:**

| Use of a resolved/measured rect | Verdict |
|---|---|
| Anchor a tooltip/popup at a click point; place a mask hole over a target element | ✅ OK (positioning) |
| Safe-area insets (`FS1.Core.UI.SafeArea`), drag-scroll offset clamp (`ScrollViewDragScroll`) | ✅ OK (sanctioned helpers) |
| Auto-shrink text to fit N lines (`MeasureTextSize`); progress-bar `Length.Percent(value)` | ✅ OK (measurement / data-driven %) |
| A **reusable control scaling its own internals to its own assigned (fixed-1920) size** (e.g. `ItemIconView` sizing its grade bar/count to the slot it was given) | ✅ OK (self-contained; it is NOT computing its size from the screen) |
| Computing a panel/cell/grid element's **width/height from the screen or a parent's resolved size** | ❌ Forbidden — author it at 1920 instead |

**Self-check before writing `someElement.style.width = …` / `.height = …` in C#:** *"Can I just put a fixed 1920-reference `px` (or `%`/flex) in USS instead?"* If yes, do that. Only set sizes in C# for genuinely dynamic content (progress %, a control adapting to its own given box, a mask following a target).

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
- **No whole-UI `scale` magnify**: never put a `scale:` transform on a panel/root to enlarge a UI that was authored at smaller `px`. A `scale` multiplies EVERY descendant — including shared components like `.common__close-btn` — so a shared 60px element renders at `60 × scale` and no longer matches the same component in unscaled UIs. Author every element at the real 1920×1080 reference sizes instead (see §1 "Sizing rules"). `scale` IS fine for **transient effects** (hover grow, screen push/pop, toast). The one existing exception is `port-popup-view.uss` `.port-popup__panel { scale: 1.8 }`; because of it, the port popup must keep a per-popup counter-override on the shared close (`.common__close-btn.port-popup__close-button { width: 33.33px }` = 60 ÷ 1.8) so the close renders ~60px instead of 108px — do NOT replicate this magnify pattern in new UIs.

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

This project requires **mouse drag-to-scroll** on every ScrollView (in addition to mouse wheel, scrollbar drag, and touch). UI Toolkit's `ScrollView` does not natively support it (web semantics: mouse = scrollbar/wheel only); we replicate the legacy UGUI `ScrollRect` behavior via a shared helper.

### When adding a ScrollView

- **UXML — required**: add `touch-scroll-type="Elastic"` to every `<ui:ScrollView>` element (enables native elastic bounce-back on touch; the helper deliberately skips touch pointers for this — see the `ScrollViewDragScroll.cs` header). Live examples to copy: `UI/Main/main-view.uxml`, `UI/Chat/chat-popup-view.uxml`, `UI/Ocean/port-popup-view.uxml`.
- **C# — required**: after querying the ScrollView, call `FS1.Core.UI.ScrollViewDragScroll.Enable(scrollView, ScrollAxis.Horizontal /* or Vertical */)`. The helper handles pointer capture, drag threshold, offset clamping, `StopPropagation`, and reset — do not roll your own, and do not modify or fork the helper. Behavior contract + rationale: comments in `FS1/Assets/Scripts/Core/UI/ScrollViewDragScroll.cs`.
- View-specific side effects (e.g. blocking gameplay shortcuts while the ScrollView is being interacted with): register **separate** PointerDown/Up/Cancel callbacks after `Enable(...)` — see `BottomTraySection.RegisterBottomTrayInteractionTracking` for the pattern.

Reference call sites:
- Vertical: `FS1/Assets/Scripts/Views/Main/ProductionPopupView.cs` (`panelRecipes`, `panelCompanions`)
- Horizontal: `FS1/Assets/Scripts/Views/Main/Sections/BottomTraySection.cs` (`bottomTrayItemScroll`)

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
