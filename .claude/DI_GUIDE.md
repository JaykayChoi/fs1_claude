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
          - ClientNetwork 등록
          - Stores
          - Application State / Services
          - project-level ViewModels
          - Persistent UI prefabs
          - ICmsProvider
          - ProductionPopupFactory
          - ToastMsg

HomesteadScene
 └─ HomesteadLifetimeScope GameObject
     ├─ parentReference.TypeName = "FS1.Core.DI.ProjectLifetimeScope"
     ├─ Scene-scoped 서비스:
     │    - GridCoordinateService (IGridCoordinateService)
     │    - PassabilityManager (pure C#, blockerTile 주입)
     │    - BuildPlacementState (IReadOnlyBuildPlacementState/IBuildPlacementState)
     │    - BuildPlacementService (IBuildPlacementService)
     ├─ RegisterComponentInHierarchy<TilemapBuilder>()
     │                              <FacilitySpawner>()
     │                              <ObjectSpawner>()
     │                              <PlacementInputBinder>()
     │                              <TilemapRendererValidator>()
     │                              <FacilityEditController>()
     │                              <FacilityEditTileOverlay>()
     │                              <GameplayInputBinder>()
     └─ RegisterBuildCallback: FacilitySpawner.SpawnAll() + ObjectSpawner.SpawnAll()

IslandScene (archive, [Obsolete])
 └─ IslandLifetimeScope GameObject (bare-named, MonoScript GUID 보존)
     ├─ parentReference.TypeName = "FS1.Core.DI.ProjectLifetimeScope"
     └─ RegisterComponentInHierarchy<GameplayInputBinder>()
                                  <FacilitySpawnerTopDown>()
                                  <FacilityEditController>()
```

Root container는 `BootstrapScene`에 존재하며 `DontDestroyOnLoad`로 유지됩니다.  
Child scope들은 런타임에 **type name**으로 `ProjectLifetimeScope`를 찾아 parent로 연결합니다.

이 패턴은 현재 프로젝트 규모에서는 충분히 유효합니다. 단, child `LifetimeScope`가 많아지거나 root scope를 prefab/package로 재사용해야 하는 상황이 오면 `VContainerSettings Project Root LifetimeScope`로의 마이그레이션을 검토합니다.

### 주의: LoginScene legacy 예외

현재 `LoginScene`은 아직 DI 구조로 정리되지 않은 legacy 예외입니다.

- `LoginScene`에는 `LoginLifetimeScope`가 없습니다.
- `LoginView`는 LoginScene에 직접 배치되어 있습니다.
- `LoginView`가 `LoginViewModel`을 직접 `new`로 생성합니다.
- `LoginViewModel`은 아직 `ClientNetwork.Instance`를 직접 사용할 수 있습니다.
- `LoginView`가 직접 만든 `LoginViewModel`을 dispose할 수 있습니다.

이 패턴은 **새 코드에서 따라 하면 안 됩니다.**  
나중에 `LoginLifetimeScope`를 추가하고 `LoginViewModel`을 VContainer 관리 대상으로 전환해야 합니다.

---

## 2. Scope 소유권 기준

### ProjectLifetimeScope에 등록하는 것

Scene 전환과 무관하게 유지되어야 하거나, 앱 전체에서 공유되어야 하는 객체를 등록합니다.

예:

- `ClientNetwork`
- `AccountStore`, `ItemStore`, `FacilityStore`, `CrewStore`
- Application State
- Application Service
- project-level ViewModels
- Persistent UI prefab
- ToastMsg
- Popup/View factories
- `ICmsProvider`

### Scene LifetimeScope에 등록하는 것

특정 Scene에만 존재하고, Scene unload 시 함께 사라져야 하는 객체를 등록합니다.

예:

- Scene 전용 좌표 서비스 (`IGridCoordinateService`) — `Lifetime.Scoped`로 등록하고 in-scene `Grid`를 `WithParameter`로 주입. Singleton lifetime 클래스가 scene 단위 인스턴스를 캐시하지 못하도록 함.
- Scene 전용 도메인 서비스 (`PassabilityManager`, `BuildPlacementService`)
- Scene 전용 State (`BuildPlacementState`)
- Scene Binder MonoBehaviour (`TilemapBuilder`, `FacilitySpawner`, `ObjectSpawner`, `PlacementInputBinder`, `FacilityEditController`, `FacilityEditTileOverlay`, `GameplayInputBinder`, `TilemapRendererValidator`)
- Scene 전용 View / Presenter / Controller
- Scene 전용 ViewModel
- Scene-load 직후 자동 실행해야 하는 초기화는 `RegisterBuildCallback`에서 resolver로 호출 (예: `FacilitySpawner.SpawnAll`, `ObjectSpawner.SpawnAll`)

### LoginScene 예외

`LoginScene`은 아직 `LoginLifetimeScope`가 없으므로 이 기준을 완전히 따르지 않습니다.  
이 상태는 legacy migration 대상으로 관리합니다.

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
var so = new SerializedObject(island);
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

## 4. 자주 발생하는 문제

### 4.1 `VContainerException: No such registration of type: ...`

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

### 4.2 `[Inject]` 메서드가 호출되지 않음

원인:

- 해당 `MonoBehaviour`가 어떤 `LifetimeScope`에도 등록되어 있지 않음
- `Object.Instantiate`로 직접 생성됨
- Scene object인데 `RegisterComponentInHierarchy<T>()`가 빠짐

해결:

```csharp
builder.RegisterComponentInHierarchy<MyMonoBehaviour>();
```

동적으로 생성하는 prefab이라면 `Object.Instantiate` 대신 `IObjectResolver.Instantiate` 또는 VContainer 등록 경로를 사용합니다.

---

### 4.3 Persistent HUD가 보이지 않음

원인:

- `MainView`, `TopBarView`, `PopupManager`, `HudManager`는 `BootstrapScene`이나 `LoginScene`에서 생성되지 않습니다.
- `ProjectLifetimeScope.OnSceneLoaded`가 `HomesteadScene` / `OceanScene` / `IslandScene` 첫 로드 시 lazy 생성합니다.
- 테스트 플로우가 gameplay scene에 도달하지 않으면 HUD가 없습니다.

해결:

- Play test는 `BootstrapScene`에서 시작해 `HomesteadScene`까지 진입합니다.
- 새 gameplay scene에서도 HUD가 필요하면 `ProjectLifetimeScope.OnSceneLoaded`의 scene-name 체크에 추가합니다.

---

### 4.4 `ToastMsg.Show(...)`가 동작하지 않음

원인 A:

- `ProjectLifetimeScope`의 `toastMsgPrefab` SerializeField가 비어 있음

원인 B:

- `ToastMsg`는 생성되었지만 UIDocument 요소가 아직 초기화되지 않음

해결:

- BootstrapScene의 `ProjectLifetimeScope` Inspector slot을 확인합니다.
- `ToastMsg`는 queue 처리 전에 UIDocument 요소를 초기화해야 합니다.
- 같은 frame에 `ToastMsg.Show()`가 호출될 수 있다면 `Start()` 타이밍에만 의존하지 않습니다.

---

### 4.5 LoginViewModel이 `ClientNetwork.Instance`를 직접 사용함

현재는 legacy 예외입니다.

원인:

- LoginScene에 `LoginLifetimeScope`가 없음
- `LoginView`가 `LoginViewModel`을 직접 생성함
- `LoginViewModel`이 VContainer 관리 객체가 아님

주의:

- 이 패턴을 새 ViewModel에 복사하지 마세요.
- 새 ViewModel은 `ClientNetwork`를 생성자 주입으로 받아야 합니다.

---

## 5. LoginScene DI 마이그레이션 TODO

현재 상태:

- `LoginScene`에 `LoginLifetimeScope` 없음
- `LoginView`는 Scene GameObject
- `LoginView`가 `LoginViewModel`을 직접 생성
- `LoginViewModel`은 `ClientNetwork.Instance` 직접 사용 가능
- `LoginView`가 직접 만든 `LoginViewModel`을 dispose 가능

목표 구조:

```
LoginScene
 └─ LoginLifetimeScope GameObject
     ├─ parentReference.TypeName = "FS1.Core.DI.ProjectLifetimeScope"
     ├─ RegisterComponentInHierarchy<LoginView>()
     └─ Register<LoginViewModel>(Lifetime.Scoped)
```

마이그레이션 단계:

1. `LoginLifetimeScope` 추가
2. `parentReference.TypeName = "FS1.Core.DI.ProjectLifetimeScope"` 설정
3. `LoginView`를 `RegisterComponentInHierarchy<LoginView>()`로 등록
4. `LoginViewModel`을 Login scope에 등록
5. `LoginView`에서 `[Inject] Construct(LoginViewModel viewModel)` 사용
6. `LoginViewModel` 생성자에서 `ClientNetwork` 주입
7. `LoginView`의 `viewModel.Dispose()` 제거
8. 필요 시 scene 전환을 `IGameSceneService` 같은 scene-flow 코드로 이동

이 작업은 `SceneManager.LoadScene` 정리와 함께 진행하는 것이 자연스럽습니다.

---

## 6. `VContainerSettings Project Root LifetimeScope`로 마이그레이션할 시점

현재 패턴은 계속 사용해도 됩니다.  
다만 아래 조건 중 **2개 이상**이 해당되면 마이그레이션을 검토합니다.

| 조건 | 현재 | 마이그레이션 검토 시점 |
|---|---|---|
| Child LifetimeScope 수 | `HomesteadLifetimeScope` 1개 (active) + `IslandLifetimeScope` 1개 (archive) | 4개 이상 active |
| 새 Scene 추가 빈도 | 낮음 | 자주 추가되어 `parentReference` 설정이 반복될 때 |
| `ProjectLifetimeScope` 재사용 필요 | 없음 | 여러 Unity 프로젝트 / 모드에서 재사용해야 할 때 |
| package 형태 배포 | 없음 | BootstrapScene에 GameObject를 직접 둘 수 없을 때 |
| 테스트 인프라 요구 | BootstrapScene 로드 필요 | BootstrapScene 없이 root scope가 필요할 때 |

마이그레이션이 필요하면 Section 7을 따릅니다.

---

## 7. 마이그레이션 절차 — VContainerSettings Project Root LifetimeScope

> 위험도: 높음  
> Bootstrap flow와 DI 초기화가 깨질 수 있으므로 다른 작업과 섞지 말고 별도 세션에서 진행하세요.

### 1. `VContainerSettings.asset` 생성

- Project Settings → VContainer
- 또는 `Assets/Create/VContainer/VContainer Settings`
- VContainer가 자동 로드할 수 있는 위치에 둡니다.

### 2. `ProjectLifetimeScope` GameObject를 prefab으로 추출

예:

```text
Assets/Prefabs/DI/ProjectLifetimeScope.prefab
```

기존 SerializeField 참조는 asset reference라면 유지됩니다.

### 3. `VContainerSettings.RootLifetimeScope`에 prefab 할당

`VContainerSettings.asset` Inspector에서 RootLifetimeScope 슬롯에 prefab을 넣습니다.

### 4. `ProjectLifetimeScope.Awake`에서 직접 DDOL 제거

```csharp
protected override void Awake()
{
    base.Awake();
    // DontDestroyOnLoad(gameObject); ← Root LifetimeScope는 VContainer가 관리
}
```

### 5. BootstrapScene에서 `ProjectLifetimeScope` GameObject 제거

Root prefab이 자동 생성되므로 BootstrapScene의 기존 GameObject는 중복입니다.

### 6. `BootstrapLifetimeScope` 생성

```csharp
namespace FS1.Core.DI
{
    public sealed class BootstrapLifetimeScope : LifetimeScope
    {
        protected override void Configure(IContainerBuilder builder)
        {
            builder.RegisterComponentInHierarchy<BootstrapController>();
        }
    }
}
```

### 7. BootstrapScene에 `BootstrapLifetimeScope` 추가

새 GameObject를 만들고 `BootstrapLifetimeScope`를 붙입니다.

### 8. `ProjectLifetimeScope.Configure`에서 BootstrapController 등록 제거

기존 코드 제거:

```csharp
builder.RegisterComponentInHierarchy<BootstrapController>();
```

`BootstrapController`는 이제 `BootstrapLifetimeScope`가 소유합니다.

### 9. Child scope의 `parentReference.TypeName` 정리

Project Root가 설정되면 child scope는 configured root를 parent로 사용해야 합니다.

- 수동 `TypeName`은 보통 불필요합니다.
- 그대로 둬도 같은 root type을 가리키면 괜찮을 수 있습니다.
- 단, Play Mode에서 child scope가 `ProjectLifetimeScope` 의존성을 resolve할 수 있는지 반드시 확인합니다.

### 10. Play test

다음 플로우를 확인합니다.

```text
Bootstrap → Login → HomesteadScene
```

확인 항목:

- Console에 `VContainerException` 없음
- `BootstrapController.Start`가 CMS init 수행
- HomesteadScene에서 HUD 표시
- Construct 버튼 → BuildCatalog 열림
- BuildCatalog open 시 player lock / camera mode 적용

---

## 8. Rollback 절차

마이그레이션 중 문제가 생기면 아래 순서로 되돌립니다.

1. `ProjectLifetimeScope` prefab을 BootstrapScene에 다시 GameObject로 배치
2. `ProjectLifetimeScope.Awake`에 `DontDestroyOnLoad(gameObject)` 복구
3. `ProjectLifetimeScope.Configure`에 `RegisterComponentInHierarchy<BootstrapController>()` 복구
4. `BootstrapLifetimeScope` GameObject와 script 제거
5. `VContainerSettings.asset`의 RootLifetimeScope 슬롯 비우기 또는 asset 삭제
6. 기존 child scope의 `parentReference.TypeName` 유지

---

## 9. Reference Files

- `FS1/Assets/Scripts/Core/DI/ProjectLifetimeScope.cs`
- `FS1/Assets/Scripts/Core/DI/HomesteadLifetimeScope.cs` (active)
- `FS1/Assets/Scripts/Core/DI/IslandLifetimeScope.cs` (archive)
- `FS1/Assets/Scripts/Core/BootstrapController.cs`
- `FS1/Assets/Scripts/Views/Login/LoginView.cs`
- `FS1/Assets/Scripts/ViewModels/Login/LoginViewModel.cs`
- VContainer source: `Library/PackageCache/jp.hadashikick.vcontainer@.../Runtime/Unity/ParentReference.cs`
- Plan history: `~/.claude/plans/parsed-launching-shannon.md`

VContainer official docs:

- Injecting into MonoBehaviours
- Register MonoBehaviour
- Lifetime Overview
- Project Root LifetimeScope