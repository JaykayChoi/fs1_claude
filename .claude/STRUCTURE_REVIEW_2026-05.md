# FS1 클라이언트 구조 정비 계획

- **작성일**: 2026-05-12
- **범위**: FS1 Unity 클라이언트 — 181 C# 파일 / 32,193 라인 / 6 씬
- **위상**: 정비 완료 시점부터 본 문서가 FS1 클라이언트 아키텍처의 권위 있는 단일 소스. `.claude/rules/CLIENT_RULE.md` 등 기존 문서는 §8 의 인벤토리에 따라 동기화.

---

## 0. 한 페이지 요약

### 결정 사항

| 항목 | 결정 |
|---|---|
| **폴더 구조** | 현 구조 유지 + `Core/Assets/`, `Core/Navigation/GameSceneService`, `Network/Clients/`, `Views/Main/Sections/`, `Game/Debug/Modules/`, `Game/World/{Homestead,Grid,Archive}/`, `Editor/{Menus,Diagnostics}/`, `Tests/{EditMode,PlayMode}/` 추가 |
| **외부 라이브러리** | Addressables 전면 도입 + UniTask 전면 도입 + R3 미도입 |
| **Archive 정책** | `Game/World/Archive/` + `FS1.Archive.asmdef` (`includePlatforms: ["Editor"]`) — TopDown 빌드 제외 |
| **Reactive 라이브러리** | in-house `ReactiveProperty<T>` 유지 (operator 미사용, 32 호출 모두 단순 `+= handler`) |

### 19개 Pillar

| # | Pillar | Sprint |
|---|---|---|
| 1 | 폴더 정비 (Game/World 3분할 + 신규 폴더 추가) | 1 |
| 2 | asmdef 12개 도입 | 1 |
| 3 | Archive/ 격리 (TopDown EditorOnly) | 1 |
| 4 | OceanLifetimeScope 신설 | 1 |
| 5 | Network `ClientNetwork` → 4-way thin clients (`ILobbyClient`/`IExecClient`/`IPartyClient`/`IPartyFriendClient`) | 2 |
| 6 | Store `IDisposable` + `eventBus.Unsubscribe<T>` | 2 |
| 7 | `IGameSceneService` 도입 + `SceneManager.LoadScene` 직호 제거 + `LoginLifetimeScope` | 2 |
| 8 | Async 인프라 현대화 — `Task` → UniTask 전면 + `async void` try/catch | 2 |
| 9 | `ConsoleCommand` god class 분할 + 도메인별 `IConsoleCommandModule` | 3 |
| 10 | `MainView`/`ProductionPopupView` god 분할 + Sections + Mock 데이터 추방 | 3 |
| 11 | `FacilityClickHandler` 11 static flag → `IReadOnly*State` | 3 |
| 12 | Application State convention 슬림화 (1~2 prop는 single file) | 3 |
| 13 | `IAssetLoader` + Resources → Addressables 전면 | 4 |
| 14 | `OceanPathfinder` GC 버퍼 재사용 | 4 |
| 15 | Camera 통합 (`ICameraController` interface) | 4 |
| 16 | Codegen 확장 (Req-method 자동, CSV header-based, FK strict) | 4 |
| 17 | `HudManager`/`IHudView` 정리 | 5 |
| 18 | Test 폴더 정비 (Diagnostics 분리 + EditMode/PlayMode asmdef) | 5 |
| 19 | .md 문서 동기화 (§8 인벤토리) | 5 |

### 예상 일정

5 sprint / 약 12주. Sprint 1-3 = 핵심 부채 (~7주), Sprint 4-5 = 인프라/위생 (~5주).

---

## 1. 정비 후 폴더/asmdef 구조

### 1.1 폴더 트리

```
FS1/Assets/Scripts/
├── Core/
│   ├── Base/                        # ReactiveProperty<T>, IReadOnlyReactiveProperty<T>, ViewModelBase
│   ├── Config/                      # GameConfig 등 ScriptableObject
│   ├── DI/
│   │   ├── ProjectLifetimeScope.cs
│   │   ├── HomesteadLifetimeScope.cs
│   │   ├── OceanLifetimeScope.cs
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
│   │   └── NetworkEventBus.cs
│   ├── Clients/
│   │   ├── ILobbyClient.cs        / LobbyClient.cs        # C2L → L2C
│   │   ├── IExecClient.cs         / ExecClient.cs         # C2E → E2C
│   │   ├── IPartyClient.cs        / PartyClient.cs        # C2P → P2C
│   │   └── IPartyFriendClient.cs  / PartyFriendClient.cs  # C2Pf → Pf2C
│   ├── ClientNetworkBootstrap.cs   # Ping driver MonoBehaviour (~50 lines)
│   ├── ServerErrorService.cs
│   ├── ItemDiffEvent.cs, ItemStatusEvent.cs
│   └── *_gen.cs                    # codegen (C2L, L2C, C2E, E2C, C2P, P2C, C2Pf, Pf2C, Co, Error)
│
├── Cms/
│   ├── Cms.cs, Enum.cs, Id.cs, CmsType.cs, Const.cs, CmsProvider.cs   # codegen
│   ├── CmsEx.cs                    # derived lookup maps
│   ├── CmsLocalization.cs
│   └── Resources/Cms/              # 8 ScriptableObject .asset (Pillar 13 후 Addressables)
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
│   │   ├── OceanSceneManager.cs, OceanPathfinder.cs (Pillar 14 GC fix)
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
│       │   ├── FacilityClickHandler.cs    (static flags 제거됨, Pillar 11)
│       │   ├── FacilityEditTileOverlay.cs
│       │   ├── HomesteadFenceBinder.cs
│       │   ├── PassabilityManager.cs, OwnedAreaService.cs
│       │   ├── SettlementRuleBasedTileMapBuilder.cs
│       │   ├── HomesteadCloudOverlayController.cs
│       │   ├── PlacementInputBinder.cs
│       │   ├── CameraZoomBoundsBinder.cs
│       │   ├── TilemapRendererValidator.cs
│       │   └── GameplayInputBinder.cs     (구 Game/Island/ 에서 이동)
│       ├── Grid/
│       │   ├── IGridCoordinateService.cs
│       │   ├── GridCoordinateService.cs
│       │   └── SortingLayerUtil.cs
│       └── Archive/
│           ├── FacilitySpawnerTopDown.cs
│           ├── IslandTilemapBuilderTopDown.cs
│           ├── IslandObjectSpawnerTopDown.cs
│           ├── PassabilityManagerTopDown.cs
│           ├── IslandConfigTopDown.cs
│           ├── IslandGeneratorTopDown.cs
│           ├── IslandSectionRendererTopDown.cs
│           ├── TerrainTransitionProcessorTopDown.cs
│           ├── TerrainRuleTileFactoryTopDown.cs
│           ├── TerrainRuleTileTopDown.cs
│           ├── ConsoleCommandGridOverlayTopDown.cs (구 Game/Debug/ 에서 이동)
│           ├── IslandLifetimeScope.cs                  (구 Core/DI/ 에서 이동)
│           └── Modules/
│               └── OldIslandConsoleCommands.cs        (Pillar 9 — Archive 도메인 콘솔)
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
└── Tests/
    ├── EditMode/
    │   ├── ReactivePropertyTests.cs
    │   ├── CmsExLookupTests.cs
    │   ├── OceanPathfinderTests.cs
    │   └── ...
    └── PlayMode/
        ├── LoginFlowTests.cs       (Mock ILobbyClient 사용)
        ├── ItemStoreTests.cs
        └── ...
```

### 1.2 asmdef 12개

```
FS1.Network.Generated.asmdef    # Network/*_gen.cs only — 의존 없음 (codegen 자주 변경)
FS1.Cms.Generated.asmdef        # Cms 의 codegen 파일들 — 의존 없음
FS1.Core.asmdef                 # Core/ — 의존 없음 (가장 안쪽 인프라)
FS1.Cms.asmdef                  # Cms/ (Generated 제외) — references: FS1.Cms.Generated, FS1.Core
FS1.Network.asmdef              # Network/ (Generated 제외) — references: FS1.Network.Generated, FS1.Cms, FS1.Core
FS1.Domain.asmdef               # Models/ (Store + Application) — references: FS1.Network, FS1.Cms, FS1.Core
FS1.UI.asmdef                   # Views/ + ViewModels/ + Factories/ — references: FS1.Domain, FS1.Cms, FS1.Core
FS1.Game.asmdef                 # Game/ (Archive 제외) — references: FS1.Domain, FS1.Network, FS1.Cms, FS1.Core
FS1.Debug.asmdef                # Game/Debug/ — references: 모든 런타임 asmdef
FS1.Archive.asmdef              # Game/World/Archive/ — includePlatforms: ["Editor"], references: FS1.Core, FS1.Cms
FS1.Editor.asmdef               # Editor/ — includePlatforms: ["Editor"], references: 모든 런타임 + UnityEditor
FS1.Tests.EditMode.asmdef       # Tests/EditMode/
FS1.Tests.PlayMode.asmdef       # Tests/PlayMode/
```

### 1.3 의존 그래프

```
FS1.Network.Generated     FS1.Cms.Generated
       │                          │
       └──────┐  ┌────────────────┘
              ▼  ▼
        FS1.Network    FS1.Cms        FS1.Core
              │           │              │
              └─────┬─────┴──────┬───────┘
                    ▼            ▼
              FS1.Domain
              ╱        ╲
             ▼          ▼
          FS1.UI    FS1.Game
              ╲      ╱
               ▼    ▼
            FS1.Debug

  FS1.Archive   ←  Editor only
  FS1.Editor    ←  Editor only
  FS1.Tests.*   ←  Test runner
```

### 1.4 asmdef 파일 형식 예

`FS1.Network.asmdef`:
```json
{
    "name": "FS1.Network",
    "rootNamespace": "FS1.Network",
    "references": ["FS1.Network.Generated", "FS1.Cms", "FS1.Core"],
    "includePlatforms": [],
    "excludePlatforms": [],
    "allowUnsafeCode": false,
    "overrideReferences": false,
    "autoReferenced": true,
    "defineConstraints": []
}
```

`FS1.Archive.asmdef`:
```json
{
    "name": "FS1.Archive",
    "rootNamespace": "FS1.Game.World.Archive",
    "references": ["FS1.Core", "FS1.Cms"],
    "includePlatforms": ["Editor"],
    "autoReferenced": true
}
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

## 3. 19개 Pillar 작업 상세

### Pillar 1. 폴더 정비

**작업 대상**:
- `FS1/Assets/Scripts/Game/World/` 의 모든 `.cs` 파일 분류 후 이동
- `FS1/Assets/Scripts/Game/Island/GameplayInputBinder.cs` (73 라인, 단일 파일) → `Game/World/Homestead/` 흡수, `Game/Island/` 폴더 폐기
- `Editor/` 루트의 `GameConfigSetup.cs`, `HomesteadBakeMenu.cs` → `Editor/Menus/` 하위로
- `Test/` → `Tests/` 이름 변경

**작업 내용** (§1.1 트리 참조):
- `Game/World/Homestead/` 신설 — 활성 코드 14 파일 이동
- `Game/World/Grid/` 신설 — `IGridCoordinateService.cs`, `GridCoordinateService.cs`, `SortingLayerUtil.cs` 이동
- `Game/World/Archive/` 신설 (Pillar 3 과 함께)
- `Views/Main/Sections/` 신설 (Pillar 10 사용)
- `Core/Assets/` 신설 (Pillar 13 사용)
- `Core/Navigation/` 에 `GameSceneService` 추가 (Pillar 7)
- `Network/Clients/` 신설 (Pillar 5 사용)
- `Game/Debug/Modules/` 신설 (Pillar 9 사용)
- namespace 갱신: `FS1.Game.World.Homestead`, `FS1.Game.World.Grid`, `FS1.Game.World.Archive`

**영향**: 약 30+ 파일 이동 + namespace 갱신 + `using` 갱신

**검증**:
1. `unity-cli refresh_unity --compile request && unity-cli console --type error` → 에러 0
2. Homestead Play Mode: 시설 배치/편집/드래그 회귀 없음
3. `grep -rn "namespace FS1.Game.World " FS1/Assets/Scripts` → Homestead/Grid/Archive 로 분화됐는지 확인

---

### Pillar 2. asmdef 12개 도입

**작업 대상**: `find FS1/Assets -name "*.asmdef"` → 현재 0건. 모든 코드가 `Assembly-CSharp.dll`.

**작업 내용**:

§1.2 의 12 asmdef 파일을 다음 위치에 생성:

```
FS1/Assets/Scripts/Network/Generated/FS1.Network.Generated.asmdef
  (Network/ 의 *_gen.cs 들을 Generated/ 서브폴더로 이동 후 그 안에 asmdef)
FS1/Assets/Scripts/Cms/Generated/FS1.Cms.Generated.asmdef
  (codegen 산출물: Cms.cs, Enum.cs, Id.cs, CmsType.cs, Const.cs, CmsProvider.cs, CmsXxxTable.cs)
FS1/Assets/Scripts/Core/FS1.Core.asmdef
FS1/Assets/Scripts/Cms/FS1.Cms.asmdef
FS1/Assets/Scripts/Network/FS1.Network.asmdef
FS1/Assets/Scripts/Models/FS1.Domain.asmdef
FS1/Assets/Scripts/Views/FS1.UI.asmdef
  (ViewModels/, Factories/, UI/ 도 같은 asmdef 에 포함되도록 references / 폴더 처리)
FS1/Assets/Scripts/Game/FS1.Game.asmdef
FS1/Assets/Scripts/Game/Debug/FS1.Debug.asmdef
FS1/Assets/Scripts/Game/World/Archive/FS1.Archive.asmdef
FS1/Assets/Scripts/Editor/FS1.Editor.asmdef
FS1/Assets/Scripts/Tests/EditMode/FS1.Tests.EditMode.asmdef
FS1/Assets/Scripts/Tests/PlayMode/FS1.Tests.PlayMode.asmdef
```

`FS1.UI.asmdef` 가 Views + ViewModels + Factories 셋을 모두 커버하려면, 셋을 같은 asmdef 폴더 하위에 두거나 한 asmdef 가 세 폴더를 모두 자기 자식으로 인식하도록 배치해야 함. 가장 단순: `Views/FS1.UI.asmdef` 만 두고 `ViewModels/`, `Factories/` 에 별도 asmdef 두지 않으면 Unity 가 부모 폴더의 asmdef 를 자동 적용 — **단 `Views/`, `ViewModels/`, `Factories/` 가 형제 폴더이므로 이 패턴 동작 안 함**. 대안:
- 옵션 A: `FS1/Assets/Scripts/FS1.UI.asmdef` (`Scripts/` 루트) 에 두고 references 로 다른 폴더 제외 — 복잡
- 옵션 B (권장): `ViewModels/FS1.UI.ViewModels.asmdef`, `Views/FS1.UI.Views.asmdef`, `Factories/FS1.UI.Factories.asmdef` 셋으로 분할. 또는 한 폴더로 통합 후 `FS1.UI.asmdef` 하나.

세 폴더를 통합하지 않고 유지하려면 셋으로 분할 (총 14 asmdef). 통합 시 12 asmdef.

**의존 그래프 설정** — 각 asmdef 의 `references` 필드:
- `FS1.Cms.Generated`: 없음
- `FS1.Network.Generated`: 없음
- `FS1.Core`: 없음
- `FS1.Cms`: `FS1.Cms.Generated`, `FS1.Core`
- `FS1.Network`: `FS1.Network.Generated`, `FS1.Cms`, `FS1.Core`
- `FS1.Domain`: `FS1.Network`, `FS1.Cms`, `FS1.Core`
- `FS1.UI`: `FS1.Domain`, `FS1.Cms`, `FS1.Core`
- `FS1.Game`: `FS1.Domain`, `FS1.Network`, `FS1.Cms`, `FS1.Core`
- `FS1.Debug`: 모든 런타임 asmdef
- `FS1.Archive`: `FS1.Core`, `FS1.Cms` (+ `includePlatforms: ["Editor"]`)
- `FS1.Editor`: 모든 런타임 + UnityEditor (+ `includePlatforms: ["Editor"]`)
- `FS1.Tests.EditMode/PlayMode`: 모든 런타임 + 테스트 프레임워크

**영향**: 신규 12+ `.asmdef` 파일. 일부 `using` 누락 컴파일 에러 → 해당 asmdef references 추가하며 해결.

**검증**:
1. `unity-cli refresh_unity --compile request && unity-cli console --type error` → 에러 0
2. Build (`File > Build Settings > Build`) 성공
3. IL2CPP 빌드 결과물에 `FS1.Archive.dll` 미포함 확인
4. 한 파일 수정 시 재컴파일 시간 측정 (Cms/Enum.cs 한 줄 수정 → Game/UI 재컴파일 안 됨)

---

### Pillar 3. Archive/ 격리

**작업 대상** (이동할 12+ 파일):
- `Game/World/FacilitySpawnerTopDown.cs`
- `Game/World/IslandTilemapBuilderTopDown.cs`
- `Game/World/IslandObjectSpawnerTopDown.cs`
- `Game/World/PassabilityManagerTopDown.cs`
- `Game/World/IslandConfigTopDown.cs`
- `Game/World/IslandGeneratorTopDown.cs`
- `Game/World/IslandSectionRendererTopDown.cs`
- `Game/World/TerrainTransitionProcessorTopDown.cs`
- `Game/World/TerrainRuleTileFactoryTopDown.cs`
- `Game/World/TerrainRuleTileTopDown.cs`
- `Game/Debug/ConsoleCommandGridOverlayTopDown.cs`
- `Core/DI/IslandLifetimeScope.cs`

**작업 내용**:
- 위 파일들을 `Game/World/Archive/` 로 이동
- `FS1.Archive.asmdef` (`includePlatforms: ["Editor"]`) — Pillar 2 와 함께
- `Assets/Scenes/IslandScene.unity` 는 `Build Settings > Scenes In Build` 에서 제거 (씬 파일 자체는 유지)
- namespace: `FS1.Game.World.Archive`
- `ConsoleCommand.cs` 의 TopDown 참조 (라인 488, 799, 1135, 1187 등) → Pillar 9 의 `OldIslandConsoleCommands.cs` 로 분리하여 `Game/World/Archive/Modules/` 에 위치

**영향**: 12+ 파일 이동. `using` 정리.

**검증**:
1. Editor 에서 컴파일 에러 0
2. IL2CPP 빌드 결과물에 `FS1.Archive.dll` 미포함 (binary 확인)
3. `grep -rn "TopDown" FS1/Assets/Scripts --include="*.cs" | grep -v "Game/World/Archive\|Editor/"` → 0건
4. Homestead Play Mode 회귀 없음

---

### Pillar 4. OceanLifetimeScope 신설

**작업 대상**: `OceanScene.unity` 에 LifetimeScope 없음. `ConsoleCommand` 가 `FindAnyObjectByType<OceanSceneManager>` 우회.

**작업 내용**:

`Core/DI/OceanLifetimeScope.cs` 신규:
```csharp
namespace FS1.Core.DI
{
    public sealed class OceanLifetimeScope : LifetimeScope
    {
        protected override void Configure(IContainerBuilder builder)
        {
            builder.RegisterComponentInHierarchy<OceanSceneManager>();
            builder.RegisterComponentInHierarchy<OceanCamera>();
            builder.RegisterComponentInHierarchy<ShipController>();
            builder.RegisterComponentInHierarchy<PortMarkerManager>();

            builder.Register<OceanConsoleCommands>(Lifetime.Scoped)
                .As<IConsoleCommandModule>();
        }
    }
}
```

OceanScene 에 GameObject 추가:
- 이름: "OceanLifetimeScope"
- 컴포넌트: `OceanLifetimeScope`
- Inspector `parentReference.TypeName`: `FS1.Core.DI.ProjectLifetimeScope`

**영향**: 신규 1 파일 + OceanScene `.unity` 수정.

**검증**:
1. OceanScene Play 시 Console 에 `VContainerException` 없음
2. Pillar 9 후 콘솔에서 Ocean 명령 동작

---

### Pillar 5. Network ClientNetwork → 4 thin clients

**작업 대상**:
- `Network/ClientNetwork.cs` (464 라인) — 모든 Req 메서드가 한 클래스
- `static Instance` 직접 호출 위치:
  - `Network/ClientNetwork.cs:19` 정의
  - `Core/BootstrapController.cs:50`
  - `ViewModels/Login/LoginViewModel.cs:50,79-81`
  - `Game/Debug/ConsoleCommand.cs:907,933`

**작업 내용**:

`Network/Clients/` 폴더에 4 client 생성:
```csharp
// ILobbyClient.cs
public interface ILobbyClient
{
    UniTask<NetworkResponse<L2C.LoginResponse>> ReqDevLogin(
        string userId, string deviceId, CancellationToken ct = default);
    UniTask<NetworkResponse<L2C.ItemStatus>> ReqItemStatus(CancellationToken ct = default);
    UniTask<NetworkResponse<L2C.FacilityStatus>> ReqFacilityStatus(CancellationToken ct = default);
    UniTask<NetworkResponse<L2C.CrewStatus>> ReqCrewStatus(CancellationToken ct = default);
    // C2L/L2C 의 모든 메서드
}

// LobbyClient.cs
public sealed class LobbyClient : ILobbyClient
{
    private readonly HttpTransport transport;
    private readonly NetworkSession session;
    private readonly NetworkEventBus eventBus;
    private readonly NetworkConfig config;

    public LobbyClient(HttpTransport t, NetworkSession s, NetworkEventBus e, NetworkConfig c)
    {
        transport = t; session = s; eventBus = e; config = c;
    }

    public async UniTask<NetworkResponse<L2C.LoginResponse>> ReqDevLogin(...)
    {
        // 기존 ClientNetwork.ReqDevLogin 본문 그대로, 시그니처는 UniTask + CancellationToken
    }
}
```

같은 패턴으로 `ExecClient`, `PartyClient`, `PartyFriendClient`.

`Network/ClientNetworkBootstrap.cs` — Ping driver MonoBehaviour:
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

`Network/ClientNetwork.cs` 삭제.

`ProjectLifetimeScope.Configure` 변경:
```csharp
// 삭제:
builder.RegisterComponent(ClientNetwork.Instance);

// 추가:
builder.Register<HttpTransport>(Lifetime.Singleton);
builder.Register<NetworkSession>(Lifetime.Singleton);
builder.Register<NetworkEventBus>(Lifetime.Singleton);
builder.RegisterInstance(NetworkConfig.LoadOrCreate());
builder.Register<LobbyClient>(Lifetime.Singleton).As<ILobbyClient>().AsSelf();
builder.Register<ExecClient>(Lifetime.Singleton).As<IExecClient>().AsSelf();
builder.Register<PartyClient>(Lifetime.Singleton).As<IPartyClient>().AsSelf();
builder.Register<PartyFriendClient>(Lifetime.Singleton).As<IPartyFriendClient>().AsSelf();
builder.RegisterComponentInNewPrefab(clientNetworkBootstrapPrefab, Lifetime.Scoped)
    .DontDestroyOnLoad();
```

소비처 마이그레이션:
- `LoginViewModel`: `ClientNetwork.Instance.ReqDevLogin()` → 생성자 주입 `ILobbyClient lobby`; `lobby.ReqDevLogin(...)`
- `BootstrapController.cs:50`: 동일 (또는 no-op 으로 제거 — 컨테이너 빌드 시 자동 인스턴스화됨)
- `ConsoleCommand`: Pillar 9 의 `NetworkConsoleCommands` 모듈로 분리

Store 생성자 시그니처 변경 (Pillar 6 과 묶음): `(ClientNetwork)` → `(NetworkEventBus)`

**영향**: 신규 9 파일 (4 interface + 4 impl + Bootstrap). 삭제 1 파일 (`ClientNetwork.cs`). 수정 ~6 파일.

**검증**:
1. 컴파일 에러 0
2. Login → Homestead → 모든 status 로딩 정상
3. `grep -rn "ClientNetwork" FS1/Assets/Scripts --include="*.cs"` → 0건
4. PlayMode 테스트에서 `class MockLobbyClient : ILobbyClient` mock 가능 확인

---

### Pillar 6. Store IDisposable + Unsubscribe

**작업 대상** (현재 `Off<T>` 호출 0건, `IDisposable` 미구현):
- `Models/AccountStore.cs:17-21` ctor 안에서 `On<Login>(...)`
- `Models/ItemStore.cs:24-28` ctor 안에서 `On<ItemStatus>`, `On<ItemDiffEvent>`, `On<ItemStatusEvent>`
- `Models/FacilityStore.cs:23-28` ctor 안에서 4개 패킷 `On<>`
- `Models/CrewStore.cs:21-23` ctor 안에서 `On<CrewStatus>`

**작업 내용** (Pillar 5 후 `eventBus.Subscribe/Unsubscribe` 사용):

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

### Pillar 7. IGameSceneService + SceneManager 직호 제거 + LoginLifetimeScope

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

### Pillar 8. Async 인프라 현대화 — Task → UniTask + try/catch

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

### Pillar 9. ConsoleCommand god class 분할

**작업 대상** (`Game/Debug/ConsoleCommand.cs` 1,223 라인):
- `:387` `FindAnyObjectByType<CameraFollow>`
- `:488, :799` `FindAnyObjectByType<IslandTilemapBuilderTopDown>` (Archive)
- `:736` `FindAnyObjectByType<OceanSceneManager>`
- `:775` `FindAnyObjectByType<SettlementRuleBasedTileMapBuilder>`
- `:824` `FindAnyObjectByType<ShipController>`
- `:907, :933` `ClientNetwork.Instance.*`
- `:1135, :1187` `PassabilityManagerTopDown.Instance` (Archive)
- `:1160` `FindAnyObjectByType<PlayerController>`
- `:1168` `FindAnyObjectByType<TilemapBuilder>`

**작업 내용**:

`Game/Debug/` 에 신규 인터페이스:
```csharp
public interface IConsoleCommandRegistry
{
    void Add(string name, string help, Action<string[]> handler);
    bool TryExecute(string line);
    IEnumerable<(string Name, string Help)> ListCommands();
}

public interface IConsoleCommandModule
{
    string Category { get; }
    void Register(IConsoleCommandRegistry registry);
}
```

`ConsoleCommandRegistry.cs` 구현 (Dictionary 기반).

`Game/Debug/Modules/` 에 5개 도메인 모듈:

```csharp
public sealed class OceanConsoleCommands : IConsoleCommandModule
{
    private readonly OceanSceneManager ocean;
    private readonly ShipController ship;

    public OceanConsoleCommands(OceanSceneManager o, ShipController s)
    {
        ocean = o;
        ship = s;
    }

    public string Category => "ocean";

    public void Register(IConsoleCommandRegistry r)
    {
        r.Add("ocean.warp", "Warp ship to (x, y)", args => { /* ocean / ship 사용 */ });
        r.Add("ocean.path.debug", "...", args => { /* ... */ });
    }
}
```

같은 패턴으로:
- `HomesteadConsoleCommands` — `TilemapBuilder`, `FacilitySpawner`, `SettlementRuleBasedTileMapBuilder`
- `PlayerConsoleCommands` — `PlayerController`
- `CameraConsoleCommands` — `CameraFollow` / `OceanCamera` (via `ICameraController`)
- `NetworkConsoleCommands` — `ILobbyClient` 등

`Game/World/Archive/Modules/OldIslandConsoleCommands.cs` (FS1.Archive asmdef — Editor only):
```csharp
public sealed class OldIslandConsoleCommands : IConsoleCommandModule
{
    // PassabilityManagerTopDown.Instance, IslandTilemapBuilderTopDown 사용
    // Editor 에서만 컴파일/등록됨
}
```

ConsoleCommand 본체 (~200 라인):
```csharp
public sealed class ConsoleCommand : MonoBehaviour
{
    [Inject] private IEnumerable<IConsoleCommandModule> modules;
    private IConsoleCommandRegistry registry;

    private void Start()
    {
        registry = new ConsoleCommandRegistry();
        foreach (var m in modules) m.Register(registry);
    }

    private void Update()
    {
        // 입력 파싱 + registry.TryExecute(line)
    }
}
```

등록 위치 (각 도메인 LifetimeScope):
- `HomesteadLifetimeScope`: `HomesteadConsoleCommands`, `PlayerConsoleCommands`, `CameraConsoleCommands`
- `OceanLifetimeScope`: `OceanConsoleCommands`
- `ProjectLifetimeScope`: `NetworkConsoleCommands` (모든 씬에서 사용)
- (Editor only) Archive 모듈은 `FS1.Archive` asmdef 가 자동으로 Editor build 에만 포함

**영향**: `ConsoleCommand.cs` 1223 → ~200. 신규 5~6 모듈 파일 + Archive 1 모듈.

**검증**:
1. 모든 기존 콘솔 명령 동작 확인
2. `grep -rn "FindAnyObjectByType\|FindObjectOfType" FS1/Assets/Scripts --include="*.cs"` → Editor/Diagnostics 외 0건
3. `grep -rn "ClientNetwork\." FS1/Assets/Scripts --include="*.cs"` → 0건

---

### Pillar 10. View god 분할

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

### Pillar 11. FacilityClickHandler static flag → State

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

### Pillar 12. Application State convention 슬림화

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
- `IsEditing`, `EditingFacilityId`, `EditCircleCenter`, `EditCircleRadius` (Pillar 11 후 추가) 유지
- `IReadOnly` + `I` 인터페이스를 한 파일로 통합
- Service 별도 유지

**영향**: 8 파일 삭제 + 3 파일 통합/유지.

**검증**:
1. 컴파일 에러 0
2. BuildCatalog open/close 회귀 없음
3. 시설 편집 모드 회귀 없음

---

### Pillar 13. IAssetLoader + Resources → Addressables

**작업 대상** (검증된 30+ `Resources.Load` 호출):

| 위치 | 호출 |
|---|---|
| `Cms/Cms.cs:293-349` | 8 테이블 동기 로드 |
| `Network/Core/NetworkConfig.cs:16` | NetworkConfig singleton |
| `Game/Ocean/OceanSceneManager.cs:61,71,74,83,86,89,215` | GameConfig + OceanMap 7개 |
| `Views/Main/MainView.cs:550-557` | 시설 아이콘 (storage 리빌드마다 재로드, 캐싱 없음) |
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
    // Tier B: 씬 진입 시 일괄 로드 (handle 보관, 씬 unload 시 Release)
    UniTask<T> LoadAsync<T>(string address, CancellationToken ct = default)
        where T : UnityEngine.Object;

    // Tier C: 캐싱 동적 로드 (반복 사용)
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

**3-Tier 마이그레이션**:

Phase A — 부팅 critical:
- `Cms.InitializeAsync(IAssetLoader)` 시그니처 변경 → 8 테이블 `await loader.LoadAsync<CmsXxxTable>(...)`
- `NetworkConfig` Addressables 또는 1개 예외 유지

Phase B — 씬 진입:
- `OceanSceneManager.LoadAndInit` 의 `Resources.Load` 7곳 → `loader.LoadAsync`
- 씬 OnDestroy 에서 `loader.Release` (Addressables handle 해제)

Phase C — 런타임 동적:
- `MainView.cs:550-557` — `loader.LoadCachedAsync<Texture2D>` + Dictionary 캐싱
- `FacilitySpawner`, `HomesteadFenceBinder`, `FacilityEditTileOverlay` — `LoadCachedAsync`
- `LoginView`, `PlayerController` — `LoadAsync` + OnDestroy Release

**Addressables 그룹 설정** (Editor 작업, asset 메타 변경):
- `Cms_Preload` — 8 테이블 + NetworkConfig (PackTogether, LoadOnInit)
- `OceanMap` — Ocean 씬 진입 시 로드
- `Facility_Icons` — Catalog (LoadCachedAsync)
- `Facility_Prefabs` — Catalog (LoadCachedAsync)

`FS1/Assets/Resources/` 폴더 정리: 이동된 asset 들 제거. NetworkConfig 가 예외로 남으면 그것만 유지.

**영향**: 신규 2 파일 (interface + impl). 수정 ~15 파일. Addressables Groups 설정.

**검증**:
1. `grep -rn "Resources\.Load" FS1/Assets/Scripts --include="*.cs"` → Editor/Diagnostics 외 0건 (또는 NetworkConfig 1개 예외)
2. 부팅 시간 측정 (Addressables Preload 후)
3. Profiler: MainView storage 리빌드 시 디스크 IO 0 (캐싱 동작)
4. 빌드 크기 측정 (Resources 폴더 → Addressables build)

---

### Pillar 14. OceanPathfinder GC 버퍼 재사용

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

### Pillar 15. Camera 통합 (ICameraController)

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

// OceanLifetimeScope (Pillar 4)
builder.RegisterComponentInHierarchy<OceanCamera>().As<ICameraController>();
```

소비자 (HUD 등 카메라 다루는 코드)는 `[Inject] ICameraController camera` 의존.

**영향**: 신규 1 파일 (interface). 2 클래스에 interface 추가.

**검증**: 컴파일 + 회귀 없음.

---

### Pillar 16. Codegen 확장

**작업 대상**:
- `Network/ClientNetwork.cs` 의 Req 메서드들 — codegen 산출 아님, 수동 boilerplate (Pillar 5 후 `LobbyClient.cs` 등에 분산)
- `Editor/Cms/CmsScriptableObjectImporter.cs:647+` `ParseXxxRow(string[] values)` — positional 인덱스, header 검증 없음
- `Cms/Cms.cs:605-673` `ResolveForeignKeys` — invalid FK silent drop

**작업 내용**:

**16A. Req-method 자동 생성**:

`go/codegen/protopro/desc/c2l.yml` (등) 각 endpoint 에 metadata 추가:
```yaml
- name: DevLogin
  request: { account: string, password: string }
  response: LoginResponse
  auth: optional
```

신규 template `go/codegen/protopro/client_unity_cs.tmpl` → `Network/Clients/LobbyClient.cs` 자동 생성 (UniTask 시그니처 + CancellationToken).

`go/codegen/protopro/unity.go` 에 `runUnityTemplate("client_unity_cs.tmpl", ...)` 호출 추가.

**16B. CSV header-based parsing**:

`Editor/Cms/CmsScriptableObjectImporter.cs` 의 `ParseXxxRow(string[] values)` 가 `values[1]`, `values[2]` 등 인덱스 → `Dictionary<string, int> headerMap` 사용으로 변경.

CSV 첫 줄을 header 로 읽고, yaml schema 의 컬럼 이름과 매칭. 매칭 실패 시 명확한 에러.

`go/codegen/cmspro/cms_importer_gen_cs_complete.tmpl` 수정.

**16C. FK strict mode**:

`Cms/Cms.cs:605-673` `ResolveForeignKeys`:
```csharp
foreach (var fkNo in row.MaterialItemNos)
{
    if (itemRowMap.TryGetValue(fkNo, out var fkRow))
    {
        row.MaterialItemNosRows.Add(fkRow);
    }
    else
    {
        Debug.LogError($"[CMS] Invalid FK: {nameof(row)} {row.Id} -> ItemNo {fkNo}");
        invalidFkCount++;
    }
}

if (invalidFkCount > 0)
{
    throw new Exception($"[CMS] {invalidFkCount} invalid FK references");
}
```

`CmsBatchModeVerifier.VerifyAssets` 가 invalid FK 발견 시 `EditorApplication.Exit(1)`.

**영향**: `go/codegen/cmspro/`, `go/codegen/protopro/` 의 codegen 본체 수정. 재생성으로 다수 `.cs` 파일 변경 (모두 codegen 산출).

**검증**:
1. `Network/Clients/LobbyClient.cs` 등이 codegen 으로 생성됨 — 손코드 0
2. Excel 컬럼 reorder 후 import → 명확한 에러 (이전: silent corruption)
3. invalid FK 추가 후 `CMS > Validate` → fail

---

### Pillar 17. HudManager / IHudView 정리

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

### Pillar 18. Test 폴더 정비

**작업 대상** (`FS1/Assets/Scripts/Test/` 13 파일):
- CMS load 진단: `SimpleCmsTest`, `TestCmsManagerLoading`, `CmsTest`, `CmsExampleUsageTest`
- BatchMode: `BatchModeTest`, `TestCmsBatchMode`, `TestCmsBatchModeFinal`
- Resources.Load 진단: `SimpleAssetTest`, `ValidateAssetLoading`, `TestAssetLoading`
- Network: `DevLoginTest`, `ItemStatusTest`
- 기타: `ScriptReferenceValidationTest`, `FinalIntegrationTest`

**작업 내용**:

`Test/` → `Tests/` 이름 변경 + 분류:

```
Tests/EditMode/ (FS1.Tests.EditMode.asmdef)
  - ReactivePropertyTests.cs           (신규 — 기본 reactive 동작)
  - CmsExLookupTests.cs                (신규 — derived map)
  - OceanPathfinderTests.cs            (신규 — FindPath 결과)
  - CmsLoadTests.cs                    (← SimpleCmsTest + TestCmsManagerLoading + CmsTest + CmsExampleUsageTest 통합)

Tests/PlayMode/ (FS1.Tests.PlayMode.asmdef)
  - LoginFlowTests.cs                  (신규 — Mock ILobbyClient)
  - ItemStoreTests.cs                  (← ItemStatusTest 재구성)

Editor/Diagnostics/ (FS1.Editor asmdef)
  - ResourcesLoadDiagnostic.cs         (← SimpleAssetTest + ValidateAssetLoading + TestAssetLoading)
  - BatchModeDiagnostic.cs             (← BatchModeTest + TestCmsBatchMode + TestCmsBatchModeFinal)
  - DevLoginDiagnostic.cs              (← DevLoginTest)
  - ScriptReferenceDiagnostic.cs       (← ScriptReferenceValidationTest)
  - FinalIntegrationDiagnostic.cs      (← FinalIntegrationTest, 또는 PlayMode test 로 변환)
```

**Test 분류 기준**:
- Test: NUnit `[Test]` + Assert + 결정적
- Diagnostic: MenuItem 또는 일회성 + Debug.Log + 사람이 보는 결과

**영향**: 13 파일 → 분산 + 신규 5-7 본격 테스트 파일. asmdef 2개 추가.

**검증**:
1. Unity Test Runner 에서 EditMode + PlayMode 탭에 테스트 표시
2. `Editor/Diagnostics/` 메뉴 동작 확인

---

### Pillar 19. .md 문서 동기화

§8 의 인벤토리에 따라 .md 갱신. 자세히는 §8.

---

## 4. Pillar 의존 그래프

```
Sprint 1 (기반)
  ┌─────────────────────────────────────────┐
  │  Pillar 1 (폴더 정비)                     │
  │  Pillar 2 (asmdef 12개)                  │ ──→ 모든 후속 Pillar 가 의존
  │  Pillar 3 (Archive 격리)                  │
  │  Pillar 4 (OceanLifetimeScope)           │
  └─────────────────────────────────────────┘

Sprint 2 (Network + Core)
  Pillar 5 (Network 4분할) ──→ Pillar 6 (Store IDisposable)
  Pillar 5 ──→ Pillar 7 (IGameSceneService + LoginLifetimeScope)
  Pillar 5 ──→ Pillar 8 (UniTask + try/catch)

Sprint 3 (결합도)
  Pillar 3 + 4 + 5 ──→ Pillar 9 (ConsoleCommand 분할)
  Pillar 7 ──→ Pillar 10 (View god 분할)
  Pillar 11 (FacilityClickHandler static) ← 독립
  Pillar 12 (State convention) ← 독립

Sprint 4 (자원/성능)
  Pillar 1 + 2 + 8 ──→ Pillar 13 (Addressables, UniTask 시그니처 필요)
  Pillar 14 (Pathfinder GC) ← 독립
  Pillar 15 (Camera 통합) ← 독립
  Pillar 5 ──→ Pillar 16 (codegen Req-method 확장)

Sprint 5 (정리)
  Pillar 17 (HudManager / IHudView) ← 독립
  Pillar 5 ──→ Pillar 18 (Test 정비, Mock 가능성 필요)
  모든 Pillar ──→ Pillar 19 (md 동기화)
```

---

## 5. 5 Sprint 로드맵 (12주)

### Sprint 1 — 기반 (3주)

| 주차 | 작업 |
|---|---|
| 1 | Pillar 1 (폴더 정비) + Pillar 3 (Archive 폴더 신설 + 파일 이동) |
| 2 | Pillar 2 (12 asmdef + 의존 그래프 + Build Settings) |
| 3 | Pillar 4 (OceanLifetimeScope + OceanScene GameObject) |

마일스톤:
- Editor 컴파일 에러 0
- IL2CPP 빌드 결과물에 `FS1.Archive.dll` 미포함
- 한 파일 수정 시 재컴파일 시간 측정 (전후 비교)
- OceanScene Play 시 VContainer 에러 0

### Sprint 2 — Network + Core (3주)

| 주차 | 작업 |
|---|---|
| 4 | Pillar 5 (Network 4-way 분할) — interface + 4 client + UniTask 시그니처 |
| 5 | Pillar 5 마무리 + Pillar 6 (Store IDisposable + Unsubscribe) |
| 6 | Pillar 7 (IGameSceneService + LoginLifetimeScope) + Pillar 8 (UniTask 전면 + async try/catch) |

마일스톤:
- `ClientNetwork` 타입 사라짐. 4 client + Bootstrap
- `grep "ClientNetwork"` → 0건
- `grep "SceneManager.LoadScene"` → BootstrapController + GameSceneService 외 0건
- `grep "[^Uni]Task<\|[^Uni]Task "` → 외부 라이브러리 wrap 외 0건
- Login → Homestead 정상
- View destroy 중 `OperationCanceledException` silent 처리
- Subscribe ↔ Unsubscribe 카운트 일치
- Profiler: Task await GC.Alloc 0

### Sprint 3 — 결합도 (2주)

| 주차 | 작업 |
|---|---|
| 7 | Pillar 11 (FacilityClickHandler static → State) + Pillar 9 시작 (ConsoleCommand) |
| 8 | Pillar 9 마무리 + Pillar 10 (View 분할) + Pillar 12 (State 슬림화) |

마일스톤:
- `grep "FacilityClickHandler\."` → 메서드 호출만, 필드 0건
- `grep "FindAnyObjectByType"` → Editor 외 0건
- `MainView.cs` < 300 라인 / `ProductionPopupView.cs` < 350 라인
- `FacilityEditState` 슬림 (5파일 → 2파일)
- `BuildCatalogState` 슬림 (5파일 → 1파일)

### Sprint 4 — 자원 + 성능 (3주)

| 주차 | 작업 |
|---|---|
| 9 | Pillar 13 Phase A (Cms + NetworkConfig → Addressables) + Pillar 14 (Pathfinder) |
| 10 | Pillar 13 Phase B (Ocean → Addressables) + Pillar 15 (Camera 통합) |
| 11 | Pillar 13 Phase C (UI 동적 + 캐싱) + Pillar 16 (codegen 확장) |

마일스톤:
- `grep "Resources\.Load"` → Editor/Diagnostics 외 0건
- Profiler: 포트 클릭 시 GC.Alloc < 100KB
- `MainView` storage 리빌드 시 디스크 IO 0
- 부팅 시 Addressables Preload 완료 후 게임 시작
- codegen Req-method 자동 생성 → 손코드 0

### Sprint 5 — 정리 (1주)

| 주차 | 작업 |
|---|---|
| 12 | Pillar 17 (HudManager polish) + Pillar 18 (Test 정비) + Pillar 19 (md 동기화) |

마일스톤:
- Unity Test Runner: EditMode + PlayMode 표시 + 기본 단위 테스트 통과
- §8 의 모든 .md 파일 새 규약 반영
- `.claude/rules/CLIENT_RULE.md` 가 §6 새 규약으로 갱신

---

## 6. 새 규약

본 정비 완료 시점에 `.claude/rules/CLIENT_RULE.md` 본문을 본 §6 으로 대체.

### 6.1 데이터 흐름

```
Network packet
  → IXxxClient (ILobbyClient / IExecClient / IPartyClient / IPartyFriendClient)
  → NetworkEventBus.Publish<T>
  → IXxxStore.OnXxx (생성자에서 Subscribe, Dispose 에서 Unsubscribe)
  → ViewModel (IReadOnlyReactiveProperty<T> 노출)
  → View (Start 에서 += , OnDestroy 에서 -=)
```

역방향 일체 금지. View → Store 직접 참조 금지. ViewModel → Network 직접 호출 금지 (Application Service 경유).

### 6.2 폴더 / asmdef

- 신규 코드는 §1.1 트리 위치에 작성
- `using` 은 §1.3 의존 그래프 위반 금지 (asmdef references 누락 시 컴파일 에러로 자동 차단)
- 신규 `*TopDown.cs` 작성 금지 (Archive 는 Editor only, 신규 코드 추가 금지)
- 신규 `ClientNetwork` 타입 등장 금지 (4 client interface 만 사용)

### 6.3 의무 패턴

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
7. **Asset 로딩**: `IAssetLoader` 만 사용. `Resources.Load` 직호 금지 (Editor/Diagnostics 외).
8. **CMS 데이터**: `ICmsProvider` + `CmsEx` 만 사용. `CmsManager` 직접 호출 금지. raw `GetAllXxxRows()` 금지.

### 6.4 Reference 구현체

§2 의 Ocean / Player 카탈로그. 새 시스템은 본받아 짤 것.

### 6.5 외부 라이브러리

- Addressables (asset 로딩 전용)
- UniTask (async 전용)
- VContainer (DI)
- Newtonsoft.Json (network serialization)
- Unity Localization (정적 UI 텍스트)
- `ReactiveProperty<T>` (in-house, Core/Base/)

R3, UniRx 미사용. 도입 시 별도 의사결정.

### 6.6 Codegen

- 단일 소스: `go/codegen/protopro/desc/*.yml` + `go/codegen/schema/cms_type.yml`
- Unity 산출물: `FS1/Assets/Scripts/{Network,Cms}/*_gen.cs`, `Editor/Cms/CmsScriptableObjectImporter.cs`, `Network/Clients/*Client.cs`
- 자동 생성 파일 첫 줄에 `// AUTO-GENERATED FILE - DO NOT EDIT MANUALLY`
- 수동 편집 금지

### 6.7 초기화 시퀀스 (요약)

```
BootstrapScene
  ProjectLifetimeScope.Awake → Configure → RegisterBuildCallback (eager Resolve 4 Store + ToastMsg)
  BootstrapController.Start (async UniTaskVoid + try/catch)
    → await Cms.InitializeAsync(assetLoader, token)
    → await InitializeNetworkAsync(token)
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

### 6.8 DontDestroyOnLoad 객체 7종

1. `ProjectLifetimeScope` GameObject
2. `ToastMsg` prefab (eager)
3. `TopBarView` prefab (lazy, 첫 게임플레이 씬 진입 시)
4. `PopupManager` prefab (lazy)
5. `HudManager` prefab (lazy)
6. `MainView` prefab (lazy)
7. `ClientNetworkBootstrap` GameObject (Ping driver)

---

## 7. 검증 체크리스트

### 7.1 정적 (grep)

```bash
# Pillar 7
grep -rn "SceneManager\.LoadScene" FS1/Assets/Scripts --include="*.cs"
  # BootstrapController.cs + GameSceneService.cs 만

# Pillar 5
grep -rn "ClientNetwork\." FS1/Assets/Scripts --include="*.cs"
  # 0건

# Pillar 9
grep -rn "FindAnyObjectByType\|FindObjectOfType\|GameObject\.Find" FS1/Assets/Scripts --include="*.cs"
  # Editor/Diagnostics 외 0건

# Pillar 11
grep -rn "FacilityClickHandler\." FS1/Assets/Scripts --include="*.cs"
  # IsPointerOverUIToolkit 메서드만, 필드 0건

# Pillar 13
grep -rn "Resources\.Load" FS1/Assets/Scripts --include="*.cs"
  # Editor/Diagnostics 외 0건

# Pillar 6
grep -c "eventBus\.Subscribe<" FS1/Assets/Scripts/Models -r
grep -c "eventBus\.Unsubscribe<" FS1/Assets/Scripts/Models -r
  # 두 카운트 일치

# Pillar 3
grep -rn "TopDown" FS1/Assets/Scripts --include="*.cs" | grep -v "Game/World/Archive\|Editor/"
  # 0건

# Pillar 8
grep -rn "[^Uni]Task<\|[^Uni]Task " FS1/Assets/Scripts --include="*.cs"
  # 외부 라이브러리 wrap 외 0건
grep -rn "async void " FS1/Assets/Scripts --include="*.cs"
  # 0건 (모두 async UniTaskVoid)
```

### 7.2 동적 (Play Mode)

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

### 7.3 측정

- 빌드 사이즈: Sprint 1 후 vs 정비 전 (Archive 제거 효과)
- 컴파일 시간: 한 파일 수정 시 재컴파일 시간 (asmdef 효과)
- GC.Alloc: 포트 클릭 시 (Pathfinder), MainView storage 리빌드 시 (캐싱), async await 시 (UniTask)
- 부팅 시간: Cms Addressables Preload 후

---

## 8. .md 문서 업데이트 인벤토리

본 정비 완료 시점에 다음 .md 파일들을 동기화.

**공통 규칙**:
- `.kr.md` 파일은 일체 건드리지 않음 (사용자 관리)
- `.omc/` 하위 (drafts/, plans/, specs/) 는 historical artifact 로 갱신 안 함
- `Library/PackageCache/**/*.md`, `node_modules/**`, `.git/**` 갱신 안 함

### 8.1 Full rewrite (1개)

| 파일 | 갱신 내용 |
|---|---|
| `.claude/rules/CLIENT_RULE.md` | 본문을 §6 새 규약으로 교체. §1.1 폴더 트리, §1.3 asmdef 그래프, §2 Reference 패턴, §6.7 초기화 시퀀스를 메인 룰로 통합. 기존 §15 Coding Rules 7~11항은 §6.3 의무 패턴으로 대체. |

### 8.2 Heavy update (4개)

| 파일 | 갱신 내용 |
|---|---|
| `.claude/DI_GUIDE.md` | §1 현재 구조: `OceanLifetimeScope` + `LoginLifetimeScope` 추가, `IslandLifetimeScope` 가 Archive 로 이동 명시. §2 Scope 소유권: `ClientNetworkBootstrap` 추가, 4 thin client 등록. §3 체크리스트: 새 씬 LifetimeScope 추가 절차. §4.5 LoginViewModel legacy 절: 해소된 상태로 변경 또는 제거. §5 LoginScene 마이그레이션 TODO: 완료 상태로 갱신. §9 Reference Files: `Network/Clients/`, `Core/Navigation/GameSceneService.cs`, `Core/Assets/`, `Core/DI/{Ocean,Login}LifetimeScope.cs` 추가. |
| `.claude/memory/project_client_network.md` | 4 thin client 패턴으로 재작성: `ILobbyClient`/`IExecClient`/`IPartyClient`/`IPartyFriendClient` interface + `NetworkEventBus.Subscribe<T>` + `IDisposable` 의무 + UniTask 시그니처 + CancellationToken. Co_gen.cs 의 `FS1.Network.Error` namespace/class 충돌 노트는 유지. |
| `FS1/Assets/Scripts/Network/NETWORK_API_GUIDE.md` | Step 1 → `Network/Clients/LobbyClient.cs` (또는 해당 서버 클라이언트) 에 Req 메서드 추가. UniTask 시그니처 + CancellationToken 포함. Step 2 → NetworkConfig.Routes (변경 없음). Step 3 → Store ctor `eventBus.Subscribe<T>` + Dispose `Unsubscribe<T>`. 추가: Pillar 16 후 yaml 수정 + codegen 만으로 자동 생성됨을 명시. |
| `.claude/memory/client.md` | `Async: UniTask` 줄 유지 (정비 후 정확). `IslandScene` archive 명시 (Game/World/Archive/). `ClientNetwork` → 4 thin client 패턴 참조. Folder Structure 표에 `Game/World/Homestead/Grid/Archive` 분할 명시. |

### 8.3 Medium update (4개)

| 파일 | 갱신 내용 |
|---|---|
| `.claude/CLAUDE.md` | Folder Structure 표 그대로 (최상위만). Knowledge Graphs 섹션은 graphify 재실행 시점 갱신. References 에 본 STRUCTURE_REVIEW 추가. |
| `.claude/TROUBLESHOOTING_CLIENT.md` | `ClientNetwork.Instance` 언급 → `ILobbyClient` 변경. Login → Homestead 전환 절차에 `IGameSceneService.LoadHomestead` 패턴 반영. `DevLoginForCliTest` 가 LoginLifetimeScope DI 정리 후에도 여전히 권장되는지 검토. |
| `.claude/EDITOR_TESTING.md` | unity-cli 호출 시 namespace 갱신 (Pillar 1 후 namespace 변경 반영). Login 후 `IGameSceneService.LoadHomestead()` 호출되는 새 패턴 반영. Test Runner EditMode/PlayMode 구분 명시. |
| `.claude/memory/MEMORY.md` | References 에 본 STRUCTURE_REVIEW 추가. `client.md` 가 본 STRUCTURE_REVIEW 를 권위 있는 출처로 가리키도록 갱신. |

### 8.4 Light update (5개)

| 파일 | 갱신 내용 |
|---|---|
| `.claude/rules/CSHARP_CONVENTION.md` | Namespaces 섹션에 asmdef 권장 한 줄 추가. 본문 대부분 유지. |
| `.claude/memory/codegen.md` | Pillar 16 후 Req-method 자동 생성 + CSV header-based + FK strict mode 추가 명시. Template 표에 `client_unity_cs.tmpl` 추가. |
| `.claude/memory/ocean_system.md` | Pillar 13 후 `Resources/OceanMap/*` 경로 → Addressables address 로 갱신. Pillar 14 (Pathfinder GC) 변경 반영. Pillar 15 (ICameraController) 반영. |
| `.claude/memory/tile_grid_system.md` | `Game/World/` 3분할 (Homestead/Grid/Archive) 반영. `GridCoordinateService` 가 `Grid/` 폴더 위치로 갱신. |
| `.claude/memory/facility_anchor_convention.md` | `Game/World/Homestead/` 폴더 경로 갱신. |

### 8.5 Light verify (5개)

다음 파일들은 정비 시점에 grep + 빠른 read 로 stale 여부 확인:

| 파일 | 확인 항목 |
|---|---|
| `.claude/memory/art.md` | `Resources.Load` 언급 → Addressables 갱신 필요 여부 |
| `.claude/memory/QA.md` | 기존 QA 항목에 옛 패턴 (ClientNetwork.Instance 등) 가정한 것 있는지 |
| `.claude/memory/TODO.md` | 본 STRUCTURE_REVIEW 의 항목들로 갱신 |
| `.claude/skills/unity-cli/SKILL.md` | unity-cli 사용 시 namespace/경로 가정 검토 |
| `FS1/Assets/Localization/WORKFLOW.md` | Editor 메뉴 이름 변경 시 갱신 (현재 변경 계획 없음) |

### 8.6 No change

| 파일 / 그룹 | 비고 |
|---|---|
| `.claude/rules/GO_RULE.md` | Server 룰 |
| `.claude/hookify.*.md` (7개) | Hookify 설정 |
| `.claude/commands/*.md` (2개) | Slash command 정의 |
| `.claude/skills/omc-reference/SKILL.md` | OMC 메타 |
| `.claude/memory/go.md`, `go_legacy_reference.md`, `go_legacy_restoration.md` | Server |
| `.claude/memory/ai_image_processing.md`, `game_concept.md` | 아트/기획 |
| `fs1_design_docs/**/*.md` | 게임 디자인 |

### 8.7 Archive (do not regenerate)

| 그룹 | 위치 |
|---|---|
| OMC Drafts | `.omc/drafts/*.md` (3개) |
| OMC Plans | `.omc/plans/*.md` (8개) |
| OMC Specs | `.omc/specs/*.md` (22개) |
| Backup READMEs | `backup/*/README.md` (3개) |
| Reference | `reference/old_uwo/**/*.md` |
| Unity package | `FS1/Library/PackageCache/**/*.md` |

### 8.8 .kr.md (절대 건드리지 않음)

```
.claude/CLAUDE.kr.md
.claude/EDITOR_TESTING.kr.md
.claude/TROUBLESHOOTING_CLIENT.kr.md
.claude/memory/QA.kr.md
.claude/memory/project_client_network.kr.md
FS1/Assets/Scripts/Network/NETWORK_API_GUIDE.kr.md
```

### 8.9 Pillar 19 작업 순서

Sprint 5 (Pillar 19) 시점:

1. Full rewrite (1개): CLIENT_RULE.md → §6 새 규약으로 교체
2. Heavy update (4개): DI_GUIDE, project_client_network, NETWORK_API_GUIDE, client.md
3. Medium update (4개): CLAUDE.md, TROUBLESHOOTING_CLIENT, EDITOR_TESTING, MEMORY.md
4. Light update (5개): CSHARP_CONVENTION, codegen.md, ocean_system.md, tile_grid_system.md, facility_anchor_convention.md
5. Light verify (5개): grep + 빠른 read 로 부분 갱신
6. 본 STRUCTURE_REVIEW: 상단 header 에 `상태: 완료` 표시

---

## 부록. 빠른 참조 (새 기능 추가 시 절차)

### A. 새 endpoint 추가

1. `go/codegen/protopro/desc/c2l.yml` (또는 해당 server yaml) 에 endpoint 추가
2. `cd go/codegen && ./codegen.exe`
3. Pillar 16 전: `Network/Clients/LobbyClient.cs` 에 손수 추가
   ```csharp
   public async UniTask<NetworkResponse<L2C.Foo>> ReqFoo(int param, CancellationToken ct = default)
   ```
4. Pillar 16 후: codegen 이 자동 생성
5. `NetworkConfig.Routes` 에 URL 상수 추가
6. Store 가 구독 필요 시: ctor `eventBus.Subscribe<T>` + `Dispose` 의 `Unsubscribe<T>`

### B. 새 CMS enum 추가

1. `go/codegen/schema/cms_type.yml` 수정
2. `cd go/codegen && ./codegen.exe`
3. 사용자에게 Excel/CSV 업데이트 요청 (Claude 가 직접 편집 금지)
4. 사용자가 `cmstool.exe` 실행 → CmsRawData/ 갱신
5. Unity Editor: `CMS > Import All CSV to ScriptableObjects`
6. Unity Editor: `Localization > 1. Gather KO from CMS & Export CSV`
7. 비즈니스 코드에서 non-PK lookup 필요 시: `Cms/CmsEx.cs` 에 derived dictionary 추가
8. `unity-cli refresh_unity --compile request && unity-cli console --type error`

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
