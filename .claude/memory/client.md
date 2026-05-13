---
name: Unity Client Rules
description: FS1/ Unity client architecture, conventions, and work rules
type: feedback
---

# Unity Client Rules (FS1/)

## Basic Info

- **Engine:** Unity 6 (C#)
- **Architecture:** MVVM with an Application layer (View / ViewModel / Application Service / Application State / Store)
- **DI:** VContainer (BootstrapScene + DontDestroyOnLoad pattern)
- **UI:** UI Toolkit (Screen UI) + UGUI (World Space UI)
- **Async:** UniTask

## Network Framework

- Details: [project_client_network.md](project_client_network.md)
- Architecture: `NetworkClientBase` (abstract, `Network/Core/`) + `ILobbyClient` / `LobbyClient` (`Network/Clients/`) per server channel
- Layer: HTTP POST + JSON via Newtonsoft.Json (`HttpTransport`) + `NetworkEventBus` for Store subscriptions
- DI-only — never resolve concrete `LobbyClient` or use a service locator
- Communicates with lobbyd (default `localhost:9001`); future channels: pushd, gateway

## Tile & Sprite Rules

- Tile size: **64x64 px**, PPU=64 (1 tile = 1 Unity unit)
- All facilities/objects: **NxM tile** units, pixel width = tile count × 64px
- Footprint (collision) and sprite size are separate: sprite extends above footprint for height
- Character: sprite sheet per character, PPU=200 (Mari: 150x162 px)

## Asset Folder Policy

Folder layout is **domain-first, type-second**. `Content/` is the umbrella for all Addressables-loaded assets, partitioned by domain (`Shared`, `Login`, `Homestead`, `Ocean`); each domain subdivides into `Art/` and `Data/` as needed.

| Loaded by | Folder | Notes |
|---|---|---|
| C# `IAssetLoader.LoadAsync` (Addressables) | `FS1/Assets/Content/<Domain>/{Art,Data}/...` | Asset must be registered in an Addressables group |
| USS `url(...)` static reference | `FS1/Assets/Resources/Art/UI/` | Convention only — USS url accepts any project path |
| Inspector `[SerializeField]` only | Either; prefer `FS1/Assets/Content/<Domain>/` | GUID-based reference is location-agnostic |
| Editor-only data (CSV etc.) | `FS1/Assets/Editor/` | Unity excludes `Editor/` from player builds |

Domains:
- `Content/Shared/` — assets used across multiple scenes (HUD item icons, GameConfig)
- `Content/Login/` — LoginScene assets
- `Content/Homestead/` — HomesteadScene assets (BoundaryFence, Characters, Facility, FacilityEdit, Tiles)
- `Content/Ocean/` — OceanScene assets (Art: tileset/ship sprites; Data: bytes/SO/csv)

New code-loaded assets must live under `Content/<Domain>/` and be registered in Addressables. `Resources/` is reserved for USS `url()` targets and the few legacy Inspector wire-up assets — do not add new `Resources.Load` callsites.

Addressables groups are independent of folder paths — group names (`Art_Fences`, `OceanMap`, `Config` etc.) reflect build/release units, not folder structure.

## View-Mode

- **Active**: QuarterView. Primary scene `HomesteadScene.unity` (Unity Isometric grid, `cellSize=(1, 0.5, 1)`). Bare-named gameplay code: `TilemapBuilder`, `PassabilityManager`, `FacilitySpawner`, `ObjectSpawner`, `GridCoordinateService`, `PlacementInputBinder`, `FacilityEditController`, `FacilityEditTileOverlay`, `FacilityClickHandler`.
- **Archived**: TopDown. `IslandScene.unity` + `*TopDown.cs` files annotated `[System.Obsolete]` and wrapped with `#pragma warning disable 618`. Compilable but not extended. `IslandLifetimeScope.cs` is intentionally not renamed to preserve `IslandScene.unity` MonoScript reference.
- **Coordinate transforms**: only via `IGridCoordinateService`. See `tile_grid_system.md`.
- **Scene allowlist**: `ProjectLifetimeScope.OnSceneLoaded` triggers persistent HUD on `IslandScene` / `OceanScene` / `HomesteadScene`.
- **Auto-mode pathfinding**: continuous-steer Rigidbody2D toward target world position; collider tilemap blocks at impassable boundaries. No path planner; Mari can stick on collider concavities by design.
- **Facility positioning**: footprint's bottom vertex sits at the anchor cell's world position via `grid.CellToWorld(anchor)`. For iso, the diamond narrows to a point at the south, so size-dependent offsets are unnecessary regardless of footprint dimensions.
- **Facility-Edit feature**: long-press an owned movable facility (or click while BuildCatalog is open) to enter edit mode. `FacilityEditController` (DI-injected `PassabilityManager` + `TilemapBuilder` + `FacilitySpawner`) shows a per-cell green/red iso overlay on the footprint; `Ground` sorting layer keeps it behind facilities. Drag uses `grid.CellToWorld` for new position. Per-cell `IsCellBlocked` check (each cell shown independently).
- **ObjectSpawner trees/rocks/grass**: visual decoration only. They do not call `passability.Block` to avoid invisible blockers under user-walkable cells.

## References

- [EDITOR_TESTING.md](../EDITOR_TESTING.md) — Editor smoke test guide (Bootstrap → Login → HomesteadScene → Movement)
- [tile_grid_system.md](tile_grid_system.md) — Iso grid / coordinate / passability
- [ocean_system.md](ocean_system.md) — Ocean world map
- [facility_anchor_convention.md](facility_anchor_convention.md) — Facility iso anchor math

## Work Rules

- **Before client testing or editing test flows: read `.claude/EDITOR_TESTING.md` first.**
- **If client work changes architecture** (folder structure, DI registration, new patterns, navigation, etc.), **update `.claude/rules/CLIENT_RULE.md`** to match. The doc must always reflect the actual codebase.
- Architecture: MVVM + VContainer + UI Toolkit.
