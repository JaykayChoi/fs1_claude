---
paths:
  - "**/*.cs"
  - "**/*.csx"
---

# FS1 Client Architecture

## 1. Project Overview

* **Engine**: Unity 6 (C#)
* **Architecture**: MVVM with an Application layer (View / ViewModel / Application Service / Application State / Store)
* **DI**: VContainer (BootstrapScene + DontDestroyOnLoad pattern)
* **UI**: UI Toolkit (UXML/USS) + UGUI (world-space only)
* **Server**: HTTP/REST through `ILobbyClient` (DI'd, extends `NetworkClientBase`). `HttpTransport` for low-level requests (`UnityWebRequest` + Newtonsoft.Json)
* **Backend ports (ports-always)**: gameplay talks to the server through domain `IXBackend` ports (`FS1.Backend`), bound at the composition root to thin `RemoteXBackend` adapters online or `LocalXBackend` (localbackend SQLite) in the Steam build — never `ILobbyClient` directly (§3; `LOCALBACKEND.md`)
* **Async**: UniTask (`Cysharp.Threading.Tasks.UniTask`) — `Task` not used in new code
* **Static data**: CMS pipeline (Excel → generated `FS1.Cms.*`)
* **Reactive primitive**: in-house lightweight `ReactiveProperty<T>` (`FS1.Core.Base`). Not a real Rx. Migrate to R3 only when stream operators or composition become necessary.

### Work Rules

- When architecture (folder layout, DI registration, navigation patterns) changes, update this file — it must reflect the actual codebase.

---

## 2. Folder Structure

```
Assets/Scripts/
├── Core/             # ViewModelBase, ReactiveProperty, DI scopes + PersistentHudCoordinator, HudManager, PopupManager, ToastMsg, IAssetLoader, IGameSceneService + SceneNames
│   ├── Ocean/        # FS1.Core.Ocean — pure deterministic ocean math (OceanPathfinder, FleetMovementCalculator, WorldTilemapData, OceanReachability, OceanCoordConverter, OceanConstants, IWorldTilemapProvider); shared by the Ocean scene and the localbackend Fleet backend
│   BootstrapController.cs
├── Models/           # Stores (AccountStore, FacilityStore, ItemStore, CrewStore, FleetStore, MailStore, TrackStore, TradeStore) + Application/ (state + services)
├── ViewModels/       # Per-feature ViewModels (pure C#) + ViewModelFactories
├── Views/            # View controllers (MonoBehaviour + UIDocument)
├── Factories/        # Popup / view factories invoked by other Views
├── UI/               # UXML + USS (per-feature; shared in Common/)
├── Game/             # Gameplay systems (World/{Homestead,Coords}, Ocean scene/render, Player, Camera, Debug) — Game/Ocean keeps scene/render (OceanSceneManager, ShipController, renderers, camera, PortMarker*, WindCurrent*); pure ocean math lives in Core/Ocean
├── Cms/              # Generated tables + hand-written CmsProvider/CmsEx
├── Network/          # Transport: ILobbyClient, NetworkClientBase, HttpTransport, NetworkEventBus, protocol DTOs
├── Backend/          # Domain backend ports (IXBackend) + Remote*/Local* adapters, Dev resolvers, DTOs — ports-always (§3)
│   └── Local/World/  # FS1.Backend.Local.World — localbackend world layer (LocalXWorld), the go server world/wX mirror; domain validate/value/diff/model-mutate logic the LocalXBackend route calls
├── Steam/            # Steamworks SDK glue (SteamRuntime, ISteamIdProvider, callbacks); Steam/localbackend build
└── Editor/           # Editor tools, importers, Diagnostics
```

### Asset Folder Policy

Folder layout is **domain-first, type-second**. `Content/` is the umbrella for project assets, partitioned by domain (`Shared`, `Login`, `Homestead`, `Ocean`). Each subdivides into `Art/`, `Config/`, `Data/` as needed.

| Loaded by | Folder | Notes |
|---|---|---|
| C# `IAssetLoader.LoadAsync` (Addressables) | `Content/<Domain>/{Art,Data}/...` | Asset must be registered in an Addressables group |
| Inspector `[SerializeField]` | `Content/<Domain>/{Art,Config}/...` | GUID-based; folder follows domain rule for consistency |
| USS `url(...)` static reference | `Resources/Art/UI/` | **Only** `Resources/` use case. UI Toolkit USS conventionally targets `Resources/` |
| Editor-only data (CSV etc.) | `Editor/` | Unity excludes `Editor/` from player builds |

Every asset under `Content/<Domain>/` except USS `url()` targets. No `Resources.Load` in runtime code — all Addressables. Addressables groups independent of folder paths.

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
| **ViewModel** (pure C#) | UI presentation state | Constructor-inject Stores, read-only Application State, Application Services, domain backend ports (`IXBackend`). Expose `ReactiveProperty<T>` for View-owned presentation state, or `IReadOnlyReactiveProperty<T>` when delegating. Call Application Services. | Holding `MonoBehaviour` references, UI Toolkit types, manipulating gameplay objects, owning global UI-mode state that affects gameplay, calling `ILobbyClient` directly (use the domain port) |
| **Application Service** (pure C#) | Cross-cutting workflows that mutate multiple states atomically | Compose Application State + Stores. Idempotent `Open` / `Close` / `Apply` style methods. May depend on writable Application State interfaces. | Direct UI access, scene-object access |
| **Application State** (pure C#) | Focused app/client state for one concern | Expose `IReadOnlyReactiveProperty<T>` to readers; expose `Set*` mutation methods through writable interfaces used by Services | Public `ReactiveProperty<T>` setters, references to View/Scene |
| **Store** (pure C#) | Server-state cache + domain operations on that cache | Subscribe to `NetworkEventBus` events, expose `IReadOnlyList<T>` slices, expose domain helpers (`HasEnoughMaterials(...)`) | `MonoBehaviour` inheritance, ReactiveProperty for non-server state, knowledge of UI |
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

### State convention slimming

When an Application State holds 1–2 ReactiveProperty values with trivial mutation, the `IReadOnlyXxxState` interface, `IXxxState` interface, and the sealed class live in a single file. Services with workflow logic remain in their own file. Use the standard 5-file split (separate read-only interface, writable interface, state class, service interface, service class) only when an Application State has 3+ ReactiveProperty values and a non-trivial Service workflow.

### Multi-key blocker pattern

Global input/camera/shortcut locks use `HashSet<string>` blocker keys (see `GameplayInputBlockState`). Different UIs add their own key (`"BuildCatalog"`, `"Inventory"`, `"Cutscene"`, …); the aggregated bool flips false only when no key remains. Never replace this with a single `bool` even when only one consumer exists today.

### ViewModel lifecycle hooks (`ViewModelBase`)

`InitializeAsync(object parameter)`, `OnAppearing()`, `OnDisappearing()`, `Dispose()`.

### Data binding — `ReactiveProperty<T>`

Lightweight implementation in `Core/Base/`. The `Value` setter only raises `ValueChanged` when the value differs. `Dispose()` clears subscribers. Always expose **`IReadOnlyReactiveProperty<T>`** when the property delegates to or is owned by another layer.

### Network access — backend ports (ports-always)

Gameplay code — ViewModels, Application Services, console commands — calls the server through a **domain backend port**, never `ILobbyClient` directly. Each domain has an `IXBackend` interface in `FS1.Backend` (e.g. `IAuthBackend`, `IFacilityBackend`, `IMailBackend`, `IFleetBackend`, `ITradeBackend`, `IPortBackend`, dev-gated `ICheatBackend`) — see `FS1/Assets/Scripts/Backend/` for the full current set. The composition root binds each to a thin `RemoteXBackend` adapter (`FS1.Backend.Remote`, wraps `ILobbyClient`) online, or to a `LocalXBackend` (`FS1.Backend.Local`, localbackend authority over the encrypted SQLite DB) in the Steam build. Which impl is bound is the only cross-mode variance — call sites are identical in Dev / Release / Steam. See `.claude/rules/LOCALBACKEND.md` (§2 namespace layout, §6 per-domain recipe) and `STEAM_BUILD_MODE.md`.

`ILobbyClient` (extends `NetworkClientBase` — `SendAsync`, `PublishL2CResponse`, error events) is injected **only** by the `Remote*` adapters and transport infra (ping, session recovery, chat). The domain mutation ports (e.g. `IFacilityBackend` / `IMailBackend` / `IFleetBackend` / `ITradeBackend` / `IPortBackend`, plus the dev-only `ICheatBackend`) each ship a `Local*` impl + resolver triad, so their mutations work in `BuildMode.Steam` via localbackend — see `FS1/Assets/Scripts/Backend/` for the full current set.

Responses are also published via `NetworkEventBus` (DI'd singleton) for Store subscriptions. Stores implement `IDisposable` and must `Unsubscribe` in `Dispose`. Signed deltas a response carries (`ItemDiff`, `TrackDiff`) are republished by `NetworkClientBase` as endpoint-agnostic client events (`ItemDiffEvent`, `TrackDiffEvent`) consumed by `ItemStore` / `TrackStore.HandleTrackDiff` — online and localbackend share that one sink. The reward (보상 획득) popup opens only from a server-granted `ItemDiff` via `IRewardPresentationService.ShowFromDiff`, gated by the single `RewardPopupClassification` set + its guard test. See `.claude/rules/NETWORK_FRAMEWORK.md` (Diff Events + Reward Popup standing rule).

### Global server-request input blocker (default-on port decorator)

Every decorated domain port is wrapped by an `InputBlocking{Domain}Backend` that routes each call through `IServerRequestBlockService.Track`, so an in-flight blocking request raises a screen-wide input cover (`FS1/Assets/Scripts/Backend/Blocking/`, `Models/Application/ServerRequestBlockState`+`Service`, `Core/UI/InputBlockOverlay`).

Standing rule when you **add a new domain `IXBackend` port**: also add its `InputBlocking{Domain}Backend` decorator and bind it as the public port via the factory DI pattern (the underlying backend stays `.AsSelf()`; the decorator wraps it) — copy an existing domain in `ProjectLifetimeScope`. A new port left undecorated **silently bypasses the blocker** (no compile error). Adding a method to an *existing* decorated port is self-enforcing (the decorator won't compile until you forward it). Reads / automatic follow-ups that must NOT block go in `ServerRequestExemptions`. Mechanics + the "why factory, not a marker interface" rationale live in the header comments on `ServerRequestBlockService`, `InputBlockingFacilityBackend`, and `ServerRequestExemptions` — read those before touching this layer.

### CMS access

Inject `ICmsProvider` (registered as singleton) — never `new CmsProvider()` and never modify generated tables. Use type-safe IDs (`ItemNo`, `FacilityNo`) as-is.

Static `CmsManager.*` calls are forbidden in runtime gameplay code. Sanctioned exceptions: `BootstrapController` (CMS init), the composition root, `Editor/**` tools, `Cms/**` internals (`CmsProvider` delegates to it), the `CmsEx` localized-enum helper facade, and `LocalSaveBackend`'s `CmsManager.IsInitialized` state guard (not a data lookup).

---

### Reference Implementation Cheat Sheet

When you need to build a new system, model it on these proven patterns from `Game/Ocean/`, `Core/Ocean/`, and `Game/Player/`:

| Need | Pattern | Reference |
|---|---|---|
| Scene entry point + all wiring | `[DefaultExecutionOrder(-100)]` + composition-root MonoBehaviour that `await`s assets, builds the pure-C# graph, then `Init()`s MonoBehaviours and subscribes events; symmetric teardown in `OnDestroy` | `OceanSceneManager.cs` |
| MonoBehaviour DI without VContainer | `public void Init(deps)` + null guards in `Update()` | `ShipController.cs` |
| Pure deterministic algorithm | `public static class` with static reusable buffers (no per-call allocation) | `Core/Ocean/OceanPathfinder.cs` |
| Stateful helper, no MonoBehaviour lifecycle | `sealed class` + ctor injection | `Game/Ocean/OceanCollision.cs` |
| Boot-time selectable behavior | Interface + `sealed` impls + composition-root branch | `IShipSpeedStrategy.cs` |
| Leaf gameplay actor | `[SerializeField]` + `GetComponent`; expose only what callers need (e.g. one `bool`) | `PlayerController.cs` |
| Use part of a fat ScriptableObject | Narrow `IXxxConfig` interface exposing only the fields one subsystem needs | `IOceanConfig.cs` |

---

## 4. UI Framework Strategy

| UI type | Framework |
|---------|-----------|
| Screen UI (menu, inventory, shop), popups | **UI Toolkit** (default) |
| World-space UI (damage text, health bar) | **UGUI** |
| Heavy animation UI (gacha, card flip) | UGUI or custom |

---

## 5. UGUI (World Space)

- Render Mode: World Space (no CanvasScaler — transform-based scaling).
- Text uses TextMeshPro (`TMP_Text`).
- Pool damage numbers, floating text, health bars.
- Disable `Raycast Target` on non-interactive elements.
- Separate dynamic and static elements onto different canvases.
- Route business logic through ViewModels.
- Prefab files: PascalCase. Hierarchy prefix: `[World] DamageText`.

---

## 6. Stores & Application Layer (DI Singletons)

### Stores

Stores are pure C# classes (not MonoBehaviour) registered as VContainer singletons. They subscribe to `NetworkEventBus` events and mirror server state to in-memory caches.

Every Store MUST:
1. Be defined alongside an `IXStore` interface that exposes only the slice consumers need (`IReadOnlyList<T>`, domain helpers). Direct `List<T>` mutation MUST NOT leak.
2. Be registered with both interface and self:
   ```csharp
   builder.Register<ItemStore>(Lifetime.Singleton).As<IItemStore>().AsSelf();
   ```
3. Be eagerly resolved in `RegisterBuildCallback` so its `NetworkEventBus` subscription is live before the first server response arrives.
4. Place domain-state predicates on the Store itself, not on ViewModels.
5. Implement `IDisposable` and call `eventBus.Unsubscribe<T>` in `Dispose` for every `Subscribe<T>` in the constructor. VContainer disposes singletons on container teardown.

`TrackStore` is the tracking aggregator and MAY depend READ-ONLY on current-state source stores (`IItemStore`/`IFacilityStore`) to derive current-state quest progress; ordinary leaf stores still must not depend on each other (precedent: `FacilityStore`→`IItemStore`). It only READS those stores (no store→store call), subscribing to their `ItemsChanged`/`FacilityUpdated` to recompute its cached `ActiveQuestProgress` and raise the broad `ProgressChanged` — keeping the DI graph acyclic (`ItemStore`→`FacilityStore`→`TrackStore`).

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

## 7. Error Handling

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

## 8. Scenes

| Scene | Role |
|-------|------|
| Bootstrap | DI initialization, CMS load, auth check, Store eager initialization, and early persistent services such as ToastMsg. Gameplay HUD is registered here but instantiated lazily by `PersistentHudCoordinator` (entry point, `Core/DI/`) on the first gameplay scene load — login-reveal and MQ1-cinematic deferrals included; see its class comments. |
| Login | Authentication. `LoginViewModel` injects `IAuthBackend` (+ `IPostLoginGameStateLoader`, `IAuthCredentialStore`, `IBuildModeService`, `SessionRecoveryManager`, `IGameSceneService`) — **not `ILobbyClient`**; the build mode selects Remote vs Local auth. Transitions to `HomesteadScene` on `LoginSucceeded` via `IGameSceneService.LoadHomestead`. |
| Homestead | Main settlement scene (QuarterView active). Iso `Grid` (cellSize `(1, 0.5, 1)`) with `Tilemap-GroundBase`/`-GroundDetail`/`-Level1Base`/`-Level1Detail` (visual) + `Tilemap-Collider` (passability, no renderer). Scene-bound: `HomesteadLifetimeScope`, `TilemapBuilder`, `PassabilityManager`, `FacilitySpawner`, `PlacementInputBinder`, `FacilityEditController`, `FacilityEditTileOverlay`, `FacilityEditActionBar` (screen-space UI Toolkit edit action bar), `HomesteadShipArrivalBinder` (reflects the primary fleet's homecoming on dock ship no3 via the fleet-agnostic `ShipApproachAnimator`, wall-clock driven), `ConsoleCommandGridOverlay`, `Camera-Main` (with `CameraTransparencySortSetup` + `CameraFollow`), `Mari` (with `PlayerController` + `AutoCharacterMover` — inactive by default, character spawn is a deferred design decision; dev console `showmari` toggles it). The persistent HUD is owned by `ProjectLifetimeScope`; the dev-only `ConsoleCommand` overlay is also a persistent HUD prefab under `ProjectLifetimeScope` (works in every scene including Bootstrap / Login). |
| Ocean | World-map sea scene. Same persistent HUD; scene-only `OceanLifetimeScope` registers ocean-specific binders/spawners as needed. |
| Port | UI-only port screen — no camera-rendered world objects. Non-homestead port entry (CMS port `No != 1`) transitions here via `IGameSceneService.LoadPortAsync` (from Ocean: port click / popup-enter; from Homestead: the ocean button when the fleet is parked at an enterable foreign port). Its root HUD is the existing Port HUD, shown via `PortHudService.Open` (`HUD_COMPOSITION.md`). Child `PortLifetimeScope` (`Core/DI/PortLifetimeScope.cs`, `parentReference.TypeName = "FS1.Core.DI.ProjectLifetimeScope"`) registers the quest-presentation plumbing: `PortQuestEntryPoint` (fires `OnSceneReady`/`OnSceneExited(Port)`) plus the guided steps `Mq3PortClaimPresentationStep` / `Mq4EnterInnPresentationStep` / `Mq5HireCrewPresentationStep` / `Mq6BuyCargoPresentationStep` / `Mq7HarborPresentationStep`, each via `RegisterEntryPoint` (DI_GUIDE §7 Rule 4). Return navigation: the harbor (출항소) building routes back to Ocean via `IGameSceneService.LoadOcean()` (`PortHudView.OnBuildingHarborClicked`). |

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

## 9. View-Mode Policy

**Active mode: QuarterView** (Unity Isometric grid, `cellSize (1, 0.5, 1)`, `HomesteadScene.unity`).

- All cell ↔ world transforms MUST go through `IGridCoordinateService` (which wraps `Grid.WorldToCell` / `CellToWorld` / `GetCellCenterWorld`). Manual iso math (`(x-y)*0.5`, `wx + 2*wy`, etc.) is forbidden.
- `IGridCoordinateService` is scene-scoped (`Lifetime.Scoped` in `HomesteadLifetimeScope`). Singleton-lifetime classes MUST NOT cache the reference past `OnDestroy` — re-resolve on each scene load.
- Y-sort: `Custom Axis (0, 1, 0)`, sorting layers `Ground` / `GameplayYSort` / `Foreground` / `UI`. `SpriteRenderer.spriteSortPoint = Pivot`. Y-sorted Tilemaps must use `TilemapRenderer.Mode = Individual` (Chunk mode breaks per-tile Y-sort).
- Reference Unity-asset config (Grid cellSize, Sorting Layers, TilemapRenderer Mode, URP Transparency Sort) is inherited from the `2D_IsoTilemaps` Plains sample. Runtime code shape is FS1-native (View → ViewModel → Service / State → Store) regardless of how the reference sample is structured.

---

## 10. Coding Rules for AI Agents

1. **Never modify CMS-generated files**: `Cms.cs`, `Const.cs`, `Enum.cs`. Access via `ICmsProvider` / `CmsEx`.
2. **Dependency direction**: View → ViewModel → Application Service / State → Store. No reverse references. Views never see Stores or Services directly.
3. **DI access in Views**: Views use `[Inject]` methods only. `FindAnyObjectByType<ProjectLifetimeScope>()`, `FindAnyObjectByType<PopupManager>()`, `Container.Resolve<>()`, `Object.Instantiate(prefab)`, and `new ViewModel(...)` from a View are forbidden.
4. **Composition root exceptions**: `ProjectLifetimeScope`, scene-flow code, and dedicated factories may use `Container.Resolve`, `IObjectResolver`, or `resolver.Instantiate` at the correct lifecycle point.
5. **No service locator in business code**: Stores, ViewModels, Application Services, and Application State must receive dependencies through constructors.
6. **MonoBehaviour singletons (`static instance` guards) are forbidden** for VContainer-managed prefabs.
7. **Async**: `UniTask` / `UniTask<T>` / `UniTaskVoid`. Unity entrypoint (`Start`, `OnEnable`) → `async UniTaskVoid` + try/catch. UI event handler delegates may use `async void`. Pass `CancellationToken` for cancellation when leaving a screen.
8. **Network (ports-always)**: gameplay / ViewModels / Application Services / console inject the domain **backend port** (`IXBackend` in `FS1.Backend`) — never `ILobbyClient` directly. `ILobbyClient` is injected only by `Remote*` adapters + transport infra (ping / session / chat); Stores inject `NetworkEventBus` for L2C subscriptions (+ `ILobbyClient` only for `OnSessionExpired`). See §3 Network access. `ClientNetwork` no longer exists.
9. **Scene navigation**: Use injected `IGameSceneService` (`LoadLogin` / `LoadHomestead` / `LoadOcean` / `LoadPortAsync`). `SceneManager.LoadScene` direct calls only inside `BootstrapController` and `GameSceneService` itself. Scene-name strings come from the `SceneNames` constants (`Core/Navigation/SceneNames.cs`) — never write a scene-name literal.
10. **Asset loading**: Use injected `IAssetLoader` (Addressables). `Resources.Load` is forbidden in runtime code (Editor/Diagnostics and `Cms.cs` codegen output excepted). USS `url(...)` static references in `Resources/Art/UI/` are the only Resources use case.
11. **Block-scoped namespaces only**: Unity targets C# 9 — do not use `namespace X;`.
12. **ViewModel disposal**: Never call `Dispose()` on VContainer-managed ViewModels from a View. Factory-created ViewModels must be disposed by the owning View or Factory.
13. **Pointer input (mouse + touch)**: world / gameplay / camera pointer reads MUST go through the unified `UnityEngine.InputSystem.Pointer.current` (resolves to `Mouse` in the editor Game view, `Touchscreen` on device / in the Device Simulator) — never `Mouse.current` alone. Touch is **not** synthesized onto `Mouse.current`, so a mouse-only read is dead on a real phone and in the Simulator. The classic symptom: a highlight/UI element shows but the **world tap does nothing** (the tap went to `Touchscreen.current`, which the code never read). Either read `Pointer.current` (`.press`, `.position`) for a single primary pointer, or provide an explicit `Touchscreen.current` path beside a null-guarded `Mouse.current` one. The one legitimate `Mouse.current`-only read is the scroll wheel (touch zoom is two-finger pinch). UI Toolkit / UGUI button clicks route through their own input modules and are already touch-safe — this rule is about **world-object / camera** input. References: `FacilityClickHandler` (`Pointer.current`), `OceanCamera` + `CameraFollow` (explicit dual mouse/touch paths), `CameraZoomInput` (wheel = mouse, pinch = touch).

---

## 11. Naming Reference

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
| Backend port | `I{Domain}Backend` | `IFacilityBackend`, `IAuthBackend` |
| Backend adapter | `Remote{Domain}Backend` / `Local{Domain}Backend` | `RemoteFacilityBackend`, `LocalAuthBackend` |
| LifetimeScope | `{Scope}LifetimeScope` | `HomesteadLifetimeScope` |
| UXML/USS file | `{feature}-view.{uxml,uss}` (kebab) | `inventory-view.uxml` |
| UXML element name | BEM `block__element` | `inventory__item-list` |
| USS class | BEM with modifiers | `.inventory__item--selected` |
| UGUI prefab | PascalCase | `DamageText.prefab` |

---

## 12. USS Gradient Workaround

USS does not support `linear-gradient()`. Use `FS1.Core.UI.UssGradient` to create a gradient `Texture2D` and apply it via `style.backgroundImage`; always `Object.Destroy` the texture in `OnDestroy` (runtime textures are not GC'd). Full usage contract: XML docs in `Assets/Scripts/Core/UI/UssGradient.cs`.

## 13. Tutorials (Quest-Driven Presentation)

Scripted presentations at quest checkpoints. Spine: Singleton `QuestPresentationPipeline` + scene-scoped `IQuestPresentationStep`s (`Models/Application/Presentation/`).

**Build a new tutorial by copying the matching reference implementation.** The detailed rules — step contract, trigger semantics, the stage-resolver loop, masking/picking semantics, blocker profiles, cancellation — live as comments IN the code. Read them there; this section only routes you and holds the invariants no single file can host.

| Shape | Copy from | Comments to read first |
|---|---|---|
| Cinematic (camera / scene actors, pre-reveal readiness) | `Mq1FleetArrivalPresentationStep` + `HomesteadMq1ArrivalCinematicRunner` | runner header (atomic commit/rollback, readiness gate); `HomesteadShipArrivalBinder` cinematic API + `cinematicPlayTcs` invariant comments |
| Guided click-chain (input lock + per-stage highlight) | `MqPlaceFacilityPresentationStep` | step header (self-healing stage resolver, awaitable exit signals, termination); `TutorialGuideState` (layering); `TutorialGuideOverlayView` header (hole/chrome masking, fail-closed, element-name mapping) |
| Guided produce highlight (facility-in-world + popup button) | `Mq2GuidedProducePresentationStep` | step header (cross-quest target read, popup-open stage derivation, world-tap blocker DIVERGENCE from MQ1); `TutorialGuideOverlayView` world→panel projection path |
| Cross-scene guided chain (Homestead→Ocean: sail → port-list → port card → 이동) | `Mq3SailPresentationStep` (Homestead half) + `Mq3PortSelectPresentationStep` (Ocean half) | both step headers (two-scene split, Homestead single-stage sail with ct-exit terminal, Ocean self-healing port-select + fleet-departed terminal, MoveButton port-identity via `PortPopupState`); `MainQuestFlowService` header (Ocean resume path); `OceanQuestEntryPoint` (gate-await mirror of `HomesteadQuestEntryPoint`) |
| Port-scene guided chain (foreign-port MQ3-final claim / MQ4 여관 / MQ5 동료 고용 / MQ6 목재 구매 / MQ7 출항소) | `Mq3PortClaimPresentationStep` / `Mq4EnterInnPresentationStep` / `Mq5HireCrewPresentationStep` / `Mq6BuyCargoPresentationStep` / `Mq7HarborPresentationStep` (`Game/Port/`), registered by `PortLifetimeScope` | step headers (per-quest `CanRun` gate + stage funnel); `ForeignPortReturnPresentationStep` (Homestead recovery mirror for MQ4-6, `Game/World/Homestead/`); `Mq7HomeReturnPresentationStep` (Homestead) / `Mq7ReturnHomePresentationStep` (Ocean) for the MQ7 home-return chain; `PortQuestEntryPoint` (`Core/DI/`, gate-await mirror of `HomesteadQuestEntryPoint`/`OceanQuestEntryPoint`) |

- Step contract + adding-a-tutorial checklist: `IQuestPresentationStep.cs` header.
- Trigger wiring (`BeforeStartDialogue` / `AfterStartDialogue` + the InProgress resume re-fire): `MainQuestFlowService` comments. `BeforeAccept`/`AfterAccept` remain unwired.
- Per-quest pacing values → `TutorialConfig.asset` (`ITutorialConfig`); shared homestead arrival visuals → `HomesteadConfig`.

### Cross-cutting invariants (span files — kept here, not in any one comment)

- Tutorial progress IS quest state. Never add "tutorial seen" flags or saves.
- Input lock = all 6 blockers (`IGameplayInputBlockState`) under ONE key per tutorial; release in `finally` AND `Dispose` so cancel/unload/exception can never leak a lock.
- sortingOrder ladder (all UIDocuments share one panel): PortHudView -1 (painted bg) < feature HUDs (Mail/Inn) + BottomTray 0 < HudChromeView (always-on chrome: currencies/title/close + profile/quest/top-right/medals) 1 < Prologue 160 < TutorialGuide 165 < Dialogue 170 < Toast 200. Chrome MUST sit above the order-0 feature HUDs so a focused overlay's currency/title/close (the only chrome it keeps — the rest hidden via `HudChromeSet.None`) paint over it. A new overlay slots in deliberately — tutorial masks stay BELOW Dialogue (a re-opened dialogue must remain operable) and below Toast.
- Puppeteer real gameplay visuals, never duplicate them: cinematics drive the real binders/animators with binder-local fake inputs (e.g. a fake arrival time); fake state never touches Stores or the network.
- Pre-reveal readiness + HUD deferral (cinematic shape): a `SceneReadinessGate` token registered synchronously in the scene build-callback with `MarkReady` on EVERY path, and `CinematicPresentationState.IsActive` deferring persistent-HUD creation — details in the readiness entry point / `PersistentHudCoordinator` comments.
- Regression gates: `FS1/Test/Run Mq1 Cinematic Diagnostics` and `FS1/Test/Run Mq1 GuidedBuild Diagnostics` must stay green.

### Caution when touching adjacent code (even for non-tutorial work)

- `HomesteadConfig` ship fields (`ShipSpeed` / `ShipDecelerationSeconds` / `ShipArrivalSeconds`) drive BOTH the live arrival and the MQ1 cinematic — the field comments and the `ShipApproachAnimator.StartCellOffsetX` doc explain the coupling; read them before retuning.
- `IsShortcutBlocked` makes the HUD's whole ESC/back chain (driven by `HudInputDriver`) inert (writers: dialogue, build placement, cinematic, guided build).

## 14. Future Architecture Evolution

- **Service Layer (`Services/`)**: `INetworkService`, broad `INavigationService`. Add when ViewModel unit tests need network mocking, when a second transport is added, or when scene/navigation logic grows beyond the narrow `IGameSceneService`.
- **Result<T> error pattern**: add when consistent retry logic is needed across many endpoints.
- **R3 migration**: replace `ReactiveProperty<T>` when stream operators (`Where`, `CombineLatest`, `Throttle`) become necessary.
- **PersistentHudRoot / PopupRoot**: introduce when persistent HUD hierarchy, popup parenting, sorting, or cached popup lifetimes become harder to reason about with separate prefabs.
- **VContainerSettings Project Root LifetimeScope**: migrate when 4+ child LifetimeScopes exist or when `ProjectLifetimeScope` must ship as a prefab/package.

---

