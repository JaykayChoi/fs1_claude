---
paths:
  - "FS1/Assets/Scripts/Game/World/**/*.cs"
  - "FS1/Assets/Scripts/Game/Player/**/*.cs"
  - "FS1/Assets/Scripts/Game/Camera/**/*.cs"
---

# Tile & Grid System Specification

## Basic Settings

| Item | Value | Note |
|---|---|---|
| Tile Image Size | **64x64 px** | RGBA, transparent background |
| Pixels Per Unit (PPU) | **64** | 1 tile = 1 Unity unit |
| Grid Cell Size | **1 x 0.5 x 1** | Isometric diamond (2:1) |
| Grid Cell Layout | **Isometric** (`HomesteadScene.unity`) | Static editor-authored tilemaps |
| Camera | **Orthographic** | size = 10 |
| View Style | **QuarterView (Isometric grid)** | |
| Rendering | **Y-sort, Custom Axis (0, 1, 0)** | Sorting layers per §Y-sort Rules below (draw order, back→front); SpriteSortPoint=Pivot; TilemapRenderer.Mode=Individual on Y-sorted tilemaps |

## Coordinate Transform Rules

All cell ↔ world transforms MUST go through `IGridCoordinateService` (`FS1.Game.World.Coords`). Manual iso math (`(x-y)*0.5`, `wx + 2*wy` etc.) is forbidden. The `Coords` namespace exists because `Grid` collides with the Unity built-in `UnityEngine.Grid` component.

`IGridCoordinateService` API (6 methods):

- `WorldToCell(Vector3) -> Vector3Int`
- `CellToWorld(Vector3Int) -> Vector3`
- `CellToCenterWorld(Vector3Int) -> Vector3` (for snapping spawn / preview positions)
- `WorldAabbToCandidateCellBounds(Bounds, int z = 0) -> BoundsInt` (samples all 4 AABB corners — iso AABB does not map to a rectangle in cell space)
- `MakeFootprintBounds(Vector3Int anchor, Vector2Int size, int z = 0) -> BoundsInt`
- `EnumerateCells(BoundsInt) -> IEnumerable<Vector3Int>`

Scope: `Lifetime.Scoped` per scene. Singleton classes MUST NOT cache the instance past `OnDestroy`.

## Y-sort Rules

- Camera: `transparencySortMode = CustomAxis`, axis `(0, 1, 0)`. Authoritative source is the URP 2D Renderer Data asset (`m_TransparencySortMode = 3`, axis `(0,1,0)`); `CameraTransparencySortSetup` is a runtime safety net.
- Sorting Layers (draw order, back→front): `Ground` < `CloudOverlay` < `GameplayYSort` < `Foreground` < `UI`. (The `Objects` layer also exists in TagManager but is currently unused.)
- Per-Tilemap settings: visual ground layers may use `TilemapRenderer.Mode = Chunk`; any Y-sorted tilemap MUST use `Mode = Individual`. `TilemapRendererValidator` warns at scene load if violated.
- Per-SpriteRenderer settings: `sortingLayerName = SortingLayerUtil.GameplayYSort`, `spriteSortPoint = SpriteSortPoint.Pivot`. Mari sprite pivot is set to foot-center via the Sprite Editor; the runtime loads sliced sub-sprites via `IAssetLoader.LoadAllAsync<Sprite>` so the editor pivot reaches runtime.
- **PlayerController exception**: Mari uses an additional manual `sortingOrder` override every frame — `sortingOrder = -(Mathf.RoundToInt(footY * 100))` where `footY = transform.position.y - 0.08f` (sprite pivot is 16px above bottom at PPU=200, so visual feet are 0.08 world units below transform.position). Facilities and objects rely solely on the CustomAxis transparency sort; the player uses this explicit integer sort on top of it.
- **CloudOverlay exception**: the homestead fog/cloud tilemap renders on the `CloudOverlay` sorting layer, which sits BELOW `GameplayYSort` (a flat Chunk overlay, NOT per-tile Y-sorted), so facilities/player/objects always draw above the cloud while it still covers unexplored ground. Invariant: **nothing on `GameplayYSort` may sit on a clouded cell** (it would draw over the cloud). The deliberate exception is the ship-arrival moving ship (`ShipApproachAnimator`), rendered on `CloudOverlay` below the cloud's `sortingOrder` so it stays hidden over clouded sea and emerges at the cleared dock.

## Character

| Item | Value |
|---|---|
| Sprite Size | 150x162 px (sheet: 750x648, 5 cols x 4 rows) |
| PPU | 200 |
| Management | 1 sprite sheet per character |

## Camera Visible Area (Orthographic Size = 10)

`HomesteadScene` uses an iso grid (`cellSize = (1, 0.5, 1)`). At orthographic size = 10 the camera spans 20 world units vertically; one iso cell occupies 0.5 world units in y, so ~40 cell-rows are visible. Horizontal cell count depends on aspect ratio (each cell occupies 1 world unit in x, but cells stagger).

| Resolution | World units (W × H) | Approx visible cells (NE × NW diagonals) |
|---|---|---|
| 1920x1080 (16:9) | ~35.6 × 20 | ~36 × 40 |
| 1080x1920 (9:16, mobile portrait) | ~11.25 × 20 | ~12 × 40 |

## 64x64 Tile Size Rationale

1. **GPU Optimization**: Power of 2 (2^6), efficient texture memory alignment
2. **Detail vs Performance Balance**: 32px lacks detail, 128px is excessive for mobile memory
3. **PPU Mapping Convenience**: PPU=64 -> 1 tile = 1 unit for intuitive coordinate calculation
4. **Atlas Efficiency**: 256 tiles at 64x64 = fits in a single 1024x1024 atlas

## Facility/Object Sprite Specification

**Rules:**
- All facilities are created in **NxM tile** units
- Pixel width = tile count x 64px
- No width/height restrictions
- **Footprint (collision) and sprite size are separate:**
  - Footprint: base tiles that are impassable
  - Sprite: can extend above footprint for roof/height
  - Characters walk behind the upper portion via Y-sort rendering

**Examples:**

| Facility | Footprint (tiles) | Sprite Size (tiles) | Sprite Pixels |
|---|---|---|---|
| Fence | 1x1 | 1x1 | 64x64 |
| Long Fence | 5x1 | 5x1 | 320x64 |
| Well | 2x2 | 2x2 | 128x128 |
| Glasshouse | 2x2 | 2x3 | 128x192 |
| Large Barn | 5x2 | 5x3 | 320x192 |
| Main Building | 3x3 | 3x4 | 192x256 |

## Homestead Owned Area Coordinate Rules

### Map Size

`HomesteadScene` always generates the full map at:

```
HomesteadConfig.MapSideLengthInTiles × HomesteadConfig.MapSideLengthInTiles
```

### Owned Area Side Length

```
ownedAreaSideLength = HomesteadInitialOwnedAreaSideLengthInTiles + Σ(TileExpansion[1..ExpansionCount].ExpansionTileLength)
```

The side length is the initial length plus the SUM of each expansion step's `ExpansionTileLength` (steps can differ per row — it is not a fixed-step multiplication). Authority: `OwnedAreaService.CurrentSideLength` / `OwnedAreaService.SumExpansionTileLength` (`FS1/Assets/Scripts/Game/World/Homestead/OwnedAreaService.cs`), which sums CMS `TileExpansion` rows `No=1..ExpansionCount` via `ICmsProvider.GetTileExpansion`. Do not inline this formula elsewhere — read it from `OwnedAreaService` so a future per-step data change can't silently desync a copy.

**Expansion-count state chain**: CMS `TileExpansion` rows (per-step `ExpansionTileLength`) → `AccountStore.HomesteadExpansionCount` (`FS1/Assets/Scripts/Models/AccountStore.cs`, updated from `L2C.ExpandTile`) → `RuntimeHomesteadMapConfig.ExpansionCount` (`FS1/Assets/Scripts/Game/World/Homestead/RuntimeHomesteadMapConfig.cs`, the `IHomesteadMapConfig` composite that reads `ExpansionCount` live from `AccountStore` while the static map-band fields come from the `HomesteadConfig` asset) → `OwnedAreaService` (reads `IHomesteadMapConfig.ExpansionCount`, lazily recomputes `CurrentBounds` when it changes).

All units are **tile counts per side**.

### Coordinate System

- Bottom-left corner of the full map = `(0, 0)`
- A 200×200 map spans `x = 0~199`, `y = 0~199`

### Owned Area Origin Calculation

The reference area is the **center 100×100 region** of the full map.

```csharp
maxOwnedAreaSideLength = 100;

baseOriginX = (HomesteadConfig.MapSideLengthInTiles - maxOwnedAreaSideLength) / 2;
baseOriginY = (HomesteadConfig.MapSideLengthInTiles - maxOwnedAreaSideLength) / 2;

ownedAreaOriginX = baseOriginX + (maxOwnedAreaSideLength - ownedAreaSideLength) / 2;
ownedAreaOriginY = baseOriginY;
```

**Expansion direction:** The owned area does NOT expand toward the bottom-right (sea). It expands on the other 3 sides — left, top-left, top.  
As a result, `ownedAreaOriginX` decreases as expansion grows, while `ownedAreaOriginY` stays fixed.

### Reference Test Cases

Conditions: `HomesteadMapSideLengthInTiles=200`, `InitialOwnedAreaSideLength=20`. With the current CMS `TileExpansion` data, all 20 step rows carry the same `ExpansionTileLength=4`, so each expansion count adds a uniform 4 tiles per side:

| HomesteadExpansionCount | ownedAreaSideLength | ownedAreaOrigin | x range   | y range    |
|------------------------:|--------------------:|-----------------|-----------|------------|
| 0                       | 20                  | `(90, 50)`      | `90~109`  | `50~69`    |
| 1                       | 24                  | `(88, 50)`      | `88~111`  | `50~73`    |
| 2                       | 28                  | `(86, 50)`      | `86~113`  | `50~77`    |
| 3                       | 32                  | `(84, 50)`      | `84~115`  | `50~81`    |
| 4                       | 36                  | `(82, 50)`      | `82~117`  | `50~85`    |

At `HomesteadExpansionCount=20` (all CMS rows applied), the owned area reaches `MaxOwnedAreaSideLength=100`: `ownedAreaSideLength=100`, `ownedAreaOrigin=(50, 50)`, `x range=50~149`, `y range=50~149`. If the CMS per-step values ever stop being uniform, recompute from `OwnedAreaService.SumExpansionTileLength` rather than trusting this table.

## Passability System

`PassabilityManager` (pure C#, scene-scoped via VContainer) manages tile blocking via a dedicated invisible collider tilemap.

- `Tilemap-Collider` GameObject (child of `Grid`) holds `Tilemap` + `TilemapCollider2D` + `CompositeCollider2D` + static `Rigidbody2D`. No `TilemapRenderer` is added — the collider tilemap is invisible.
- `PassabilityManager.Block(BoundsInt)` writes a blocker `Tile` (`Assets/Content/Homestead/Art/Tiles/Plains/Isometric/Colliders/ColliderTiles/cube08-a.asset`, wired via `HomesteadLifetimeScope.blockerTile`) into the bounds. `Unblock(BoundsInt)` clears them. Both raise `BlockChanged`.
- `IsPassable(Vector3Int)` simply tests `!colliderTilemap.HasTile(cell)`.
- `FacilitySpawner` calls `Block` for `!IsPassable` facilities; `BuildPlacementService.TryConfirm` calls `Block` after a placement is confirmed; `FacilityEditController` calls `Unblock` on entering edit mode and `Block` on exit.
- The map perimeter is painted with the same blocker tile in `Tilemap-Collider` to bound Mari to the play area. (Manually painted in the editor — not enforced by runtime code.)

### Blocking Tile Spec

The blocker `Tile` asset (`cube08-a.asset`) must have `colliderType = Tile.ColliderType.Grid`. A 1×1 px PPU=1 tile produces zero collision because the composite collider ignores its near-zero geometry.

## Character Collider

- **Type**: CircleCollider2D
- **Radius**: 0.05 units
- **Offset**: `(0, -0.3)` — positioned at the character's feet
- Keeps the collision point at ground level, consistent with the foot pivot used for Y-sort

## Implementation Gotchas

### Sorting Layers
- Setting `sortingLayerName` to a layer that doesn't exist in `ProjectSettings/TagManager.asset` (`m_SortingLayers`) makes sprites completely invisible with no error. `TilemapRendererValidator` warns at scene load if any of `Ground / GameplayYSort / Foreground / UI` are missing.

### TilemapRenderer Mode for Y-sort
- Any tilemap on `GameplayYSort` MUST set `TilemapRenderer.mode = Individual`. The default `Chunk` mode batches tiles into a single mesh and breaks per-tile Y-sort. `TilemapRendererValidator` warns at scene load when violated.

### Character Collider Placement
- The `CircleCollider2D` must sit at the character's feet (offset `-0.3` from the sprite-renderer center) so collision aligns with the foot-pivot Y-sort reference. A center-placed collider produces collision a tile away from where the player visually stands.

### Sprite Pivot vs Runtime Slicing
- The Sprite Editor `.meta` pivot only takes effect when Unity itself slices the sprite. Manual `Sprite.Create(..., new Vector2(...))` ignores the asset pivot. Mari's frames are loaded via `IAssetLoader.LoadAllAsync<Sprite>("SDNPCAnim_Mari")` (Addressables `Art_Characters` group, sheet at `Content/Homestead/Art/Characters/SDNPCAnim_Mari.png`) so the editor-set foot pivot reaches the runtime sprite.

### Tilemap Residual Data
- Tile data lives in the scene file. Repainting code must `ClearAllTiles()` first; stale tiles from previous edits otherwise persist after scene load.

### Iso Diamond Overlays
- Square overlay sprites (e.g. legacy `GreenBox32`/`RedBox32`) misalign on iso cells. Use diamond-shaped 64×32 sprites with pivot `(0.5, 0.5)` (e.g. `GreenIsoBox`/`RedIsoBox`) so each overlay matches a single iso cell exactly.
