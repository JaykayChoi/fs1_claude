# Graph Report - FS1/Assets/Scripts  (2026-05-03)

## Corpus Check
- 176 files ¡¤ ~84,551 words
- Verdict: corpus is large enough that graph structure adds value.

## Summary
- 2537 nodes ¡¤ 4160 edges ¡¤ 63 communities detected
- Extraction: 79% EXTRACTED ¡¤ 21% INFERRED ¡¤ 0% AMBIGUOUS ¡¤ INFERRED: 877 edges (avg confidence: 0.8)
- Token cost: 0 input ¡¤ 0 output

## Community Hubs (Navigation)
- [[_COMMUNITY_Apple Auth Packets|Apple Auth Packets]]
- [[_COMMUNITY_L2C Protocol Generation|L2C Protocol Generation]]
- [[_COMMUNITY_Account & Session Management|Account & Session Management]]
- [[_COMMUNITY_Account Type Enums|Account Type Enums]]
- [[_COMMUNITY_Camera Controls|Camera Controls]]
- [[_COMMUNITY_Facility Edit & HUD|Facility Edit & HUD]]
- [[_COMMUNITY_Debug Console Commands|Debug Console Commands]]
- [[_COMMUNITY_Debug History & Logging|Debug History & Logging]]
- [[_COMMUNITY_Camera Zoom Bounds|Camera Zoom Bounds]]
- [[_COMMUNITY_CMS Item & Crew Tables|CMS Item & Crew Tables]]
- [[_COMMUNITY_CMS Localization Export|CMS Localization Export]]
- [[_COMMUNITY_Feature Map Generator|Feature Map Generator]]
- [[_COMMUNITY_Facility Click Interaction|Facility Click Interaction]]
- [[_COMMUNITY_Island Tilemap (TopDown Legacy)|Island Tilemap (TopDown Legacy)]]
- [[_COMMUNITY_Feature Map Generator (QV)|Feature Map Generator (QV)]]
- [[_COMMUNITY_Game Data Models|Game Data Models]]
- [[_COMMUNITY_Build Catalog & Placement|Build Catalog & Placement]]
- [[_COMMUNITY_Client Network Layer|Client Network Layer]]
- [[_COMMUNITY_Login Cache|Login Cache]]
- [[_COMMUNITY_Combat Constants|Combat Constants]]
- [[_COMMUNITY_DI Lifetime Scopes|DI Lifetime Scopes]]
- [[_COMMUNITY_Ocean Ship Movement|Ocean Ship Movement]]
- [[_COMMUNITY_Island Object Spawning|Island Object Spawning]]
- [[_COMMUNITY_CMS Crew & Facility Rows|CMS Crew & Facility Rows]]
- [[_COMMUNITY_CMS Provider Interface|CMS Provider Interface]]
- [[_COMMUNITY_Auto Character Movement|Auto Character Movement]]
- [[_COMMUNITY_HTTP Network & Popup Base|HTTP Network & Popup Base]]
- [[_COMMUNITY_Terrain Rule Tiles (QV)|Terrain Rule Tiles (QV)]]
- [[_COMMUNITY_C2P Protocol|C2P Protocol]]
- [[_COMMUNITY_P2C Protocol|P2C Protocol]]
- [[_COMMUNITY_Facility Edit Tile Overlay|Facility Edit Tile Overlay]]
- [[_COMMUNITY_Reactive MVVM Base|Reactive MVVM Base]]
- [[_COMMUNITY_Terrain Transition|Terrain Transition]]
- [[_COMMUNITY_C2PF Protocol|C2PF Protocol]]
- [[_COMMUNITY_PF2C Protocol|PF2C Protocol]]
- [[_COMMUNITY_Grid Coordinate Service|Grid Coordinate Service]]
- [[_COMMUNITY_C2E Protocol|C2E Protocol]]
- [[_COMMUNITY_E2C Protocol|E2C Protocol]]
- [[_COMMUNITY_Network Error Handling|Network Error Handling]]
- [[_COMMUNITY_Facility Edit State|Facility Edit State]]
- [[_COMMUNITY_CMS Type Utilities|CMS Type Utilities]]
- [[_COMMUNITY_World Renderer Interface|World Renderer Interface]]
- [[_COMMUNITY_Feature Map Data|Feature Map Data]]
- [[_COMMUNITY_Build Catalog State|Build Catalog State]]
- [[_COMMUNITY_Feature Map Data (QV)|Feature Map Data (QV)]]
- [[_COMMUNITY_Popup View Interface|Popup View Interface]]
- [[_COMMUNITY_Ship Speed Interface|Ship Speed Interface]]
- [[_COMMUNITY_Item Store Interface|Item Store Interface]]
- [[_COMMUNITY_Owned Area Interface|Owned Area Interface]]
- [[_COMMUNITY_Ocean Config Interface|Ocean Config Interface]]
- [[_COMMUNITY_Account Store Interface|Account Store Interface]]
- [[_COMMUNITY_Crew Store Interface|Crew Store Interface]]
- [[_COMMUNITY_Facility Store Interface|Facility Store Interface]]
- [[_COMMUNITY_Build Catalog State Interface|Build Catalog State Interface]]
- [[_COMMUNITY_Input Block State Interface|Input Block State Interface]]
- [[_COMMUNITY_Facility Edit State Interface|Facility Edit State Interface]]
- [[_COMMUNITY_Ocean Enumerations|Ocean Enumerations]]
- [[_COMMUNITY_Port Data|Port Data]]
- [[_COMMUNITY_Tile Type Enums|Tile Type Enums]]
- [[_COMMUNITY_Zone Type Enums|Zone Type Enums]]
- [[_COMMUNITY_Tile Type (QV)|Tile Type (QV)]]
- [[_COMMUNITY_Zone Type (QV)|Zone Type (QV)]]
- [[_COMMUNITY_CMS Example Tests|CMS Example Tests]]

## God Nodes (most connected - your core abstractions)
1. `IC2lPacket` - 146 edges
2. `IL2cPacket` - 132 edges
3. `ToString()` - 54 edges
4. `CmsManager` - 37 edges
5. `MainView` - 37 edges
6. `ConsoleCommand` - 36 edges
7. `ICmsProvider` - 26 edges
8. `CmsProvider` - 26 edges
9. `CmsScriptableObjectImporter` - 25 edges
10. `FacilityEditController` - 19 edges

## Surprising Connections (you probably didn't know these)
- `CmsItemTable` --inherits--> `ScriptableObject`  [EXTRACTED]
  FS1\Assets\Scripts\Cms\CmsItemTable.cs ¡æ   _Bridges community 9 ¡æ community 2_
- `IslandConfig` --inherits--> `ScriptableObject`  [EXTRACTED]
  FS1\Assets\Scripts\Game\World\IslandConfig.cs ¡æ   _Bridges community 9 ¡æ community 11_
- `IslandConfigTopDown` --inherits--> `ScriptableObject`  [EXTRACTED]
  FS1\Assets\Scripts\Game\World\IslandConfigTopDown.cs ¡æ   _Bridges community 9 ¡æ community 14_
- `TileCatalog` --inherits--> `ScriptableObject`  [EXTRACTED]
  FS1\Assets\Scripts\Game\World\TileCatalog.cs ¡æ   _Bridges community 9 ¡æ community 13_
- `CmsProvider` --inherits--> `ICmsProvider`  [EXTRACTED]
  FS1\Assets\Scripts\Cms\CmsProvider.cs ¡æ FS1\Assets\Scripts\Cms\CmsProvider.cs  _Bridges community 24 ¡æ community 2_

## Communities

### Community 0 - "Apple Auth Packets"
Cohesion: 0.01
Nodes (148): AppleLink, AppleLogin, AppleLoginAuto, AppleRelink, AuthChangeServer, AuthGetUsers, C2lProtocol, ChangeNickname (+140 more)

### Community 1 - "L2C Protocol Generation"
Cohesion: 0.01
Nodes (134): AppleLink, AppleRelink, AuthChangeServer, AuthGetUsers, ChangeNickname, ChangeProfile, CheatCompletePassQuest, CheatCompleteQuest (+126 more)

### Community 2 - "Account & Session Management"
Cohesion: 0.02
Nodes (51): AccountStore, FS1.Models, BatchModeTest, BootstrapController, FS1.Core, CmsManager, CmsBatchModeTestRunner, FS1.Editor.Cms (+43 more)

### Community 3 - "Account Type Enums"
Cohesion: 0.01
Nodes (40): EAccountTypeExtensions, EChatCategoryTypeExtensions, EClientCacheJsonExtensions, EClientLanguageExtensions, EClientPlatformExtensions, EConstructCategoryExtensions, EContentTicketTypeExtensions, ECrewAssignTypeExtensions (+32 more)

### Community 4 - "Camera Controls"
Cohesion: 0.02
Nodes (35): CameraFollow, FS1.Game.Camera, CameraTransparencySortSetup, FS1.Game.Camera, CmsTest, ConsoleCommandGridOverlay, GameDebug, FS1.Game.Island (+27 more)

### Community 5 - "Facility Edit & HUD"
Cohesion: 0.03
Nodes (19): FacilityEditService, FS1.Models.Application, FS1.Core.Navigation, HudManager, HudViewBase, FS1.Models.Application, IBuildCatalogService, IFacilityEditService (+11 more)

### Community 6 - "Debug Console Commands"
Cohesion: 0.05
Nodes (16): ConsoleCommand, GameDebug, PassabilityFileData, ConsoleCommandGridOverlayQV, GameDebug, ConsoleCommandGridOverlayTopDown, GameDebug, CopyTextureRenderer (+8 more)

### Community 7 - "Debug History & Logging"
Cohesion: 0.04
Nodes (21): ConsoleCommandHistory, GameDebug, HistoryData, FS1.Models.Application, GameplayInputBlockState, IGameplayInputBlockState, FS1.Game.Ocean, OceanCollision (+13 more)

### Community 8 - "Camera Zoom Bounds"
Cohesion: 0.04
Nodes (23): CameraZoomBoundsBinder, FS1.Game.World, FS1.Network.Core, IdJsonConverter, FS1.Game.World, IslandGenerator, FS1.Game.World, IslandSectionRenderer (+15 more)

### Community 9 - "CMS Item & Crew Tables"
Cohesion: 0.04
Nodes (35): CmsItemBoxRow, AddRow(), CmsCrewTable, FS1.Cms, AddRow(), CmsDefaultFacilityTable, FS1.Cms, AddRow() (+27 more)

### Community 10 - "CMS Localization Export"
Cohesion: 0.06
Nodes (14): CmsLocalizationGather, FS1.Editor.Cms, CmsScriptableObjectImporter, FS1.Editor.Cms, CmsScriptableObjectImporterTest, CmsScriptableObjectImporterTestHelper, FS1.Editor.Cms, IOwnedAreaService (+6 more)

### Community 11 - "Feature Map Generator"
Cohesion: 0.05
Nodes (12): FeatureMapGenerator, FS1.Game.World, FS1.Game.World, IslandConfig, FS1.Game.World, IslandData, FS1.Game.World, IslandExpansionManager (+4 more)

### Community 12 - "Facility Click Interaction"
Cohesion: 0.04
Nodes (13): FacilityClickHandler, FS1.Game.World, FacilityEditCircularUI, FS1.Views.World, FacilityEditController, FS1.Game.World, FacilitySpawnerTopDown, FS1.Game.World (+5 more)

### Community 13 - "Island Tilemap (TopDown Legacy)"
Cohesion: 0.05
Nodes (16): FS1.Game.World, IslandGeneratorTopDown, FS1.Game.World, IslandSectionRendererTopDown, FS1.Game.World, IslandTilemapBuilderTopDown, PassabilityData, FS1.Game.World (+8 more)

### Community 14 - "Feature Map Generator (QV)"
Cohesion: 0.06
Nodes (12): FeatureMapGeneratorTopDown, FS1.Game.World, FS1.Game.World, IslandConfigTopDown, FS1.Game.World, IslandDataTopDown, FS1.Game.World, IslandExpansionManagerTopDown (+4 more)

### Community 15 - "Game Data Models"
Cohesion: 0.03
Nodes (59): AccountSummary, AssumeGuildMasterMsg, ChatChannel, ChatMsg, ClientCacheJson, CombatPreset, ComebackConfig, ComebackServer (+51 more)

### Community 16 - "Build Catalog & Placement"
Cohesion: 0.05
Nodes (20): BuildCatalogService, FS1.Models.Application, BuildPlacementService, FS1.Models.Application, IBuildPlacementService, BuildPlacementState, FS1.Models.Application, IBuildPlacementState (+12 more)

### Community 17 - "Client Network Layer"
Cohesion: 0.06
Nodes (12): ClientNetwork, FS1.Network, DevLoginTest, FS1.Test, FS1.Test, ItemStatusTest, FS1.ViewModels.Login, LoginViewModel (+4 more)

### Community 18 - "Login Cache"
Cohesion: 0.05
Nodes (17): CacheData, DevLoginCache, FS1.Views.Login, DevLoginForCliTest(), FS1.Views.Login, LoginView, PopupViewBase, FS1.Factories (+9 more)

### Community 19 - "Combat Constants"
Cohesion: 0.04
Nodes (46): AccuracyConstPve, AccuracyConstPvp, AttackAccuracyConst, AttackSpeedCoefficient, AttackSpeedDefault, AttackSpeedMax, BaseStatAccuracyRatio, BattlefieldTimeLimit (+38 more)

### Community 20 - "DI Lifetime Scopes"
Cohesion: 0.08
Nodes (11): FS1.Core.DI, HomesteadLifetimeScope, FS1.Core.DI, IslandLifetimeScope, FS1.Game.World, IslandObjectSpawnerTopDown, LifetimeScope, FS1.Game.World (+3 more)

### Community 21 - "Ocean Ship Movement"
Cohesion: 0.07
Nodes (13): FixedSpeedStrategy, FS1.Game.Ocean, IShipSpeedStrategy, FS1.Game.Ocean, OceanCoordConverter, FS1.Game.Ocean, ShipController, FS1.Game.Ocean (+5 more)

### Community 22 - "Island Object Spawning"
Cohesion: 0.14
Nodes (4): FS1.Game.World, IslandObjectSpawner, FS1.Game.World, IslandObjectSpawnerQV

### Community 23 - "CMS Crew & Facility Rows"
Cohesion: 0.07
Nodes (10): CmsCrewRow, CmsDefaultFacilityRow, CmsDefaultItemRow, CmsEnumTextRow, CmsFacilityRow, CmsGoodsRow, CmsItemRow, FS1.Cms (+2 more)

### Community 24 - "CMS Provider Interface"
Cohesion: 0.07
Nodes (2): FS1.Cms, ICmsProvider

### Community 25 - "Auto Character Movement"
Cohesion: 0.1
Nodes (7): AutoCharacterMover, FS1.Game.Player, ICharacterMover, FS1.Game.Player, ICharacterMover, FS1.Game.Player, PlayerController

### Community 26 - "HTTP Network & Popup Base"
Cohesion: 0.11
Nodes (6): FS1.Network.Core, HttpTransport, NetworkResponse, IPopupView, FS1.Core.Popup, PopupViewBase

### Community 27 - "Terrain Rule Tiles (QV)"
Cohesion: 0.12
Nodes (7): RuleTile, FS1.Game.World, TerrainRuleTile, FS1.Game.World, TerrainRuleTileFactoryTopDown, FS1.Game.World, TerrainRuleTileTopDown

### Community 28 - "C2P Protocol"
Cohesion: 0.14
Nodes (10): C2pProtocol, Channels, EC2pTypeExtensions, Fetch, FS1.Network.C2P, IC2pPacket, Join, Leave (+2 more)

### Community 29 - "P2C Protocol"
Cohesion: 0.14
Nodes (10): Channels, EP2cTypeExtensions, Fetch, FS1.Network.P2C, IP2cPacket, Join, Leave, Msg (+2 more)

### Community 30 - "Facility Edit Tile Overlay"
Cohesion: 0.16
Nodes (4): FacilityEditTileOverlay, FS1.Game.World, FS1.Game.World, TilemapBuilder

### Community 31 - "Reactive MVVM Base"
Cohesion: 0.17
Nodes (6): IDisposable, FS1.Core.Base, IReadOnlyReactiveProperty, ReactiveProperty, FS1.Core.Base, ViewModelBase

### Community 32 - "Terrain Transition"
Cohesion: 0.29
Nodes (2): FS1.Game.World, TerrainTransitionProcessor

### Community 33 - "C2PF Protocol"
Cohesion: 0.19
Nodes (7): C2pfProtocol, Delete, EC2pfTypeExtensions, FS1.Network.C2Pf, IC2pfPacket, Read, Write

### Community 34 - "PF2C Protocol"
Cohesion: 0.21
Nodes (7): Delete, EPf2cTypeExtensions, FS1.Network.Pf2C, IPf2cPacket, Pf2cProtocol, Read, Write

### Community 35 - "Grid Coordinate Service"
Cohesion: 0.22
Nodes (3): FS1.Game.World, GridCoordinateService, IGridCoordinateService

### Community 36 - "C2E Protocol"
Cohesion: 0.25
Nodes (5): C2eProtocol, EC2eTypeExtensions, FS1.Network.C2E, IC2ePacket, Status

### Community 37 - "E2C Protocol"
Cohesion: 0.25
Nodes (5): E2cProtocol, EE2cTypeExtensions, FS1.Network.E2C, IE2cPacket, Status

### Community 38 - "Network Error Handling"
Cohesion: 0.32
Nodes (4): ErrorInfo, ErrorInfoHandler, FS1.Network.Errors, Proto

### Community 39 - "Facility Edit State"
Cohesion: 0.29
Nodes (3): FacilityEditState, FS1.Models.Application, IFacilityEditState

### Community 40 - "CMS Type Utilities"
Cohesion: 0.4
Nodes (1): FS1.Cms

### Community 41 - "World Renderer Interface"
Cohesion: 0.4
Nodes (2): FS1.Game.Ocean.Rendering, IWorldRenderer

### Community 42 - "Feature Map Data"
Cohesion: 0.4
Nodes (4): FeatureMapData, FeatureRect, FeatureRegion, FS1.Game.World

### Community 43 - "Build Catalog State"
Cohesion: 0.4
Nodes (3): BuildCatalogState, FS1.Models.Application, IBuildCatalogState

### Community 44 - "Feature Map Data (QV)"
Cohesion: 0.4
Nodes (4): FeatureMapDataTopDown, FeatureRect, FeatureRegion, FS1.Game.World

### Community 45 - "Popup View Interface"
Cohesion: 0.5
Nodes (2): FS1.Core.Popup, IPopupView

### Community 46 - "Ship Speed Interface"
Cohesion: 0.5
Nodes (2): FS1.Game.Ocean, IShipSpeedStrategy

### Community 47 - "Item Store Interface"
Cohesion: 0.5
Nodes (2): FS1.Models, IItemStore

### Community 48 - "Owned Area Interface"
Cohesion: 0.5
Nodes (2): FS1.Game.World, IOwnedAreaService

### Community 49 - "Ocean Config Interface"
Cohesion: 0.67
Nodes (2): FS1.Game.Ocean, IOceanConfig

### Community 50 - "Account Store Interface"
Cohesion: 0.67
Nodes (2): FS1.Models, IAccountStore

### Community 51 - "Crew Store Interface"
Cohesion: 0.67
Nodes (2): FS1.Models, ICrewStore

### Community 52 - "Facility Store Interface"
Cohesion: 0.67
Nodes (2): FS1.Models, IFacilityStore

### Community 53 - "Build Catalog State Interface"
Cohesion: 0.67
Nodes (2): FS1.Models.Application, IReadOnlyBuildCatalogState

### Community 54 - "Input Block State Interface"
Cohesion: 0.67
Nodes (2): FS1.Models.Application, IReadOnlyGameplayInputBlockState

### Community 55 - "Facility Edit State Interface"
Cohesion: 0.67
Nodes (2): FS1.Models.Application, IReadOnlyFacilityEditState

### Community 56 - "Ocean Enumerations"
Cohesion: 1.0
Nodes (1): FS1.Game.Ocean

### Community 57 - "Port Data"
Cohesion: 1.0
Nodes (1): FS1.Game.Ocean.Data

### Community 58 - "Tile Type Enums"
Cohesion: 1.0
Nodes (1): FS1.Game.World

### Community 59 - "Zone Type Enums"
Cohesion: 1.0
Nodes (1): FS1.Game.World

### Community 60 - "Tile Type (QV)"
Cohesion: 1.0
Nodes (1): FS1.Game.World

### Community 61 - "Zone Type (QV)"
Cohesion: 1.0
Nodes (1): FS1.Game.World

### Community 62 - "CMS Example Tests"
Cohesion: 1.0
Nodes (0): 

## Knowledge Gaps
- **327 isolated node(s):** `FS1.Cms`, `FS1.Cms`, `FS1.Cms`, `FS1.Cms`, `FS1.Cms` (+322 more)
  These have ¡Â1 connection - possible missing edges or undocumented components.
- **Thin community `Ocean Enumerations`** (2 nodes): `OceanEnums.cs`, `FS1.Game.Ocean`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Port Data`** (2 nodes): `PortEntry.cs`, `FS1.Game.Ocean.Data`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Tile Type Enums`** (2 nodes): `TileType.cs`, `FS1.Game.World`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Zone Type Enums`** (2 nodes): `ZoneType.cs`, `FS1.Game.World`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Tile Type (QV)`** (2 nodes): `TileTypeTopDown.cs`, `FS1.Game.World`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Zone Type (QV)`** (2 nodes): `ZoneTypeTopDown.cs`, `FS1.Game.World`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `CMS Example Tests`** (1 nodes): `CmsExampleUsageTest.cs`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.

## Suggested Questions
_Questions this graph is uniquely positioned to answer:_

- **Why does `ToString()` connect `Account Type Enums` to `Terrain Transition`, `Account & Session Management`, `Facility Edit & HUD`, `Debug Console Commands`, `Debug History & Logging`, `Network Error Handling`, `Camera Zoom Bounds`, `CMS Localization Export`, `Facility Click Interaction`, `Feature Map Generator (QV)`, `Client Network Layer`, `Terrain Rule Tiles (QV)`?**
  _High betweenness centrality (0.129) - this node is a cross-community bridge._
- **Why does `ConsoleCommand` connect `Debug Console Commands` to `Account & Session Management`, `Camera Controls`?**
  _High betweenness centrality (0.043) - this node is a cross-community bridge._
- **Why does `ShipController` connect `Ocean Ship Movement` to `Camera Controls`?**
  _High betweenness centrality (0.032) - this node is a cross-community bridge._
- **Are the 53 inferred relationships involving `ToString()` (e.g. with `.ToName()` and `.ToName()`) actually correct?**
  _`ToString()` has 53 INFERRED edges - model-reasoned connections that need verification._
- **What connects `FS1.Cms`, `FS1.Cms`, `FS1.Cms` to the rest of the system?**
  _327 weakly-connected nodes found - possible documentation gaps or missing edges._
- **Should `Apple Auth Packets` be split into smaller, more focused modules?**
  _Cohesion score 0.01 - nodes in this community are weakly interconnected._
- **Should `L2C Protocol Generation` be split into smaller, more focused modules?**
  _Cohesion score 0.01 - nodes in this community are weakly interconnected._