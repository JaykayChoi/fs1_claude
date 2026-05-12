# DI / LifetimeScope 가이드

> 이 프로젝트에서 VContainer를 운용하기 위한 실무 메모입니다.
> **DI가 필요한 새 Scene을 추가하기 전** 또는 **`ProjectLifetimeScope`를 리팩토링하기 전** 반드시 읽으세요.

---

## 1. 현재 구조 — Bootstrap + DontDestroyOnLoad 패턴

```
BootstrapScene
 └─ ProjectLifetimeScope GameObject
     └─ Awake()에서 DontDestroyOnLoad(gameObject) 호출
        → 모든 scene 전환 후에도 유지됨
        → 소유:
          - NetworkSession, NetworkEventBus, NetworkConfig
          - LobbyClient (ILobbyClient)
          - AddressablesAssetLoader (IAssetLoader)
          - GameSceneService (IGameSceneService)
          - Stores (AccountStore, ItemStore, FacilityStore, CrewStore — IDisposable)
          - Application State (BuildCatalogState, FacilityEditState, GameplayInputBlockState, InteractionState)
          - Application Service
          - project-level ViewModels
          - Persistent UI prefabs (MainView, TopBarView, PopupManager, HudManager, ToastMsg)
          - ICmsProvider
          - ProductionPopupFactory

LoginScene
 └─ LoginLifetimeScope GameObject
     └─ parentReference.TypeName = "FS1.Core.DI.ProjectLifetimeScope"
        → LoginView는 [Inject] Construct(LoginViewModel)
        → LoginViewModel은 ProjectLifetimeScope에서 등록

HomesteadScene
 └─ HomesteadLifetimeScope GameObject
     ├─ parentReference.TypeName = "FS1.Core.DI.ProjectLifetimeScope"
     ├─ Scene-scoped 서비스:
     │    - GridCoordinateService (IGridCoordinateService)
     │    - PassabilityManager (pure C#, blockerTile 주입)
     │    - OwnedAreaService (IOwnedAreaService)
     │    - BuildPlacementState (IReadOnlyBuildPlacementState/IBuildPlacementState)
     │    - BuildPlacementService (IBuildPlacementService)
     ├─ RegisterComponentInHierarchy<TilemapBuilder>()
     │                              <CameraFollow>().As<ICameraController>()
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

`IslandScene`은 archive 상태 — `Game/World/Archive/IslandLifetimeScope.cs`는 MonoScript 참조 보존을 위해 남아 있으나 새 작업은 진행하지 않습니다.

Root container는 `BootstrapScene`에 존재하며 `DontDestroyOnLoad`로 유지됩니다.
Child scope들은 런타임에 **type name**으로 `ProjectLifetimeScope`를 찾아 parent로 연결합니다.

이 패턴은 현재 프로젝트 규모에서는 충분히 유효합니다. 단, child `LifetimeScope`가 많아지거나 root scope를 prefab/package로 재사용해야 하는 상황이 오면 `VContainerSettings Project Root LifetimeScope`로의 마이그레이션을 검토합니다.

---

## 2. Scope 소유권 기준

### ProjectLifetimeScope에 등록하는 것

Scene 전환과 무관하게 유지되어야 하거나, 앱 전체에서 공유되어야 하는 객체를 등록합니다.

예:

- `NetworkSession`, `NetworkEventBus`, `NetworkConfig`
- `ILobbyClient` / `LobbyClient` (NetworkClientBase 상속)
- `IAssetLoader` / `AddressablesAssetLoader`
- `IGameSceneService` / `GameSceneService`
- `AccountStore`, `ItemStore`, `FacilityStore`, `CrewStore` (전부 `IDisposable`)
- Application State (`BuildCatalogState`, `FacilityEditState`, `InteractionState`, `GameplayInputBlockState`)
- Application Service (`BuildCatalogService`, `FacilityEditService`)
- project-level ViewModels (`MainViewModel`, `TopBarViewModel`, `LoginViewModel`)
- Persistent UI prefab
- `ToastMsg`
- Popup/View factories
- `ICmsProvider`

### Scene LifetimeScope에 등록하는 것

특정 Scene에만 존재하고, Scene unload 시 함께 사라져야 하는 객체를 등록합니다.

예 (Homestead 기준):

- Scene 전용 좌표 서비스 (`IGridCoordinateService`) — `Lifetime.Scoped`로 등록하고 in-scene `Grid`를 `WithParameter`로 주입. Singleton lifetime 클래스가 scene 단위 인스턴스를 캐시하지 못하도록 함.
- Scene 전용 도메인 서비스 (`PassabilityManager`, `BuildPlacementService`, `OwnedAreaService`)
- Scene 전용 State (`BuildPlacementState`)
- Scene Binder MonoBehaviour (`TilemapBuilder`, `FacilitySpawner`, `ObjectSpawner`, `PlacementInputBinder`, `FacilityEditController`, `FacilityEditTileOverlay`, `FacilityEditCircularUI`, `GameplayInputBinder`, `HomesteadFenceBinder`, `CameraFollow`, `CameraZoomBoundsBinder`)
- Scene 전용 View / Presenter / Controller
- Scene 전용 ViewModel
- Scene-load 직후 자동 실행해야 하는 초기화는 `RegisterBuildCallback`에서 resolver로 호출 (예: `FacilitySpawner.SpawnAll`, `ObjectSpawner.SpawnAll`)

---

## 3. 새 Scene에 Parent DI가 필요한 경우 체크리스트

새 Scene 안의 `MonoBehaviour`가 `ProjectLifetimeScope`에 등록된 Store, Application State, Application Service, project-level ViewModel 등을 `[Inject]` 받아야 할 때 사용합니다.

Scene 전용 ViewModel은 보통 해당 Scene의 `XxxLifetimeScope`에 등록합니다.

### 1. Child LifetimeScope 생성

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

### 2. 새 Scene에 GameObject 추가

새 GameObject를 만들고 `XxxLifetimeScope` 컴포넌트를 붙입니다.

### 3. `parentReference.TypeName` 설정

Child scope가 persistent root를 찾을 수 있도록 `parentReference.TypeName`을 설정합니다.

권장 값:

```text
FS1.Core.DI.ProjectLifetimeScope
```

`unity-cli exec` 예시:

```csharp
var so = new SerializedObject(scopeGo);
so.FindProperty("parentReference")
  .FindPropertyRelative("TypeName").stringValue =
    typeof(ProjectLifetimeScope).FullName; // "FS1.Core.DI.ProjectLifetimeScope"
so.ApplyModifiedProperties();
```

Inspector에서 직접 설정해도 됩니다.

1. Scene의 LifetimeScope GameObject 선택
2. `Parent Reference` 펼치기
3. `TypeName`에 `FS1.Core.DI.ProjectLifetimeScope` 입력

### 4. Play Mode 검증

Play Mode에서 해당 Scene을 열고 Console을 확인합니다.

다음과 같은 에러가 나면 parent 연결이 누락된 것입니다.

```text
VContainerException: Failed to resolve ...
No such registration of type: ...
```

### Parent DI가 필요 없는 Scene

아래와 같은 Scene은 child `LifetimeScope`가 없어도 됩니다.

- 순수 로딩 화면
- static asset만 사용하는 튜토리얼 Scene
- `ProjectLifetimeScope`에 등록된 객체를 `[Inject]` 받지 않는 Scene

---

## 4. 동적으로 추가되는 MonoBehaviour의 DI

`FacilitySpawner`처럼 런타임에 `GameObject.AddComponent<T>()`로 컴포넌트를 추가하는 경우 `RegisterComponentInHierarchy`만으로는 `[Inject]`가 호출되지 않습니다.

해결: spawner가 `IObjectResolver`를 주입받아 컴포넌트 추가 직후 `resolver.Inject(component)`를 명시 호출.

```csharp
var handler = go.AddComponent<FacilityClickHandler>();
resolver.Inject(handler);
handler.Setup(facilityId);
```

`resolver.Instantiate(prefab)`은 prefab에 이미 붙어 있는 컴포넌트만 자동 주입합니다. 인스턴스 생성 후 추가되는 컴포넌트는 위 패턴이 필요합니다.

---

## 5. 자주 발생하는 문제

### 5.1 `VContainerException: No such registration of type: ...`

원인:

- child `LifetimeScope`가 parent를 찾지 못함
- `parentReference.TypeName`이 비어 있음
- type name 오타 또는 namespace 누락
- `ProjectLifetimeScope`가 생성되기 전에 child Scene이 먼저 로드됨

해결:

- `parentReference.TypeName`을 다시 확인합니다.
- 플레이어 플로우가 항상 `BootstrapScene`에서 시작하는지 확인합니다.
- Scene에 `ProjectLifetimeScope`를 중복 배치하지 않습니다.

---

### 5.2 `[Inject]` 메서드가 호출되지 않음

원인:

- 해당 `MonoBehaviour`가 어떤 `LifetimeScope`에도 등록되어 있지 않음
- `Object.Instantiate`로 직접 생성됨 (`resolver.Instantiate` 사용해야 함)
- Scene object인데 `RegisterComponentInHierarchy<T>()`가 빠짐
- `AddComponent<T>()`로 동적 추가 후 `resolver.Inject(component)` 호출 누락

해결:

```csharp
builder.RegisterComponentInHierarchy<MyMonoBehaviour>();
```

동적으로 생성하는 prefab이라면 `Object.Instantiate` 대신 `IObjectResolver.Instantiate`를 사용하고, prefab에 없는 컴포넌트를 동적 추가하면 `resolver.Inject(comp)`를 호출합니다.

---

### 5.3 Persistent HUD가 보이지 않음

원인:

- `MainView`, `TopBarView`, `PopupManager`, `HudManager`는 `BootstrapScene`이나 `LoginScene`에서 생성되지 않습니다.
- `ProjectLifetimeScope.OnSceneLoaded`가 `HomesteadScene` / `OceanScene` 첫 로드 시 lazy 생성합니다.
- 테스트 플로우가 gameplay scene에 도달하지 않으면 HUD가 없습니다.

해결:

- Play test는 `BootstrapScene`에서 시작해 `HomesteadScene`까지 진입합니다.
- 새 gameplay scene에서도 HUD가 필요하면 `ProjectLifetimeScope.OnSceneLoaded`의 scene-name 체크에 추가합니다.

---

### 5.4 `ToastMsg.Show(...)`가 동작하지 않음

원인 A: `ProjectLifetimeScope`의 `toastMsgPrefab` SerializeField가 비어 있음
원인 B: `ToastMsg`는 생성되었지만 UIDocument 요소가 아직 초기화되지 않음

해결:

- BootstrapScene의 `ProjectLifetimeScope` Inspector slot을 확인합니다.
- `ToastMsg`는 queue 처리 전에 UIDocument 요소를 초기화해야 합니다.
- 같은 frame에 `ToastMsg.Show()`가 호출될 수 있다면 `Start()` 타이밍에만 의존하지 않습니다.

---

## 6. `VContainerSettings Project Root LifetimeScope`로 마이그레이션할 시점

현재 패턴은 계속 사용해도 됩니다.
다만 아래 조건 중 **2개 이상**이 해당되면 마이그레이션을 검토합니다.

| 조건 | 현재 | 마이그레이션 검토 시점 |
|---|---|---|
| Child LifetimeScope 수 | `LoginLifetimeScope` + `HomesteadLifetimeScope` 2개 active | 4개 이상 active |
| 새 Scene 추가 빈도 | 낮음 | 자주 추가되어 `parentReference` 설정이 반복될 때 |
| `ProjectLifetimeScope` 재사용 필요 | 없음 | 여러 Unity 프로젝트 / 모드에서 재사용해야 할 때 |
| package 형태 배포 | 없음 | BootstrapScene에 GameObject를 직접 둘 수 없을 때 |
| 테스트 인프라 요구 | BootstrapScene 로드 필요 | BootstrapScene 없이 root scope가 필요할 때 |

---

## 7. Reference Files

- `FS1/Assets/Scripts/Core/DI/ProjectLifetimeScope.cs`
- `FS1/Assets/Scripts/Core/DI/LoginLifetimeScope.cs`
- `FS1/Assets/Scripts/Core/DI/HomesteadLifetimeScope.cs`
- `FS1/Assets/Scripts/Game/World/Archive/IslandLifetimeScope.cs` (archive)
- `FS1/Assets/Scripts/Core/BootstrapController.cs`
- `FS1/Assets/Scripts/Views/Login/LoginView.cs`
- `FS1/Assets/Scripts/ViewModels/Login/LoginViewModel.cs`
- VContainer source: `Library/PackageCache/jp.hadashikick.vcontainer@.../Runtime/Unity/ParentReference.cs`

VContainer official docs:

- Injecting into MonoBehaviours
- Register MonoBehaviour
- Lifetime Overview
- Project Root LifetimeScope
