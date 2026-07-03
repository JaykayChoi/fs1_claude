---
paths:
  - "FS1/Assets/Scripts/Core/DI/**/*.cs"
  - "FS1/Assets/Scripts/Core/BootstrapController.cs"
---

# DI / LifetimeScope Guide

> Practical notes for operating VContainer in this project.
> **Read before adding a new scene that requires DI** or **refactoring `ProjectLifetimeScope`**.

---

## 1. Current Structure — Bootstrap + DontDestroyOnLoad Pattern

```
BootstrapScene
 └─ ProjectLifetimeScope GameObject
     └─ Awake() calls DontDestroyOnLoad(gameObject)
        → Persists across all scene transitions
        → Owns:
          - NetworkSession, NetworkEventBus, NetworkConfig
          - LobbyClient (ILobbyClient)
          - Backend ports (ports-always; CLIENT_RULE §3): IAuthBackend / IPostLoginGameStateLoader
            (+ *ForDev resolvers in editor/Steam) and the domain mutation ports (e.g.
            IFacilityBackend / IMailBackend / IFleetBackend / ITradeBackend / IPortBackend — see
            FS1/Assets/Scripts/Backend/ for the full current set) → Remote* adapters; localbackend
            LocalXBackend + ISaveBackend gated by #if FS1_INCLUDE_LOCALBACKEND
          - GameSceneService (IGameSceneService)
          - Stores (AccountStore, ItemStore, FacilityStore, CrewStore, FleetStore, MailStore,
            TrackStore, TradeStore — IDisposable)
          - Application State (BuildCatalogState, FacilityEditState, GameplayInputBlockState, InteractionState)
          - Application Services
          - project-level ViewModels
          - Persistent UI prefabs (HudChromeView, HomesteadHud, OceanHud, BottomTrayView, PortHudView, MailHudView, PopupManager, HudManager, ToastMsg)
          - PersistentHudCoordinator (entry point — lazy persistent-HUD creation
            on first gameplay scene; login-reveal + cinematic deferrals; see its
            class comments)
          - SafeAreaState + SafeAreaDriver (entry point — the single safe-area
            authority; polls Screen.safeArea + orientation, writes the shared insets)
          - ICmsProvider
          - ProductionPopupFactory
          - Debug console (dev-only, `#if UNITY_EDITOR || DEVELOPMENT_BUILD`):
            IConsoleCommandRegistry, ConsoleSceneObserver (RegisterEntryPoint),
            I*Feature services (CollisionOverlay / ColliderVisualizer / PosLog),
            all IConsoleCommand implementors (auto-registered via reflection scan),
            and the ConsoleCommand prefab itself (RegisterComponentInNewPrefab +
            DontDestroyOnLoad, ToastMsg pattern).

LoginScene
 └─ LoginLifetimeScope GameObject
     └─ parentReference.TypeName = "FS1.Core.DI.ProjectLifetimeScope"
        → LoginView gets [Inject] Construct(LoginViewModel)
        → LoginViewModel registered in ProjectLifetimeScope

HomesteadScene
 └─ HomesteadLifetimeScope GameObject
     ├─ parentReference.TypeName = "FS1.Core.DI.ProjectLifetimeScope"
     ├─ Scene-scoped services:
     │    - GridCoordinateService (IGridCoordinateService)
     │    - PassabilityManager (pure C#, blockerTile injected)
     │    - OwnedAreaService (IOwnedAreaService)
     │    - BuildPlacementState (IReadOnlyBuildPlacementState / IBuildPlacementState)
     │    - BuildPlacementService (IBuildPlacementService)
     ├─ RegisterComponentInHierarchy<TilemapBuilder>()
     │                              <CameraFollow>()
     │                              <CameraZoomBoundsBinder>()
     │                              <FacilitySpawner>()
     │                              <PlacementInputBinder>()
     │                              <TilemapRendererValidator>()
     │                              <FacilityEditController>()
     │                              <FacilityEditTileOverlay>()
     │                              <GameplayInputBinder>()
     │                              <HomesteadFenceBinder>()
     │                              <HomesteadCloudOverlayController>()
     └─ RegisterBuildCallback: FacilitySpawner.SpawnAll()
```

The root container lives in `BootstrapScene` and persists via `DontDestroyOnLoad`. Child scopes find `ProjectLifetimeScope` at runtime by **type name**.

This pattern is sufficient at the current project scale. If child `LifetimeScope`s multiply or the root scope must be reused as a prefab/package, consider migrating to `VContainerSettings Project Root LifetimeScope`.

---

## 2. Scope Ownership

### Register in `ProjectLifetimeScope`

Objects that must persist across scene transitions or be shared application-wide.

Examples:

- `NetworkSession`, `NetworkEventBus`, `NetworkConfig`
- `ILobbyClient` / `LobbyClient` (extends `NetworkClientBase`)
- `IAssetLoader` / `AddressablesAssetLoader`
- `IGameSceneService` / `GameSceneService`
- `AccountStore`, `ItemStore`, `FacilityStore`, `CrewStore`, `FleetStore`, `MailStore`, `TrackStore`, `TradeStore` (all `IDisposable`)
- Application State (`BuildCatalogState`, `FacilityEditState`, `InteractionState`, `GameplayInputBlockState`)
- Application Services (`BuildCatalogService`, `FacilityEditService`)
- project-level ViewModels (`MainViewModel`, `TopBarViewModel`, `LoginViewModel`)
- Persistent UI prefabs
- `ToastMsg`
- Popup/View factories
- `ICmsProvider`

### Register in a Scene LifetimeScope

Objects that exist only in a specific scene and must be disposed on scene unload.

Examples (Homestead):

- Scene-only coordinate service (`IGridCoordinateService`) — register as `Lifetime.Scoped` and inject the in-scene `Grid` via `WithParameter`. Prevents singleton-lifetime classes from caching a per-scene instance.
- Scene-only domain services (`PassabilityManager`, `BuildPlacementService`, `OwnedAreaService`)
- Scene-only State (`BuildPlacementState`)
- Scene Binder MonoBehaviours (`TilemapBuilder`, `FacilitySpawner`, `PlacementInputBinder`, `FacilityEditController`, `FacilityEditTileOverlay`, `GameplayInputBinder`, `HomesteadFenceBinder`, `CameraFollow`, `CameraZoomBoundsBinder`). The screen-space `FacilityEditActionBar` (facility edit UI) is NOT registered here — it has no `[Inject]` and is referenced by `FacilityEditController` via `SerializeField`.
- Scene-only Views / Presenters / Controllers
- Scene-only ViewModels
- Initialization that must run right after scene load via `RegisterBuildCallback` (e.g. `FacilitySpawner.SpawnAll`)

---

## 3. Checklist — New Scene Needing Parent DI

Use this when a MonoBehaviour in the new scene must `[Inject]` something registered in `ProjectLifetimeScope` (Store, Application State, Application Service, project-level ViewModel, etc.).

Scene-only ViewModels are usually registered in that scene's `XxxLifetimeScope`.

### 1. Create child LifetimeScope

```csharp
namespace FS1.Core.DI
{
    public sealed class XxxLifetimeScope : LifetimeScope
    {
        protected override void Configure(IContainerBuilder builder)
        {
            builder.RegisterComponentInHierarchy<MyMonoBehaviour>();
            // ... other scene-only components
        }
    }
}
```

### 2. Add GameObject to the new scene

Create a new GameObject and attach the `XxxLifetimeScope` component.

### 3. Set `parentReference.TypeName`

So the child scope can locate the persistent root:

```text
FS1.Core.DI.ProjectLifetimeScope
```

Via `unity-cli exec`:

```csharp
var so = new SerializedObject(scopeGo);
so.FindProperty("parentReference")
  .FindPropertyRelative("TypeName").stringValue =
    typeof(ProjectLifetimeScope).FullName; // "FS1.Core.DI.ProjectLifetimeScope"
so.ApplyModifiedProperties();
```

Or set it directly in the Inspector:

1. Select the scene's LifetimeScope GameObject
2. Expand `Parent Reference`
3. Type `FS1.Core.DI.ProjectLifetimeScope` into `TypeName`

### 4. Verify in Play Mode

Open the scene in Play Mode and watch the Console. Errors like the following indicate a missing parent link:

```text
VContainerException: Failed to resolve ...
No such registration of type: ...
```

### Scenes that don't need parent DI

These don't need a child `LifetimeScope`:

- Pure loading screens
- Tutorial scenes using only static assets
- Scenes that don't `[Inject]` anything registered in `ProjectLifetimeScope`

---

## 4. DI for Dynamically Added MonoBehaviours

When a component is added at runtime via `GameObject.AddComponent<T>()` (e.g. `FacilitySpawner`), `RegisterComponentInHierarchy` alone won't trigger `[Inject]`.

Solution: the spawner constructor-injects `IObjectResolver` and explicitly calls `resolver.Inject(component)` right after adding the component.

```csharp
var handler = go.AddComponent<FacilityClickHandler>();
resolver.Inject(handler);
handler.Setup(facilityId);
```

`resolver.Instantiate(prefab)` auto-injects only components already on the prefab. Components added after instantiation need the explicit pattern above.

---

## 5. Common Issues

### 5.1 `VContainerException: No such registration of type: ...`

Causes:

- Child `LifetimeScope` can't find its parent
- `parentReference.TypeName` is blank
- Type-name typo or missing namespace
- Child scene loaded before `ProjectLifetimeScope` was created

Fixes:

- Re-check `parentReference.TypeName`.
- Ensure the player flow always starts at `BootstrapScene`.
- Don't place `ProjectLifetimeScope` in a scene twice.

---

### 5.2 `[Inject]` method not called

Causes:

- The MonoBehaviour isn't registered in any `LifetimeScope`
- Instantiated via `Object.Instantiate` instead of `resolver.Instantiate`
- Scene object missing `RegisterComponentInHierarchy<T>()`
- Component added at runtime via `AddComponent<T>()` without a follow-up `resolver.Inject(component)`

Fix:

```csharp
builder.RegisterComponentInHierarchy<MyMonoBehaviour>();
```

For dynamically instantiated prefabs, use `IObjectResolver.Instantiate` instead of `Object.Instantiate`. For components added dynamically to existing GameObjects, call `resolver.Inject(comp)` after `AddComponent<T>()`.

---

### 5.3 Persistent HUD doesn't appear

Causes:

- The HUD prefabs (`HudChromeView` / `BottomTrayView` / `PortHudView` / `MailHudView` / `PopupManager` / `HudManager`) are not created in `BootstrapScene` or `LoginScene`.
- `PersistentHudCoordinator.OnSceneLoaded` lazy-creates them on the first `HomesteadScene` / `OceanScene` load.
- Test flows that never reach a gameplay scene won't have HUD.

Fixes:

- Run Play tests starting from `BootstrapScene` and reach `HomesteadScene`.
- If a new gameplay scene also needs the HUD, add it to the `SceneNames` check in `PersistentHudCoordinator.OnSceneLoaded`.

---

### 5.4 `ToastMsg.Show(...)` does nothing

Cause A: The `toastMsgPrefab` SerializeField on `ProjectLifetimeScope` is empty.
Cause B: `ToastMsg` was created but its UIDocument elements haven't initialized yet.

Fixes:

- Check the Inspector slot on BootstrapScene's `ProjectLifetimeScope`.
- `ToastMsg` must initialize its UIDocument elements before draining the message queue.
- Don't rely solely on `Start()` timing if `ToastMsg.Show()` may be called in the same frame as instantiation.

---

## 6. When to Migrate to `VContainerSettings Project Root LifetimeScope`

The current pattern is fine to keep using. Consider migrating if **two or more** of the following apply.

| Condition | Now | Migrate when |
|---|---|---|
| Number of child LifetimeScopes | `LoginLifetimeScope` / `HomesteadLifetimeScope` / `OceanLifetimeScope` / `PortLifetimeScope` (4 active) | 4 or more active |
| Frequency of new scenes | Low | Frequent enough that `parentReference` setup becomes repetitive |
| Need to reuse `ProjectLifetimeScope` | None | Reused across multiple Unity projects / mods |
| Distribute as a package | None | Can't place a GameObject in BootstrapScene directly |
| Test infrastructure | BootstrapScene load required | Tests need root scope without BootstrapScene |

The child-scope count has reached the "4 or more" trigger, but this section's own migration criterion ("consider migrating if **two or more** conditions apply") is not met — only this one condition is true; scene frequency, package reuse, and test infrastructure still don't call for it. The current Bootstrap + DontDestroyOnLoad pattern remains the effective guidance; revisit if a second condition is also triggered.

---

## 7. Constructor design rules (re-occurrence prevention)

These rules exist because VContainer's `ReflectionInjector` makes the following patterns silently dangerous. The pitfall surfaces only when the type is actually resolved (e.g. via `RegisterBuildCallback` eager-resolve or as an `IInitializable` entry point), so it can hide for a long time when the registered type is sitting unused as a lazy `Lifetime.Singleton`.

### Rule 1. No primitive / `string` parameters in DI-resolved constructors

VContainer resolves every constructor parameter against the container at the moment of resolution. Primitives and `string` are not registered, so the resolve fails with `No such registration of type: System.Int32` (or `System.String`, etc.).

Forbidden:

```csharp
public FooService(int timeoutMs, string baseUrl, bool enableCache) { ... }
```

Allowed — wrap the values in a class:

```csharp
public sealed class FooServiceOptions
{
    public int TimeoutMs { get; }
    public string BaseUrl { get; }
    public bool EnableCache { get; }
    public FooServiceOptions(int timeoutMs, string baseUrl, bool enableCache) { ... }
}

public FooService(FooServiceOptions options) { ... }
```

Register the options with `builder.RegisterInstance(new FooServiceOptions(...));` in `ProjectLifetimeScope`.

### Rule 2. No C# default-value parameters in DI-resolved constructors

VContainer does **not** consult the C# default value when a parameter cannot be resolved — it throws. A signature like the one below looks safe but breaks the first time the type is resolved.

Forbidden:

```csharp
public FooService(IDep dep, int retries = 3) { ... }
public FooService(IDep dep, IOptionalDep optional = null) { ... }
```

Allowed — promote the optional dimension to a policy / options class (Rule 1) or split the constructor into a DI ctor without defaults plus a separate non-DI test ctor.

VContainer's official docs explicitly note that constructor optional dependency is unsupported.

### Rule 3. No side effects in constructors of DI-resolved types

Event subscription, `async` kickoff, scene loading, network calls, file I/O — none of these belong in a constructor. The constructor stores dependencies and validates invariants; lifecycle starts elsewhere.

Move side effects to one of VContainer's entry-point interfaces:

| Need | Interface | When called |
|---|---|---|
| One-shot setup at container build | `VContainer.Unity.IInitializable` | Right after container build, before first `Update` |
| Frame-driven work | `ITickable` / `ILateTickable` / `IFixedTickable` | PlayerLoop |
| Async setup | `IAsyncStartable` | Awaitable from container build |

Pair every subscription with `IDisposable.Dispose` so VContainer auto-unsubscribes at teardown.

Why this matters: putting `lobby.OnSessionExpired += ...` in a constructor makes the constructor a hidden Initialize. If the type is later registered as a lazy singleton without an eager-resolve, the subscription silently never happens (dead code). If the type is later wrapped by a factory or factory-lambda registration, the subscription still happens but the "create" / "start" boundary is gone and unit tests cannot distinguish them.

**Carve-out — Store constructor subscription.** The Store pattern (`NetworkEventBus.Subscribe<T>` in the constructor, `Unsubscribe<T>` in `Dispose`) is a sanctioned exception to "no side effects in constructors": Stores are eagerly resolved in `RegisterBuildCallback` (CLIENT_RULE §6.3), so the subscription is guaranteed live before the first server response arrives — it does not carry the lazy-singleton dead-subscription risk this rule otherwise guards against. See the Store example in `NETWORK_FRAMEWORK.md`.

### Rule 4. Boot-mandatory services use `RegisterEntryPoint`, not `RegisterBuildCallback + Resolve`

When a service must be alive from the moment the container finishes building (typically because it subscribes to events that the system starts publishing immediately), register it as an entry point:

```csharp
builder.RegisterEntryPoint<SessionRecoveryManager>(Lifetime.Singleton).AsSelf();
```

VContainer will instantiate it and call `Initialize()` right after build. This is preferred over the `RegisterBuildCallback(resolver => resolver.Resolve<T>())` pattern because the registration site itself states the lifecycle intent. The callback pattern is fine for ad-hoc "warm caches at boot" cases that have no `Initialize` work.

### Rule 5. EditMode smoke test for the boot container

Add (at least) one EditMode test that loads `BootstrapScene` and confirms `ProjectLifetimeScope.Awake` finishes without exceptions. This is the only practical guard against a future regression that puts a primitive / default-value parameter into a DI-resolved constructor or that introduces a ctor side effect on an unregistered dependency.

```csharp
[Test]
public void ProjectLifetimeScope_Builds_Without_Di_Error()
{
    // Load BootstrapScene (or instantiate the ProjectLifetimeScope prefab/scene fixture)
    // and assert that the container builds without throwing.
}
```

### Rule 6. Test helpers must mirror production lifecycle

If a class uses `IInitializable.Initialize()` to start its lifecycle, the test helper that constructs the instance must also call `Initialize()` — otherwise tests silently exercise a "created but not started" object that does not match production behaviour. The test fixture for `SessionRecoveryManager` calls `mgr.Initialize()` inside its `NewManager(...)` helper exactly to avoid this drift, and reserves a separate `NewManagerWithoutInitialize(...)` for the one test that asserts the un-initialized state.

`SessionRecoveryManager` (options class, `Initialize()` subscription, `RegisterEntryPoint`) is the worked reference for Rules 1–4; `PersistentHudCoordinator` is a second minimal example (resolver-only ctor, subscribe in `Initialize`, unsubscribe in `Dispose`).

---

## 8. Reference Files

- `FS1/Assets/Scripts/Core/DI/ProjectLifetimeScope.cs`
- `FS1/Assets/Scripts/Core/DI/LoginLifetimeScope.cs`
- `FS1/Assets/Scripts/Core/DI/HomesteadLifetimeScope.cs`
- `FS1/Assets/Scripts/Core/DI/OceanLifetimeScope.cs`
- `FS1/Assets/Scripts/Core/DI/PortLifetimeScope.cs`
- `FS1/Assets/Scripts/Core/DI/PortQuestEntryPoint.cs`
- `FS1/Assets/Scripts/Core/BootstrapController.cs`
- `FS1/Assets/Scripts/Views/Login/LoginView.cs`
- `FS1/Assets/Scripts/ViewModels/Login/LoginViewModel.cs`
- VContainer source: `Library/PackageCache/jp.hadashikick.vcontainer@.../Runtime/Unity/ParentReference.cs`

VContainer official docs:

- Injecting into MonoBehaviours
- Register MonoBehaviour
- Lifetime Overview
- Project Root LifetimeScope
