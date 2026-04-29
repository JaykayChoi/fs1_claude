# Graph Report - FS1\Assets\Scripts  (2026-04-29)

## Corpus Check
- 155 files · ~92,123 words
- Verdict: corpus is large enough that graph structure adds value.

## Summary
- 2137 nodes · 3398 edges · 52 communities detected
- Extraction: 81% EXTRACTED · 19% INFERRED · 0% AMBIGUOUS · INFERRED: 638 edges (avg confidence: 0.8)
- Token cost: 0 input · 0 output

## Community Hubs (Navigation)
- [[_COMMUNITY_Community 0|Community 0]]
- [[_COMMUNITY_Community 1|Community 1]]
- [[_COMMUNITY_Community 2|Community 2]]
- [[_COMMUNITY_Community 3|Community 3]]
- [[_COMMUNITY_Community 4|Community 4]]
- [[_COMMUNITY_Community 5|Community 5]]
- [[_COMMUNITY_Community 6|Community 6]]
- [[_COMMUNITY_Community 7|Community 7]]
- [[_COMMUNITY_Community 8|Community 8]]
- [[_COMMUNITY_Community 9|Community 9]]
- [[_COMMUNITY_Community 10|Community 10]]
- [[_COMMUNITY_Community 11|Community 11]]
- [[_COMMUNITY_Community 12|Community 12]]
- [[_COMMUNITY_Community 13|Community 13]]
- [[_COMMUNITY_Community 14|Community 14]]
- [[_COMMUNITY_Community 15|Community 15]]
- [[_COMMUNITY_Community 16|Community 16]]
- [[_COMMUNITY_Community 17|Community 17]]
- [[_COMMUNITY_Community 18|Community 18]]
- [[_COMMUNITY_Community 19|Community 19]]
- [[_COMMUNITY_Community 20|Community 20]]
- [[_COMMUNITY_Community 21|Community 21]]
- [[_COMMUNITY_Community 22|Community 22]]
- [[_COMMUNITY_Community 23|Community 23]]
- [[_COMMUNITY_Community 24|Community 24]]
- [[_COMMUNITY_Community 25|Community 25]]
- [[_COMMUNITY_Community 26|Community 26]]
- [[_COMMUNITY_Community 27|Community 27]]
- [[_COMMUNITY_Community 28|Community 28]]
- [[_COMMUNITY_Community 29|Community 29]]
- [[_COMMUNITY_Community 30|Community 30]]
- [[_COMMUNITY_Community 31|Community 31]]
- [[_COMMUNITY_Community 32|Community 32]]
- [[_COMMUNITY_Community 33|Community 33]]
- [[_COMMUNITY_Community 34|Community 34]]
- [[_COMMUNITY_Community 35|Community 35]]
- [[_COMMUNITY_Community 36|Community 36]]
- [[_COMMUNITY_Community 37|Community 37]]
- [[_COMMUNITY_Community 38|Community 38]]
- [[_COMMUNITY_Community 39|Community 39]]
- [[_COMMUNITY_Community 40|Community 40]]
- [[_COMMUNITY_Community 41|Community 41]]
- [[_COMMUNITY_Community 42|Community 42]]
- [[_COMMUNITY_Community 43|Community 43]]
- [[_COMMUNITY_Community 44|Community 44]]
- [[_COMMUNITY_Community 45|Community 45]]
- [[_COMMUNITY_Community 46|Community 46]]
- [[_COMMUNITY_Community 47|Community 47]]
- [[_COMMUNITY_Community 48|Community 48]]
- [[_COMMUNITY_Community 49|Community 49]]
- [[_COMMUNITY_Community 50|Community 50]]
- [[_COMMUNITY_Community 51|Community 51]]

## God Nodes (most connected - your core abstractions)
1. `IC2lPacket` - 144 edges
2. `IL2cPacket` - 130 edges
3. `ToString()` - 52 edges
4. `CmsManager` - 37 edges
5. `MainView` - 37 edges
6. `ConsoleCommand` - 33 edges
7. `ICmsProvider` - 26 edges
8. `CmsProvider` - 26 edges
9. `CmsScriptableObjectImporter` - 25 edges
10. `PopupViewBase` - 18 edges

## Surprising Connections (you probably didn't know these)
- `CmsItemTable` --inherits--> `ScriptableObject`  [EXTRACTED]
  FS1\Assets\Scripts\Cms\CmsItemTable.cs →   _Bridges community 7 → community 2_
- `IslandConfig` --inherits--> `ScriptableObject`  [EXTRACTED]
  FS1\Assets\Scripts\Game\World\IslandConfig.cs →   _Bridges community 7 → community 10_
- `CmsProvider` --inherits--> `ICmsProvider`  [EXTRACTED]
  FS1\Assets\Scripts\Cms\CmsProvider.cs → FS1\Assets\Scripts\Cms\CmsProvider.cs  _Bridges community 18 → community 2_
- `BootstrapController` --inherits--> `MonoBehaviour`  [EXTRACTED]
  FS1\Assets\Scripts\Core\BootstrapController.cs →   _Bridges community 2 → community 4_
- `HudManager` --inherits--> `MonoBehaviour`  [EXTRACTED]
  FS1\Assets\Scripts\Core\Navigation\HudManager.cs →   _Bridges community 4 → community 5_

## Communities

### Community 0 - "Community 0"
Cohesion: 0.01
Nodes (146): AppleLink, AppleLogin, AppleLoginAuto, AppleRelink, AuthChangeServer, AuthGetUsers, C2lProtocol, ChangeNickname (+138 more)

### Community 1 - "Community 1"
Cohesion: 0.01
Nodes (132): AppleLink, AppleRelink, AuthChangeServer, AuthGetUsers, ChangeNickname, ChangeProfile, CheatCompletePassQuest, CheatCompleteQuest (+124 more)

### Community 2 - "Community 2"
Cohesion: 0.02
Nodes (47): AccountStore, FS1.Models, BatchModeTest, BootstrapController, FS1.Core, CmsManager, CmsBatchModeTestRunner, FS1.Editor.Cms (+39 more)

### Community 3 - "Community 3"
Cohesion: 0.01
Nodes (42): EAccountTypeExtensions, EChatCategoryTypeExtensions, EClientCacheJsonExtensions, EClientLanguageExtensions, EClientPlatformExtensions, EConstructCategoryExtensions, EContentTicketTypeExtensions, ECrewAssignTypeExtensions (+34 more)

### Community 4 - "Community 4"
Cohesion: 0.02
Nodes (40): AutoCharacterMover, FS1.Game.Player, CameraFollow, FS1.Game.Camera, CmsTest, ConsoleCommandGridOverlay, GameDebug, FacilityClickHandler (+32 more)

### Community 5 - "Community 5"
Cohesion: 0.04
Nodes (15): FS1.Core.Navigation, HudManager, HudViewBase, FS1.Models.Application, IBuildCatalogService, FS1.Core.Navigation, IHudView, FS1.Views.Main (+7 more)

### Community 6 - "Community 6"
Cohesion: 0.04
Nodes (22): ConsoleCommandHistory, GameDebug, HistoryData, FS1.Models.Application, GameplayInputBlockState, IGameplayInputBlockState, FS1.Game.Ocean, OceanCollision (+14 more)

### Community 7 - "Community 7"
Cohesion: 0.03
Nodes (40): CmsItemBoxRow, AddRow(), ClearRows(), CmsCrewTable, FS1.Cms, AddRow(), ClearRows(), CmsDefaultFacilityTable (+32 more)

### Community 8 - "Community 8"
Cohesion: 0.04
Nodes (23): FS1.Network.Core, IdJsonConverter, FS1.Game.World, IslandGenerator, FS1.Game.World, IslandSectionRenderer, FS1.Game.World, IslandSectionRendererQV (+15 more)

### Community 9 - "Community 9"
Cohesion: 0.07
Nodes (12): ConsoleCommand, GameDebug, PassabilityFileData, ConsoleCommandGridOverlayQV, GameDebug, CopyTextureRenderer, FS1.Game.Ocean.Rendering, IWorldRenderer (+4 more)

### Community 10 - "Community 10"
Cohesion: 0.05
Nodes (12): FeatureMapGenerator, FS1.Game.World, FS1.Game.World, IslandConfig, FS1.Game.World, IslandData, FS1.Game.World, IslandExpansionManager (+4 more)

### Community 11 - "Community 11"
Cohesion: 0.03
Nodes (59): AccountSummary, AssumeGuildMasterMsg, ChatChannel, ChatMsg, ClientCacheJson, CombatPreset, ComebackConfig, ComebackServer (+51 more)

### Community 12 - "Community 12"
Cohesion: 0.06
Nodes (12): ClientNetwork, FS1.Network, DevLoginTest, FS1.Test, FS1.Test, ItemStatusTest, FS1.ViewModels.Login, LoginViewModel (+4 more)

### Community 13 - "Community 13"
Cohesion: 0.05
Nodes (17): CacheData, DevLoginCache, FS1.Views.Login, DevLoginForCliTest(), FS1.Views.Login, LoginView, PopupViewBase, FS1.Factories (+9 more)

### Community 14 - "Community 14"
Cohesion: 0.05
Nodes (43): AccuracyConstPve, AccuracyConstPvp, AttackAccuracyConst, AttackSpeedCoefficient, AttackSpeedDefault, AttackSpeedMax, BaseStatAccuracyRatio, BattlefieldTimeLimit (+35 more)

### Community 15 - "Community 15"
Cohesion: 0.1
Nodes (4): CmsLocalizationGather, FS1.Editor.Cms, CmsScriptableObjectImporter, FS1.Editor.Cms

### Community 16 - "Community 16"
Cohesion: 0.08
Nodes (8): FS1.Network.Core, HttpTransport, NetworkResponse, IPopupView, FS1.Core.Popup, PopupManager, FS1.Core.Popup, PopupViewBase

### Community 17 - "Community 17"
Cohesion: 0.07
Nodes (10): CmsCrewRow, CmsDefaultFacilityRow, CmsDefaultItemRow, CmsEnumTextRow, CmsFacilityRow, CmsGoodsRow, CmsItemRow, FS1.Cms (+2 more)

### Community 18 - "Community 18"
Cohesion: 0.07
Nodes (2): FS1.Cms, ICmsProvider

### Community 19 - "Community 19"
Cohesion: 0.14
Nodes (10): C2pProtocol, Channels, EC2pTypeExtensions, Fetch, FS1.Network.C2P, IC2pPacket, Join, Leave (+2 more)

### Community 20 - "Community 20"
Cohesion: 0.14
Nodes (10): Channels, EP2cTypeExtensions, Fetch, FS1.Network.P2C, IP2cPacket, Join, Leave, Msg (+2 more)

### Community 21 - "Community 21"
Cohesion: 0.14
Nodes (4): FS1.Game.Player, ICharacterMover, FS1.Game.Player, PlayerController

### Community 22 - "Community 22"
Cohesion: 0.14
Nodes (9): BuildCatalogService, FS1.Models.Application, IBuildCatalogService, FS1.Models.Application, IBuildCatalogState, FS1.Models.Application, IGameplayInputBlockState, IReadOnlyBuildCatalogState (+1 more)

### Community 23 - "Community 23"
Cohesion: 0.28
Nodes (2): FS1.Game.World, IslandObjectSpawnerQV

### Community 24 - "Community 24"
Cohesion: 0.15
Nodes (7): FixedSpeedStrategy, FS1.Game.Ocean, IShipSpeedStrategy, FS1.Game.Ocean, WindCurrentData, FS1.Game.Ocean, WindCurrentSystem

### Community 25 - "Community 25"
Cohesion: 0.17
Nodes (6): IDisposable, FS1.Core.Base, IReadOnlyReactiveProperty, ReactiveProperty, FS1.Core.Base, ViewModelBase

### Community 26 - "Community 26"
Cohesion: 0.17
Nodes (5): FS1.Core.DI, IslandLifetimeScope, LifetimeScope, FS1.Core.DI, ProjectLifetimeScope

### Community 27 - "Community 27"
Cohesion: 0.29
Nodes (2): FS1.Game.World, TerrainTransitionProcessor

### Community 28 - "Community 28"
Cohesion: 0.19
Nodes (7): C2pfProtocol, Delete, EC2pfTypeExtensions, FS1.Network.C2Pf, IC2pfPacket, Read, Write

### Community 29 - "Community 29"
Cohesion: 0.21
Nodes (7): Delete, EPf2cTypeExtensions, FS1.Network.Pf2C, IPf2cPacket, Pf2cProtocol, Read, Write

### Community 30 - "Community 30"
Cohesion: 0.25
Nodes (5): C2eProtocol, EC2eTypeExtensions, FS1.Network.C2E, IC2ePacket, Status

### Community 31 - "Community 31"
Cohesion: 0.25
Nodes (5): E2cProtocol, EE2cTypeExtensions, FS1.Network.E2C, IE2cPacket, Status

### Community 32 - "Community 32"
Cohesion: 0.32
Nodes (4): ErrorInfo, ErrorInfoHandler, FS1.Network.Errors, Proto

### Community 33 - "Community 33"
Cohesion: 0.4
Nodes (1): FS1.Cms

### Community 34 - "Community 34"
Cohesion: 0.4
Nodes (2): FS1.Game.Ocean.Rendering, IWorldRenderer

### Community 35 - "Community 35"
Cohesion: 0.4
Nodes (4): FeatureMapData, FeatureRect, FeatureRegion, FS1.Game.World

### Community 36 - "Community 36"
Cohesion: 0.4
Nodes (3): BuildCatalogState, FS1.Models.Application, IBuildCatalogState

### Community 37 - "Community 37"
Cohesion: 0.5
Nodes (2): FS1.Core.Popup, IPopupView

### Community 38 - "Community 38"
Cohesion: 0.5
Nodes (2): FS1.Editor, PlayModeGridSwitcherQV

### Community 39 - "Community 39"
Cohesion: 0.5
Nodes (2): FS1.Game.Ocean, IShipSpeedStrategy

### Community 40 - "Community 40"
Cohesion: 0.5
Nodes (2): FS1.Models, IItemStore

### Community 41 - "Community 41"
Cohesion: 0.67
Nodes (2): FS1.Game.Ocean, IOceanConfig

### Community 42 - "Community 42"
Cohesion: 0.67
Nodes (2): FS1.Models, IAccountStore

### Community 43 - "Community 43"
Cohesion: 0.67
Nodes (2): FS1.Models, ICrewStore

### Community 44 - "Community 44"
Cohesion: 0.67
Nodes (2): FS1.Models, IFacilityStore

### Community 45 - "Community 45"
Cohesion: 0.67
Nodes (2): FS1.Models.Application, IReadOnlyBuildCatalogState

### Community 46 - "Community 46"
Cohesion: 0.67
Nodes (2): FS1.Models.Application, IReadOnlyGameplayInputBlockState

### Community 47 - "Community 47"
Cohesion: 1.0
Nodes (1): FS1.Game.Ocean

### Community 48 - "Community 48"
Cohesion: 1.0
Nodes (1): FS1.Game.Ocean.Data

### Community 49 - "Community 49"
Cohesion: 1.0
Nodes (1): FS1.Game.World

### Community 50 - "Community 50"
Cohesion: 1.0
Nodes (1): FS1.Game.World

### Community 51 - "Community 51"
Cohesion: 1.0
Nodes (0): 

## Knowledge Gaps
- **273 isolated node(s):** `FS1.Cms`, `FS1.Cms`, `FS1.Cms`, `FS1.Cms`, `FS1.Cms` (+268 more)
  These have ≤1 connection - possible missing edges or undocumented components.
- **Thin community `Community 47`** (2 nodes): `OceanEnums.cs`, `FS1.Game.Ocean`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Community 48`** (2 nodes): `PortEntry.cs`, `FS1.Game.Ocean.Data`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Community 49`** (2 nodes): `TileType.cs`, `FS1.Game.World`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Community 50`** (2 nodes): `ZoneType.cs`, `FS1.Game.World`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Community 51`** (1 nodes): `CmsExampleUsageTest.cs`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.

## Suggested Questions
_Questions this graph is uniquely positioned to answer:_

- **Why does `ToString()` connect `Community 3` to `Community 32`, `Community 2`, `Community 5`, `Community 6`, `Community 8`, `Community 9`, `Community 12`, `Community 15`, `Community 27`?**
  _High betweenness centrality (0.091) - this node is a cross-community bridge._
- **Why does `CmsProvider` connect `Community 2` to `Community 18`?**
  _High betweenness centrality (0.034) - this node is a cross-community bridge._
- **Why does `ICmsProvider` connect `Community 18` to `Community 2`?**
  _High betweenness centrality (0.031) - this node is a cross-community bridge._
- **Are the 51 inferred relationships involving `ToString()` (e.g. with `.ToName()` and `.ToName()`) actually correct?**
  _`ToString()` has 51 INFERRED edges - model-reasoned connections that need verification._
- **What connects `FS1.Cms`, `FS1.Cms`, `FS1.Cms` to the rest of the system?**
  _273 weakly-connected nodes found - possible documentation gaps or missing edges._
- **Should `Community 0` be split into smaller, more focused modules?**
  _Cohesion score 0.01 - nodes in this community are weakly interconnected._
- **Should `Community 1` be split into smaller, more focused modules?**
  _Cohesion score 0.01 - nodes in this community are weakly interconnected._