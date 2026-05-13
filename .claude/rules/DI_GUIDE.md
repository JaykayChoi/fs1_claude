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
          - AddressablesAssetLoader (IAssetLoader)
          - GameSceneService (IGameSceneService)
          - Stores (AccountStore, ItemStore, FacilityStore, CrewStore — IDisposable)
          - Application State (BuildCatalogState, FacilityEditState, GameplayInputBlockState, InteractionState)
          - Application Services
          - project-level ViewModels
          - Persistent UI prefabs (MainView, TopBarView, PopupManager, HudManager, ToastMsg)
          - ICmsProvider
          - ProductionPopupFactory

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
     │                              <ObjectSpawner>()
     │                              <PlacementInputBinder>()
     │                              <TilemapRendererValidator>()
     │                              <FacilityEditController>()
     │                              <FacilityEditTileOverlay>()
     │                              <FacilityEditCircularUI>()
     │                              <GameplayInputBinder>()
     │                              <HomesteadFenceBinder>()
     │                              <HomesteadCloudOverlayController>()
     └─ RegisterBuildCallback: FacilitySpawner.SpawnAll() + ObjectSpawner.SpawnAll()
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
- `AccountStore`, `ItemStore`, `FacilityStore`, `CrewStore` (all `IDisposable`)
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
- Scene Binder MonoBehaviours (`TilemapBuilder`, `FacilitySpawner`, `ObjectSpawner`, `PlacementInputBinder`, `FacilityEditController`, `FacilityEditTileOverlay`, `FacilityEditCircularUI`, `GameplayInputBinder`, `HomesteadFenceBinder`, `CameraFollow`, `CameraZoomBoundsBinder`)
- Scene-only Views / Presenters / Controllers
- Scene-only ViewModels
- Initialization that must run right after scene load via `RegisterBuildCallback` (e.g. `FacilitySpawner.SpawnAll`, `ObjectSpawner.SpawnAll`)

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

- `MainView`, `TopBarView`, `PopupManager`, `HudManager` are not created in `BootstrapScene` or `LoginScene`.
- `ProjectLifetimeScope.OnSceneLoaded` lazy-creates them on the first `HomesteadScene` / `OceanScene` load.
- Test flows that never reach a gameplay scene won't have HUD.

Fixes:

- Run Play tests starting from `BootstrapScene` and reach `HomesteadScene`.
- If a new gameplay scene also needs the HUD, add it to the scene-name check in `ProjectLifetimeScope.OnSceneLoaded`.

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
| Number of child LifetimeScopes | `LoginLifetimeScope` + `HomesteadLifetimeScope` (2 active) | 4 or more active |
| Frequency of new scenes | Low | Frequent enough that `parentReference` setup becomes repetitive |
| Need to reuse `ProjectLifetimeScope` | None | Reused across multiple Unity projects / mods |
| Distribute as a package | None | Can't place a GameObject in BootstrapScene directly |
| Test infrastructure | BootstrapScene load required | Tests need root scope without BootstrapScene |

---

## 7. Reference Files

- `FS1/Assets/Scripts/Core/DI/ProjectLifetimeScope.cs`
- `FS1/Assets/Scripts/Core/DI/LoginLifetimeScope.cs`
- `FS1/Assets/Scripts/Core/DI/HomesteadLifetimeScope.cs`
- `FS1/Assets/Scripts/Core/DI/OceanLifetimeScope.cs`
- `FS1/Assets/Scripts/Core/BootstrapController.cs`
- `FS1/Assets/Scripts/Views/Login/LoginView.cs`
- `FS1/Assets/Scripts/ViewModels/Login/LoginViewModel.cs`
- VContainer source: `Library/PackageCache/jp.hadashikick.vcontainer@.../Runtime/Unity/ParentReference.cs`

VContainer official docs:

- Injecting into MonoBehaviours
- Register MonoBehaviour
- Lifetime Overview
- Project Root LifetimeScope
