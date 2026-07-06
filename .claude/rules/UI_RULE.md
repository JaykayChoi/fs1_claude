---
paths:
  - "FS1/Assets/Scripts/Views/**/*.cs"
  - "FS1/Assets/Scripts/Core/Navigation/**/*.cs"
  - "FS1/Assets/Scripts/Core/Popup/**/*.cs"
  - "FS1/Assets/Scripts/Factories/**/*.cs"
---

# Navigation, HUD, Popup

## Scene flow

**Bootstrap → Login → Homestead ↔ Ocean**, plus **PortScene** — a UI-only port screen entered from Ocean (port click / popup-enter) or Homestead (the ocean button when the fleet is parked at an enterable non-homestead port). PortScene's root HUD is the existing Port HUD.

Scene transitions go through `IGameSceneService` (`LoadLogin` / `LoadHomestead` / `LoadOcean` / `LoadPortAsync`). `SceneManager.LoadScene` direct calls only inside `BootstrapController` and `GameSceneService` itself.

## Persistent HUD ownership

`HudChromeView`, `HomesteadHud`, `OceanHud`, `BottomTrayView`, `PortHudView`, `PopupManager`, `HudManager`, `ToastMsg` are **prefab assets** owned by `ProjectLifetimeScope`. They are never placed directly in gameplay scenes as scene GameObjects; doing so causes duplicate-instance bugs and breaks the DI graph. Each gameplay scene has a thin scene-root `HudViewBase` (`HomesteadHud`/`OceanHud` with empty UXML; `PortHudView` paints the port bg) managed by `HudManager`; `HudChromeView` is the always-on VISUAL chrome layer those roots drive via `OnEnterHud` → `PushBase`. The gameplay HUD structure (always-on chrome + thin scene roots + shared tray + the flag mechanism) is documented in `HUD_COMPOSITION.md`.

- `ToastMsg` is instantiated immediately in `RegisterBuildCallback` (no CMS dependency).
- The HUD prefabs (`HudChromeView` / `HomesteadHud` / `OceanHud` / `BottomTrayView` / `PortHudView` / `MailHudView` / `PopupManager` / `HudManager`) are registered by `ProjectLifetimeScope` and instantiated lazily by `PersistentHudCoordinator` (entry point, `Core/DI/`) on the first `HomesteadScene` / `OceanScene` load. The login-reveal and MQ1-cinematic deferral paths, resolve order, the per-scene `SetRoot(sceneHud)` + `OnEnter`, and the `activeSceneChanged` swap are documented in that class's comments. `PortScene` roots `PortHudView` via `PortHudService.Open` on the swap (see `HUD_COMPOSITION.md`).
- Safe area is centralized: `SafeAreaDriver` (`ITickable` entry point) polls `Screen.safeArea` + `Screen.orientation` and writes `SafeAreaState`; `HudChromeView` and `BottomTrayView` subscribe and apply the insets. No `GeometryChangedEvent` safe-area path.
- The per-scene non-visual responsibilities (base-entry `PushBase` + world facility-click routing + bottom-tray shortcut) live on each scene's thin root HUD (`HomesteadHud`/`OceanHud`) in `OnEnterHud`/`OnLeaveHud`; the coordinator drives them via `SetRoot` + `OnEnter`/`OnLeave`.
- `DialogueOverlayView` and `TutorialGuideOverlayView` are also persistent prefabs owned by `ProjectLifetimeScope`, eager-resolved hidden at boot on their own UIDocuments (sortingOrder ladder: CLIENT_RULE §13).
- They MUST NOT be resolved during `RegisterBuildCallback`, because they should not appear over BootstrapScene/LoginScene.
- Each prefab is registered with `RegisterComponentInNewPrefab(prefab, Lifetime.Scoped).DontDestroyOnLoad()`, and all share one `PanelSettings` asset.
- Create dependencies before dependents when resolving persistent HUD. See `HUD_COMPOSITION.md`'s "Scene → root-HUD routing" section for the exact resolve order (single source — do not duplicate the order here).
- The single ESC/back driver is `HudInputDriver` (`ITickable`), not any HUD's `Update`. Each scene's root HUD `OnBackRequested` returns `bottomTray.OnBackRequested()`, so an open tray closes on ESC through the normal `HudManager.HandleBackButton` chain — no special rootless fallback (every scene has a root).

## In-scene HUD (`HudManager`)

Manages full-screen HUD transitions:

```csharp
public sealed class HudManager : MonoBehaviour
{
    public void SetRoot(HudViewBase root);
    public void NavigateTo(HudViewBase target);
    public bool GoBack();
    public bool HandleBackButton();
    public void ForceCloseAll();
    public bool CanGoBack { get; }
}
```

Every navigable HUD view inherits `HudViewBase`. Override hooks:
- `OnEnterHud(object shortcut)` — restore state (`null` = fresh entry).
- `OnLeaveHud()` — return shortcut for state preservation.
- `OnBackRequested()` — return `true` to consume back internally.
- `OnLocaleChanged()` — refresh CMS-text-derived UI.

Visibility is managed via `rootVisualElement.style.display` (not `SetActive`).

## Popups (`PopupManager`)

```csharp
public sealed class PopupManager : MonoBehaviour
{
    public void RegisterPopup(PopupViewBase popup);
    public void UnregisterPopup(PopupViewBase popup);
    public bool HandleBackButton();
    public void ForceCloseAll();
    public bool HasOpenPopups { get; }
}
```

Every popup view inherits `PopupViewBase`:
- UXML: root's first child is `<block>__backdrop` (click → close); backdrop's first child is `<block>__panel` (StopPropagation).
- `root`/`backdrop`/`panel` are lazy-located on the first `OpenPopup()` call.
- `OpenPopup()` shows + registers; `RequestClose()` hides + unregisters.
- `OpenPopupAsync()` returns `UniTask<bool>` for confirmation dialogs. The awaiter never hangs: destroying the popup cancels it, and re-opening cancels the previous pending awaiter (contract comments in `PopupViewBase`). Subclasses that declare `OnDestroy` must `override` and call `base.OnDestroy()`.
- `OnLocaleChanged()` only fires while the popup is open.
- `PopupViewBase` receives `PopupManager` through VContainer injection. It must not use `FindAnyObjectByType<PopupManager>()`.

### Popup creation pattern (Factory)

Popups that take runtime arguments are NEVER created by Views directly.

1. Popup `View` exposes `Bind(viewModel)` and `OpenPopup()`.
2. `XxxViewModelFactory` creates a fresh ViewModel per open call.
3. `XxxFactory` injects `IObjectResolver` + prefab + ViewModelFactory, lazily instantiates/caches the View, creates/binds the ViewModel, then opens the popup.
4. Callers only call `factory.Open(arg)`.

Cached popup Views created by singleton factories must be instantiated under a persistent UI root or explicitly marked `DontDestroyOnLoad`. Do not let a singleton factory cache a scene-owned popup instance unless the factory clears the cache on scene unload.

Factory-created ViewModels that are not registered in VContainer must be disposed by the owning View or Factory when rebinding, closing, or destroying the View.

### Popup UXML structure

```xml
<ui:VisualElement name="my-popup__backdrop" class="popup__backdrop">
    <ui:VisualElement name="my-popup__panel" class="my-popup__panel">
        ...
    </ui:VisualElement>
</ui:VisualElement>
```

Popup prefabs are registered as **assets** on `ProjectLifetimeScope` via `RegisterInstance(prefab)`. Factories decide when to instantiate. Never instantiate a popup with `Object.Instantiate(prefab)` from a View.

### Popup Factory pattern

- **Parameterless popups**: Use `PopupFactory<TView>` (`Factories/PopupFactory.cs`). No dedicated factory class needed — just register `PopupFactory<MyPopupView>` as singleton in DI and inject it.
- **Parameterized popups** (Open takes arguments): Create a dedicated `XxxPopupFactory` class with the custom `Open(...)` signature (e.g. `ProductionPopupFactory`, `PortPopupFactory`).

USS: `.popup__backdrop` MUST use `position: absolute; left/right/top/bottom: 0;`.

### Shared confirm dialog (`ConfirmPopupView` + `ConfirmPopupFactory`)

`ConfirmPopupView` (`Views/Login/ConfirmPopupView.cs`, UXML/USS `UI/Login/confirm-popup.{uxml,uss}`) is the shared themed two-button confirmation popup — a full-width dark band with a fixed gold `CONFIRM REQUIRED` tag, a two-line question box, and two buttons. Reuse it for any "are you sure?" prompt rather than authoring a bespoke confirm popup. Inject the ungated singleton `ConfirmPopupFactory` (registered in `ProjectLifetimeScope`, works in every scene/build) and call:

```csharp
confirmPopupFactory.Open(
    "Delete this save? This cannot be undone.",
    onConfirm: () => DoDelete(),
    onCancel:  null,            // optional; backdrop / ESC also invoke onCancel
    confirmText: "Delete",      // defaults to "확인"
    cancelText:  "Cancel");     // defaults to "취소"
```

- **Callback API, returns void.** `onConfirm` fires on the confirm button; `onCancel` fires on the cancel button, a backdrop click, or back/ESC. Both callbacks are optional.
- **Acknowledge variant:** `confirmPopupFactory.OpenAcknowledge(heading, message, buttonText = "OK")` returns `UniTask` and shows a single-button notice (cancel hidden); the `heading` is shown in the tag slot. Used for messages the player can only dismiss.
- The question box reserves two lines and auto-shrinks longer text to fit — mechanics in the `ConfirmPopupView.FitQuestionText` doc comment.
- Button/label text is passed per-open as plain strings (pre-localization); a single cached instance serves every prompt. The `CONFIRM REQUIRED` tag is fixed (the acknowledge variant overrides it).
- It is a `PopupViewBase`; `ConfirmPopupFactory` lazily instantiates it via `IObjectResolver.Instantiate`, marks it `DontDestroyOnLoad`, and `HideUntilOpened()`. `SaveListPopupFactory` / `SaveListView` are the reference consumers (delete confirm + acknowledge).

## Shared Styles (`common.uss`)

`UI/Common/common.uss` is the single source of truth for design tokens and shared utility classes. Every UXML imports it, so all tokens and classes cascade to all UIDocuments.

### Before writing new styles

When creating or modifying a UI component, **always read `common.uss` first** and check for existing tokens (colors, surfaces, borders) and utility classes (scrollbar, backdrop, close button, etc.) that fit the need. Reuse what exists; only add a new token or class when nothing in `common.uss` covers the intent.

### Token rules

- **Always use `var(--token)`** in USS instead of hardcoding hex/rgba values.
- **HUD token overrides**: `hud-shared.uss` overrides some tokens on `.main-hud` (e.g. `--ink` for pure white, brighter `--ink-dim`). Each gameplay-HUD root (`HudChromeView`, `BottomTrayView`, `PortHudView`) carries the `main-hud` class so the overrides cascade within those documents.
- **Popups and separate UIDocuments** inherit the `common.uss` `:root` defaults automatically. Do not redeclare tokens in popup USS files.
- When adding a new color, add it to `common.uss` `:root` first.
- **Every UXML must include `common.uss`** as its first `<ui:Style>`: `<ui:Style src="../Common/common.uss" />`. Without this, `var()` references resolve to default/black and text becomes invisible.

## Text Outline (Unity 6)

USS properties for text floating over game backgrounds without card/panel behind it:

```uss
-unity-text-outline-width: 4px;
-unity-text-outline-color: #1a0e04;
text-shadow: 0 2px 0 rgba(0, 0, 0, 0.35);
```

Tiers: **Heavy (3-4px)** for primary HUD text, **Medium (2px)** for secondary labels, **Light (1-1.5px)** for chat. Omit for text on solid backgrounds. Always pair with `text-shadow`. Outline width must be less than font asset's SDF atlas padding in texels — if 4px clips, fall back to 3px.

## Border lines — never let them break up

A visible border (`border-width`) **MUST be at least 2px**. A 1px border renders as a
sub-pixel line and visibly breaks up / disappears in places at the editor Game-view's 0.5x
zoom and at some device scales. Use **2px** for inner frames / dividers and **3px** for the
main panel/modal outline that must read as one solid line.

- Never author a `border-width: 1px` for a line the player should see. If a hairline look is
  wanted, achieve it with color/opacity at 2px, not by thinning to 1px.
- Beware: `overflow: hidden` combined with `border-radius` can clip an element's **own** border
  at the rounded corners, so the corners look cut off even at 2px+. If a rounded, clipped
  element's border breaks only at the corners, move the visible border onto a non-clipping
  wrapper (or drop `overflow: hidden` there) rather than thickening the border further.

## Section sizing must be stable — fixed by default

A section's size (width and height) **MUST NOT change with its content** — text length, item
count, or state (idle / active / building / loading / …). A section that grows or shrinks as its
content changes makes the whole layout jump and is treated as a bug.

- Author every section at fixed 1920-reference sizes (UI_TOOLKIT.md §1) and **reserve space for
  the maximum expected content**: a fixed N-slot row (render the real items, leave the unused
  slots as empty reserved space), a fixed-height footer/panel that fits every state without
  clipping, a fixed-`width` button (never `min-width`, which grows with the label).
- State blocks that swap in the same spot (e.g. idle / building / done footers) must all fit the
  **same fixed box**, so switching state never resizes the container.

**This is a strong default, not an absolute ban.** If a situation genuinely requires a
content-driven / variable size, **ASK the user first** and get approval before implementing it —
never silently make a section resize by content or state.

## Back-button priority (in `HudInputDriver.Tick`)

The single ESC/back driver is `HudInputDriver` (`ITickable`, registered as an entry point in `ProjectLifetimeScope`) — not any HUD's `Update`.

0. If `IsShortcutBlocked` (aggregated multi-key lock: dialogue open, build placement, MQ1 cinematic) → the whole chain is inert
1. `PopupManager.HandleBackButton()` → close topmost popup
2. `HudManager.HandleBackButton()` → run `OnBackRequested()` then `GoBack()`
3. `viewModel.ToggleMenu()` → default
