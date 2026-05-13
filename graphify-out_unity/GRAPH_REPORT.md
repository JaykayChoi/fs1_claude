# Graph Report - FS1/Assets/Scripts  (2026-05-13)

## Corpus Check
- 173 files ¡¤ ~84,989 words
- Verdict: corpus is large enough that graph structure adds value.

## Summary
- 2415 nodes ¡¤ 3826 edges ¡¤ 55 communities detected
- Extraction: 81% EXTRACTED ¡¤ 19% INFERRED ¡¤ 0% AMBIGUOUS ¡¤ INFERRED: 713 edges (avg confidence: 0.8)
- Token cost: 0 input ¡¤ 0 output

## Community Hubs (Navigation)
- [[_COMMUNITY_Client to Lobby Packets|Client to Lobby Packets]]
- [[_COMMUNITY_Lobby to Client Packets|Lobby to Client Packets]]
- [[_COMMUNITY_CMS Enum Extensions|CMS Enum Extensions]]
- [[_COMMUNITY_App Bootstrap and Core|App Bootstrap and Core]]
- [[_COMMUNITY_Build Catalog System|Build Catalog System]]
- [[_COMMUNITY_Player and Camera Movement|Player and Camera Movement]]
- [[_COMMUNITY_CMS Table Rows|CMS Table Rows]]
- [[_COMMUNITY_Camera Follow and Zoom|Camera Follow and Zoom]]
- [[_COMMUNITY_CMS Localization Export|CMS Localization Export]]
- [[_COMMUNITY_UI Views and Handlers|UI Views and Handlers]]
- [[_COMMUNITY_Network Bootstrap and Login|Network Bootstrap and Login]]
- [[_COMMUNITY_Build Catalog UI Section|Build Catalog UI Section]]
- [[_COMMUNITY_Shared Protocol Objects|Shared Protocol Objects]]
- [[_COMMUNITY_Debug Console Commands|Debug Console Commands]]
- [[_COMMUNITY_Ocean World Systems|Ocean World Systems]]
- [[_COMMUNITY_Account and Asset Loading|Account and Asset Loading]]
- [[_COMMUNITY_CMS Data Rows|CMS Data Rows]]
- [[_COMMUNITY_Combat Constants|Combat Constants]]
- [[_COMMUNITY_Camera Zoom Bounds|Camera Zoom Bounds]]
- [[_COMMUNITY_Homestead Tilemap and Baking|Homestead Tilemap and Baking]]
- [[_COMMUNITY_CMS Provider Interface|CMS Provider Interface]]
- [[_COMMUNITY_Popup Manager System|Popup Manager System]]
- [[_COMMUNITY_Chat UI Section|Chat UI Section]]
- [[_COMMUNITY_VContainer DI Scopes|VContainer DI Scopes]]
- [[_COMMUNITY_Facility Edit Overlay|Facility Edit Overlay]]
- [[_COMMUNITY_Facility Edit Service|Facility Edit Service]]
- [[_COMMUNITY_C2P Protocol Packets|C2P Protocol Packets]]
- [[_COMMUNITY_P2C Protocol Packets|P2C Protocol Packets]]
- [[_COMMUNITY_Player Controller|Player Controller]]
- [[_COMMUNITY_Ship Speed and Wind|Ship Speed and Wind]]
- [[_COMMUNITY_Lobby Client Interface|Lobby Client Interface]]
- [[_COMMUNITY_C2PF Protocol Packets|C2PF Protocol Packets]]
- [[_COMMUNITY_Asset Loader Interface|Asset Loader Interface]]
- [[_COMMUNITY_Grid Coordinate Service|Grid Coordinate Service]]
- [[_COMMUNITY_C2E Protocol Packets|C2E Protocol Packets]]
- [[_COMMUNITY_E2C Protocol Packets|E2C Protocol Packets]]
- [[_COMMUNITY_Network Error Handling|Network Error Handling]]
- [[_COMMUNITY_Scene Navigation Service|Scene Navigation Service]]
- [[_COMMUNITY_HTTP Transport|HTTP Transport]]
- [[_COMMUNITY_Item Store Interface|Item Store Interface]]
- [[_COMMUNITY_Main View Section Base|Main View Section Base]]
- [[_COMMUNITY_CMS Type Value Object|CMS Type Value Object]]
- [[_COMMUNITY_World Renderer Interface|World Renderer Interface]]
- [[_COMMUNITY_Popup View Interface|Popup View Interface]]
- [[_COMMUNITY_Ship Speed Interface|Ship Speed Interface]]
- [[_COMMUNITY_Owned Area Interface|Owned Area Interface]]
- [[_COMMUNITY_Crew Store Interface|Crew Store Interface]]
- [[_COMMUNITY_Facility Store Interface|Facility Store Interface]]
- [[_COMMUNITY_Ocean Config Interface|Ocean Config Interface]]
- [[_COMMUNITY_Input Block State|Input Block State]]
- [[_COMMUNITY_Item Diff Event|Item Diff Event]]
- [[_COMMUNITY_Item Status Event|Item Status Event]]
- [[_COMMUNITY_Ocean Enums|Ocean Enums]]
- [[_COMMUNITY_Port Entry Data|Port Entry Data]]
- [[_COMMUNITY_CMS Editor Test|CMS Editor Test]]

## God Nodes (most connected - your core abstractions)
1. `IC2lPacket` - 145 edges
2. `IL2cPacket` - 131 edges
3. `ToString()` - 51 edges
4. `CmsManager` - 46 edges
5. `ConsoleCommand` - 39 edges
6. `ICmsProvider` - 32 edges
7. `CmsProvider` - 32 edges
8. `ProductionPopupView` - 30 edges
9. `BuildCatalogSection` - 29 edges
10. `CmsScriptableObjectImporter` - 27 edges

## Surprising Connections (you probably didn't know these)
- `CmsRegionTable` --inherits--> `ScriptableObject`  [EXTRACTED]
  FS1\Assets\Scripts\Cms\CmsRegionTable.cs ¡æ   _Bridges community 6 ¡æ community 3_
- `TileCatalog` --inherits--> `ScriptableObject`  [EXTRACTED]
  FS1\Assets\Scripts\Game\World\Homestead\TileCatalog.cs ¡æ   _Bridges community 6 ¡æ community 19_
- `CmsProvider` --inherits--> `ICmsProvider`  [EXTRACTED]
  FS1\Assets\Scripts\Cms\CmsProvider.cs ¡æ FS1\Assets\Scripts\Cms\CmsProvider.cs  _Bridges community 20 ¡æ community 3_
- `BootstrapController` --inherits--> `MonoBehaviour`  [EXTRACTED]
  FS1\Assets\Scripts\Core\BootstrapController.cs ¡æ   _Bridges community 3 ¡æ community 5_
- `PopupManager` --inherits--> `MonoBehaviour`  [EXTRACTED]
  FS1\Assets\Scripts\Core\Popup\PopupManager.cs ¡æ   _Bridges community 5 ¡æ community 21_

## Communities

### Community 0 - "Client to Lobby Packets"
Cohesion: 0.01
Nodes (147): AppleLink, AppleLogin, AppleLoginAuto, AppleRelink, AuthChangeServer, AuthGetUsers, C2lProtocol, ChangeNickname (+139 more)

### Community 1 - "Lobby to Client Packets"
Cohesion: 0.01
Nodes (133): AppleLink, AppleRelink, AuthChangeServer, AuthGetUsers, ChangeNickname, ChangeProfile, CheatCompletePassQuest, CheatCompleteQuest (+125 more)

### Community 2 - "CMS Enum Extensions"
Cohesion: 0.01
Nodes (43): EAccountTypeExtensions, EChatCategoryTypeExtensions, EClientCacheJsonExtensions, EClientLanguageExtensions, EClientPlatformExtensions, EConstructCategoryExtensions, EContentTicketTypeExtensions, ECrewAssignTypeExtensions (+35 more)

### Community 3 - "App Bootstrap and Core"
Cohesion: 0.03
Nodes (29): BatchModeTest, BootstrapController, FS1.Core, CmsManager, Initialize(), CmsBatchModeTestRunner, FS1.Editor.Cms, CmsBatchModeVerifier (+21 more)

### Community 4 - "Build Catalog System"
Cohesion: 0.02
Nodes (33): BuildCatalogService, FS1.Models.Application, BuildCatalogState, FS1.Models.Application, IBuildCatalogState, IReadOnlyBuildCatalogState, BuildPlacementService, FS1.Models.Application (+25 more)

### Community 5 - "Player and Camera Movement"
Cohesion: 0.02
Nodes (38): AutoCharacterMover, FS1.Game.Player, CameraTransparencySortSetup, FS1.Game.Camera, CmsTest, FS1.Game.World.Homestead, GameplayInputBinder, FS1.Core.Navigation (+30 more)

### Community 6 - "CMS Table Rows"
Cohesion: 0.03
Nodes (48): CmsRegionRow, AddRow(), ClearRows(), CmsCrewTable, FS1.Cms, AddRow(), ClearRows(), CmsDefaultFacilityTable (+40 more)

### Community 7 - "Camera Follow and Zoom"
Cohesion: 0.03
Nodes (19): CameraFollow, FS1.Game.Camera, FacilityClickHandler, FS1.Game.World.Homestead, FacilityEditCircularUI, FS1.Views.World, FacilityStore, FS1.Models (+11 more)

### Community 8 - "CMS Localization Export"
Cohesion: 0.05
Nodes (20): CmsLocalizationGather, FS1.Editor.Cms, AddRow(), ClearRows(), FS1.Cms, CmsScriptableObjectImporter, FS1.Editor.Cms, ConsoleCommandHistory (+12 more)

### Community 9 - "UI Views and Handlers"
Cohesion: 0.05
Nodes (11): FS1.Views.Main.Sections, NavButtonsSection, PopupViewBase, FS1.Factories, ProductionPopupFactory, FS1.Views.Main, ProductionPopupView, FS1.Core.UI (+3 more)

### Community 10 - "Network Bootstrap and Login"
Cohesion: 0.04
Nodes (23): ClientNetworkBootstrap, FS1.Network, CacheData, DevLoginCache, FS1.Views.Login, ILobbyClient, FS1.Network.Clients, LobbyClient (+15 more)

### Community 11 - "Build Catalog UI Section"
Cohesion: 0.05
Nodes (9): BuildCatalogSection, FS1.Views.Main.Sections, HudViewBase, FS1.Models.Application, IBuildCatalogService, FS1.Views.Main, MainView, FS1.ViewModels.Main (+1 more)

### Community 12 - "Shared Protocol Objects"
Cohesion: 0.03
Nodes (59): AccountSummary, AssumeGuildMasterMsg, ChatChannel, ChatMsg, ClientCacheJson, CombatPreset, ComebackConfig, ComebackServer (+51 more)

### Community 13 - "Debug Console Commands"
Cohesion: 0.08
Nodes (8): ConsoleCommand, GameDebug, ConsoleCommandGridOverlay, GameDebug, CopyTextureRenderer, FS1.Game.Ocean.Rendering, FS1.Game.Ocean, OceanTileRemap

### Community 14 - "Ocean World Systems"
Cohesion: 0.06
Nodes (13): FS1.Game.Ocean, OceanCamera, FS1.Game.Ocean, OceanCollision, FS1.Game.Ocean, MinHeap, OceanPathfinder, FS1.Game.Ocean (+5 more)

### Community 15 - "Account and Asset Loading"
Cohesion: 0.05
Nodes (22): AccountStore, FS1.Models, AddressablesAssetLoader, FS1.Core.Assets, CrewStore, FS1.Models, IAccountStore, IAssetLoader (+14 more)

### Community 16 - "CMS Data Rows"
Cohesion: 0.04
Nodes (18): CmsCrewRow, CmsDefaultFacilityRow, CmsDefaultItemRow, CmsEnumTextRow, CmsFacilityRow, CmsGoodsRow, CmsItemBoxRow, CmsItemRow (+10 more)

### Community 17 - "Combat Constants"
Cohesion: 0.04
Nodes (46): AccuracyConstPve, AccuracyConstPvp, AttackAccuracyConst, AttackSpeedCoefficient, AttackSpeedDefault, AttackSpeedMax, BaseStatAccuracyRatio, BattlefieldTimeLimit (+38 more)

### Community 18 - "Camera Zoom Bounds"
Cohesion: 0.07
Nodes (9): CameraZoomBoundsBinder, FS1.Game.World.Homestead, FS1.Cms, GetHashCode(), LoginView, FS1.Core.Utility, PlaceholderSprites, FS1.ViewModels.Main (+1 more)

### Community 19 - "Homestead Tilemap and Baking"
Cohesion: 0.08
Nodes (12): FS1.Editor, HomesteadBakeMenu, BakeStaticClouds(), ClearNearSea(), FillOutsideMaxBounds(), FS1.Game.World.Homestead, HomesteadCloudOverlayController, FS1.Game.World.Homestead (+4 more)

### Community 20 - "CMS Provider Interface"
Cohesion: 0.06
Nodes (2): FS1.Cms, ICmsProvider

### Community 21 - "Popup Manager System"
Cohesion: 0.1
Nodes (5): IPopupView, FS1.Core.Popup, PopupManager, FS1.Core.Popup, PopupViewBase

### Community 22 - "Chat UI Section"
Cohesion: 0.11
Nodes (5): ChatSection, FS1.Views.Main.Sections, FS1.Views.Main.Sections, HudHeaderSection, MainViewSection

### Community 23 - "VContainer DI Scopes"
Cohesion: 0.11
Nodes (8): FS1.Core.DI, HomesteadLifetimeScope, LifetimeScope, FS1.Core.DI, LoginLifetimeScope, OceanLifetimeScope, FS1.Core.DI, ProjectLifetimeScope

### Community 24 - "Facility Edit Overlay"
Cohesion: 0.16
Nodes (4): FacilityEditTileOverlay, FS1.Game.World.Homestead, FS1.Game.World.Homestead, TilemapBuilder

### Community 25 - "Facility Edit Service"
Cohesion: 0.14
Nodes (7): FacilityEditService, FS1.Models.Application, FacilityEditState, FS1.Models.Application, IFacilityEditState, IReadOnlyFacilityEditState, IFacilityEditService

### Community 26 - "C2P Protocol Packets"
Cohesion: 0.14
Nodes (10): C2pProtocol, Channels, EC2pTypeExtensions, Fetch, FS1.Network.C2P, IC2pPacket, Join, Leave (+2 more)

### Community 27 - "P2C Protocol Packets"
Cohesion: 0.14
Nodes (10): Channels, EP2cTypeExtensions, Fetch, FS1.Network.P2C, IP2cPacket, Join, Leave, Msg (+2 more)

### Community 28 - "Player Controller"
Cohesion: 0.14
Nodes (4): FS1.Game.Player, ICharacterMover, FS1.Game.Player, PlayerController

### Community 29 - "Ship Speed and Wind"
Cohesion: 0.15
Nodes (7): FixedSpeedStrategy, FS1.Game.Ocean, IShipSpeedStrategy, FS1.Game.Ocean, WindCurrentData, FS1.Game.Ocean, WindCurrentSystem

### Community 30 - "Lobby Client Interface"
Cohesion: 0.13
Nodes (2): FS1.Network.Clients, ILobbyClient

### Community 31 - "C2PF Protocol Packets"
Cohesion: 0.19
Nodes (7): C2pfProtocol, Delete, EC2pfTypeExtensions, FS1.Network.C2Pf, IC2pfPacket, Read, Write

### Community 32 - "Asset Loader Interface"
Cohesion: 0.2
Nodes (2): FS1.Core.Assets, IAssetLoader

### Community 33 - "Grid Coordinate Service"
Cohesion: 0.22
Nodes (3): FS1.Game.World.Coords, GridCoordinateService, IGridCoordinateService

### Community 34 - "C2E Protocol Packets"
Cohesion: 0.25
Nodes (5): C2eProtocol, EC2eTypeExtensions, FS1.Network.C2E, IC2ePacket, Status

### Community 35 - "E2C Protocol Packets"
Cohesion: 0.25
Nodes (5): E2cProtocol, EE2cTypeExtensions, FS1.Network.E2C, IE2cPacket, Status

### Community 36 - "Network Error Handling"
Cohesion: 0.32
Nodes (4): ErrorInfo, ErrorInfoHandler, FS1.Network.Errors, Proto

### Community 37 - "Scene Navigation Service"
Cohesion: 0.29
Nodes (3): FS1.Core.Navigation, GameSceneService, IGameSceneService

### Community 38 - "HTTP Transport"
Cohesion: 0.38
Nodes (3): FS1.Network.Core, HttpTransport, NetworkResponse

### Community 39 - "Item Store Interface"
Cohesion: 0.33
Nodes (2): FS1.Models, IItemStore

### Community 40 - "Main View Section Base"
Cohesion: 0.33
Nodes (2): FS1.Views.Main.Sections, MainViewSection

### Community 41 - "CMS Type Value Object"
Cohesion: 0.4
Nodes (1): FS1.Cms

### Community 42 - "World Renderer Interface"
Cohesion: 0.4
Nodes (2): FS1.Game.Ocean.Rendering, IWorldRenderer

### Community 43 - "Popup View Interface"
Cohesion: 0.5
Nodes (2): FS1.Core.Popup, IPopupView

### Community 44 - "Ship Speed Interface"
Cohesion: 0.5
Nodes (2): FS1.Game.Ocean, IShipSpeedStrategy

### Community 45 - "Owned Area Interface"
Cohesion: 0.5
Nodes (2): FS1.Game.World.Homestead, IOwnedAreaService

### Community 46 - "Crew Store Interface"
Cohesion: 0.5
Nodes (2): FS1.Models, ICrewStore

### Community 47 - "Facility Store Interface"
Cohesion: 0.5
Nodes (2): FS1.Models, IFacilityStore

### Community 48 - "Ocean Config Interface"
Cohesion: 0.67
Nodes (2): FS1.Game.Ocean, IOceanConfig

### Community 49 - "Input Block State"
Cohesion: 0.67
Nodes (2): FS1.Models.Application, IReadOnlyGameplayInputBlockState

### Community 50 - "Item Diff Event"
Cohesion: 0.67
Nodes (2): FS1.Network, ItemDiffEvent

### Community 51 - "Item Status Event"
Cohesion: 0.67
Nodes (2): FS1.Network, ItemStatusEvent

### Community 52 - "Ocean Enums"
Cohesion: 1.0
Nodes (1): FS1.Game.Ocean

### Community 53 - "Port Entry Data"
Cohesion: 1.0
Nodes (1): FS1.Game.Ocean.Data

### Community 54 - "CMS Editor Test"
Cohesion: 1.0
Nodes (0): 

## Knowledge Gaps
- **285 isolated node(s):** `FS1.Cms`, `FS1.Cms`, `FS1.Cms`, `FS1.Cms`, `FS1.Cms` (+280 more)
  These have ¡Â1 connection - possible missing edges or undocumented components.
- **Thin community `Ocean Enums`** (2 nodes): `OceanEnums.cs`, `FS1.Game.Ocean`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Port Entry Data`** (2 nodes): `PortEntry.cs`, `FS1.Game.Ocean.Data`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `CMS Editor Test`** (1 nodes): `CmsExampleUsageTest.cs`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.

## Suggested Questions
_Questions this graph is uniquely positioned to answer:_

- **Why does `ToString()` connect `CMS Enum Extensions` to `App Bootstrap and Core`, `Network Error Handling`, `Camera Follow and Zoom`, `CMS Localization Export`, `Network Bootstrap and Login`, `Build Catalog UI Section`, `Debug Console Commands`, `CMS Data Rows`, `Camera Zoom Bounds`, `Chat UI Section`?**
  _High betweenness centrality (0.106) - this node is a cross-community bridge._
- **Why does `ConsoleCommand` connect `Debug Console Commands` to `App Bootstrap and Core`, `Player and Camera Movement`, `Ocean World Systems`?**
  _High betweenness centrality (0.039) - this node is a cross-community bridge._
- **Why does `BuildCatalogSection` connect `Build Catalog UI Section` to `Chat UI Section`?**
  _High betweenness centrality (0.034) - this node is a cross-community bridge._
- **Are the 50 inferred relationships involving `ToString()` (e.g. with `.ToName()` and `.ToName()`) actually correct?**
  _`ToString()` has 50 INFERRED edges - model-reasoned connections that need verification._
- **What connects `FS1.Cms`, `FS1.Cms`, `FS1.Cms` to the rest of the system?**
  _285 weakly-connected nodes found - possible documentation gaps or missing edges._
- **Should `Client to Lobby Packets` be split into smaller, more focused modules?**
  _Cohesion score 0.01 - nodes in this community are weakly interconnected._
- **Should `Lobby to Client Packets` be split into smaller, more focused modules?**
  _Cohesion score 0.01 - nodes in this community are weakly interconnected._