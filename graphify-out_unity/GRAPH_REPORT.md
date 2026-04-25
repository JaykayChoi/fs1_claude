# Graph Report - FS1/Assets/Scripts  (2026-04-25)

## Corpus Check
- 137 files · ~94,246 words
- Verdict: corpus is large enough that graph structure adds value.

## Summary
- 2599 nodes · 4200 edges · 55 communities detected
- Extraction: 86% EXTRACTED · 14% INFERRED · 0% AMBIGUOUS · INFERRED: 609 edges (avg confidence: 0.8)
- Token cost: 0 input · 0 output

## Community Hubs (Navigation)
- [[_COMMUNITY_C2L Adventure Packets|C2L Adventure Packets]]
- [[_COMMUNITY_L2C Lobby Packets|L2C Lobby Packets]]
- [[_COMMUNITY_CMS Batch & Enum Extensions|CMS Batch & Enum Extensions]]
- [[_COMMUNITY_Account Store & Tests|Account Store & Tests]]
- [[_COMMUNITY_CMS Default Tables|CMS Default Tables]]
- [[_COMMUNITY_Island Feature Map Generation|Island Feature Map Generation]]
- [[_COMMUNITY_CMS Manager|CMS Manager]]
- [[_COMMUNITY_Player & Console Commands|Player & Console Commands]]
- [[_COMMUNITY_Cheat & DevLogin Packets|Cheat & DevLogin Packets]]
- [[_COMMUNITY_CMS Default Table Rows|CMS Default Table Rows]]
- [[_COMMUNITY_Navigation & ViewModels|Navigation & ViewModels]]
- [[_COMMUNITY_Co Common Packets|Co Common Packets]]
- [[_COMMUNITY_Game Constants|Game Constants]]
- [[_COMMUNITY_C2P Protocol Packets|C2P Protocol Packets]]
- [[_COMMUNITY_Network API Documentation|Network API Documentation]]
- [[_COMMUNITY_Dev Login Cache|Dev Login Cache]]
- [[_COMMUNITY_Camera Follow|Camera Follow]]
- [[_COMMUNITY_C2Pf Protocol Packets|C2Pf Protocol Packets]]
- [[_COMMUNITY_Login View & ReactiveProperty|Login View & ReactiveProperty]]
- [[_COMMUNITY_CMS Item & Enum Types|CMS Item & Enum Types]]
- [[_COMMUNITY_Ocean Speed Strategy|Ocean Speed Strategy]]
- [[_COMMUNITY_ReactiveProperty Base|ReactiveProperty Base]]
- [[_COMMUNITY_CMS Tables|CMS Tables]]
- [[_COMMUNITY_C2E Protocol Packets|C2E Protocol Packets]]
- [[_COMMUNITY_DI Lifetime Scope|DI Lifetime Scope]]
- [[_COMMUNITY_CMS Type|CMS Type]]
- [[_COMMUNITY_World Renderer Interface|World Renderer Interface]]
- [[_COMMUNITY_Popup Interface|Popup Interface]]
- [[_COMMUNITY_Ship Speed Strategy Interface|Ship Speed Strategy Interface]]
- [[_COMMUNITY_Ocean Config Interface|Ocean Config Interface]]
- [[_COMMUNITY_Graph Report Metadata|Graph Report Metadata]]
- [[_COMMUNITY_ScriptableObject References|ScriptableObject References]]
- [[_COMMUNITY_Tile Type|Tile Type]]
- [[_COMMUNITY_Zone Type|Zone Type]]
- [[_COMMUNITY_Ocean Enums|Ocean Enums]]
- [[_COMMUNITY_Port Entry Data|Port Entry Data]]
- [[_COMMUNITY_CMS Provider Interface|CMS Provider Interface]]
- [[_COMMUNITY_CMS Example Usage|CMS Example Usage]]
- [[_COMMUNITY_CMS Example Usage Tests|CMS Example Usage Tests]]
- [[_COMMUNITY_Account ID|Account ID]]
- [[_COMMUNITY_User ID|User ID]]
- [[_COMMUNITY_Item ID|Item ID]]
- [[_COMMUNITY_Hero ID|Hero ID]]
- [[_COMMUNITY_Channel ID|Channel ID]]
- [[_COMMUNITY_Server ID|Server ID]]
- [[_COMMUNITY_Guild ID|Guild ID]]
- [[_COMMUNITY_CMS Example Usage Class|CMS Example Usage Class]]
- [[_COMMUNITY_C2E Packet Types|C2E Packet Types]]
- [[_COMMUNITY_Error Codes|Error Codes]]
- [[_COMMUNITY_Network Config|Network Config]]
- [[_COMMUNITY_Network Namespace|Network Namespace]]
- [[_COMMUNITY_IC2L Packet Interface|IC2L Packet Interface]]
- [[_COMMUNITY_IL2C Packet Interface|IL2C Packet Interface]]
- [[_COMMUNITY_CMS Manager Script|CMS Manager Script]]
- [[_COMMUNITY_Error Community|Error Community]]

## God Nodes (most connected - your core abstractions)
1. `IC2lPacket` - 273 edges
2. `IL2cPacket` - 258 edges
3. `CmsManager` - 55 edges
4. `ToString()` - 50 edges
5. `ConsoleCommand` - 42 edges
6. `CmsScriptableObjectImporter` - 41 edges
7. `MainView` - 36 edges
8. `ClientNetwork` - 34 edges
9. `ICmsProvider` - 33 edges
10. `IslandTilemapBuilder` - 26 edges

## Surprising Connections (you probably didn't know these)
- `BootstrapController` --conceptually_related_to--> `ProjectLifetimeScope`  [INFERRED]
  FS1\Assets\Scripts\Core\BootstrapController.cs → FS1\Assets\Scripts\Core\DI\ProjectLifetimeScope.cs
- `DefaultFacilitySpawner` --conceptually_related_to--> `IslandTilemapBuilder`  [INFERRED]
  FS1\Assets\Scripts\Game\World\DefaultFacilitySpawner.cs → FS1\Assets\Scripts\Game\World\IslandTilemapBuilder.cs
- `IslandImageParser` --conceptually_related_to--> `ZoneMapParser`  [INFERRED]
  FS1\Assets\Scripts\Game\World\IslandImageParser.cs → FS1/Assets/Scripts/Game/World/ZoneMapParser.cs
- `IslandObjectSpawner` --shares_data_with--> `IslandTilemapBuilder`  [INFERRED]
  FS1\Assets\Scripts\Game\World\IslandObjectSpawner.cs → FS1\Assets\Scripts\Game\World\IslandTilemapBuilder.cs
- `ZoneMapParser` --conceptually_related_to--> `ZoneType`  [INFERRED]
  FS1\Assets\Scripts\Game\World\ZoneMapParser.cs → FS1/Assets/Scripts/Game/World/ZoneType.cs

## Hyperedges (group relationships)
- **Network Layer: ClientNetwork + HttpTransport + NetworkSession + NetworkConfig + NetworkEventBus** — clientnetwork_cs, httptransport_cs, networksession_cs, networkconfig_cs, networkeventbus_cs [EXTRACTED 1.00]
- **CMS Abstraction: ICmsProvider + CmsProvider + CmsManager** — icmsprovider_cs, cmsprovider_cs, cmsmanager_cs [EXTRACTED 1.00]
- **Network Packet Interfaces: IC2lPacket + IL2cPacket (god nodes)** — ic2lpacket, il2cpacket, ns_fs1_network_c2l, ns_fs1_network_l2c [EXTRACTED 1.00]
- **DI Setup: ProjectLifetimeScope + VContainer + AccountStore** — projectlifetimescope_cs, vcontainer_di, accountstore_cs [EXTRACTED 1.00]

## Communities

### Community 0 - "C2L Adventure Packets"
Cohesion: 0.01
Nodes (271): AdvChallengeAreaBoss, AdvCreate, AdvEncounterAreaBoss, AdvLose, AdvLoseAreaBoss, AdvMoveTo, AdvStatus, AdvSummonAreaBoss (+263 more)

### Community 1 - "L2C Lobby Packets"
Cohesion: 0.01
Nodes (257): AdvChallengeAreaBoss, AdvCreate, AdvEncounterAreaBoss, AdvLose, AdvLoseAreaBoss, AdvMoveTo, AdvStatus, AdvSummonAreaBoss (+249 more)

### Community 2 - "CMS Batch & Enum Extensions"
Cohesion: 0.01
Nodes (40): EAccountTypeExtensions, EChatCategoryTypeExtensions, EClientCacheJsonExtensions, EClientLanguageExtensions, EClientPlatformExtensions, EConstructCategoryExtensions, EContentTicketTypeExtensions, EFacilityStateExtensions (+32 more)

### Community 3 - "Account Store & Tests"
Cohesion: 0.03
Nodes (29): AccountStore, FS1.Models, BatchModeTest, BootstrapController, FS1.Core, CmsEx, FS1.Cms, CmsExampleUsageTest (disabled) (+21 more)

### Community 4 - "CMS Default Tables"
Cohesion: 0.02
Nodes (50): CmsDefaultFacilityRow, CmsDefaultItemRow, CmsEnumTextRow, CmsFacilityRow, CmsGoodsRow, CmsItemBoxRow, CmsItemRow, CmsManager (+42 more)

### Community 5 - "Island Feature Map Generation"
Cohesion: 0.03
Nodes (41): PlaceholderSprites, FeatureMapGenerator, FS1.Game.World, FS1.Game.World, IslandConfig, FS1.Game.World, IslandData, FS1.Game.World (+33 more)

### Community 6 - "CMS Manager"
Cohesion: 0.03
Nodes (25): ConsoleCommand, GameDebug, PassabilityFileData, ConsoleCommandGridOverlayQV, GameDebug, CopyTextureRenderer, FS1.Game.Ocean.Rendering, FeatureMapData (+17 more)

### Community 7 - "Player & Console Commands"
Cohesion: 0.02
Nodes (41): AutoCharacterMover, FS1.Game.Player, CmsTest, ConsoleCommandGridOverlay, GameDebug, FacilityClickHandler, FS1.Game.World, FS1.Core.Navigation (+33 more)

### Community 8 - "Cheat & DevLogin Packets"
Cohesion: 0.03
Nodes (38): CheatItem, DevLogin, ItemStatus, Ping, ClientNetwork, FS1.Network, Error, LoginClient (+30 more)

### Community 9 - "CMS Default Table Rows"
Cohesion: 0.04
Nodes (31): AddRow(), ClearRows(), FS1.Cms, AddRow(), ClearRows(), FS1.Cms, AddRow(), ClearRows() (+23 more)

### Community 10 - "Navigation & ViewModels"
Cohesion: 0.04
Nodes (17): FS1.Core.Navigation, HudManager, HudViewBase, FS1.Core.Navigation, IHudView, FS1.Views.Main, MainView, FS1.ViewModels.Main (+9 more)

### Community 11 - "Co Common Packets"
Cohesion: 0.03
Nodes (59): AccountSummary, AssumeGuildMasterMsg, ChatChannel, ChatMsg, ClientCacheJson, CombatPreset, ComebackConfig, ComebackServer (+51 more)

### Community 12 - "Game Constants"
Cohesion: 0.05
Nodes (43): AccuracyConstPve, AccuracyConstPvp, AttackAccuracyConst, AttackSpeedCoefficient, AttackSpeedDefault, AttackSpeedMax, BaseStatAccuracyRatio, BattlefieldTimeLimit (+35 more)

### Community 13 - "C2P Protocol Packets"
Cohesion: 0.07
Nodes (20): C2pProtocol, Channels, EC2pTypeExtensions, Fetch, FS1.Network.C2P, IC2pPacket, Join, Leave (+12 more)

### Community 14 - "Network API Documentation"
Cohesion: 0.09
Nodes (30): AccountStore, BootstrapController, ClientNetwork, CmsScriptableObjectImporter, Community 11: Network (ClientNetwork, NetworkEventBus, LoginViewModel), Community 12: Login/Main Views (LoginView, DevLoginCache, MainView), Community 26: HttpTransport + NetworkResponse, Community 27: DI (LifetimeScope, ProjectLifetimeScope) (+22 more)

### Community 15 - "Dev Login Cache"
Cohesion: 0.11
Nodes (6): CacheData, DevLoginCache, FS1.Views.Login, DevLoginForCliTest(), FS1.Views.Login, LoginView

### Community 16 - "Camera Follow"
Cohesion: 0.1
Nodes (6): CameraFollow, FS1.Game.Camera, FS1.Game.Player, ICharacterMover, FS1.Game.Player, PlayerController

### Community 17 - "C2Pf Protocol Packets"
Cohesion: 0.1
Nodes (14): C2pfProtocol, Delete, EC2pfTypeExtensions, FS1.Network.C2Pf, IC2pfPacket, Read, Write, Delete (+6 more)

### Community 18 - "Login View & ReactiveProperty"
Cohesion: 0.16
Nodes (18): ReactiveProperty, DevLoginTest, ItemStatusTest, LoginView, LoginViewModel, MainView, MainViewModel, ClientNetwork (+10 more)

### Community 19 - "CMS Item & Enum Types"
Cohesion: 0.15
Nodes (16): CmsItemRow, CmsItemTable (ScriptableObject), EAccountType, EItemGrade, EItemType, ItemNo, CmsManager, CmsTest (+8 more)

### Community 20 - "Ocean Speed Strategy"
Cohesion: 0.15
Nodes (7): FixedSpeedStrategy, FS1.Game.Ocean, IShipSpeedStrategy, FS1.Game.Ocean, WindCurrentData, FS1.Game.Ocean, WindCurrentSystem

### Community 21 - "ReactiveProperty Base"
Cohesion: 0.18
Nodes (5): IDisposable, FS1.Core.Base, ReactiveProperty, FS1.Core.Base, ViewModelBase

### Community 22 - "CMS Tables"
Cohesion: 0.22
Nodes (7): CmsDefaultFacilityTable, CmsDefaultItemTable, CmsFacilityTable, CmsItemBoxTable, CmsItemTable, FS1.Editor.Cms, TestAssetLoading

### Community 23 - "C2E Protocol Packets"
Cohesion: 0.25
Nodes (5): C2eProtocol, EC2eTypeExtensions, FS1.Network.C2E, IC2ePacket, Status

### Community 24 - "DI Lifetime Scope"
Cohesion: 0.33
Nodes (3): LifetimeScope, FS1.Core.DI, ProjectLifetimeScope

### Community 25 - "CMS Type"
Cohesion: 0.4
Nodes (1): FS1.Cms

### Community 26 - "World Renderer Interface"
Cohesion: 0.4
Nodes (2): FS1.Game.Ocean.Rendering, IWorldRenderer

### Community 27 - "Popup Interface"
Cohesion: 0.5
Nodes (2): FS1.Core.Popup, IPopupView

### Community 28 - "Ship Speed Strategy Interface"
Cohesion: 0.5
Nodes (2): FS1.Game.Ocean, IShipSpeedStrategy

### Community 29 - "Ocean Config Interface"
Cohesion: 0.67
Nodes (2): FS1.Game.Ocean, IOceanConfig

### Community 30 - "Graph Report Metadata"
Cohesion: 0.67
Nodes (3): Corpus Statistics (95 files, 70309 words), Graph Report - FS1 Assets Scripts, Graph Statistics (2143 nodes, 3292 edges, 236 communities)

### Community 31 - "ScriptableObject References"
Cohesion: 0.67
Nodes (3): CmsItemTable, IslandConfig, ScriptableObject (Unity)

### Community 32 - "Tile Type"
Cohesion: 1.0
Nodes (1): FS1.Game.World

### Community 33 - "Zone Type"
Cohesion: 1.0
Nodes (1): FS1.Game.World

### Community 34 - "Ocean Enums"
Cohesion: 1.0
Nodes (1): FS1.Game.Ocean

### Community 35 - "Port Entry Data"
Cohesion: 1.0
Nodes (1): FS1.Game.Ocean.Data

### Community 36 - "CMS Provider Interface"
Cohesion: 1.0
Nodes (2): CmsProvider, ICmsProvider

### Community 37 - "CMS Example Usage"
Cohesion: 1.0
Nodes (0): 

### Community 38 - "CMS Example Usage Tests"
Cohesion: 1.0
Nodes (0): 

### Community 39 - "Account ID"
Cohesion: 1.0
Nodes (1): AccountId

### Community 40 - "User ID"
Cohesion: 1.0
Nodes (1): UserId

### Community 41 - "Item ID"
Cohesion: 1.0
Nodes (1): ItemId

### Community 42 - "Hero ID"
Cohesion: 1.0
Nodes (1): HeroId

### Community 43 - "Channel ID"
Cohesion: 1.0
Nodes (1): ChannelId

### Community 44 - "Server ID"
Cohesion: 1.0
Nodes (1): ServerId

### Community 45 - "Guild ID"
Cohesion: 1.0
Nodes (1): GuildId

### Community 46 - "CMS Example Usage Class"
Cohesion: 1.0
Nodes (1): CmsExampleUsage (commented out)

### Community 47 - "C2E Packet Types"
Cohesion: 1.0
Nodes (1): EC2eType Enum

### Community 48 - "Error Codes"
Cohesion: 1.0
Nodes (1): EErrorCode Enum

### Community 49 - "Network Config"
Cohesion: 1.0
Nodes (1): NetworkConfig (Network API Guide)

### Community 50 - "Network Namespace"
Cohesion: 1.0
Nodes (1): Namespace FS1.Network (Common types)

### Community 51 - "IC2L Packet Interface"
Cohesion: 1.0
Nodes (1): IC2lPacket

### Community 52 - "IL2C Packet Interface"
Cohesion: 1.0
Nodes (1): IL2cPacket

### Community 53 - "CMS Manager Script"
Cohesion: 1.0
Nodes (1): CmsManager

### Community 54 - "Error Community"
Cohesion: 1.0
Nodes (1): Community 25: Error Handling (ErrorInfo, Proto, ErrorInfoHandler)

## Knowledge Gaps
- **296 isolated node(s):** `FS1.Cms`, `FS1.Cms`, `FS1.Cms`, `FS1.Cms`, `FS1.Cms` (+291 more)
  These have ≤1 connection - possible missing edges or undocumented components.
- **Thin community `Tile Type`** (2 nodes): `TileType.cs`, `FS1.Game.World`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Zone Type`** (2 nodes): `ZoneType.cs`, `FS1.Game.World`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Ocean Enums`** (2 nodes): `OceanEnums.cs`, `FS1.Game.Ocean`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Port Entry Data`** (2 nodes): `PortEntry.cs`, `FS1.Game.Ocean.Data`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `CMS Provider Interface`** (2 nodes): `CmsProvider`, `ICmsProvider`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `CMS Example Usage`** (1 nodes): `CmsExampleUsage.cs`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `CMS Example Usage Tests`** (1 nodes): `CmsExampleUsageTest.cs`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Account ID`** (1 nodes): `AccountId`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `User ID`** (1 nodes): `UserId`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Item ID`** (1 nodes): `ItemId`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Hero ID`** (1 nodes): `HeroId`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Channel ID`** (1 nodes): `ChannelId`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Server ID`** (1 nodes): `ServerId`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Guild ID`** (1 nodes): `GuildId`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `CMS Example Usage Class`** (1 nodes): `CmsExampleUsage (commented out)`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `C2E Packet Types`** (1 nodes): `EC2eType Enum`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Error Codes`** (1 nodes): `EErrorCode Enum`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Network Config`** (1 nodes): `NetworkConfig (Network API Guide)`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Network Namespace`** (1 nodes): `Namespace FS1.Network (Common types)`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `IC2L Packet Interface`** (1 nodes): `IC2lPacket`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `IL2C Packet Interface`** (1 nodes): `IL2cPacket`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `CMS Manager Script`** (1 nodes): `CmsManager`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.
- **Thin community `Error Community`** (1 nodes): `Community 25: Error Handling (ErrorInfo, Proto, ErrorInfoHandler)`
  Too small to be a meaningful cluster - may be noise or needs more connections extracted.

## Suggested Questions
_Questions this graph is uniquely positioned to answer:_

- **Why does `ClientNetwork` connect `Cheat & DevLogin Packets` to `Co Common Packets`, `Account Store & Tests`, `Player & Console Commands`?**
  _High betweenness centrality (0.499) - this node is a cross-community bridge._
- **Why does `IC2lPacket` connect `C2L Adventure Packets` to `Cheat & DevLogin Packets`?**
  _High betweenness centrality (0.169) - this node is a cross-community bridge._
- **Why does `IL2cPacket` connect `L2C Lobby Packets` to `Cheat & DevLogin Packets`, `Co Common Packets`?**
  _High betweenness centrality (0.162) - this node is a cross-community bridge._
- **Are the 2 inferred relationships involving `CmsManager` (e.g. with `EItemType` and `CmsScriptableObjectImporter`) actually correct?**
  _`CmsManager` has 2 INFERRED edges - model-reasoned connections that need verification._
- **Are the 49 inferred relationships involving `ToString()` (e.g. with `.ToName()` and `.ToName()`) actually correct?**
  _`ToString()` has 49 INFERRED edges - model-reasoned connections that need verification._
- **What connects `FS1.Cms`, `FS1.Cms`, `FS1.Cms` to the rest of the system?**
  _296 weakly-connected nodes found - possible documentation gaps or missing edges._
- **Should `C2L Adventure Packets` be split into smaller, more focused modules?**
  _Cohesion score 0.01 - nodes in this community are weakly interconnected._