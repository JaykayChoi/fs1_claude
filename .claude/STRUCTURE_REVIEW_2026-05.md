# FS1 클라이언트 구조 정비 계획

- **작성일**: 2026-05-12
- **범위**: FS1 Unity 클라이언트 — 181 C# 파일 / 32,193 라인 / 6 씬
- **위상**: 정비 완료 시점부터 본 문서가 FS1 클라이언트 아키텍처의 권위 있는 단일 소스. `.claude/rules/CLIENT_RULE.md` 등 기존 문서는 §6 의 인벤토리에 따라 동기화.

---

## 0. 한 페이지 요약

### 결정 사항

| 항목 | 결정 |
|---|---|
| **폴더 구조** | 최상위 폴더 변경 없음. 하위 신규 경로 추가: `Core/Assets/`, `Core/Navigation/GameSceneService`, `Network/Core/NetworkClientBase`, `Network/Clients/`, `Views/Main/Sections/`, `Game/World/{Homestead,Coords,Archive}/`, `Editor/{Menus,Diagnostics}/`. `Game/Island/` 폐기, `Assets/Editor/` 폐기 (`Assets/Scripts/Editor/` 로 통합), `Test/` → `Tests/` |
| **외부 라이브러리** | Addressables 도입 (신규 자산) + UniTask 도입 + R3 미도입. 패키지: `com.unity.addressables`, `com.cysharp.unitask` |
| **Archive 정책** | `Game/World/Archive/` 폴더로 격리 (Pillar 1). `[Obsolete]` 마킹 + 신규 코드 추가 금지. 폴더는 "사용 안 함 표시" 의미만 (Production 빌드 포함) |
| **Reactive 라이브러리** | in-house `ReactiveProperty<T>` 유지 (operator 미사용, 32 호출 모두 단순 `+= handler`) |

### Pillar

| # | Pillar | 왜 |
|---|---|---|
| 1 | 폴더 정비 (Game/World 3분할 + Archive 격리 + Editor 통합 + 신규 경로) | 후속 Pillar 의존 신규 경로(`Core/Assets/`, `Network/Clients/`, `Views/Main/Sections/`, `Editor/{Menus,Diagnostics}/`) 부재 + `Game/World/` Homestead/Coords/Archive 혼재 + 사용 중단된 TopDown 코드가 신규 코드와 같은 폴더 + `Assets/Editor/` 와 `Assets/Scripts/Editor/` 두 폴더 분리 |
| 2 | Network `ClientNetwork` → `NetworkClientBase` + `ILobbyClient` | `ClientNetwork.cs` 464라인 거대 클래스 + `.Instance` singleton → mock 불가, 테스트 작성 불가. 현재 사용 서버 채널은 C2L (Lobby) 만 — `NetworkClientBase` abstract + `ILobbyClient` 단일 구현체 |
| 3 | Store `IDisposable` + `eventBus.Unsubscribe<T>` | Store ctor 가 `Subscribe<T>` 만 호출하고 `Unsubscribe` 누락 → 씬 전환/재로그인 시 dangling subscriber 누수 + 중복 호출 |
| 4 | `IGameSceneService` 도입 + `SceneManager.LoadScene` 직호 제거 + `LoginLifetimeScope` | `SceneManager.LoadScene` 이 View 에서 직호출되어 흐름 추적/mock 불가 + `LoginViewModel.cs:9-15` 의 `// LEGACY DI EXCEPTION` 부채 (`ClientNetwork.Instance` 직접 사용) |
| 5 | Async 인프라 현대화 — `Task` → UniTask 전면 + `async void` try/catch | `Task` awaiter 가 await 마다 GC 할당 + `async void` 가 try/catch 없이 쓰여서 silent crash + `CancellationToken` 부재로 View destroy 후 callback 실행 |
| 6 | `ConsoleCommand` Dev/Editor 격리 (`#if UNITY_EDITOR \|\| DEVELOPMENT_BUILD`) | `ConsoleCommand.cs` 1,223라인이 현재 가드 없이 Shipping 빌드에 포함됨 → 출시 빌드에서 백쿼트 키로 치트 콘솔 노출 (보안 위험). 거대 클래스 자체는 개발자 본인 도구라 분할 안 함 |
| 7 | `MainView`/`ProductionPopupView` 거대 클래스 분할 + Sections + Mock 데이터 추방 | `MainView.cs` 922라인 (HUD+ESC+Build+Storage+Chat+`Resources.Load` 혼재) + `ProductionPopupView.cs` 588라인 (Mock 데이터 `:21-44` 박힘) |
| 8 | `FacilityClickHandler` 11 static flag → `IReadOnly*State` | `FacilityClickHandler.cs:53-95` 의 11개 `static` 필드로 전역 상태 보유 → 테스트 격리 불가 + 씬 재진입 시 stale 상태로 입력 차단 버그 |
| 9 | Application State convention 슬림화 (1~2 prop는 single file) | 모든 State 가 5-file split 강제 — `BuildCatalogState`(1 prop), `FacilityEditState`(2 prop) 도 5파일씩 차지해 보일러플레이트 과다 |
| 10 | `IAssetLoader` (신규 자산) + Addressables Group | 신규 자산 (Ocean 타일맵, MainView 아이콘, NetworkConfig 등) 의 `Resources.Load` 를 `IAssetLoader` 로 마이그레이션. **Cms 자산 (Cms.cs 의 10건 Resources.Load) 은 codegen 출력이라 직접 수정 불가** → Addressables Group 으로 Resources 폴더 포함하는 우회 전략. Cms 자산의 IAssetLoader 마이그레이션은 codegen 변경 가능 시점에 별도 |
| 11 | `OceanPathfinder` GC 버퍼 재사용 | `FindPath` 호출마다 `List<>`, `Dictionary<>`, `PriorityQueue<>` 등 컬렉션을 신규 할당 → 항구 클릭당 GC.Alloc 수백 KB, 다회 클릭 시 GC spike |
| 12 | Camera 통합 (`ICameraController` interface) | `CameraFollow`(Homestead) 와 `OceanCamera`(Ocean) 가 별도 클래스인데 사용 코드가 두 타입을 직접 참조 → 씬별 분기 발생 |
| 13 | `HudManager`/`IHudView` 정리 | `IHudView` 구현체가 `HudViewBase` 1개뿐 (redundant interface) + `HudManager.NavigateTo` production 호출 0건 (dead code) |
| 14 | Test 폴더 정비 (Diagnostics 분리) | `Tests/` 13 파일 중 NUnit `[Test]` 와 `Debug.Log` 진단 스크립트 혼재 — Diagnostics 만 `Editor/Diagnostics/` 로 분리 |
| 15 | .md 문서 동기화 (§6 인벤토리) | 본 정비 후 기존 `.claude/rules/CLIENT_RULE.md`, `DI_GUIDE.md`, `NETWORK_API_GUIDE.md`, memory 문서가 모두 stale → 신규 패턴 미반영 시 옛 패턴으로 회귀 |

### 진행 상황 (2026-05-13 기준)

| # | Pillar | 상태 | 커밋 | 비고 |
|---|---|---|---|---|
| 1 | 폴더 정비 | ✅ 완료 | a9a1b39 | Game/World 3분할 (Coords/Homestead/Archive), Editor 통합 (Menus/Diagnostics/OceanMap), 신규 경로 (Core/Assets, Network/Clients) |
| 2 | NetworkClientBase + ILobbyClient | ✅ 완료 | a9a1b39 | ClientNetwork 삭제, NetworkClientBase abstract + ILobbyClient 단일 구현체 |
| 3 | Store IDisposable + Unsubscribe | ✅ 완료 | a9a1b39 | 4개 Store (Account/Item/Facility/Crew) IDisposable + Dispose 에서 eventBus.Unsubscribe + lobby.OnSessionExpired -= |
| 4 | IGameSceneService + LoginLifetimeScope | ✅ 완료 | a9a1b39 + 948a990 | LoginLifetimeScope GameObject 배치 + Configure 에 LoginView/LoginViewModel 등록 |
| 5 | UniTask 마이그레이션 | ✅ 완료 | a9a1b39 | Task → UniTask 전면, async void 가드, UniTaskCompletionSource.TrySetResult |
| 6 | ConsoleCommand Dev/Editor 격리 | ✅ 완료 | a9a1b39 | `#if UNITY_EDITOR \|\| DEVELOPMENT_BUILD` 가드 추가, Shipping 빌드 치트 노출 차단 |
| 7 | MainView/ProductionPopup 분할 | ✅ 완료 | c513b47 + 후속 | MainView 935 → 130 라인. `Views/Main/Sections/` 신규 경로 + `MainViewSection` base + `HudHeaderSection` / `ChatSection` / `NavButtonsSection` / `BuildCatalogSection` 4 분할. MainView 는 [Inject] / lifecycle / ESC / OnLocaleChanged·OnEnterHud·OnLeaveHud·OnBackRequested 위임 / FacilityClicked → popupFactory 만 보유. ProductionPopup Mock data ViewModel 이동은 선행 |
| 8 | FacilityClickHandler statics → State | ✅ 완료 | a9a1b39 + 4498392 | 11 static → InteractionState (신규) + FacilityEditState 확장. FacilitySpawner 가 resolver.Inject(handler) 동적 DI. 입력 누수 후속 수정 (FacilityClickHandler.IsPointerOverUIToolkit 조상 chain walk) |
| 9 | State convention 슬림화 | ✅ 완료 | a9a1b39 | BuildCatalogState 3 파일 → 1 파일, FacilityEditState 3 파일 → 1 파일 + dead TileX/TileY/SetPosition 제거 |
| 10 | IAssetLoader + Addressables Group | ⚠ Phase A 완료 | 6661421 + 907bb28 | Cms_Compat (10 entries) + Resources_Compat (5 entries — Art/Config/OceanMap/Data/World) Addressables 그룹 등록. **Phase B (22 production callsite Resources.Load → IAssetLoader 비동기 변환) deferred** — sync→async 캐스케이드 + 주소 매핑 callsite 당 20-30분 소요 |
| 11 | OceanPathfinder GC 버퍼 | ✅ 완료 | a9a1b39 | static reuse buffer (MinHeap.Clear, gScore/cameFrom/closed Dictionary 재사용) + FindPath/FindNearestNavigable 양쪽 적용 + ReconstructPath/SmoothPath dest 버퍼 패턴 |
| 12 | ICameraController interface | ❌ skip | 0559374 | 도입 시도했으나 소비자 0건 dead abstraction 으로 revert. 두 카메라 (CameraFollow/OceanCamera) 표면이 너무 달라 자연스러운 공통 추상이 안 됨. 추후 실 소비자 발생 시점에 재도입 검토 |
| 13 | HudManager/IHudView 정리 | ✅ 완료 | a9a1b39 | IHudView 삭제, HudManager.NavigateTo dead code 제거 |
| 14 | Test 폴더 정비 (Diagnostics 분리) | ✅ 완료 | a9a1b39 | Tests/ → Editor/Diagnostics/ 이동 (13 파일) |
| 15 | .md 문서 동기화 | ✅ 완료 | 00825ee + 6661421 | NETWORK_API_GUIDE / project_client_network / DI_GUIDE / tile_grid_system / facility_anchor_convention / CLIENT_RULE 갱신. Unity Editor 씬/빌드 설정 (LoginLifetimeScope 배치 / IslandScene 빌드 제외 / ClientNetworkBootstrap 배치 / Cms_Compat 그룹) 동반 적용 |

**부수 산출물:**
- `.claude/rules/UI_TOOLKIT.md` 신규 (커밋 `ffad2e4`) — `paths: ["**/*.uxml", "**/*.uss"]` 한정. ScrollView 작성 시 UXML 의 `touch-scroll-type="Elastic"` + C# 커스텀 마우스 드래그 핸들러 (`pointerType == touch` early-return, `scrollOffset` clamp, popup backdrop 보호) 의무 명시.
- ScrollView 4개 (ProductionPopup×2, MainView 빌드카탈로그×2, ConsoleCommand) 에 `touch-scroll-type="Elastic"` UXML 속성 + 커스텀 드래그 핸들러 터치 패스스루 (커밋 `b931960`).
- ProductionPopup 캐시 인스턴스 재오픈 시 `scrollOffset = Vector2.zero` 리셋 (커밋 `4498392`).
- ProductionPopup 빈 영역 입력 누수 차단 (`IsPointerOverUIToolkit` 조상 chain walk, 커밋 `4498392`).
- 마우스 드래그 over-scroll hard clamp (커밋 `e737cd3`).

**검증:**
- 모든 commit 컴파일 클린 (`unity-cli console --type error` → `[]`)
- 사용자 Play mode 진입 검증 통과 (Login → Homestead → ProductionPopup → 시설 클릭/드래그/카메라 이동/스크롤 정상)

---

## 1. 정비 후 폴더 구조

### 1.1 폴더 트리

```
FS1/Assets/Scripts/
├── Core/
│   ├── Base/                        # ReactiveProperty<T>, IReadOnlyReactiveProperty<T>, ViewModelBase
│   ├── Config/                      # GameConfig 등 ScriptableObject
│   ├── DI/
│   │   ├── ProjectLifetimeScope.cs
│   │   ├── HomesteadLifetimeScope.cs
│   │   └── LoginLifetimeScope.cs
│   ├── Navigation/
│   │   ├── HudManager.cs
│   │   ├── HudViewBase.cs
│   │   ├── IGameSceneService.cs
│   │   └── GameSceneService.cs
│   ├── Popup/
│   ├── Toast/                       # ToastMsg (sole static)
│   ├── Assets/
│   │   ├── IAssetLoader.cs
│   │   └── AddressablesAssetLoader.cs
│   └── Utility/
│
├── Models/
│   ├── AccountStore.cs, IAccountStore.cs
│   ├── ItemStore.cs, IItemStore.cs
│   ├── FacilityStore.cs, IFacilityStore.cs
│   ├── CrewStore.cs, ICrewStore.cs
│   └── Application/
│       ├── BuildCatalogState.cs (slim, 1 file)
│       ├── BuildPlacementState/Service
│       ├── FacilityEditState/Service (slim, 2 files)
│       ├── GameplayInputBlockState/Service
│       └── InteractionState/Service
│
├── ViewModels/
│   ├── Common/ (TopBarViewModel)
│   ├── Login/  (LoginViewModel — VContainer-managed)
│   └── Main/   (MainViewModel, ProductionPopupViewModel + Factory)
│
├── Views/
│   ├── Common/ (TopBarView)
│   ├── Login/  (LoginView, DevLoginCache)
│   ├── World/  (FacilityEditCircularUI)
│   └── Main/
│       ├── MainView.cs (~200 lines)
│       ├── ProductionPopupView.cs (~300 lines)
│       └── Sections/
│           ├── BuildCatalogSection.cs
│           ├── StorageSection.cs
│           ├── ChatStripSection.cs
│           └── MainNavButtonsSection.cs
│
├── UI/                              # uxml + uss (no .cs)
│   ├── Common/  (common.uss, top-bar.{uxml,uss})
│   ├── Login/
│   ├── Main/
│   ├── Debug/
│   └── Toast/
│
├── Factories/
│   └── ProductionPopupFactory.cs
│
├── Network/
│   ├── Core/
│   │   ├── HttpTransport.cs
│   │   ├── NetworkSession.cs
│   │   ├── NetworkConfig.cs
│   │   ├── NetworkEventBus.cs
│   │   └── NetworkClientBase.cs    # 공용 추상 클래스 — Send/Publish/Dispatch/HandleError + shared events
│   ├── Clients/
│   │   └── ILobbyClient.cs        / LobbyClient.cs        # C2L → L2C
│   ├── ClientNetworkBootstrap.cs   # Ping driver MonoBehaviour (~50 lines)
│   ├── ServerErrorService.cs
│   ├── ItemDiffEvent.cs, ItemStatusEvent.cs
│   └── *_gen.cs                    # codegen (C2L, L2C, C2E, E2C, C2P, P2C, C2Pf, Pf2C, Co, Error)
│
├── Cms/
│   ├── Cms.cs, Enum.cs, Id.cs, CmsType.cs, Const.cs, CmsProvider.cs   # codegen
│   ├── CmsEx.cs                    # derived lookup maps
│   ├── CmsLocalization.cs
│   └── Resources/Cms/              # 8 ScriptableObject .asset (Pillar 10 후 Addressables)
│
├── Game/
│   ├── Camera/
│   │   ├── ICameraController.cs
│   │   └── CameraFollow.cs         # Homestead 용 — ICameraController 구현
│   ├── Debug/
│   │   ├── ConsoleCommand.cs       (~200 lines, dispatcher only)
│   │   ├── IConsoleCommandRegistry.cs
│   │   ├── ConsoleCommandRegistry.cs
│   │   ├── IConsoleCommandModule.cs
│   │   └── Modules/
│   │       ├── OceanConsoleCommands.cs
│   │       ├── HomesteadConsoleCommands.cs
│   │       ├── PlayerConsoleCommands.cs
│   │       ├── CameraConsoleCommands.cs
│   │       └── NetworkConsoleCommands.cs
│   ├── Ocean/
│   │   ├── OceanSceneManager.cs, OceanPathfinder.cs (Pillar 11 GC fix)
│   │   ├── OceanCamera.cs          # ICameraController 구현
│   │   ├── ShipController.cs, ShipRenderer.cs
│   │   ├── PortMarkerManager.cs, PortMarkerClickHandler.cs
│   │   ├── IShipSpeedStrategy.cs, FixedSpeedStrategy.cs, WindCurrentSystem.cs
│   │   ├── OceanCollision.cs, OceanReachability.cs, OceanCoordConverter.cs
│   │   ├── OceanTileRemap.cs, OceanEnums.cs, IOceanConfig.cs
│   │   ├── WorldTilemapData.cs, WorldTilemapRendererDriver.cs
│   │   ├── Data/                   (WindCurrentData)
│   │   └── Rendering/              (ShaderRenderer, CopyTextureRenderer)
│   ├── Player/
│   │   ├── PlayerController.cs
│   │   ├── ICharacterMover.cs, AutoCharacterMover.cs
│   └── World/
│       ├── Homestead/
│       │   ├── TilemapBuilder.cs
│       │   ├── FacilitySpawner.cs, ObjectSpawner.cs
│       │   ├── FacilityEditController.cs
│       │   ├── FacilityClickHandler.cs    (static flags 제거됨, Pillar 8)
│       │   ├── FacilityEditTileOverlay.cs
│       │   ├── HomesteadFenceBinder.cs
│       │   ├── PassabilityManager.cs, OwnedAreaService.cs
│       │   ├── SettlementRuleBasedTileMapBuilder.cs
│       │   ├── HomesteadCloudOverlayController.cs
│       │   ├── PlacementInputBinder.cs
│       │   ├── CameraZoomBoundsBinder.cs
│       │   ├── TilemapRendererValidator.cs
│       │   └── GameplayInputBinder.cs     (구 Game/Island/ 에서 이동)
│       ├── Coords/
│       │   ├── IGridCoordinateService.cs
│       │   ├── GridCoordinateService.cs
│       │   └── SortingLayerUtil.cs
│       └── Archive/                                 # 사용 중단 코드 (Pillar 1 에 통합)
│           ├── *TopDown.cs                          # 22 파일 (Island/Feature/Zone/Terrain/Tile/Spawned 등)
│           ├── ConsoleCommandGridOverlayTopDown.cs
│           └── IslandLifetimeScope.cs
│
├── Editor/
│   ├── Cms/                        # CmsScriptableObjectImporter (codegen) + Verifier
│   ├── Menus/
│   │   ├── GameConfigSetup.cs
│   │   └── HomesteadBakeMenu.cs
│   └── Diagnostics/
│       ├── ResourcesLoadDiagnostic.cs
│       ├── BatchModeDiagnostic.cs
│       └── DevLoginDiagnostic.cs
│
└── Tests/                                          # 평탄 구조
    ├── ReactivePropertyTests.cs
    ├── CmsExLookupTests.cs
    ├── OceanPathfinderTests.cs
    ├── LoginFlowTests.cs                            # Mock ILobbyClient 사용
    └── ItemStoreTests.cs
```

---

## 2. Reference 패턴 (Ocean / Player)

새 시스템을 짤 때 본받을 패턴.

### 2.1 Composition Root — `OceanSceneManager`

`OceanSceneManager.cs:11`:
```csharp
[DefaultExecutionOrder(-100)]
public sealed class OceanSceneManager : MonoBehaviour
```

`OceanSceneManager.cs:59-67` — 2-phase init:
```csharp
private void Awake()
{
    config = Resources.Load<GameConfig>("Config/GameConfig")
        ?? throw new InvalidOperationException("[OceanSceneManager] GameConfig not found");
    StartCoroutine(LoadAndInit());
}
```

`OceanSceneManager.cs:100-133` — wire-up: load → pure-C# graph → Init(MonoBehaviours) → subscribe:
```csharp
tilemapData = new WorldTilemapData(cleanedBytes);
collision = new OceanCollision(tilemapData);
IShipSpeedStrategy speedStrategy = config.OceanSpeedMode == OceanSpeedMode.Fixed
    ? (IShipSpeedStrategy)new FixedSpeedStrategy(config)
    : new WindCurrentSystem(windData);

shipController.Init(startPos, collision, speedStrategy);
oceanCamera.Init(shipController, config.MinZoom, config.MaxZoom);
oceanCamera.OnWorldTileClicked += HandleWorldClick;
```

`OceanSceneManager.cs:288-296` — 대칭 teardown:
```csharp
private void OnDestroy()
{
    if (oceanCamera != null) oceanCamera.OnWorldTileClicked -= HandleWorldClick;
    if (portMarkerManager != null) portMarkerManager.PortClicked -= HandlePortClicked;
    if (shipController != null) shipController.PathCompleted -= HandleShipArrived;
}
```

### 2.2 Init() DI for MonoBehaviour — `ShipController`

`ShipController.cs:38-46, 67`:
```csharp
public void Init(Vector2 startPosition, OceanCollision col, IShipSpeedStrategy speed)
{
    position = startPosition;
    collision = col;
    speedStrategy = speed;
}

private void Update()
{
    if (collision == null) return;
    UpdateMovement();
}
```

### 2.3 Pure static helper

`OceanPathfinder.cs:12`:
```csharp
public static class OceanPathfinder
{
    public static List<Vector2> FindPath(
        Vector2 startPos, Vector2 goalPos, WorldTilemapData tilemap, ...)
```

`Update()`/Inspector/라이프사이클 불필요 + 결정적 → static.

### 2.4 Strategy 패턴

`IShipSpeedStrategy.cs:5-8`:
```csharp
public interface IShipSpeedStrategy
{
    float GetSpeed(Vector2 worldPos, int heading8);
}
```

`FixedSpeedStrategy.cs:5-15`:
```csharp
public sealed class FixedSpeedStrategy : IShipSpeedStrategy
{
    private readonly IOceanConfig config;
    public FixedSpeedStrategy(IOceanConfig config) { this.config = config; }
    public float GetSpeed(Vector2 worldPos, int heading8) => config.OceanFixedSpeed;
}
```

### 2.5 Pure C# `sealed class` 상태 헬퍼

`OceanCollision.cs:10-30`:
```csharp
public sealed class OceanCollision
{
    private readonly WorldTilemapData tilemap;
    public OceanCollision(WorldTilemapData tilemap) { this.tilemap = tilemap; }
    public bool IsBlocked(Vector2 pos) { ... }
}
```

### 2.6 Leaf module — `PlayerController`

외부 노출 = `IsMovementBlocked` bool 1개 (`PlayerController.cs:40`). `Awake` 자기 완결.

### 2.7 Narrow interface over fat ScriptableObject

`IOceanConfig.cs` — `GameConfig` 30+ 필드 중 Ocean이 보는 5개만 노출. Ocean은 인터페이스 의존, `GameConfig` 확장 무영향.

### 2.8 Cheat Sheet

| 필요 | 패턴 | Reference |
|---|---|---|
| 씬 진입점 하나 + 모든 wiring | `[DefaultExecutionOrder(-100)]` + composition root MonoBehaviour | `OceanSceneManager.cs:11` |
| MonoBehaviour VContainer 우회 의존 주입 | `public void Init(...)` + Update null guard | `ShipController.cs:38-46, 67` |
| Pure 알고리즘 | `public static class` | `OceanPathfinder.cs:12` |
| 상태 있는 헬퍼, 라이프사이클 불필요 | `sealed class` + ctor injection | `OceanCollision.cs:10` |
| Boot 시 선택 변경 가능한 동작 | Interface + `sealed` impls + composition root branch | `IShipSpeedStrategy.cs` |
| Leaf 게임플레이 액터 | `[SerializeField]` + `GetComponent`; 외부 노출 bool 1개 | `PlayerController.cs` |
| Fat SO 부분만 사용 | 좁은 `IXxxConfig` interface | `IOceanConfig.cs` |

---

## 3. 17개 Pillar 작업 상세

### Pillar 1. 폴더 정비 (+ Archive 격리 + Editor 통합)

**왜**: 후속 Pillar 가 의존할 신규 경로 부재 + `Game/World/` 가 Homestead/Coords/Archive 혼재 + 사용 중단된 TopDown 22 파일이 활성 코드와 같은 폴더 + `Assets/Editor/` 와 `Assets/Scripts/Editor/` 두 폴더 분리.

**작업 대상**:
- `FS1/Assets/Scripts/Game/World/` 의 `.cs` 파일 전수 (활성 17 + TopDown 22)
- `FS1/Assets/Scripts/Game/Island/GameplayInputBinder.cs`
- `Core/DI/IslandLifetimeScope.cs` (Archive 로 이동, `ProjectLifetimeScope.OnSceneLoaded` 의 IslandScene 분기 제거)
- `Game/Debug/ConsoleCommandGridOverlayTopDown.cs`
- `Editor/` 루트의 `GameConfigSetup.cs`, `HomesteadBakeMenu.cs`
- `FS1/Assets/Editor/CoastTileSetup.cs`, `FS1/Assets/Editor/OceanMap/PortDatabaseImporter.cs`
- `Test/` 폴더

**작업 내용** (§1.1 트리 참조):

1. **활성 코드 분류**:
   - `Game/World/Homestead/` 신설 — 활성 17 파일 + `GameplayInputBinder.cs` (`Game/Island/` 폐기)
   - `Game/World/Coords/` 신설 — Grid 관련 3 파일 (`IGridCoordinateService`, `GridCoordinateService`, `SortingLayerUtil`). **폴더 이름 `Coords` 인 이유**: Unity 의 `Grid` 컴포넌트와 namespace 충돌 회피.

2. **TopDown 격리**:
   - `Game/World/Archive/` 신설 — 22 TopDown 파일 + `IslandLifetimeScope.cs` + `ConsoleCommandGridOverlayTopDown.cs`
   - namespace: `FS1.Game.World.Archive`
   - `Assets/Scenes/IslandScene.unity` 를 Build Settings 에서 제거 (씬 파일은 유지)
   - `ProjectLifetimeScope.OnSceneLoaded` 의 `IslandScene` 분기 제거
   - Archive 폴더는 "사용 안 함 표시" 의미. 신규 코드 추가 금지

3. **신규 경로 골격** (후속 Pillar 가 채움):
   - `Views/Main/Sections/` (Pillar 7)
   - `Core/Assets/` (Pillar 10)
   - `Core/Navigation/` 에 `GameSceneService` 자리 (Pillar 4)
   - `Network/Clients/`, `Network/Core/` (Pillar 2)
   - `Editor/Diagnostics/` (Pillar 14)

4. **Editor 통합**:
   - `Assets/Editor/CoastTileSetup.cs`, `Assets/Editor/OceanMap/PortDatabaseImporter.cs` → `Assets/Scripts/Editor/` 이동
   - `Assets/Editor/` 폴더 폐기 (`Editor/Cms/` 는 codegen 출력이므로 이동 금지)
   - `Editor/GameConfigSetup.cs`, `Editor/HomesteadBakeMenu.cs` → `Editor/Menus/` 하위로

5. **Tests/**: `Test/` → `Tests/` 이름 변경 (평탄 구조 유지)

6. **namespace 갱신**:
   - 활성 Homestead: `FS1.Game.World` → `FS1.Game.World.Homestead`
   - Coords: → `FS1.Game.World.Coords`
   - Archive: → `FS1.Game.World.Archive`
   - GameplayInputBinder: `FS1.Game.Island` → `FS1.Game.World.Homestead`

7. **`using` 갱신** (caller 전체):
   - `using FS1.Game.World;` 가 있던 모든 파일에 `using FS1.Game.World.Homestead;` + `using FS1.Game.World.Coords;` 병기
   - `using FS1.Game.Island;` 제거
   - Archive 의존 caller (예: ConsoleCommand) 는 `using FS1.Game.World.Archive;`

**영향**: 약 50+ 파일 이동 + namespace 갱신 + `using` 갱신.

**검증**:
1. `unity-cli refresh_unity --compile request && unity-cli console --type error` → 에러 0
2. Homestead Play Mode: 시설 배치/편집/드래그 회귀 없음
3. `Get-ChildItem "FS1/Assets/Editor"` → 빈 결과 또는 폴더 부재
4. `grep -rn "namespace FS1.Game.World " FS1/Assets/Scripts` 결과가 Homestead/Coords/Archive 로 분화 확인
5. Bootstrap → IslandScene 자동 로드 없음

---

### Pillar 2. Network ClientNetwork → NetworkClientBase + ILobbyClient

**왜**: `ClientNetwork.cs` 464 라인 거대 클래스 + `.Instance` singleton 패턴 — 모든 ViewModel 이 `ClientNetwork.Instance.*` 로 직접 의존해 mock 불가 → 테스트 작성 불가. 현재 사용 서버 채널은 C2L (Lobby) 만이라 `NetworkClientBase` abstract + `ILobbyClient` 단일 구현체로 분리.

**작업 대상**:
- `Network/ClientNetwork.cs` (464 라인) — 모든 Req 메서드가 한 클래스
- `static Instance` 직접 호출 위치:
  - `Network/ClientNetwork.cs:19` 정의
  - `Core/BootstrapController.cs:50`
  - `ViewModels/Login/LoginViewModel.cs:50,79-81`
  - `Game/Debug/ConsoleCommand.cs:907,933`

**작업 내용**:

**(1) `Network/Core/NetworkClientBase.cs` — 공용 추상 클래스** (옛 `ClientNetwork.cs` 의 공용 로직 7가지를 모두 이동):

```csharp
public abstract class NetworkClientBase
{
    protected readonly HttpTransport transport;
    protected readonly NetworkSession session;
    protected readonly NetworkEventBus eventBus;
    protected readonly NetworkConfig config;

    // 옛 ClientNetwork 의 shared events 그대로 이동
    public event Action OnSessionExpired;
    public event Action<Errors.Proto> OnServerError;
    public event Action<string> OnNetworkError;

    protected NetworkClientBase(HttpTransport t, NetworkSession s, NetworkEventBus eb, NetworkConfig c)
    {
        transport = t; session = s; eventBus = eb; config = c;
    }

    /// <summary>Req 메서드 공통 후처리: 성공 시 publish + dispatch, 실패 시 HandleError.</summary>
    protected async UniTask<NetworkResponse<TRes>> SendAsync<TReq, TRes>(
        string url, TReq packet,
        Action<TRes> onSuccess = null, Action<Errors.Proto> onError = null,
        CancellationToken ct = default) where TRes : class
    {
        var response = await transport.PostAsync<TReq, TRes>(
            url, packet, session.GetSessionHeaders(), ct);
        if (response.IsSuccess)
        {
            onSuccess?.Invoke(response.Data);
            PublishL2CResponse(response.Data);
        }
        else
        {
            HandleError(response, onError);
        }
        return response;
    }

    // === 옛 ClientNetwork.cs:324-432 의 공용 코드 그대로 이동 ===
    private void PublishL2CResponse<T>(T data)       { /* DispatchResponseEffects + eventBus.Publish */ }
    private void DispatchResponseEffects<T>(T data)  { /* ItemDiff/ItemStatus 추출 후 publish */ }
    private static IReadOnlyList<Item> TryExtractList<T>(...) { /* Reflection 캐싱 */ }
    private void HandleError<T>(NetworkResponse<T> r, Action<Errors.Proto> onError) { /* 401/server/network 분기 */ }

    private static readonly ConcurrentDictionary<Type, PropertyInfo> itemDiffPropertyCache = ...;
    private static readonly ConcurrentDictionary<Type, byte>         typesWithoutItemDiff = ...;
    private static readonly ConcurrentDictionary<Type, PropertyInfo> itemStatusPropertyCache = ...;
    private static readonly ConcurrentDictionary<Type, byte>         typesWithoutItemStatus = ...;
}
```

**(2) `Network/Clients/` 의 4 thin client** (`NetworkClientBase` 상속, 도메인 Req 만 보유):

```csharp
// ILobbyClient.cs
public interface ILobbyClient
{
    UniTask<NetworkResponse<L2C.Login>> ReqDevLogin(
        string account, string password,
        Action<L2C.Login> onSuccess = null, Action<Errors.Proto> onError = null,
        CancellationToken ct = default);
    UniTask<NetworkResponse<L2C.ItemStatus>> ReqItemStatus(...);
    UniTask<NetworkResponse<L2C.FacilityStatus>> ReqFacilityStatus(...);
    UniTask<NetworkResponse<L2C.CrewStatus>> ReqCrewStatus(...);
    // ... 9개 (현재) — Req 증가 시 여기 추가
}

// LobbyClient.cs
public sealed class LobbyClient : NetworkClientBase, ILobbyClient
{
    public LobbyClient(HttpTransport t, NetworkSession s, NetworkEventBus eb, NetworkConfig c)
        : base(t, s, eb, c) { }

    public async UniTask<NetworkResponse<L2C.Login>> ReqDevLogin(
        string account, string password,
        Action<L2C.Login> onSuccess = null, Action<Errors.Proto> onError = null,
        CancellationToken ct = default)
    {
        var packet = new C2L.DevLogin
        {
            Account = account, Password = password,
            Client = CreateLoginClient()
        };
        return await SendAsync<C2L.DevLogin, L2C.Login>(
            config.ServerAddress + config.Routes.LoginDev, packet, onSuccess, onError, ct);
    }

    public async UniTask<NetworkResponse<L2C.ItemStatus>> ReqItemStatus(
        Action<L2C.ItemStatus> onSuccess = null, Action<Errors.Proto> onError = null,
        CancellationToken ct = default)
    {
        var packet = new C2L.ItemStatus();
        return await SendAsync<C2L.ItemStatus, L2C.ItemStatus>(
            config.ServerAddress + config.Routes.ItemStatus, packet, onSuccess, onError, ct);
    }
    // ... 나머지 7개 동일 패턴, 각 ~4 라인

    // Login 전용 private helpers (옛 ClientNetwork.cs:435-462 그대로 이동)
    private LoginClient CreateLoginClient() { /* ... */ }
    private static string GetDeviceUuid()   { /* ... */ }
}
```


**(3) `Network/ClientNetworkBootstrap.cs` — Ping driver MonoBehaviour**:

```csharp
public sealed class ClientNetworkBootstrap : MonoBehaviour
{
    [Inject] private NetworkSession session;

    private void Update()
    {
        if (session.ShouldPing()) session.SendPing();
    }
}
```

**(4) `Network/ClientNetwork.cs` 삭제** — 공용 코드는 `NetworkClientBase`, 도메인 Req 는 4 client, Ping 은 `ClientNetworkBootstrap`, 인프라(`NetworkSession`/`NetworkEventBus`/`HttpTransport`) 는 기존 별도 클래스 유지.

**(5) `ProjectLifetimeScope.Configure` 변경**:
```csharp
// 삭제:
builder.RegisterComponent(ClientNetwork.Instance);

// 추가:
builder.Register<HttpTransport>(Lifetime.Singleton);
builder.Register<NetworkSession>(Lifetime.Singleton);
builder.Register<NetworkEventBus>(Lifetime.Singleton);
builder.RegisterInstance(NetworkConfig.LoadOrCreate());
// NetworkClientBase 는 abstract — 등록 안 함. 자식만 등록:
builder.Register<LobbyClient>(Lifetime.Singleton).As<ILobbyClient>().AsSelf();
builder.RegisterComponentInNewPrefab(clientNetworkBootstrapPrefab, Lifetime.Scoped)
    .DontDestroyOnLoad();
```

**(6) 소비처 마이그레이션**:
- `LoginViewModel`: `ClientNetwork.Instance.ReqDevLogin()` → 생성자 주입 `ILobbyClient lobby`; `lobby.ReqDevLogin(...)`
- `BootstrapController.cs:50`: 동일 (또는 no-op 으로 제거 — 컨테이너 빌드 시 자동 인스턴스화됨)
- `ConsoleCommand`: Pillar 6 후 `#if UNITY_EDITOR || DEVELOPMENT_BUILD` 가드 내부에서 새 client(`ILobbyClient` 등)를 `FindAnyObjectByType<>` 또는 `[SerializeField]` 로 직접 잡음 (Dev-only 코드라 grep 검증 면제)
- `ServerErrorService`: 4 client 의 `OnServerError`/`OnSessionExpired`/`OnNetworkError` 모두 구독하거나, `NetworkClientBase.HandleError` 가 `eventBus.Publish(new ServerErrorEvent(...))` 등을 발사하도록 변경 후 `eventBus.Subscribe<ServerErrorEvent>` 1번 구독 (후자 추천)

Store 생성자 시그니처 변경 (Pillar 3 와 묶음): `(ClientNetwork)` → `(NetworkEventBus)`

**영향**: 신규 10 파일 (`NetworkClientBase` + 4 interface + 4 impl + Bootstrap). 삭제 1 파일 (`ClientNetwork.cs`). 수정 ~6 파일. 공용 코드 (PublishL2CResponse + DispatchResponseEffects + TryExtractList + HandleError + 4 캐시 dict + 3 events) 는 `NetworkClientBase` 한 곳에 집중되어 중복 0.

**검증**:
1. 컴파일 에러 0
2. Login → Homestead → 모든 status 로딩 정상
3. `grep -rn "ClientNetwork" FS1/Assets/Scripts --include="*.cs"` → 0건 (Game/Debug 외)
4. PlayMode 테스트에서 `class MockLobbyClient : ILobbyClient` mock 가능 확인
5. 각 client 의 Req 메서드가 3~4 라인 (공용 로직 base 에 집중되었음을 코드 길이로 확인)

---

### Pillar 3. Store IDisposable + Unsubscribe

**왜**: Store 들이 ctor 에서 `eventBus.Subscribe<T>` 만 호출하고 `Unsubscribe` 누락. 씬 전환 / 강제 재로그인 시 dangling subscriber 가 남아 메모리 누수 + 동일 이벤트 중복 처리. VContainer scope dispose 시점에 정리될 hook 부재.

**작업 대상** (현재 `Off<T>` 호출 0건, `IDisposable` 미구현):
- `Models/AccountStore.cs:17-21` ctor 안에서 `On<Login>(...)`
- `Models/ItemStore.cs:24-28` ctor 안에서 `On<ItemStatus>`, `On<ItemDiffEvent>`, `On<ItemStatusEvent>`
- `Models/FacilityStore.cs:23-28` ctor 안에서 4개 패킷 `On<>`
- `Models/CrewStore.cs:21-23` ctor 안에서 `On<CrewStatus>`

**작업 내용** (Pillar 2 후 `eventBus.Subscribe/Unsubscribe` 사용):

```csharp
public sealed class ItemStore : IItemStore, IDisposable
{
    private readonly NetworkEventBus eventBus;
    private readonly Action<L2C.ItemStatus> handleStatus;
    private readonly Action<ItemDiffEvent> handleDiff;
    private readonly Action<ItemStatusEvent> handleStatusEvent;

    public ItemStore(NetworkEventBus eventBus)
    {
        this.eventBus = eventBus;
        handleStatus = HandleItemStatus;
        handleDiff = HandleItemDiff;
        handleStatusEvent = HandleItemStatusEvent;
        eventBus.Subscribe<L2C.ItemStatus>(handleStatus);
        eventBus.Subscribe<ItemDiffEvent>(handleDiff);
        eventBus.Subscribe<ItemStatusEvent>(handleStatusEvent);
    }

    public void Dispose()
    {
        eventBus.Unsubscribe<L2C.ItemStatus>(handleStatus);
        eventBus.Unsubscribe<ItemDiffEvent>(handleDiff);
        eventBus.Unsubscribe<ItemStatusEvent>(handleStatusEvent);
    }
}
```

4 Store 모두 같은 패턴 적용. VContainer 가 `Lifetime.Singleton` 의 `IDisposable` 을 컨테이너 dispose 시 자동 호출.

**영향**: 4 Store 파일.

**검증**:
1. 컴파일 에러 0
2. Subscribe ↔ Unsubscribe 카운트 일치: `grep -c "eventBus\.Subscribe<" FS1/Assets/Scripts/Models -r` == `grep -c "eventBus\.Unsubscribe<" FS1/Assets/Scripts/Models -r`
3. Login → Homestead 회귀 없음

---

### Pillar 4. IGameSceneService + SceneManager 직호 제거 + LoginLifetimeScope

**왜**: 두 가지 문제 — (1) `SceneManager.LoadScene` 이 View(`LoginView.cs:212` 등)에서 직호출되어 씬 전환 흐름 추적 불가 + mock 불가, 씬 이름이 문자열 리터럴로 흩어져 있음. (2) `LoginViewModel.cs:9-15` 가 `// LEGACY DI EXCEPTION` 주석으로 명시된 부채 — `LoginView` 가 `viewModel = new LoginViewModel()` 로 직접 instantiate, ViewModel 이 `ClientNetwork.Instance` 직접 사용. Pillar 3 후 `ILobbyClient` 주입 패턴으로 통일하려면 `LoginView` 에 `[Inject]` 가 가능해야 하고, 그러려면 `LoginLifetimeScope` 가 필요.

**작업 대상**:
- `Views/Main/MainView.cs:786,788` — `SceneManager.LoadScene("OceanScene"/"HomesteadScene")`
- `Views/Login/LoginView.cs:212` — `SceneManager.LoadScene("HomesteadScene")`
- `Network/ServerErrorService.cs:64` — `SceneManager.LoadScene(LoginSceneName)`
- `Core/BootstrapController.cs:34` — 유지 (composition root)

**작업 내용**:

`Core/Navigation/IGameSceneService.cs`:
```csharp
namespace FS1.Core.Navigation
{
    public interface IGameSceneService
    {
        void LoadHomestead();
        void LoadOcean();
        void LoadLogin(LoginReason reason);
    }

    public enum LoginReason
    {
        UserInitiated,
        AfterLoginSuccess,
        SessionExpired,
        ServerError
    }
}
```

`Core/Navigation/GameSceneService.cs`:
```csharp
public sealed class GameSceneService : IGameSceneService
{
    private const string Login = "LoginScene";
    private const string Homestead = "HomesteadScene";
    private const string Ocean = "OceanScene";

    private readonly HudManager hudManager;
    private readonly PopupManager popupManager;

    public GameSceneService(HudManager hud, PopupManager popup)
    {
        hudManager = hud;
        popupManager = popup;
    }

    public void LoadHomestead() => SceneManager.LoadScene(Homestead);
    public void LoadOcean()    => SceneManager.LoadScene(Ocean);

    public void LoadLogin(LoginReason reason)
    {
        popupManager.ForceCloseAll();
        hudManager.ForceCloseAll();
        SceneManager.LoadScene(Login);
    }
}
```

ProjectLifetimeScope.Configure 추가:
```csharp
builder.Register<GameSceneService>(Lifetime.Singleton).As<IGameSceneService>();
```

마이그레이션:
- `MainView`: `[Inject] IGameSceneService gameScene` → `OnOceanButtonClicked() => gameScene.LoadOcean()`
- `LoginView` (또는 LoginViewModel 안): `gameScene.LoadHomestead()`
- `ServerErrorService.cs:64`: `gameScene.LoadLogin(LoginReason.SessionExpired)` 또는 `ServerError`

**LoginLifetimeScope 신설** (LoginScene 의 DI legacy 해소):

`Core/DI/LoginLifetimeScope.cs`:
```csharp
namespace FS1.Core.DI
{
    public sealed class LoginLifetimeScope : LifetimeScope
    {
        protected override void Configure(IContainerBuilder builder)
        {
            builder.RegisterComponentInHierarchy<LoginView>();
            builder.Register<LoginViewModel>(Lifetime.Scoped);
        }
    }
}
```

LoginScene `.unity` 에 GameObject 추가 + `parentReference.TypeName = "FS1.Core.DI.ProjectLifetimeScope"`.

`LoginView` 변경:
- `Start()` 안의 `viewModel = new LoginViewModel()` 제거
- `[Inject] LoginViewModel viewModel` 으로 변경
- `viewModel.Dispose()` 호출 제거 (VContainer 가 관리)

`LoginViewModel` 변경:
- 생성자에 `ILobbyClient lobby, IGameSceneService gameScene` 주입
- 본문의 `ClientNetwork.Instance.*` → `lobby.*`
- 로그인 성공 후 `gameScene.LoadHomestead()` (View 가 아니라 VM 에서 호출)

**영향**: 신규 3 파일 (IGameSceneService, GameSceneService, LoginLifetimeScope). 수정 4 파일 (MainView, LoginView, LoginViewModel, ServerErrorService). LoginScene `.unity` 수정.

**검증**:
1. `grep -rn "SceneManager\.LoadScene" FS1/Assets/Scripts --include="*.cs"` → `BootstrapController.cs` + `GameSceneService.cs` 만
2. Login → Homestead → Ocean → Homestead 회귀 없음
3. 강제 재로그인 시 HudManager.history clear 확인 (Popup/Hud `ForceCloseAll` 호출됨)

---

### Pillar 5. Async 인프라 현대화 — Task → UniTask + try/catch

**왜**: `Task<T>` 의 awaiter 가 await 마다 GC 할당. `async void` 가 try/catch 없이 쓰여서 예외 발생 시 silent crash. `CancellationToken` 부재로 View destroy 후에도 callback 실행 → NullReference. UniTask 는 Unity 전용 zero-alloc 대안.

**작업 대상**:
- `Packages/manifest.json` 에 `com.cysharp.unitask` 패키지 추가
- 모든 `async Task` / `async Task<T>` / `Task.Delay` / `Task.WhenAll` / `Task.CompletedTask` 등 — Network, Cms, ViewModels, BootstrapController, Factory 등 ~15-20곳
- `Core/BootstrapController.cs:22` `async void Start()` — try/catch 없음
- `ViewModels/Login/LoginViewModel.cs:77-82` `LoadAllStatusAsync` — try/catch 없음
- Coroutine 사용 위치: `Game/Ocean/OceanSceneManager.cs:66`, `Core/Toast/ToastMsg.cs:50`

**작업 내용**:

**8A. Task → UniTask 일괄 변환**:
```
Task                       → UniTask
Task<T>                    → UniTask<T>
async Task Foo()           → async UniTask Foo()
async Task<int> Bar()      → async UniTask<int> Bar()
async void Start()         → async UniTaskVoid Start()  (Unity entrypoint)
await Task.Delay(ms)       → await UniTask.Delay(ms)
await Task.Yield()         → await UniTask.Yield()
Task.CompletedTask         → UniTask.CompletedTask
Task.FromResult(x)         → UniTask.FromResult(x)
Task.WhenAll(a, b)         → UniTask.WhenAll(a, b)
```

`Network/Core/HttpTransport.cs` 의 `PostAsync` 시그니처 변경:
```csharp
public static async UniTask<NetworkResponse<TRes>> PostAsync<TReq, TRes>(
    string url, TReq packet, Dictionary<string, string> headers,
    CancellationToken ct = default)
{
    using var req = UnityWebRequest.Post(url, ...);
    await req.SendWebRequest().ToUniTask(cancellationToken: ct);
    // ...
}
```

Newtonsoft.Json 등 외부 Task API 는 `.AsUniTask()` wrap.

**8B. async void Start 패턴**:

`BootstrapController.cs`:
```csharp
private async UniTaskVoid Start()
{
    var token = this.GetCancellationTokenOnDestroy();
    try
    {
        await Cms.InitializeAsync(assetLoader, token);
        await InitializeNetworkAsync(token);
        if (accountStore.IsLoggedIn)
            gameScene.LoadHomestead();
        else
            gameScene.LoadLogin(LoginReason.UserInitiated);
    }
    catch (OperationCanceledException) { /* 종료 중 */ }
    catch (System.Exception e)
    {
        Debug.LogError($"[Bootstrap] Initialization failed: {e}");
        ToastMsg.Show("초기화 실패. 앱을 재시작해주세요.", 5f);
    }
}
```

`LoginViewModel.LoadAllStatusAsync`:
```csharp
private async UniTask LoadAllStatusAsync(CancellationToken ct = default)
{
    try
    {
        await lobby.ReqItemStatus(ct);
        await lobby.ReqFacilityStatus(ct);
        await lobby.ReqCrewStatus(ct);
        AllStatusLoaded?.Invoke();
    }
    catch (OperationCanceledException) { /* VM disposed */ }
    catch (System.Exception e)
    {
        ErrorMessage.Value = $"상태 로드 실패: {e.Message}";
        Debug.LogError($"[Login] LoadAllStatusAsync failed: {e}");
    }
    finally
    {
        IsLoading.Value = false;
    }
}
```

**8C. Coroutine 점진 대체**:

`OceanSceneManager.cs:66`:
```csharp
// 변경 전
StartCoroutine(LoadAndInit());

// 변경 후
LoadAndInitAsync(this.GetCancellationTokenOnDestroy()).Forget();
```

`ToastMsg.cs:50`:
```csharp
instance.ShowToastAsync(...).Forget();
```

**영향**: 신규 의존 1개 (`com.cysharp.unitask`). 수정 ~15-20 파일.

**검증**:
1. 컴파일 에러 0
2. CMS `.asset` 1개 일시 삭제 → 부팅이 에러 토스트 후 안전 처리 (try/catch 동작)
3. `ReqFacilityStatus` throw 모킹 → `LoginView` 가 `IsLoading=false` + `ErrorMessage` 표시
4. View destroy 중 await 진행 시 `OperationCanceledException` silent 처리
5. `grep -rn "[^Uni]Task<\|[^Uni]Task " FS1/Assets/Scripts --include="*.cs"` → `using System.Threading.Tasks` 와 외부 라이브러리 wrap 외 0건
6. `grep -rn "async void " FS1/Assets/Scripts --include="*.cs"` → 0건 (모두 `async UniTaskVoid`)
7. Profiler: Task await 시점의 GC.Alloc 0

---

### Pillar 6. ConsoleCommand Dev/Editor 격리

**왜**: `Game/Debug/ConsoleCommand.cs` 1,223 라인이 현재 `#if UNITY_EDITOR` 가드 없이 그대로 Shipping 빌드에 포함됨 (`grep "UNITY_EDITOR" ConsoleCommand.cs` 0건). 출시 빌드에서 백쿼트 키 한 번에 텔레포트/시설물 강제 배치/네트워크 디버그 등 치트 콘솔이 열리는 상태 — 보안상 위험. 거대 클래스 자체는 개발자 본인이 쓰는 도구라 분할 안 함.

**작업 대상**:
- `Game/Debug/ConsoleCommand.cs` 전체
- `ConsoleCommand.cs` 내 Archive 참조 (`:488, :799` `IslandTilemapBuilderTopDown` / `:1135, :1187` `PassabilityManagerTopDown.Instance`) — Archive 가 Editor only 라 Dev Build 에서 사용 불가
- Pillar 2 (NetworkClientBase + ILobbyClient) 후 `ConsoleCommand.cs:907, :933` 의 `ClientNetwork.Instance.*` 사용처 갱신

**작업 내용**:

(1) 클래스 전체를 Dev/Editor 가드로 감싸기:
```csharp
#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace GameDebug
{
    public sealed class ConsoleCommand : MonoBehaviour
    {
        // 기존 1,223 라인 그대로 유지
    }
}
#endif
```

(2) Archive 참조 부분만 Editor only 로 한 단계 더 좁히기 (Archive 격리와 정합):
```csharp
private void HandleTilemapDebugCommand(string[] args)
{
#if UNITY_EDITOR
    var topDown = FindAnyObjectByType<IslandTilemapBuilderTopDown>();
    // ... Archive 명령
#else
    PrintOutput("Archive command available in Editor only.");
#endif
}
```

(3) Pillar 2 (NetworkClientBase + ILobbyClient) 후 `ClientNetwork.Instance.*` 사용처 갱신:
- `ConsoleCommand.cs:907, :933` 의 호출을 `ILobbyClient` 로 변경
- `[SerializeField]` 또는 `FindAnyObjectByType<>` 로 새 client 참조 잡음 (Dev-only 코드라 grep 검증 면제)

(4) `#if` 가드만으로 빌드 격리 충분 — 다른 코드에서 ConsoleCommand 를 참조하지 않으므로 추가 분리 불필요.

**영향**:
- `ConsoleCommand.cs` 변경: 클래스 외곽 가드 + Archive 참조 부분만 추가 가드. 라인 수 거의 동일 (1,223 → ~1,230).
- Shipping 빌드: ConsoleCommand 컴포넌트가 컴파일되지 않아 씬 GameObject 에 missing script 상태로 남음 (동작은 무영향, 빈 GameObject 만 남음).

**검증**:
1. Editor 에서 `` ` `` 키로 콘솔 열기 + 기존 모든 명령 동작 확인
2. Build Settings 에서 "Development Build" 체크 후 빌드 → 콘솔 동작 확인
3. Build Settings 에서 "Development Build" 해제 후 빌드 (Shipping) → `` ` `` 키 눌러도 무반응
4. Shipping 빌드의 IL2CPP 산출물에 `ConsoleCommand` 타입이 없는지 확인 (`strings` 명령 또는 IL2CPP cpp 출력 grep)

---

### Pillar 7. View 거대 클래스 분할

**왜**: `MainView.cs` 922 라인 (HUD lifecycle + ESC + Build Catalog + Storage + Chat + Scene 네비 + `Resources.Load` + Mock 혼재) + `ProductionPopupView.cs` 588 라인 (Mock data `:21-44` 박혀있음). 한 화면 수정에 다른 화면 회귀 위험, 테스트 격리 불가.

**작업 대상**:
- `Views/Main/MainView.cs` (922 라인) — HUD lifecycle + ESC + Build Catalog + Storage + Chat + Scene 네비 + `Resources.Load(550-557)` + Mock 혼재
- `Views/Main/ProductionPopupView.cs` (588 라인) — Timer + Tab + Production + Companion + Mock data 정의 (`:21-44`)

**작업 내용**:

`Views/Main/Sections/` 에 Section 베이스 + 4 구현:

```csharp
public abstract class MainSection
{
    protected readonly VisualElement root;
    protected MainSection(VisualElement root) { this.root = root; }
    public abstract void Bind();
    public abstract void Unbind();
    public virtual void OnLocaleChanged() { }
}

public sealed class BuildCatalogSection : MainSection
{
    private readonly IBuildCatalogService service;
    private readonly IReadOnlyBuildCatalogState state;

    public BuildCatalogSection(VisualElement root,
        IBuildCatalogService service, IReadOnlyBuildCatalogState state) : base(root)
    {
        this.service = service;
        this.state = state;
    }

    public override void Bind() { state.IsOpen.ValueChanged += OnIsOpenChanged; /* ... */ }
    public override void Unbind() { state.IsOpen.ValueChanged -= OnIsOpenChanged; /* ... */ }
}
```

같은 패턴으로:
- `StorageSection` — `ItemStore` 의존
- `ChatStripSection` — `MainViewModel` 의존
- `MainNavButtonsSection` — `IGameSceneService` 의존

MainView 본체 (~200 라인):
```csharp
public sealed class MainView : HudViewBase
{
    [Inject] private MainViewModel viewModel;
    [Inject] private PopupManager popupManager;
    [Inject] private HudManager hudManager;
    [Inject] private IGameSceneService gameScene;
    [Inject] private IBuildCatalogService buildCatalog;
    [Inject] private IReadOnlyBuildCatalogState buildCatalogState;
    [Inject] private IItemStore itemStore;

    private BuildCatalogSection buildSection;
    private StorageSection storageSection;
    private ChatStripSection chatSection;
    private MainNavButtonsSection navSection;

    private void Start()
    {
        var root = uiDocument.rootVisualElement;
        buildSection = new BuildCatalogSection(root.Q("main__build-catalog"), buildCatalog, buildCatalogState);
        storageSection = new StorageSection(root.Q("main__storage"), itemStore);
        chatSection = new ChatStripSection(root.Q("main__chat"), viewModel);
        navSection = new MainNavButtonsSection(root.Q("main__nav"), gameScene);

        buildSection.Bind(); storageSection.Bind(); chatSection.Bind(); navSection.Bind();
    }

    private void OnDestroy()
    {
        buildSection?.Unbind(); storageSection?.Unbind();
        chatSection?.Unbind(); navSection?.Unbind();
    }

    public override void OnLocaleChanged()
    {
        buildSection?.OnLocaleChanged(); storageSection?.OnLocaleChanged();
        chatSection?.OnLocaleChanged(); navSection?.OnLocaleChanged();
    }

    private void Update()
    {
        if (Keyboard.current == null || !Keyboard.current.escapeKey.wasPressedThisFrame) return;
        if (popupManager.HandleBackButton()) return;
        if (hudManager.HandleBackButton()) return;
        viewModel.ToggleMenu();
    }
}
```

`ProductionPopupView.cs:21-44` 의 `MockCompanions`, `MockExtraRecipes` 정의 → `ProductionPopupViewModel` 로 이동.

**영향**: `MainView.cs` 922 → ~200. 신규 4 Section 파일 + 1 base. `ProductionPopupView.cs` 588 → ~300.

**검증**:
1. Build Catalog 열기/닫기/카테고리/아이템 클릭
2. Storage 탭 전환/아이템 리스트
3. Chat 토글/3단계/채널 드롭다운
4. Ocean/Homestead/PortList 버튼
5. ESC (popup → hud → menu)
6. Locale 변경 시 갱신
7. 라인 수: `MainView` < 300, `ProductionPopupView` < 350

---

### Pillar 8. FacilityClickHandler static flag → State

**왜**: `FacilityClickHandler.cs:53-95` 에 11개 `static` 필드로 전역 상태 보유 (편집/배치/드래그 등 상호배타 상태). 테스트 격리 불가, 씬 재진입 시 stale 상태로 입력 차단 버그 빈발. State 패턴(Pillar 9 의 `IReadOnly*State`) 미적용.

**작업 대상** (`Game/World/FacilityClickHandler.cs:53-95`):
```
public static bool IsEditModeActive;               (:54)
public static bool IsDraggingFacility;             (:60)
public static bool IsBuildCatalogOpen;             (:63)
public static Vector2 EditCircleCenter;            (:66)
public static float EditCircleRadius;              (:69)
public static bool IsDragBlockedByButton;          (:72)
public static bool IsPointerDownOnBuildCatalog;    (:75)
public static int EditButtonPressedFrame = -1;     (:78)
public static bool IsCameraMovedSincePress;        (:88)
public static bool IsPlacementActive;              (:95)
public static bool IsPointerOverUIToolkit(Vector2) (:115)  // 메서드는 유지
```

소비자: `Game/Camera/CameraFollow.cs:28` 등 World/Camera/MainView 의 다수.

**작업 내용** — 매핑:

| Static flag | 이동 대상 |
|---|---|
| `IsEditModeActive` | `IReadOnlyFacilityEditState.IsEditing` (이미 존재) |
| `IsBuildCatalogOpen` | `IReadOnlyBuildCatalogState.IsOpen` (이미 존재) |
| `IsPlacementActive` | `IReadOnlyBuildPlacementState.IsPlacing` (필드 추가) |
| `IsDraggingFacility`, `IsCameraMovedSincePress`, `EditButtonPressedFrame`, `IsDragBlockedByButton`, `IsPointerDownOnBuildCatalog` | 신규 `InteractionState` |
| `EditCircleCenter`, `EditCircleRadius` | `IReadOnlyFacilityEditState` 확장 |
| `IsPointerOverUIToolkit()` | static 메서드 유지 (pure helper) |

신규 `Models/Application/InteractionState.cs`:
```csharp
public interface IReadOnlyInteractionState
{
    IReadOnlyReactiveProperty<bool> IsDraggingFacility { get; }
    IReadOnlyReactiveProperty<bool> IsCameraMovedSincePress { get; }
    IReadOnlyReactiveProperty<int> EditButtonPressedFrame { get; }
    IReadOnlyReactiveProperty<bool> IsDragBlockedByButton { get; }
    IReadOnlyReactiveProperty<bool> IsPointerDownOnBuildCatalog { get; }
}

public interface IInteractionState : IReadOnlyInteractionState
{
    void SetDraggingFacility(bool v);
    void SetCameraMovedSincePress(bool v);
    void SetEditButtonPressedFrame(int frame);
    void SetDragBlockedByButton(bool v);
    void SetPointerDownOnBuildCatalog(bool v);
}

public sealed class InteractionState : IInteractionState
{
    private readonly ReactiveProperty<bool> isDraggingFacility = new();
    // ... 5 ReactiveProperty + Set 메서드들
}
```

`ProjectLifetimeScope.Configure` 등록:
```csharp
builder.Register<InteractionState>(Lifetime.Singleton)
    .As<IReadOnlyInteractionState>()
    .As<IInteractionState>()
    .AsSelf();
```

소비자 마이그레이션:
- `Game/Camera/CameraFollow.cs`: `[Inject] IReadOnlyInteractionState interaction` → `interaction.IsCameraMovedSincePress.Value`
- `FacilityClickHandler.cs`: `[Inject] IInteractionState interaction` (writer)
- 기타 ~10 소비자

**영향**: 신규 3 파일 (InteractionState + 인터페이스 2개). `FacilityClickHandler` 의 11 static 필드 제거. ~10 소비자 파일 수정.

**검증**:
1. `grep -rn "FacilityClickHandler\." FS1/Assets/Scripts --include="*.cs"` → 메서드 호출 (`IsPointerOverUIToolkit`)만, 필드 0건
2. 시설 드래그/배치/편집 모드 진입·탈출 회귀 없음
3. Camera 자동 추적 ↔ 드래그 후 카메라 정지 정상

---

### Pillar 9. Application State convention 슬림화

**왜**: 현재 convention 이 모든 State 를 5-file split (State/IState/IReadOnlyState/Service/IService) 강제. `BuildCatalogState` 가 1 prop, `FacilityEditState` 가 2 prop인데도 5파일씩 차지해 보일러플레이트 과다 + 신규 State 추가 부담 큼.

**작업 대상**:
- `Models/Application/BuildCatalogState/IBuildCatalogState/IReadOnlyBuildCatalogState/BuildCatalogService/IBuildCatalogService` (5 파일, `IsOpen` bool 1개)
- `Models/Application/FacilityEditState/IFacilityEditState/IReadOnlyFacilityEditState/FacilityEditService/IFacilityEditService` (5 파일, `TileX/TileY` dead code 포함)

**작업 내용**:

**Convention 정립**:
- 1~2 ReactiveProperty, mutation 단순: **1 파일** (`XxxState.cs` 안에 `IXxxState : IReadOnlyXxxState` + sealed class)
- 3+ ReactiveProperty + service workflow: **표준 5 파일** 유지

**대상 슬림화**:

`BuildCatalogState` — 5 파일 → 1 파일:
```csharp
// Models/Application/BuildCatalogState.cs
namespace FS1.Models.Application
{
    public interface IReadOnlyBuildCatalogState
    {
        IReadOnlyReactiveProperty<bool> IsOpen { get; }
    }

    public interface IBuildCatalogState : IReadOnlyBuildCatalogState
    {
        void SetOpen(bool v);
    }

    public sealed class BuildCatalogState : IBuildCatalogState
    {
        private readonly ReactiveProperty<bool> isOpen = new();
        public IReadOnlyReactiveProperty<bool> IsOpen => isOpen;
        public void SetOpen(bool v) => isOpen.Value = v;
    }
}
```

`BuildCatalogService` 는 유지 (workflow 가 있으므로) — `OpenAsync()` 같은 메서드가 multiple state 조작.

`FacilityEditState` — 5 파일 → 2 파일:
- `TileX`/`TileY` dead 필드 제거
- `IsEditing`, `EditingFacilityId`, `EditCircleCenter`, `EditCircleRadius` (Pillar 8 후 추가) 유지
- `IReadOnly` + `I` 인터페이스를 한 파일로 통합
- Service 별도 유지

**영향**: 8 파일 삭제 + 3 파일 통합/유지.

**검증**:
1. 컴파일 에러 0
2. BuildCatalog open/close 회귀 없음
3. 시설 편집 모드 회귀 없음

---

### Pillar 10. IAssetLoader (신규 자산) + Addressables Group

**왜**: `Resources.Load` 가 신규 자산 (Ocean 타일맵, MainView 아이콘, NetworkConfig 등) 에서 사용 중 — sync IO, 메모리 상주, 빌드 사이즈 부담. Addressables 가 Unity 권장 표준.

**제약**: `Cms/Cms.cs` 의 10건 `Resources.Load` (라인 349-421) 는 codegen 출력 — 직접 수정하면 다음 codegen 실행 시 덮어쓰여짐. go 측 codegen 변경은 본 plan 범위 외.

**전략** (Two-Track):
- **Track A (본 Pillar 작업)**: 신규 자산만 `IAssetLoader` + Addressables 로 마이그레이션
- **Track B (Cms 자산)**: `Cms.cs` 의 Resources.Load 유지. Addressables Group 으로 `Resources/Cms/` 폴더 포함 — Addressables 빌드 시스템이 동일 asset 을 인식. 추후 codegen 재설계 가능 시점에 IAssetLoader 로 마이그레이션.

**작업 대상** (Track A — 신규 자산):

| 위치 | 호출 |
|---|---|
| `Network/Core/NetworkConfig.cs:16` | NetworkConfig singleton |
| `Game/Ocean/OceanSceneManager.cs:61,71,74,83,86,89,215` | GameConfig + OceanMap 7개 |
| `Views/Main/MainView.cs:550-557` | 시설 아이콘 (storage 리빌드마다 재로드) |
| `Game/World/Homestead/FacilitySpawner.cs:201,213` | 시설 prefab + sprite |
| `Game/World/Homestead/HomesteadFenceBinder.cs:132-135` | 펜스 sprite 4개 |
| `Game/World/Homestead/FacilityEditTileOverlay.cs:27,28` | 오버레이 텍스처 2개 |
| `Views/Login/LoginView.cs:62,120` | Login 배경 + 버튼 그라데이션 |
| `Game/Player/PlayerController.cs:96` | Player sprite sheet |

**작업 내용**:

`Core/Assets/IAssetLoader.cs`:
```csharp
public interface IAssetLoader
{
    UniTask<T> LoadAsync<T>(string address, CancellationToken ct = default)
        where T : UnityEngine.Object;
    UniTask<T> LoadCachedAsync<T>(string address, CancellationToken ct = default)
        where T : UnityEngine.Object;
    void Release(string address);
    void ReleaseCached(string address);
}
```

`Core/Assets/AddressablesAssetLoader.cs`:
```csharp
public sealed class AddressablesAssetLoader : IAssetLoader, IDisposable
{
    private readonly Dictionary<string, AsyncOperationHandle> handles = new();
    private readonly Dictionary<string, AsyncOperationHandle> cachedHandles = new();

    public async UniTask<T> LoadAsync<T>(string address, CancellationToken ct = default)
        where T : UnityEngine.Object
    {
        var handle = Addressables.LoadAssetAsync<T>(address);
        handles[address] = handle;
        await handle.ToUniTask(cancellationToken: ct);
        return handle.Result;
    }
    // ... 캐싱 변형 + Release
}
```

ProjectLifetimeScope 등록:
```csharp
builder.Register<AddressablesAssetLoader>(Lifetime.Singleton).As<IAssetLoader>().AsSelf();
```

**Addressables Group 설정** (Editor 작업, asset 메타 변경):
- `Cms_Compat` — Track B. `Resources/Cms/` 의 ScriptableObject 포함 (PackTogether). Cms.cs 의 Resources.Load 계속 사용 가능.
- `OceanMap` — Ocean 씬 진입 시 로드
- `Facility_Icons` — Catalog (LoadCachedAsync)
- `Facility_Prefabs` — Catalog (LoadCachedAsync)

**3-Tier 마이그레이션** (Track A 만):

Phase A — 부팅:
- `NetworkConfig` Addressables

Phase B — 씬 진입:
- `OceanSceneManager.LoadAndInit` 의 `Resources.Load` 7곳 → `loader.LoadAsync`
- 씬 OnDestroy 에서 `loader.Release`

Phase C — 런타임 동적:
- `MainView.cs:550-557` — `loader.LoadCachedAsync<Texture2D>` + Dictionary 캐싱
- `FacilitySpawner`, `HomesteadFenceBinder`, `FacilityEditTileOverlay` — `LoadCachedAsync`
- `LoginView`, `PlayerController` — `LoadAsync` + OnDestroy Release

**영향**: 신규 2 파일 (interface + impl). 수정 ~10 파일. Addressables Groups 설정.

**검증**:
1. `grep -rn "Resources\.Load" FS1/Assets/Scripts --include="*.cs" | grep -v "Cms/Cms.cs\|Editor/Diagnostics"` → 0건 (Cms 자산만 예외)
2. Profiler: MainView storage 리빌드 시 디스크 IO 0 (캐싱 동작)
3. Addressables 빌드 산출물에 `Cms_Compat` 그룹 포함 확인

---

### Pillar 11. OceanPathfinder GC 버퍼 재사용

**왜**: `OceanPathfinder.FindPath` 호출마다 `List<>`, `Dictionary<>`, `PriorityQueue<>` 등 컬렉션을 신규 할당. 항구 클릭 한 번에 GC.Alloc 수백 KB → 다회 클릭 시 GC spike 로 프레임 드롭.

**작업 대상** (`Game/Ocean/OceanPathfinder.cs:53-56, :298`):
```csharp
public static List<Vector2> FindPath(...)
{
    var openHeap = new MinHeap();          // List<(float,int)>(256)
    var gScore = new Dictionary<int, float>(4096);
    var cameFrom = new Dictionary<int, int>(4096);
    var closed = new HashSet<int>(4096);
    // ...
}
```

2160×1080 그리드, maxExpansions 200,000 → 클릭당 GC 스파이크 (~수 MB).

**작업 내용** — 정적 재사용 버퍼:
```csharp
public static class OceanPathfinder
{
    private static readonly MinHeap openHeap = new MinHeap(256);
    private static readonly Dictionary<int, float> gScore = new(8192);
    private static readonly Dictionary<int, int> cameFrom = new(8192);
    private static readonly HashSet<int> closed = new(8192);
    private static readonly List<Vector2> resultBuffer = new(256);

    public static List<Vector2> FindPath(...)
    {
        openHeap.Clear();
        gScore.Clear();
        cameFrom.Clear();
        closed.Clear();
        resultBuffer.Clear();
        // ... 알고리즘 (resultBuffer 에 waypoint 추가)
        return new List<Vector2>(resultBuffer); // caller 가 가지는 결과만 새 list
    }
}
```

`FindNearestNavigable` (`:122-161`) 도 같은 패턴 적용. `ComputeReachableNavigableMask` (`:117`) 는 씬 로드 1회만이므로 변경 없음.

**전제**: main thread only. 멀티스레드 도입 시 `[ThreadStatic]` 또는 호출자 풀 패턴으로 변경.

**영향**: 1 파일 (`OceanPathfinder.cs`).

**검증**:
1. Unity Profiler: 포트 클릭 시 GC.Alloc (수 MB → 수십 KB)
2. FindPath 결과 동일 (회귀 없음)
3. (선택) EditMode 테스트: 동일 입력 → 동일 path

---

### Pillar 12. Camera 통합 (ICameraController)

**왜**: `CameraFollow` (Homestead) 와 `OceanCamera` (Ocean) 가 별도 클래스인데 사용 코드가 두 타입을 직접 참조 → 씬별 분기 발생. Camera 동작 표준(zoom, follow, shake 등) 이 코드로 표현되지 않아 새 씬 추가 시 패턴 일관성 깨짐.

**작업 대상**:
- `Game/Camera/CameraFollow.cs:361` (Homestead/Island 용)
- `Game/Ocean/OceanCamera.cs` (Ocean 용)

**작업 내용**:

`Game/Camera/ICameraController.cs` 신규:
```csharp
public interface ICameraController
{
    Vector3 Position { get; }
    float ZoomScale { get; }
    void SetTarget(Transform target);
    void Pan(Vector2 deltaPx);
    void Zoom(float delta);
    void ResetPan();
}
```

`CameraFollow.cs`:
```csharp
public sealed class CameraFollow : MonoBehaviour, ICameraController
{
    public Vector3 Position => transform.position;
    public float ZoomScale => Camera.main.orthographicSize;
    // 기존 메서드들이 interface 메서드와 매칭되도록 시그니처 조정
}
```

`OceanCamera.cs`:
```csharp
public sealed class OceanCamera : MonoBehaviour, ICameraController
{
    // 기존 구현 + ICameraController 시그니처 추가
}
```

LifetimeScope 등록 (각 씬마다 다른 impl):
```csharp
// HomesteadLifetimeScope
builder.RegisterComponentInHierarchy<CameraFollow>().As<ICameraController>();

// OceanCamera 는 OceanSceneManager 의 Init() DI 흐름(§2.2) 으로 잡히므로
// VContainer 등록 안 함. 사용 코드는 OceanScene 에서만 동작 (HUD 등 production
// 카메라 의존 코드는 Homestead 전용 — 씬별로 분리).
```

소비자 (HUD 등 카메라 다루는 코드)는 `[Inject] ICameraController camera` 의존.

**영향**: 신규 1 파일 (interface). 2 클래스에 interface 추가.

**검증**: 컴파일 + 회귀 없음.

---

### Pillar 13. HudManager / IHudView 정리

**왜**: `IHudView` 의 유일 구현체가 `HudViewBase` 뿐 (redundant interface). `HudManager.NavigateTo` 메서드는 production 호출 0건이라 dead code 상태. 사용처 없는 API 가 남아 있어 신규 작업자에게 잘못된 entry point 로 비춤.

**작업 대상**:
- `Core/Navigation/HudManager.cs` 의 `NavigateTo` — production 코드에서 호출 0건
- `Core/Navigation/IHudView.cs` — 유일 구현체 `HudViewBase`. redundant.

**작업 내용**:

`IHudView.cs` 삭제. `HudViewBase` 가 interface 미구현 (직접 사용).

`HudManager.NavigateTo` 메서드 자체는 유지 (HUD framework 확장 시 사용 가능). 단 사용 안 함을 주석으로 명시:
```csharp
/// <summary>
/// HUD 화면 stack push. 현재 production 사용자 0 — 두 번째 HUD 화면 추가 시 활성.
/// </summary>
public void NavigateTo(HudViewBase target) { /* ... */ }
```

**영향**: `IHudView.cs` 삭제. `HudViewBase.cs` 의 `: IHudView` 제거. `Core/Navigation/` references 정리.

**검증**: Main HUD Play Mode 회귀 없음.

---

### Pillar 14. Test 폴더 정비 (Diagnostics 분리)

**왜**: `Tests/` 13 파일 중 NUnit `[Test]` 기반 진짜 테스트와 `Debug.Log` 일회성 진단 스크립트가 혼재 — 신규 작업자가 "어떤 게 자동화 테스트인가" 판단 어려움.

**작업 대상** (`FS1/Assets/Scripts/Tests/` 13 파일):
- CMS load 진단: `SimpleCmsTest`, `TestCmsManagerLoading`, `CmsTest`, `CmsExampleUsageTest`
- BatchMode: `BatchModeTest`, `TestCmsBatchMode`, `TestCmsBatchModeFinal`
- Resources.Load 진단: `SimpleAssetTest`, `ValidateAssetLoading`, `TestAssetLoading`
- Network: `DevLoginTest`, `ItemStatusTest`
- 기타: `ScriptReferenceValidationTest`, `FinalIntegrationTest`

**작업 내용**:

분류 (평탄 구조):
```
Tests/                                  # NUnit [Test] 기반
  - ReactivePropertyTests.cs            (신규 — 기본 reactive 동작)
  - CmsExLookupTests.cs                 (신규 — derived map)
  - OceanPathfinderTests.cs             (신규 — FindPath 결과)
  - CmsLoadTests.cs                     (← SimpleCmsTest + TestCmsManagerLoading + CmsTest + CmsExampleUsageTest 통합)
  - LoginFlowTests.cs                   (신규 — Mock ILobbyClient)
  - ItemStoreTests.cs                   (← ItemStatusTest 재구성)

Editor/Diagnostics/                     # MenuItem + Debug.Log
  - ResourcesLoadDiagnostic.cs          (← SimpleAssetTest + ValidateAssetLoading + TestAssetLoading)
  - BatchModeDiagnostic.cs              (← BatchModeTest + TestCmsBatchMode + TestCmsBatchModeFinal)
  - DevLoginDiagnostic.cs               (← DevLoginTest)
  - ScriptReferenceDiagnostic.cs        (← ScriptReferenceValidationTest)
  - FinalIntegrationDiagnostic.cs       (← FinalIntegrationTest)
```

**분류 기준**:
- Test: NUnit `[Test]` + Assert + 결정적
- Diagnostic: MenuItem 또는 일회성 + Debug.Log + 사람이 보는 결과

**영향**: 13 파일 → 분류 + 신규 5-7 본격 테스트 파일.

**검증**:
1. `Editor/Diagnostics/` 메뉴 동작 확인
2. NUnit 테스트 수동 Run 시 정상

---

### Pillar 15. .md 문서 동기화

**왜**: 본 정비 후 기존 `.claude/rules/CLIENT_RULE.md`, `DI_GUIDE.md`, `NETWORK_API_GUIDE.md`, memory 문서들이 모두 stale. 신규 패턴(`ILobbyClient`, `IGameSceneService`, Addressables, UniTask, Archive 격리, `Game/World/Coords`) 미반영 상태로 두면 신규 작업자가 옛 패턴으로 회귀.

§6 의 인벤토리에 따라 .md 갱신. 자세히는 §6.

---

## 4. 새 규약

본 정비 완료 시점에 `.claude/rules/CLIENT_RULE.md` 본문을 본 §4 으로 대체.

### 4.1 데이터 흐름

```
Network packet
  → ILobbyClient (NetworkClientBase 상속)
  → NetworkEventBus.Publish<T>
  → IXxxStore.OnXxx (생성자에서 Subscribe, Dispose 에서 Unsubscribe)
  → ViewModel (IReadOnlyReactiveProperty<T> 노출)
  → View (Start 에서 += , OnDestroy 에서 -=)
```

역방향 일체 금지. View → Store 직접 참조 금지. ViewModel → Network 직접 호출 금지 (Application Service 경유).

### 4.2 폴더 / 레이어

- 신규 코드는 §1.1 트리 위치에 작성
- 레이어 의존 방향: `View → ViewModel → Application Service/State → Store → Network/Cms/Core`. 역방향 금지 (코드 리뷰로 보완)
- 신규 `*TopDown.cs` 작성 금지 (`Game/World/Archive/` 는 사용 중단 표시 폴더)
- 신규 `ClientNetwork` 타입 등장 금지 (`ILobbyClient` 등 client interface 만 사용)

### 4.3 의무 패턴

1. **씬 전환**: `IGameSceneService` 만 사용. `SceneManager.LoadScene` 직호는 `BootstrapController` 와 `GameSceneService` 에만.
2. **Network 호출**: `ILobbyClient` 등 interface 만 사용. `ClientNetwork` 타입 존재하지 않음.
3. **Store**: `IDisposable` 의무 구현 + 모든 `Subscribe` 에 대응 `Unsubscribe`.
4. **Application State**:
   - 간단 (ReactiveProperty 1~2개): single file (`XxxState.cs` 에 `IXxxState : IReadOnlyXxxState` + sealed class)
   - 복잡 (3+ ReactiveProperty + Service workflow): 표준 5-file split
5. **MonoBehaviour 의존성**:
   - VContainer DI 우선 (`[Inject]` 메서드)
   - VContainer 우회 시: `public void Init(deps)` + Update null guard (Ocean 패턴)
   - `FindAnyObjectByType`, `GameObject.Find` 금지 (Editor/Diagnostics 외)
   - `static Instance` 금지 (`ToastMsg.Show()` 만 예외)
6. **Async**: UniTask 만 사용.
   - 모든 시그니처 `UniTask` / `UniTask<T>` / `UniTaskVoid`
   - Unity entrypoint (`Start`, `OnEnable`): `async UniTaskVoid` + try/catch
   - `OperationCanceledException` 별도 catch (silent 처리)
   - `finally` 에서 UI lock 해제
   - `GetCancellationTokenOnDestroy()` 패턴
   - `async void` 금지 (Unity 이벤트 핸들러 시그니처 외)
7. **Asset 로딩**: 신규 자산은 `IAssetLoader` 만 사용. `Resources.Load` 직호 금지 (Editor/Diagnostics 와 `Cms.cs` codegen 출력 외).
8. **CMS 데이터**: `ICmsProvider` + `CmsEx` 만 사용. `CmsManager` 직접 호출 금지. raw `GetAllXxxRows()` 금지.

### 4.4 Reference 구현체

§2 의 Ocean / Player 카탈로그. 새 시스템은 본받아 짤 것.

### 4.5 외부 라이브러리

- Addressables (asset 로딩 전용)
- UniTask (async 전용)
- VContainer (DI)
- Newtonsoft.Json (network serialization)
- Unity Localization (정적 UI 텍스트)
- `ReactiveProperty<T>` (in-house, Core/Base/)

R3, UniRx 미사용. 도입 시 별도 의사결정.

### 4.6 Codegen

- Unity 산출물 (외부 codegen 결과): `FS1/Assets/Scripts/Network/*_gen.cs`, `FS1/Assets/Scripts/Cms/{Cms,Const,Enum,Id,CmsType,CmsProvider,CmsXxxTable}.cs`, `FS1/Assets/Scripts/Editor/Cms/CmsScriptableObjectImporter.cs`, `FS1/Assets/Scripts/Cms/Resources/Cms/Cms*Table.asset`
- 출력 경로는 `go/codegen/config/default.yml` 의 `unityDestPath` 로 고정 — go 측 변경 없이 Unity 측에서 파일 위치 이동 불가 (이동해도 다음 codegen 시 원위치 복귀)
- 자동 생성 파일 첫 줄에 `// AUTO-GENERATED FILE - DO NOT EDIT MANUALLY`
- 수동 편집 금지 (서버 측 codegen 워크플로우는 본 리팩토링 범위 외)
- Cms 자산의 `Resources.Load` (`Cms.cs:349-421`) 는 codegen 출력이므로 `IAssetLoader` 로 직접 마이그레이션 불가 — Addressables Group `Cms_Compat` 으로 우회

### 4.7 초기화 시퀀스 (요약)

```
BootstrapScene
  ProjectLifetimeScope.Awake → Configure → RegisterBuildCallback (eager Resolve 4 Store + ToastMsg)
  BootstrapController.Start (async UniTaskVoid + try/catch)
    → await Cms.InitializeAsync(token)        // codegen 출력 — Resources.Load 유지
    → await InitializeNetworkAsync(token)     // NetworkConfig 는 IAssetLoader 로 로드
    → gameScene.LoadLogin() or LoadHomestead()

LoginScene
  LoginLifetimeScope (parent = Project)
  LoginView.[Inject] LoginViewModel
  User submit → LoginViewModel.LoginAsync()
    → await lobby.ReqDevLogin()
    → await LoadAllStatusAsync (try/catch + finally)
    → gameScene.LoadHomestead()

HomesteadScene
  HomesteadLifetimeScope (parent = Project)
  ProjectLifetimeScope.OnSceneLoaded → lazy Resolve persistent HUD (5 prefab)
  MainView.Start → Sections.Bind() each

(씬 전환 시 child LifetimeScope dispose. ProjectLifetimeScope + DontDestroyOnLoad 객체는 유지.)
```

### 4.8 DontDestroyOnLoad 객체 7종

1. `ProjectLifetimeScope` GameObject
2. `ToastMsg` prefab (eager)
3. `TopBarView` prefab (lazy, 첫 게임플레이 씬 진입 시)
4. `PopupManager` prefab (lazy)
5. `HudManager` prefab (lazy)
6. `MainView` prefab (lazy)
7. `ClientNetworkBootstrap` GameObject (Ping driver)

---

## 5. 검증 체크리스트

### 5.1 정적 (grep)

```bash
# Pillar 4
grep -rn "SceneManager\.LoadScene" FS1/Assets/Scripts --include="*.cs"
  # BootstrapController.cs + GameSceneService.cs 만

# Pillar 2
grep -rn "ClientNetwork\." FS1/Assets/Scripts --include="*.cs"
  # 0건 (Game/Debug 는 Dev/Editor 격리되어 면제)

# Pillar 6
grep -rn "FindAnyObjectByType\|FindObjectOfType\|GameObject\.Find" FS1/Assets/Scripts --include="*.cs"
  # Editor/Diagnostics/Game/Debug 외 0건 (Game/Debug 는 Dev/Editor 격리됨)

# Pillar 8
grep -rn "FacilityClickHandler\." FS1/Assets/Scripts --include="*.cs"
  # IsPointerOverUIToolkit 메서드만, 필드 0건

# Pillar 10
grep -rn "Resources\.Load" FS1/Assets/Scripts --include="*.cs" | grep -v "Cms/Cms.cs\|Editor/Diagnostics"
  # 0건 (Cms.cs 의 codegen 출력 + Editor/Diagnostics 만 예외)

# Pillar 3
grep -c "eventBus\.Subscribe<" FS1/Assets/Scripts/Models -r
grep -c "eventBus\.Unsubscribe<" FS1/Assets/Scripts/Models -r
  # 두 카운트 일치

# Archive (Pillar 1)
grep -rn "TopDown" FS1/Assets/Scripts --include="*.cs" | grep -v "Game/World/Archive\|Editor/"
  # 0건

# Pillar 5
grep -rn "[^Uni]Task<\|[^Uni]Task " FS1/Assets/Scripts --include="*.cs"
  # 외부 라이브러리 wrap 외 0건
grep -rn "async void " FS1/Assets/Scripts --include="*.cs"
  # 0건 (모두 async UniTaskVoid)
```

### 5.2 동적 (Play Mode)

| 시나리오 | 기대 |
|---|---|
| 첫 부팅 (비로그인) | Bootstrap → Login |
| 로그인 → Homestead | Status 3종 로드 + HUD |
| Homestead → Ocean → Homestead | 씬 전환 + Scope 정리 + HUD 유지 |
| BuildCatalog → 시설 배치 → 편집 → 드래그 | 회귀 없음 |
| Chat 3단계 토글 | 정상 |
| ESC (popup → hud → menu) | 우선순위 정상 |
| Locale 변경 (KO ↔ EN) | CMS 텍스트 갱신 |
| 강제 재로그인 | Stores Clear + HUD/Popup Clear + LoginScene |
| Network throw 모킹 | LoginView 에 에러 표시 + IsLoading=false |

### 5.3 측정

- GC.Alloc: 포트 클릭 시 (Pathfinder), MainView storage 리빌드 시 (캐싱), async await 시 (UniTask)
- 부팅 시간: Addressables Preload 후 (신규 자산)

---

## 6. .md 문서 업데이트 인벤토리

본 정비 완료 시점에 다음 .md 파일들을 동기화.

**공통 규칙**:
- `.kr.md` 파일은 일체 건드리지 않음 (사용자 관리)
- `.omc/` 하위 (drafts/, plans/, specs/) 는 historical artifact 로 갱신 안 함
- `Library/PackageCache/**/*.md`, `node_modules/**`, `.git/**` 갱신 안 함

### 6.1 Full rewrite (1개)

| 파일 | 갱신 내용 |
|---|---|
| `.claude/rules/CLIENT_RULE.md` | 본문을 §4 새 규약으로 교체. §1.1 폴더 트리, §2 Reference 패턴, §4.7 초기화 시퀀스를 메인 룰로 통합. 기존 §15 Coding Rules 7~11항은 §4.3 의무 패턴으로 대체. |

### 6.2 Heavy update (4개)

| 파일 | 갱신 내용 |
|---|---|
| `.claude/DI_GUIDE.md` | §1 현재 구조: `OceanLifetimeScope` + `LoginLifetimeScope` 추가, `IslandLifetimeScope` 가 Archive 로 이동 명시. §2 Scope 소유권: `ClientNetworkBootstrap` 추가, 4 thin client 등록. §3 체크리스트: 새 씬 LifetimeScope 추가 절차. §4.5 LoginViewModel legacy 절: 해소된 상태로 변경 또는 제거. §5 LoginScene 마이그레이션 TODO: 완료 상태로 갱신. §9 Reference Files: `Network/Clients/`, `Core/Navigation/GameSceneService.cs`, `Core/Assets/`, `Core/DI/{Ocean,Login}LifetimeScope.cs` 추가. |
| `.claude/memory/project_client_network.md` | `NetworkClientBase` + `ILobbyClient` 패턴으로 재작성: interface + `NetworkEventBus.Subscribe<T>` + `IDisposable` 의무 + UniTask 시그니처 + CancellationToken. Co_gen.cs 의 `FS1.Network.Error` namespace/class 충돌 노트는 유지. |
| `FS1/Assets/Scripts/Network/NETWORK_API_GUIDE.md` | Step 1 → `Network/Clients/LobbyClient.cs` (또는 해당 서버 클라이언트) 에 Req 메서드 추가. UniTask 시그니처 + CancellationToken 포함. Step 2 → NetworkConfig.Routes (변경 없음). Step 3 → Store ctor `eventBus.Subscribe<T>` + Dispose `Unsubscribe<T>`. |
| `.claude/memory/client.md` | `Async: UniTask` 줄 유지 (정비 후 정확). `IslandScene` archive 명시 (Game/World/Archive/). `ClientNetwork` → 4 thin client 패턴 참조. Folder Structure 표에 `Game/World/Homestead/Grid/Archive` 분할 명시. |

### 6.3 Medium update (4개)

| 파일 | 갱신 내용 |
|---|---|
| `.claude/CLAUDE.md` | Folder Structure 표 그대로 (최상위만). Knowledge Graphs 섹션은 graphify 재실행 시점 갱신. References 에 본 STRUCTURE_REVIEW 추가. |
| `.claude/TROUBLESHOOTING_CLIENT.md` | `ClientNetwork.Instance` 언급 → `ILobbyClient` 변경. Login → Homestead 전환 절차에 `IGameSceneService.LoadHomestead` 패턴 반영. `DevLoginForCliTest` 가 LoginLifetimeScope DI 정리 후에도 여전히 권장되는지 검토. |
| `.claude/EDITOR_TESTING.md` | unity-cli 호출 시 namespace 갱신 (Pillar 1 후 namespace 변경 반영). Login 후 `IGameSceneService.LoadHomestead()` 호출되는 새 패턴 반영. Test Runner EditMode/PlayMode 구분 명시. |
| `.claude/memory/MEMORY.md` | References 에 본 STRUCTURE_REVIEW 추가. `client.md` 가 본 STRUCTURE_REVIEW 를 권위 있는 출처로 가리키도록 갱신. |

### 6.4 Light update (4개)

| 파일 | 갱신 내용 |
|---|---|
| `.claude/rules/CSHARP_CONVENTION.md` | 본문 유지. |
| `.claude/memory/ocean_system.md` | Pillar 10 후 `Resources/OceanMap/*` 경로 → Addressables address 로 갱신. Pillar 11 (Pathfinder GC) 변경 반영. Pillar 12 (ICameraController) 반영. |
| `.claude/memory/tile_grid_system.md` | `Game/World/` 3분할 (Homestead/Coords/Archive) 반영. `GridCoordinateService` 가 `Coords/` 폴더 위치로 갱신 (`Grid` 는 Unity 컴포넌트와 충돌하므로 `Coords` 사용). |
| `.claude/memory/facility_anchor_convention.md` | `Game/World/Homestead/` 폴더 경로 갱신. |

### 6.5 Light verify (5개)

다음 파일들은 정비 시점에 grep + 빠른 read 로 stale 여부 확인:

| 파일 | 확인 항목 |
|---|---|
| `.claude/memory/art.md` | `Resources.Load` 언급 → Addressables 갱신 필요 여부 |
| `.claude/memory/QA.md` | 기존 QA 항목에 옛 패턴 (ClientNetwork.Instance 등) 가정한 것 있는지 |
| `.claude/memory/TODO.md` | 본 STRUCTURE_REVIEW 의 항목들로 갱신 |
| `.claude/skills/unity-cli/SKILL.md` | unity-cli 사용 시 namespace/경로 가정 검토 |
| `FS1/Assets/Localization/WORKFLOW.md` | Editor 메뉴 이름 변경 시 갱신 (현재 변경 계획 없음) |

### 6.6 No change

| 파일 / 그룹 | 비고 |
|---|---|
| `.claude/rules/GO_RULE.md` | Server 룰 |
| `.claude/hookify.*.md` (7개) | Hookify 설정 |
| `.claude/commands/*.md` (2개) | Slash command 정의 |
| `.claude/skills/omc-reference/SKILL.md` | OMC 메타 |
| `.claude/memory/go.md`, `go_legacy_reference.md`, `go_legacy_restoration.md` | Server |
| `.claude/memory/ai_image_processing.md`, `game_concept.md` | 아트/기획 |
| `fs1_design_docs/**/*.md` | 게임 디자인 |

### 6.7 Archive (do not regenerate)

| 그룹 | 위치 |
|---|---|
| OMC Drafts | `.omc/drafts/*.md` (3개) |
| OMC Plans | `.omc/plans/*.md` (8개) |
| OMC Specs | `.omc/specs/*.md` (22개) |
| Backup READMEs | `backup/*/README.md` (3개) |
| Reference | `reference/old_uwo/**/*.md` |
| Unity package | `FS1/Library/PackageCache/**/*.md` |

### 6.8 .kr.md (절대 건드리지 않음)

```
.claude/CLAUDE.kr.md
.claude/EDITOR_TESTING.kr.md
.claude/TROUBLESHOOTING_CLIENT.kr.md
.claude/memory/QA.kr.md
.claude/memory/project_client_network.kr.md
FS1/Assets/Scripts/Network/NETWORK_API_GUIDE.kr.md
```

---

## 부록. 빠른 참조 (새 기능 추가 시 절차)

### A. 새 endpoint 추가 (Unity 측 작업)

전제: 서버 측 codegen 으로 `*_gen.cs` 가 갱신됨 (본 문서 범위 외).

Unity 측:
1. `Network/Clients/LobbyClient.cs` (또는 해당 서버 클라이언트) 에 Req 메서드 추가
   ```csharp
   public async UniTask<NetworkResponse<L2C.Foo>> ReqFoo(int param, CancellationToken ct = default)
   ```
2. `NetworkConfig.Routes` 에 URL 상수 추가
3. Store 가 구독 필요 시: ctor `eventBus.Subscribe<T>` + `Dispose` 의 `Unsubscribe<T>`

### B. 새 CMS enum 추가 (Unity 측 작업)

전제: 서버 측 codegen 으로 `Cms/Enum.cs` 등이 갱신됨, CmsRawData/ CSV 도 사용자가 갱신 완료 (본 문서 범위 외).

Unity 측:
1. Unity Editor: `CMS > Import All CSV to ScriptableObjects`
2. Unity Editor: `Localization > 1. Gather KO from CMS & Export CSV`
3. 비즈니스 코드에서 non-PK lookup 필요 시: `Cms/CmsEx.cs` 에 derived dictionary 추가
4. `unity-cli refresh_unity --compile request && unity-cli console --type error`

### C. 새 UI 화면 추가

1. `UI/{Feature}/` 에 uxml + uss (BEM 네이밍, kebab-case)
2. `ViewModels/{Feature}/` 에 ViewModel (pure C#, interface 의존)
3. `Views/{Feature}/` 에 View MonoBehaviour + UIDocument + `[Inject]`
4. 게임플레이 영향 있으면 `Models/Application/` 에 State + Service
   - 1~2 prop: single file
   - 3+ prop: 5-file split
5. `ProjectLifetimeScope.Configure` (영구 UI) 또는 씬별 LifetimeScope (씬 전용) 에 등록
6. View Bind: Start. Unbind: OnDestroy.
7. CMS 텍스트 사용 시 `OnLocaleChanged` 오버라이드
8. `unity-cli refresh_unity --compile request && unity-cli console --type error`

### D. 새 씬 추가

1. `XxxLifetimeScope : LifetimeScope` 신설 (`Core/DI/`)
2. Configure 에 scene-scoped service / MonoBehaviour 등록
3. 새 씬 `.unity` 에 LifetimeScope GameObject 추가
4. Inspector `parentReference.TypeName = "FS1.Core.DI.ProjectLifetimeScope"`
5. `IGameSceneService` 에 `LoadXxx()` 메서드 + 씬 이름 상수 추가
6. `BootstrapController` 또는 다른 진입점에서 호출
7. ProjectLifetimeScope.OnSceneLoaded 의 allowlist 에 추가 (HUD 표시 필요 시)
8. Play Mode 검증

### E. 검증 명령

```bash
# 컴파일
unity-cli refresh_unity --compile request && unity-cli console --type error

# 규약 위반 검사
grep -rn "SceneManager\.LoadScene\|ClientNetwork\.\|FindAnyObjectByType\|Resources\.Load" \
    FS1/Assets/Scripts --include="*.cs"

# UniTask 마이그레이션 검증
grep -rn "[^Uni]Task<\|[^Uni]Task " FS1/Assets/Scripts --include="*.cs"
grep -rn "async void " FS1/Assets/Scripts --include="*.cs"

# Store 구독 균형
grep -c "eventBus\.Subscribe<" FS1/Assets/Scripts/Models -r
grep -c "eventBus\.Unsubscribe<" FS1/Assets/Scripts/Models -r
```
