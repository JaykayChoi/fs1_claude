# Graph Report - FS1/Assets/Scripts  (2026-05-06)

## Corpus Check
- 178 files · ~86,874 words
- Verdict: corpus is large enough that graph structure adds value.

## Summary
- 2381 nodes · 3837 edges · 59 communities detected
- Extraction: 80% EXTRACTED · 20% INFERRED · 0% AMBIGUOUS · INFERRED: 765 edges (avg confidence: 0.8)
- Token cost: 0 input · 0 output

## Community Hubs (Navigation)
- [[_COMMUNITY_Apple Auth Packets|Apple Auth Packets]]
- [[_COMMUNITY_Lobby Protocol Messages|Lobby Protocol Messages]]
- [[_COMMUNITY_Account Type Enum|Account Type Enum]]
- [[_COMMUNITY_Account Store & Session|Account Store & Session]]
- [[_COMMUNITY_Camera System|Camera System]]
- [[_COMMUNITY_Facility Click & Edit|Facility Click & Edit]]
- [[_COMMUNITY_CMS Localization Export|CMS Localization Export]]
- [[_COMMUNITY_Facility Edit Service|Facility Edit Service]]
- [[_COMMUNITY_CMS Item & Crew Tables|CMS Item & Crew Tables]]
- [[_COMMUNITY_Console Debug Commands|Console Debug Commands]]
- [[_COMMUNITY_Console Command History|Console Command History]]
- [[_COMMUNITY_Top-Down Terrain Generation|Top-Down Terrain Generation]]
- [[_COMMUNITY_Network Data Models|Network Data Models]]
- [[_COMMUNITY_Client Network Layer|Client Network Layer]]
- [[_COMMUNITY_Build Catalog & Placement|Build Catalog & Placement]]
- [[_COMMUNITY_Dev Login Cache|Dev Login Cache]]
- [[_COMMUNITY_Game Constants|Game Constants]]
- [[_COMMUNITY_Ocean Movement & Coords|Ocean Movement & Coords]]
- [[_COMMUNITY_Facility Edit Tile Overlay|Facility Edit Tile Overlay]]
- [[_COMMUNITY_Camera Follow & Zoom|Camera Follow & Zoom]]
- [[_COMMUNITY_CMS Row Types|CMS Row Types]]
- [[_COMMUNITY_CMS Provider Interface|CMS Provider Interface]]
- [[_COMMUNITY_HTTP Transport & Popup Base|HTTP Transport & Popup Base]]
- [[_COMMUNITY_Character Movement|Character Movement]]
- [[_COMMUNITY_Copy Texture Renderer|Copy Texture Renderer]]
- [[_COMMUNITY_C2P Protocol|C2P Protocol]]
- [[_COMMUNITY_Terrain Rule Tiles|Terrain Rule Tiles]]
- [[_COMMUNITY_Passability Manager|Passability Manager]]
- [[_COMMUNITY_Reactive Property & ViewModel|Reactive Property & ViewModel]]
- [[_COMMUNITY_Prefab Protocol|Prefab Protocol]]
- [[_COMMUNITY_Terrain Transition Processor|Terrain Transition Processor]]
- [[_COMMUNITY_Pf2C Protocol|Pf2C Protocol]]
- [[_COMMUNITY_Grid Coordinate Service|Grid Coordinate Service]]
- [[_COMMUNITY_Console Grid Overlay|Console Grid Overlay]]
- [[_COMMUNITY_Ocean Camera|Ocean Camera]]
- [[_COMMUNITY_C2E Protocol|C2E Protocol]]
- [[_COMMUNITY_E2C Protocol|E2C Protocol]]
- [[_COMMUNITY_Error Handling|Error Handling]]
- [[_COMMUNITY_Facility Edit State|Facility Edit State]]
- [[_COMMUNITY_CMS Type|CMS Type]]
- [[_COMMUNITY_World Renderer Interface|World Renderer Interface]]
- [[_COMMUNITY_Build Catalog State|Build Catalog State]]
- [[_COMMUNITY_Feature Map Data|Feature Map Data]]
- [[_COMMUNITY_Popup Interface|Popup Interface]]
- [[_COMMUNITY_Ship Speed Strategy|Ship Speed Strategy]]
- [[_COMMUNITY_Item Store Interface|Item Store Interface]]
- [[_COMMUNITY_Owned Area Service Interface|Owned Area Service Interface]]
- [[_COMMUNITY_Ocean Config Interface|Ocean Config Interface]]
- [[_COMMUNITY_Account Store Interface|Account Store Interface]]
- [[_COMMUNITY_Crew Store Interface|Crew Store Interface]]
- [[_COMMUNITY_Facility Store Interface|Facility Store Interface]]
- [[_COMMUNITY_Build Catalog State Interface|Build Catalog State Interface]]
- [[_COMMUNITY_Input Block State Interface|Input Block State Interface]]
- [[_COMMUNITY_Facility Edit State Interface|Facility Edit State Interface]]
- [[_COMMUNITY_Ocean Enums|Ocean Enums]]
- [[_COMMUNITY_Port Entry Data|Port Entry Data]]
- [[_COMMUNITY_Tile Type Enum|Tile Type Enum]]
- [[_COMMUNITY_Zone Type Enum|Zone Type Enum]]
- [[_COMMUNITY_CMS Example Tests|CMS Example Tests]]

## God Nodes (most connected - your core abstractions)
1. `IC2lPacket` - 146 edges
2. `IL2cPacket` - 132 edges
3. `ToString()` - 52 edges
4. `CmsManager` - 37 edges
5. `ConsoleCommand` - 37 edges
6. `MainView` - 37 edges
7. `ICmsProvider` - 26 edges
8. `CmsProvider` - 26 edges
9. `CmsScriptableObjectImporter` - 25 edges
10. `FacilityEditController` - 23 edges

## Surprising Connections (you probably didn't know these)
- `CmsItemTable` --inherits--> `ScriptableObject`  [EXTRACTED]
  FS1\Assets\Scripts\Cms\CmsItemTable.cs →   _Bridges community 8 → community 3_
- `TileCatalog` --inherits--> `ScriptableObject`  [EXTRACTED]
  FS1\Assets\Scripts\Game\World\TileCatalog.cs →   _Bridges community 8 → community 9_
- `IslandConfigTopDown` --inherits--> `ScriptableObject`  [EXTRACTED]
  FS1\Assets\Scripts\Game\World\IslandConfigTopDown.cs →   _Bridges community 8 → community 11_
- `CmsProvider` --inherits--> `ICmsProvider`  [EXTRACTED]
  FS1\Assets\Scripts\Cms\CmsProvider.cs → FS1\Assets\Scripts\Cms\CmsProvider.cs  _Bridges community 21 → community 3_
- `BootstrapController` --inherits--> `MonoBehaviour`  [EXTRACTED]
  FS1\Assets\Scripts\Core\BootstrapController.cs →   _Bridges community 3 → community 4_

## Communities

### Community 0 - "Apple Auth Packets"
Cohesion: 0.01
Nodes (148): AppleLink, AppleLogin, AppleLoginAuto, AppleRelink, AuthChangeServer, AuthGetUsers, C2lProtocol, ChangeNickname (+140 more)

### Community 1 - "Lobby Protocol Messages"
Cohesion: 0.01
Nodes (134): AppleLink, AppleRelink, AuthChangeServer, AuthGetUsers, ChangeNickname, ChangeProfile, CheatCompletePassQuest, CheatCompleteQuest (+126 more)

### Community 2 - "Account Type Enum"
Cohesion: 0.01
Nodes (44): EAccountTypeExtensions, EChatCategoryTypeExtensions, EClientCacheJsonExtensions, EClientLanguageExtensions, EClientPlatformExtensions, EConstructCategoryExtensions, EContentTicketTypeExtensions, ECrewAssignTypeExtensions (+36 more)

### Community 3 - "Account Store & Session"
Cohesion: 0.03
Nodes (42): AccountStore, FS1.Models, BatchModeTest, BootstrapController, FS1.Core, CmsManager, CmsBatchModeTestRunner, FS1.Editor.Cms (+34 more)

### Community 4 - "Camera System"
Cohesion: 0.03
Nodes (33): CameraTransparencySortSetup, FS1.Game.Camera, CameraZoomBoundsBinder, FS1.Game.World, CmsTest, GetHashCode(), FS1.Game.World, IslandGeneratorTopDown (+25 more)

### Community 5 - "Facility Click & Edit"
Cohesion: 0.03
Nodes (18): FacilityClickHandler, FS1.Game.World, FacilityEditCircularUI, FS1.Views.World, FacilityEditController, FS1.Game.World, FacilitySpawner, FS1.Game.World (+10 more)

### Community 6 - "CMS Localization Export"
Cohesion: 0.04
Nodes (26): CmsLocalizationGather, FS1.Editor.Cms, CmsScriptableObjectImporter, FS1.Editor.Cms, CmsScriptableObjectImporterTest, CmsScriptableObjectImporterTestHelper, FS1.Editor.Cms, IOwnedAreaService (+18 more)

### Community 7 - "Facility Edit Service"
Cohesion: 0.04
Nodes (17): FacilityEditService, FS1.Models.Application, FS1.Core.Navigation, HudManager, HudViewBase, FS1.Models.Application, IBuildCatalogService, IFacilityEditService (+9 more)

### Community 8 - "CMS Item & Crew Tables"
Cohesion: 0.04
Nodes (35): CmsItemBoxRow, AddRow(), CmsCrewTable, FS1.Cms, AddRow(), CmsDefaultFacilityTable, FS1.Cms, AddRow() (+27 more)

### Community 9 - "Console Debug Commands"
Cohesion: 0.06
Nodes (12): ConsoleCommand, GameDebug, PassabilityFileData, ConsoleCommandGridOverlayTopDown, GameDebug, FS1.Editor, HomesteadBakeMenu, FS1.Game.World (+4 more)

### Community 10 - "Console Command History"
Cohesion: 0.05
Nodes (19): ConsoleCommandHistory, GameDebug, HistoryData, FS1.Models.Application, GameplayInputBlockState, IGameplayInputBlockState, FS1.Game.Ocean, OceanCollision (+11 more)

### Community 11 - "Top-Down Terrain Generation"
Cohesion: 0.06
Nodes (15): FeatureMapGeneratorTopDown, FS1.Game.World, BakeStaticClouds(), ClearNearSea(), FillOutsideMaxBounds(), FS1.Game.World, HomesteadCloudOverlayController, FS1.Game.World (+7 more)

### Community 12 - "Network Data Models"
Cohesion: 0.03
Nodes (59): AccountSummary, AssumeGuildMasterMsg, ChatChannel, ChatMsg, ClientCacheJson, CombatPreset, ComebackConfig, ComebackServer (+51 more)

### Community 13 - "Client Network Layer"
Cohesion: 0.06
Nodes (12): ClientNetwork, FS1.Network, DevLoginTest, FS1.Test, FS1.Test, ItemStatusTest, FS1.ViewModels.Login, LoginViewModel (+4 more)

### Community 14 - "Build Catalog & Placement"
Cohesion: 0.05
Nodes (20): BuildCatalogService, FS1.Models.Application, BuildPlacementService, FS1.Models.Application, IBuildPlacementService, BuildPlacementState, FS1.Models.Application, IBuildPlacementState (+12 more)

### Community 15 - "Dev Login Cache"
Cohesion: 0.05
Nodes (17): CacheData, DevLoginCache, FS1.Views.Login, DevLoginForCliTest(), FS1.Views.Login, LoginView, PopupViewBase, FS1.Factories (+9 more)

### Community 16 - "Game Constants"
Cohesion: 0.04
Nodes (49): AccuracyConstPve, AccuracyConstPvp, AttackAccuracyConst, AttackSpeedCoefficient, AttackSpeedDefault, AttackSpeedMax, BaseStatAccuracyRatio, BattlefieldTimeLimit (+41 more)

### Community 17 - "Ocean Movement & Coords"
Cohesion: 0.05
Nodes (18): FixedSpeedStrategy, FS1.Game.Ocean, IPointerClickHandler, IShipSpeedStrategy, FS1.Game.Ocean, OceanCoordConverter, FS1.Game.Ocean, PortMarkerClickHandler (+10 more)

### Community 18 - "Facility Edit Tile Overlay"
Cohesion: 0.06
Nodes (13): FacilityEditTileOverlay, FS1.Game.World, FS1.Core.DI, HomesteadLifetimeScope, FS1.Core.DI, IslandLifetimeScope, LifetimeScope, FS1.Game.World (+5 more)

### Community 19 - "Camera Follow & Zoom"
Cohesion: 0.08
Nodes (7): CameraFollow, FS1.Game.Camera, FS1.Game.Island, GameplayInputBinder, FS1.Core.Navigation, HudViewBase, IHudView

### Community 20 - "CMS Row Types"
Cohesion: 0.07
Nodes (10): CmsCrewRow, CmsDefaultFacilityRow, CmsDefaultItemRow, CmsEnumTextRow, CmsFacilityRow, CmsGoodsRow, CmsItemRow, FS1.Cms (+2 more)

### Community 21 - "CMS Provider Interface"
Cohesion: 0.07
Nodes (2): FS1.Cms, ICmsProvider

### Community 22 - "HTTP Transport & Popup Base"
Cohesion: 0.11
Nodes (6): FS1.Network.Core, HttpTransport, NetworkResponse, IPopupView, FS1.Core.Popup, PopupViewBase

### Community 23 - "Character Movement"
Cohesion: 0.1
Nodes (7): AutoCharacterMover, FS1.Game.Player, ICharacterMover, FS1.Game.Player, ICharacterMover, FS1.Game.Player, PlayerController

### Community 24 - "Copy Texture Renderer"
Cohesion: 0.09
Nodes (9): CopyTextureRenderer, FS1.Game.Ocean.Rendering, IWorldRenderer, FS1.Game.Ocean, OceanTileRemap, FS1.Game.Ocean.Rendering, ShaderRenderer, FS1.Game.Ocean (+1 more)

### Community 25 - "C2P Protocol"
Cohesion: 0.14
Nodes (10): C2pProtocol, Channels, EC2pTypeExtensions, Fetch, FS1.Network.C2P, IC2pPacket, Join, Leave (+2 more)

### Community 26 - "Terrain Rule Tiles"
Cohesion: 0.17
Nodes (5): RuleTile, FS1.Game.World, TerrainRuleTileFactoryTopDown, FS1.Game.World, TerrainRuleTileTopDown

### Community 27 - "Passability Manager"
Cohesion: 0.17
Nodes (2): FS1.Game.World, PassabilityManager

### Community 28 - "Reactive Property & ViewModel"
Cohesion: 0.17
Nodes (6): IDisposable, FS1.Core.Base, IReadOnlyReactiveProperty, ReactiveProperty, FS1.Core.Base, ViewModelBase

### Community 29 - "Prefab Protocol"
Cohesion: 0.19
Nodes (7): C2pfProtocol, Delete, EC2pfTypeExtensions, FS1.Network.C2Pf, IC2pfPacket, Read, Write

### Community 30 - "Terrain Transition Processor"
Cohesion: 0.29
Nodes (2): FS1.Game.World, TerrainTransitionProcessorTopDown

### Community 31 - "Pf2C Protocol"
Cohesion: 0.21
Nodes (7): Delete, EPf2cTypeExtensions, FS1.Network.Pf2C, IPf2cPacket, Pf2cProtocol, Read, Write

### Community 32 - "Grid Coordinate Service"
Cohesion: 0.22
Nodes (3): FS1.Game.World, GridCoordinateService, IGridCoordinateService

### Community 33 - "Console Grid Overlay"
Cohesion: 0.36
Nodes (2): ConsoleCommandGridOverlay, GameDebug

### Community 34 - "Ocean Camera"
Cohesion: 0.36
Nodes (2): FS1.Game.Ocean, OceanCamera

### Community 35 - "C2E Protocol"
Cohesion: 0.25
Nodes (5): C2eProtocol, EC2eTypeExtensions, FS1.Network.C2E, IC2ePacket, Status

### Community 36 - "E2C Protocol"
Cohesion: 0.25
Nodes (5): E2cProtocol, EE2cTypeExtensions, FS1.Network.E2C, IE2cPacket, Status

### Community 37 - "Error Handling"
Cohesion: 0.32
Nodes (4): ErrorInfo, ErrorInfoHandler, FS1.Network.Errors, Proto

### Community 38 - "Facility Edit State"
Cohesion: 0.29
Nodes (3): FacilityEditState, FS1.Models.Application, IFacilityEditState

### Community 39 - "CMS Type"
Cohesion: 0.4
Nodes (1): FS1.Cms

### Community 40 - "World Renderer Interface"
Cohesion: 0.4
Nodes (2): FS1.Game.Ocean.Rendering, IWorldRenderer

### Community 41 - "Build Catalog State"
Cohesion: 0.4
Nodes (3): BuildCatalogState, FS1.Models.Application, IBuildCatalogState

### Community 42 - "Feature Map Data"
Cohesion: 0.4
Nodes (4): FeatureMapDataTopDown, FeatureRect, FeatureRegion, FS1.Game.World

### Community 43 - "Popup Interface"
Cohesion: 0.5
Nodes (2): FS1.Core.Popup, IPopupView

### Community 44 - "Ship Speed Strategy"
Cohesion: 0.5
Nodes (2): FS1.Game.Ocean, IShipSpeedStrategy

### Community 45 - "Item Store Interface"
Cohesion: 0.5
Nodes (2): FS1.Models, IItemStore

### Community 46 - "Owned Area Service Interface"
Cohesion: 0.5
Nodes (2): FS1.Game.World, IOwnedAreaService

### Community 47 - "Ocean Config Interface"
Cohesion: 0.67
Nodes (2): FS1.Game.Ocean, IOceanConfig

### Community 48 - "Account Store Interface"
Cohesion: 0.67
Nodes (2): FS1.Models, IAccountStore

### Community 49 - "Crew Store Interface"
Cohesion: 0.67
Nodes (2): FS1.Models, ICrewStore

### Community 50 - "Facility Store Interface"
Cohesion: 0.67
Nodes (2): FS1.Models, IFacilityStore

### Community 51 - "Build Catalog State Interface"
Cohesion: 0.67
Nodes (2): FS1.Models.Application, IReadOnlyBuildCatalogState

### Community 52 - "Input Block State Interface"
Cohesion: 0.67
Nodes (2): FS1.Models.Application, IReadOnlyGameplayInputBlockState

### Community 53 - "Facility Edit State Interface"
Cohesion: 0.67
Nodes (2): FS1.Models.Application, IReadOnlyFacilityEditState

### Community 54 - "Ocean Enums"
Cohesion: 1.0
Nodes (1): FS1.Game.Ocean

### Community 55 - "Port Entry Data"
Cohesion: 1.0
Nodes (1): FS1.Game.Ocean.Data

### Community 56 - "Tile Type Enum"
Cohesion: 1.0
Nodes (1): FS1.Game.World

### Community 57 - "Zone Type Enum"
Cohesion: 1.0
Nodes (1): FS1.Game.World

### Community 58 - "CMS Example Tests"
Cohesion: 1.0
Nodes (0): 

## Knowledge Gaps
- **303 isolated node(s):** `FS1.Cms`, `FS1.Cms`, `FS1.Cms`, `FS1.Cms`, `FS1.Cms` (+298 more)
  These have ≤1 connection - possible missing edges or undocumented components.
- **Thin community `Ocean Enums`** (2 nodes): `OceanEnums.cs`, `FS1.Game.Ocean`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Port Entry Data`** (2 nodes): `PortEntry.cs`, `FS1.Game.Ocean.Data`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Tile Type Enum`** (2 nodes): `TileTypeTopDown.cs`, `FS1.Game.World`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Zone Type Enum`** (2 nodes): `ZoneTypeTopDown.cs`, `FS1.Game.World`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `CMS Example Tests`** (1 nodes): `CmsExampleUsageTest.cs`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.

## Suggested Questions
_Questions this graph is uniquely positioned to answer:_

- **Why does `ToString()` connect `Account Type Enum` to `Account Store & Session`, `Error Handling`, `CMS Localization Export`, `Facility Edit Service`, `Console Debug Commands`, `Client Network Layer`, `Terrain Rule Tiles`, `Terrain Transition Processor`?**
  _High betweenness centrality (0.100) - this node is a cross-community bridge._
- **Why does `ConsoleCommand` connect `Console Debug Commands` to `Account Store & Session`, `Camera System`?**
  _High betweenness centrality (0.050) - this node is a cross-community bridge._
- **Why does `CmsProvider` connect `Account Store & Session` to `Facility Click & Edit`, `CMS Provider Interface`?**
  _High betweenness centrality (0.023) - this node is a cross-community bridge._
- **Are the 51 inferred relationships involving `ToString()` (e.g. with `.ToName()` and `.ToName()`) actually correct?**
  _`ToString()` has 51 INFERRED edges - model-reasoned connections that need verification._
- **What connects `FS1.Cms`, `FS1.Cms`, `FS1.Cms` to the rest of the system?**
  _303 weakly-connected nodes found - possible documentation gaps or missing edges._
- **Should `Apple Auth Packets` be split into smaller, more focused modules?**
  _Cohesion score 0.01 - nodes in this community are weakly interconnected._
- **Should `Lobby Protocol Messages` be split into smaller, more focused modules?**
  _Cohesion score 0.01 - nodes in this community are weakly interconnected._