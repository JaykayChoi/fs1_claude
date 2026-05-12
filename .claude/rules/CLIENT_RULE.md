---
paths:
  - "**/*.cs"
  - "**/*.csx"
  - "**/*.uxml"
  - "**/*.uss"
---

# FS1 Client Architecture & UI Guide

> Single source of truth for the FS1 Unity client. Update this file whenever an architectural, layering, or UI rule changes.

## 1. Project Overview

* **Engine**: Unity 6 (C#)
* **Architecture**: MVVM with an Application layer (View / ViewModel / Application Service / Application State / Store)
* **DI**: VContainer (BootstrapScene + DontDestroyOnLoad pattern)
* **UI**: UI Toolkit (UXML/USS) + UGUI (world-space only)
* **Server**: HTTP/REST through `ILobbyClient` (DI'd, extends `NetworkClientBase`). `HttpTransport` for low-level requests (`UnityWebRequest` + Newtonsoft.Json)
* **Async**: UniTask (`Cysharp.Threading.Tasks.UniTask`) — `Task` not used in new code
* **Static data**: CMS pipeline (Excel → generated `FS1.Cms.*`)
* **Reactive primitive**: in-house lightweight `ReactiveProperty<T>` (`FS1.Core.Base`). Not a real Rx. Migrate to R3 only when stream operators or composition become necessary.

---

## 2. Folder Structure

```
Assets/Scripts/
├── Core/             # ViewModelBase, ReactiveProperty, DI scopes, HudManager, PopupManager, ToastMsg
│   BootstrapController.cs
├── Models/           # Stores (AccountStore, FacilityStore, ItemStore, CrewStore) + Application/ (state + services)
├── ViewModels/       # Per-feature ViewModels (pure C#) + ViewModelFactories
├── Views/            # View controllers (MonoBehaviour + UIDocument)
├── Factories/        # Popup / view factories invoked by other Views
├── UI/               # UXML + USS (per-feature; shared in Common/)
├── Game/             # Gameplay systems (World, Player, Camera, Island, Debug)
├── Cms/              # Generated tables + hand-written CmsProvider/CmsEx
├── Network/          # ClientNetwork, transport, protocol DTOs
├── Test/             # Integration + unit tests
└── Editor/           # Editor tools, importers
```

---

## 3. Architecture & Layering

```
                         ┌────────────── Store / CMS
                         │
View  →  ViewModel  →  Application Service
                         │
                         └────────────── Application State
                                             ↑
                                             │ subscribe / read
Scene Object  ←  Scene Binder  ─────────────┘
```

Summary:

```
UI Flow:
View → ViewModel → Application Service → Application State / Store / CMS

Scene Flow:
Application State → Scene Binder → Scene Object
```

### Layer responsibilities

| Layer | Owns | Allowed | Forbidden |
|-------|------|---------|-----------|
| **View** (MonoBehaviour + UIDocument) | UI Toolkit elements, event bindings | Query elements, subscribe to ViewModel `ReactiveProperty`, call ViewModel methods | Business logic, `Container.Resolve`, `FindAnyObjectByType<LifetimeScope>`, direct gameplay object access |
| **ViewModel** (pure C#) | UI presentation state | Constructor-inject Stores, read-only Application State, Application Services. Expose `ReactiveProperty<T>` for View-owned presentation state, or `IReadOnlyReactiveProperty<T>` when delegating. Call Application Services. | Holding `MonoBehaviour` references, UI Toolkit types, manipulating gameplay objects, owning global UI-mode state that affects gameplay |
| **Application Service** (pure C#) | Cross-cutting workflows that mutate multiple states atomically | Compose Application State + Stores. Idempotent `Open` / `Close` / `Apply` style methods. May depend on writable Application State interfaces. | Direct UI access, scene-object access |
| **Application State** (pure C#) | Focused app/client state for one concern | Expose `IReadOnlyReactiveProperty<T>` to readers; expose `Set*` mutation methods through writable interfaces used by Services | Public `ReactiveProperty<T>` setters, references to View/Scene |
| **Store** (pure C#) | Server-state cache + domain operations on that cache | Subscribe to `ClientNetwork` events, expose `IReadOnlyList<T>` slices, expose domain helpers (`HasEnoughMaterials(...)`) | `MonoBehaviour` inheritance, ReactiveProperty for non-server state, knowledge of UI |
| **Scene Binder** (MonoBehaviour) | Adapting Application State to scene-bound objects | `[SerializeField]` scene objects, `[Inject]` read-only Application State, subscribe to state and write to scene objects | Owning state, knowing about ViewModels, knowing about other UI |

### Application State / Service rule

If a UI flag affects **only display** (a panel show/hide), it stays inside the ViewModel as a `ReactiveProperty<T>`.

If a UI flag affects **gameplay** (input lock, camera mode, scene pause, shortcut blocking), it MUST live in an `Application State` and be mutated through an `Application Service`. ViewModels expose it via `IReadOnlyReactiveProperty<T>` delegation; Scene Binders subscribe.

`PlayerController` does not know about `IGameplayInputBlockState`, ViewModels, or UI. `GameplayInputBinder` subscribes to `IReadOnlyGameplayInputBlockState` and writes final values into scene objects such as `PlayerController` and `CameraFollow`.

### Application State read/write interface rule

Application State exposes two interfaces when mutation must be restricted:

- `IReadOnlyXxxState`: read-only properties for ViewModels and Scene Binders.
- `IXxxState`: extends the read-only state with `Set*` mutation methods for Application Services.

ViewModels and Scene Binders should depend on `IReadOnlyXxxState`.  
Application Services may depend on `IXxxState`.

Example naming:

```csharp
IReadOnlyBuildCatalogState
IBuildCatalogState
IReadOnlyGameplayInputBlockState
IGameplayInputBlockState
```

Registration pattern:

```csharp
builder.Register<BuildCatalogState>(Lifetime.Singleton)
    .As<IReadOnlyBuildCatalogState>()
    .As<IBuildCatalogState>()
    .AsSelf();
```

### Multi-key blocker pattern

Global input/camera/shortcut locks use `HashSet<string>` blocker keys (see `GameplayInputBlockState`). Different UIs add their own key (`"BuildCatalog"`, `"Inventory"`, `"Cutscene"`, …); the aggregated bool flips false only when no key remains. Never replace this with a single `bool` even when only one consumer exists today.

### ViewModel lifecycle hooks (`ViewModelBase`)

`InitializeAsync(object parameter)`, `OnAppearing()`, `OnDisappearing()`, `Dispose()`.

### Data binding — `ReactiveProperty<T>`

Lightweight implementation in `Core/Base/`. The `Value` setter only raises `ValueChanged` when the value differs. `Dispose()` clears subscribers. Always expose **`IReadOnlyReactiveProperty<T>`** when the property delegates to or is owned by another layer.

### Network access

`ILobbyClient` is registered in `ProjectLifetimeScope` and must be constructor-injected into ViewModels and Application Services that need network calls. `LobbyClient` extends `NetworkClientBase` (abstract — `SendAsync`, `PublishL2CResponse`, error events).

`ClientNetwork` (legacy singleton) no longer exists. Do not introduce a service locator pattern.

Responses are also published via `NetworkEventBus` (DI'd singleton) for Store subscriptions. Stores implement `IDisposable` and must `Unsubscribe` in `Dispose`. See `Network/NETWORK_API_GUIDE.md`.

### CMS access

Inject `ICmsProvider` (registered as singleton) — never `new CmsProvider()` and never modify generated tables. Use type-safe IDs (`ItemNo`, `FacilityNo`) as-is.

---

## 4. UI Framework Strategy

| UI type | Framework |
|---------|-----------|
| Screen UI (menu, inventory, shop), popups | **UI Toolkit** (default) |
| World-space UI (damage text, health bar) | **UGUI** |
| Heavy animation UI (gacha, card flip) | UGUI or custom |

---

## 5. Resolution & Screen Setup

- **Reference resolution**: 1920×1080 (16:9, landscape). Landscape auto-rotation only; portrait disabled.
- **Safe area**: apply insets to the root `VisualElement` on mobile.

### PanelSettings (UI Toolkit)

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

## 6. UXML & USS Guidelines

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

Naming: BEM `block__element--modifier`. See `CSHARP_CONVENTION.md` "UI Toolkit Naming (UXML/USS)".
- `name` attribute → BEM `block__element` (used by `Q<>()`).
- `class` attribute → BEM with modifier (used by USS).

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

---

## 7. Navigation

### Scene flow

**Bootstrap → Login → Homestead ↔ Ocean**.

Scene transitions should go through a central scene flow service when the scene contains a LifetimeScope or needs DI parent setup.

`SceneManager.LoadScene()` may be used inside `GameSceneService`, `BootstrapController`, or other composition-root/scene-flow code. Views should not call it directly.

### Persistent HUD ownership

`MainView`, `TopBarView`, `PopupManager`, `HudManager`, `ToastMsg` are **prefab assets** owned by `ProjectLifetimeScope`. They are never placed directly in gameplay scenes as scene GameObjects; doing so causes duplicate-instance bugs and breaks the DI graph.

- `ToastMsg` is instantiated immediately in `RegisterBuildCallback` (no CMS dependency).
- `MainView` / `TopBarView` / `PopupManager` / `HudManager` are registered by `ProjectLifetimeScope` and instantiated lazily by `ProjectLifetimeScope.OnSceneLoaded` on the first `HomesteadScene` / `OceanScene` load.
- They MUST NOT be resolved during `RegisterBuildCallback`, because they should not appear over BootstrapScene/LoginScene.
- Each prefab is registered with `RegisterComponentInNewPrefab(prefab, Lifetime.Scoped).DontDestroyOnLoad()`.
- Create dependencies before dependents when resolving persistent HUD. Recommended order: `PopupManager`, `HudManager`, `TopBarView`, then `MainView`.

### In-scene HUD (`HudManager`)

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

### Popups (`PopupManager`)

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
- `OpenPopupAsync()` returns `Task<bool>` for confirmation dialogs.
- `OnLocaleChanged()` only fires while the popup is open.
- `PopupViewBase` receives `PopupManager` through VContainer injection. It must not use `FindAnyObjectByType<PopupManager>()`.

#### Popup creation pattern (Factory)

Popups that take runtime arguments are NEVER created by Views directly.

1. Popup `View` exposes `Bind(viewModel)` and `OpenPopup()`.
2. `XxxViewModelFactory` creates a fresh ViewModel per open call.
3. `XxxFactory` injects `IObjectResolver` + prefab + ViewModelFactory, lazily instantiates/caches the View, creates/binds the ViewModel, then opens the popup.
4. Callers only call `factory.Open(arg)`.

Cached popup Views created by singleton factories must be instantiated under a persistent UI root or explicitly marked `DontDestroyOnLoad`. Do not let a singleton factory cache a scene-owned popup instance unless the factory clears the cache on scene unload.

Factory-created ViewModels that are not registered in VContainer must be disposed by the owning View or Factory when rebinding, closing, or destroying the View.

#### Popup UXML structure

```xml
<ui:VisualElement name="my-popup__backdrop" class="popup__backdrop">
    <ui:VisualElement name="my-popup__panel" class="my-popup__panel">
        ...
    </ui:VisualElement>
</ui:VisualElement>
```

Popup prefabs are registered as **assets** on `ProjectLifetimeScope` via `RegisterInstance(prefab)`. Factories decide when to instantiate. Never instantiate a popup with `Object.Instantiate(prefab)` from a View.

USS: `.popup__backdrop` MUST use `position: absolute; left/right/top/bottom: 0;`.

### Back-button priority (in `MainView.Update`)

1. `PopupManager.HandleBackButton()` → close topmost popup
2. `HudManager.HandleBackButton()` → run `OnBackRequested()` then `GoBack()`
3. `viewModel.ToggleMenu()` → default

### Transition timing

Screen push/pop: 0.25–0.35s. Popup open/close: 0.2–0.3s. Toast: 0.26s enter / duration / 0.26s exit.

### Transitions via USS classes (GPU-accelerated)

```css
.screen--entering { opacity: 0; translate: 50px 0;
    transition: opacity 0.3s ease-out, translate 0.3s ease-out; }
.screen--visible  { opacity: 1; translate: 0 0; }
.screen--exiting  { opacity: 0; translate: -50px 0;
    transition: opacity 0.2s ease-in, translate 0.2s ease-in; }
```

---

## 8. UGUI (World Space)

- Render Mode: World Space (no CanvasScaler — transform-based scaling).
- Text uses TextMeshPro (`TMP_Text`).
- Pool damage numbers, floating text, health bars.
- Disable `Raycast Target` on non-interactive elements.
- Separate dynamic and static elements onto different canvases.
- Route business logic through ViewModels.
- Prefab files: PascalCase. Hierarchy prefix: `[World] DamageText`.

---

## 9. Stores & Application Layer (DI Singletons)

### Stores

Stores are pure C# classes (not MonoBehaviour) registered as VContainer singletons. They subscribe to `ClientNetwork` events and mirror server state to in-memory caches.

Every Store MUST:
1. Be defined alongside an `IXStore` interface that exposes only the slice consumers need (`IReadOnlyList<T>`, domain helpers). Direct `List<T>` mutation MUST NOT leak.
2. Be registered with both interface and self:
   ```csharp
   builder.Register<ItemStore>(Lifetime.Singleton).As<IItemStore>().AsSelf();
   ```
3. Be eagerly resolved in `RegisterBuildCallback` so its `ClientNetwork` subscription is live before the first server response arrives.
4. Place domain-state predicates on the Store itself, not on ViewModels.
5. Implement `IDisposable` and unsubscribe from `ClientNetwork` events when the Store subscribes to events and `ClientNetwork.Off<T>()` is available.

### Application State

Pure C# objects in `Models/Application/` that own a focused set of `ReactiveProperty<T>` values for one concern. For aggregate states such as `GameplayInputBlockState`, multiple related read-only properties are allowed.

Expose read-only interfaces to ViewModels and Scene Binders. Expose writable interfaces with `Set*` methods to Application Services only.

Registration pattern:

```csharp
builder.Register<BuildCatalogState>(Lifetime.Singleton)
    .As<IReadOnlyBuildCatalogState>()
    .As<IBuildCatalogState>()
    .AsSelf();
```

### Application Service

Pure C# objects in `Models/Application/` that compose multiple Application States and Stores into idempotent commands (`Open()`, `Close()`, `Apply(...)`). The single point where "opening BuildCatalog also blocks player movement and forces camera drag" is encoded — never spread that workflow across ViewModels.

### ViewModel binding to Application Layer

ViewModels constructor-inject the **interface** of every dependency. Never inject the concrete class.

ViewModels should depend on read-only Application State interfaces and mutate state through Application Services.

```csharp
public MainViewModel(
    IBuildCatalogService buildCatalogService,
    IReadOnlyBuildCatalogState buildCatalogState,
    IFacilityStore facilityStore,
    IItemStore itemStore) { ... }
```

---

## 10. Error Handling

```
Server response error (EErrorHandle):
  None  → ignore (ViewModel handles)
  Toast → toast (non-blocking)
  Close → close current screen + show error
  Login → force LoginScene + reconnect

Network error:
  Timeout      → retry popup
  NoNetwork    → offline notice + wait
  InvalidToken → auto re-login
```

`ToastMsg.Show(message, duration)` is the only sanctioned global toast entry point. The static method delegates to a singleton instantiated by `ProjectLifetimeScope`. Do not call `Object.FindObjectOfType<ToastMsg>()`.

`ToastMsg.Show()` is an explicit pragmatic exception to the no-static-access rule. Do not introduce similar static entry points without architecture review.

---

## 11. Scenes

| Scene | Role |
|-------|------|
| Bootstrap | DI initialization, CMS load, auth check, Store eager initialization, and early persistent services such as ToastMsg. Gameplay HUD is registered here but instantiated lazily on the first gameplay scene load. |
| Login | Authentication. `LoginLifetimeScope` registers `LoginViewModel` with `ILobbyClient` + `IGameSceneService` ctor injection. Transitions to `HomesteadScene` on `LoginSucceeded` via `IGameSceneService.LoadHomestead`. |
| Homestead | Main settlement scene (QuarterView active). Iso `Grid` (cellSize `(1, 0.5, 1)`) with `Tilemap-GroundBase`/`-GroundDetail`/`-Level1Base`/`-Level1Detail` (visual) + `Tilemap-Collider` (passability, no renderer). Scene-bound: `HomesteadLifetimeScope`, `TilemapBuilder`, `PassabilityManager`, `FacilitySpawner`, `ObjectSpawner`, `PlacementInputBinder`, `FacilityEditController`, `FacilityEditTileOverlay`, `FacilityEditCircularUI`, `ConsoleCommandGridOverlay`, `ConsoleCommand`, `Camera-Main` (with `CameraTransparencySortSetup` + `CameraFollow`), `Mari` (with `PlayerController` + `AutoCharacterMover`). The persistent HUD is owned by `ProjectLifetimeScope`. |
| Ocean | World-map sea scene. Same persistent HUD; scene-only `OceanLifetimeScope` registers ocean-specific binders/spawners as needed. |

### Adding a new scene that requires DI

If the new scene contains MonoBehaviours that must `[Inject]` anything from `ProjectLifetimeScope`:
1. Create a child `XxxLifetimeScope` and `RegisterComponentInHierarchy<T>()` for each scene-only component.
2. Place the LifetimeScope GameObject in the scene.
3. Set `parentReference.TypeName = "FS1.Core.DI.ProjectLifetimeScope"`.
4. Verify in Play mode that no `VContainerException: No such registration of type: …` appears.

Current pattern:
- Scene LifetimeScopes MUST set `parentReference.TypeName = "FS1.Core.DI.ProjectLifetimeScope"`.
- Verify in Play Mode that scene binders can resolve `ProjectLifetimeScope` dependencies.
- If this becomes fragile, migrate to `VContainerSettings` Project Root LifetimeScope or a `GameSceneService` using `LifetimeScope.EnqueueParent`.

---

## 12. Performance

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

## 13. Text & Localization

### General

- Use Unity dynamic SDF for CJK.
- Never hardcode display strings in UXML or C#.
- Keep text elements flexibly sized.

### Two systems (hybrid)

| Text source | System | Reason |
|---|---|---|
| **CMS data** (item names, descriptions, enum_text, …) | `CmsLocalization` (custom) | Synchronous API for computed properties; row-based keys; thousands of entries — memory-efficient |
| **Static UI text** (button labels, dialogs, "Confirm"/"Cancel") | `LocalizedString` (Unity official) | Designer-friendly Inspector binding; auto-refresh on locale change |

Both systems share the same `LocalizationSettings` / locale.

### A. CMS text — usage

For schema fields with `type: text` or `type: text.array`, codegen produces locale-aware accessors:

- **Single text** (`type: text`): use `row.Name` — returns localized text. The raw Korean source is at `row.NameSource` (don't use directly).
- **Array text** (`type: text.array`): use the helper `row.GetLocalizedTexts(index)`. The raw `List<string>` is at `row.Texts` (only when source is genuinely needed).

Convenience helper for enum display strings:

```csharp
string label = CmsEx.GetLocalizedEnumText(nameof(EConstructCategory), (int)cat);
```

**Wrong patterns**:

```csharp
label.text = item.NameSource;             // ❌ bypasses localization
label.text = enumTextRow.Texts[index];    // ❌ raw KO
private string cached = item.Name;        // ❌ stale on locale change
```

**Locale-change refresh — base classes auto-handle**: `HudViewBase` and `PopupViewBase` auto-subscribe to `CmsLocalization.LocaleChanged`. Derived views only need to override `OnLocaleChanged()`.

- `HudViewBase.OnLocaleChanged` fires regardless of HUD visibility.
- `PopupViewBase.OnLocaleChanged` fires only while the popup is open.
- For popups that take a context id, store it in `OpenPopup(...)` and re-initialize/bind its factory-created ViewModel inside `OnLocaleChanged`.

### B. Static UI text — usage

For `LocalizedString` (e.g. `Loc_Storage` in the `CommonUI` table):

```csharp
[SerializeField] private LocalizedString confirmLabel;

void OnEnable()  => confirmLabel.StringChanged += OnConfirmChanged;
void OnDisable() => confirmLabel.StringChanged -= OnConfirmChanged;
private void OnConfirmChanged(string value) => button.text = value;
```

`StringChanged` fires on subscription and on every locale change.

**UGUI binding**: add `LocalizeStringEvent` component, pick table+entry in Inspector, wire `OnUpdateString` to `Text.SetText`.

**One-shot lookup** (logs, non-UI):

```csharp
string msg = LocalizationSettings.StringDatabase.GetLocalizedString("CommonUI", "common.confirm");
```

### C. Locale switching

```csharp
LocalizationSettings.SelectedLocale = LocalizationSettings.AvailableLocales.GetLocale("en"); // or "ko"
```

This raises `LocalizedString.StringChanged`, `LocalizeStringEvent`, and `CmsLocalization.LocaleChanged`.

---

## 14. View-Mode Policy

**Active mode: QuarterView** (Unity Isometric grid, `cellSize (1, 0.5, 1)`, `HomesteadScene.unity`). All new development targets this. TopDown (`*TopDown.cs`) is a frozen `[System.Obsolete]` archive — do not extend.

- All cell ↔ world transforms MUST go through `IGridCoordinateService` (which wraps `Grid.WorldToCell` / `CellToWorld` / `GetCellCenterWorld`). Manual iso math (`(x-y)*0.5`, `wx + 2*wy`, etc.) is forbidden in non-archive code.
- `IGridCoordinateService` is scene-scoped (`Lifetime.Scoped` in `HomesteadLifetimeScope`). Singleton-lifetime classes MUST NOT cache the reference past `OnDestroy` — re-resolve on each scene load.
- Y-sort: `Custom Axis (0, 1, 0)`, sorting layers `Ground` / `GameplayYSort` / `Foreground` / `UI`. `SpriteRenderer.spriteSortPoint = Pivot`. Y-sorted Tilemaps must use `TilemapRenderer.Mode = Individual` (Chunk mode breaks per-tile Y-sort).
- Reference Unity-asset config (Grid cellSize, Sorting Layers, TilemapRenderer Mode, URP Transparency Sort) is inherited from the `2D_IsoTilemaps` Plains sample. Runtime code shape is FS1-native (View → ViewModel → Service / State → Store) regardless of how the reference sample is structured.

---

## 15. Coding Rules for AI Agents

1. **Never modify CMS-generated files**: `Cms.cs`, `Const.cs`, `Enum.cs`. Access via `ICmsProvider` / `CmsEx`.
2. **Dependency direction**: View → ViewModel → Application Service / State → Store. No reverse references. Views never see Stores or Services directly.
3. **DI access in Views**: Views use `[Inject]` methods only. `FindAnyObjectByType<ProjectLifetimeScope>()`, `FindAnyObjectByType<PopupManager>()`, `Container.Resolve<>()`, `Object.Instantiate(prefab)`, and `new ViewModel(...)` from a View are forbidden.
4. **Composition root exceptions**: `ProjectLifetimeScope`, scene-flow code, and dedicated factories may use `Container.Resolve`, `IObjectResolver`, or `resolver.Instantiate` at the correct lifecycle point.
5. **No service locator in business code**: Stores, ViewModels, Application Services, and Application State must receive dependencies through constructors.
6. **MonoBehaviour singletons (`static instance` guards) are forbidden** for VContainer-managed prefabs.
7. **Async**: `UniTask` / `UniTask<T>` / `UniTaskVoid`. Unity entrypoint (`Start`, `OnEnable`) → `async UniTaskVoid` + try/catch. UI event handler delegates may use `async void`. Pass `CancellationToken` for cancellation when leaving a screen.
8. **Network**: Constructor-inject `ILobbyClient` (and `NetworkEventBus` for Store subscriptions). `ClientNetwork` class no longer exists.
9. **Scene navigation**: Use injected `IGameSceneService` (`LoadLogin` / `LoadHomestead` / `LoadOcean`). `SceneManager.LoadScene` direct calls only inside `BootstrapController` and `GameSceneService` itself.
10. **Block-scoped namespaces only**: Unity targets C# 9 — do not use `namespace X;`.
11. **ViewModel disposal**: Never call `Dispose()` on VContainer-managed ViewModels from a View. Factory-created ViewModels must be disposed by the owning View or Factory.

---

## 16. Naming Reference

| Item | Convention | Example |
|---|---|---|
| ViewModel class | `{Feature}ViewModel` | `InventoryViewModel` |
| ViewModel factory | `{Feature}ViewModelFactory` | `ProductionPopupViewModelFactory` |
| Popup factory | `{Feature}Factory` | `ProductionPopupFactory` |
| View Controller class | `{Feature}View` | `InventoryView` |
| Scene Binder | `{Concern}Binder` | `GameplayInputBinder` |
| Read-only Application State interface | `IReadOnly{Concern}State` | `IReadOnlyBuildCatalogState` |
| Writable Application State interface | `I{Concern}State` | `IBuildCatalogState` |
| Application State class | `{Concern}State` | `BuildCatalogState` |
| Application Service | `{Concern}Service` + `I{Concern}Service` | `BuildCatalogService`, `IBuildCatalogService` |
| Store | `{Domain}Store` + `I{Domain}Store` | `ItemStore`, `IItemStore` |
| LifetimeScope | `{Scope}LifetimeScope` | `HomesteadLifetimeScope` |
| UXML/USS file | `{feature}-view.{uxml,uss}` (kebab) | `inventory-view.uxml` |
| UXML element name | BEM `block__element` | `inventory__item-list` |
| USS class | BEM with modifiers | `.inventory__item--selected` |
| UGUI prefab | PascalCase | `DamageText.prefab` |

---

## 17. Checklist — New UI Feature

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

---

## 18. UI Toolkit Verification via unity-cli

`unity-cli screenshot` does not capture UI Toolkit (separate overlay). In Play mode, use `unity-cli exec` to query `resolvedStyle`:

```bash
unity-cli exec --usings "UnityEngine.UIElements" "
var root = GameObject.Find(\"UI\").GetComponent<UIDocument>().rootVisualElement;
var btn = root.Q<Button>(\"main-hud__menu-button\");
return $\"{btn?.resolvedStyle.width}x{btn?.resolvedStyle.height}\";"
```

Verify position, size, color, backgroundImage, opacity, display, visibility.

---

## 19. Future Architecture Evolution

- **Service Layer (`Services/`)**: `INetworkService`, broad `INavigationService`. Add when ViewModel unit tests need network mocking, when a second transport is added, or when scene/navigation logic grows beyond the narrow `IGameSceneService`.
- **Result<T> error pattern**: add when consistent retry logic is needed across many endpoints.
- **R3 migration**: replace `ReactiveProperty<T>` when stream operators (`Where`, `CombineLatest`, `Throttle`) become necessary.
- **PersistentHudRoot / PopupRoot**: introduce when persistent HUD hierarchy, popup parenting, sorting, or cached popup lifetimes become harder to reason about with separate prefabs.
- **VContainerSettings Project Root LifetimeScope**: migrate when 4+ child LifetimeScopes exist or when `ProjectLifetimeScope` must ship as a prefab/package.

---

## 20. Common UI Components (Common/)

### TopBarView — currency display

Top-left currencies (Gold/Gem/Labor) live on a dedicated GameObject (not a child of MainView). Set `sortingOrder: 1` so it renders above MainView (sortingOrder 0).

| Layer | Path |
|---|---|
| UXML | `UI/Common/top-bar.uxml` |
| USS | `UI/Common/top-bar.uss` |
| ViewModel | `ViewModels/Common/TopBarViewModel.cs` |
| View | `Views/Common/TopBarView.cs` |

`TopBarViewModel` should derive its display values from `AccountStore`, `ItemStore`, or a dedicated currency/Application State. External code must not mutate `TopBarView.ViewModel.Gold.Value` directly.

Legacy-only pattern. Do not use in new code:

```csharp
topBarView.ViewModel.Gold.Value = "1,000";
topBarView.ViewModel.GemCount.Value = "50";
topBarView.ViewModel.Labor.Value = "3/10";
```

To add a new currency slot: extend `top-bar.uxml` with another `top-bar__res-cell` and add a matching read-only display property in `TopBarViewModel`. Do NOT put currencies inside `main-view.uxml` / `MainViewModel`.

### ToastMsg — global toast

`ToastMsg.Show(message, duration)` is the only sanctioned entry point. Default duration 3s. The instance is created by `ProjectLifetimeScope`'s `RegisterBuildCallback` and persists via `.DontDestroyOnLoad()`. Never instantiate `ToastMsg` manually or place it in a scene.

`ToastMsg` must initialize its UIDocument elements before handling queued messages. Do not rely on `Start()` timing if `ToastMsg.Show()` can be called in the same frame as instantiation.

---

## 21. MainView Composition (Views/Main/)

`MainView` is a slim orchestrator that delegates feature areas to sealed `MainViewSection` subclasses under `Views/Main/Sections/`. Adding a new HUD area means adding a new Section — never inline the logic back into `MainView`.

### Section base

```csharp
public abstract class MainViewSection
{
    protected readonly VisualElement root;
    protected readonly MainViewModel viewModel;

    protected MainViewSection(VisualElement root, MainViewModel viewModel)
    {
        this.root = root;
        this.viewModel = viewModel;
    }

    public abstract void Setup();
    public abstract void Teardown();
    public virtual void OnLocaleChanged() { }
}
```

### Current sections

| Section | Owns |
|---|---|
| `HudHeaderSection` | profile / quest / top-right buttons (unfold, event, mail, inven, extra menu) + expand-row visual |
| `ChatSection` | chat panel + channel dropdown + 3-stage chat-msgs toggle |
| `NavButtonsSection` | construct / ocean / homestead / port buttons + scene-and-catalog-aware column visibility + `SceneManager.sceneLoaded` subscription |
| `BuildCatalogSection` | Storage tab + EConstructCategory tabs + drag-scroll + `BuyFacilityAsync` + `MainViewShortcut` save/restore + `OnBackRequested` |

### Section lifecycle contract

- Each section takes `(VisualElement root, MainViewModel viewModel, ...extra services)` in its constructor.
- `MainView.Start` creates each section then calls `Setup()` (Query + Bind + initial refresh).
- `MainView.OnDestroy` calls `Teardown()` (Unbind only — sections are managed C# objects, not MonoBehaviours).
- `MainView` forwards `OnLocaleChanged` / `OnEnterHud` / `OnLeaveHud` / `OnBackRequested` to the appropriate section. Sections that don't care override nothing.
- Extra services (e.g. `IInteractionState`, `IGameSceneService`, `LocalizedString storageLabel`) come from `MainView` 's `[Inject] Construct` and are passed to the relevant section's constructor.

### MainView keeps only

- `[Inject] Construct(...)` dependency injection
- Section creation + lifecycle
- ESC routing (`Popup` → `Hud` → `Menu` toggle in `Update`)
- HUD hooks: `OnLocaleChanged`, `OnEnterHud`, `OnLeaveHud`, `OnBackRequested` — pure delegation
- `FacilityClickHandler.FacilityClicked` subscription → `popupFactory.Open`

If `MainView.cs` grows past ~150 lines, look for inline logic that should be in a section.

---

## 22. CmsEx Rules — No Raw CMS Iteration

Do not iterate `CmsManager.GetAllXxxRows()` to find rows by non-primary fields. Add a derived `Dictionary` to `CmsEx.cs` and use it.

```csharp
// ✅ Correct
if (CmsEx.EnumTextRowByEnum.TryGetValue("EConstructCategory", out var row)) { ... }

// ❌ Forbidden
foreach (var row in CmsManager.GetAllEnumTextRows())
    if (row.Enum == "EConstructCategory") { ... }
```

How to add a new derived map:
1. Add a private backing field + public lazy property to `CmsEx`.
2. Build the map once in a private `LoadXxx()`.
3. Reset the field in `Clear()`.
4. Use the property at call sites — never use `GetAllXxxRows()` for lookups.
5. Add `CmsEx.Clear()` next to every `CmsManager.Clear()`.
