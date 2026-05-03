# Tile & Grid System Specification

## Basic Settings

| Item | Value | Note |
|---|---|---|
| Tile Image Size | **64x64 px** | RGBA, transparent background |
| Pixels Per Unit (PPU) | **64** | 1 tile = 1 Unity unit |
| Grid Cell Size | **1 x 0.5 x 1** (QV active) / **1 x 1** (TopDown archive) | QV = isometric diamond (2:1); TopDown = square |
| Grid Cell Layout | **Isometric** (QV active, `HomesteadScene.unity`) / **Rectangle** (TopDown archive, `IslandScene.unity`) | Static editor-authored tilemaps; no runtime grid switching |
| Camera | **Orthographic** | size = 10 |
| View Style | **QuarterView (Isometric grid) — primary** | TopDown lives under `*TopDown.cs` suffix + `IslandScene.unity` as frozen archive |
| Archive policy | `*TopDown` types carry `[System.Obsolete(...)]` and `#pragma warning disable 618` — do NOT extend; all new features go on QuarterView only |
| Rendering | **Y-sort, Custom Axis (0, 1, 0)** | Sorting layers Ground / GameplayYSort / Foreground / UI; SpriteSortPoint=Pivot; TilemapRenderer.Mode=Individual on Y-sorted tilemaps |

## Coordinate Transform Rules

All cell ↔ world transforms MUST go through `IGridCoordinateService` (`FS1.Game.World`). Manual iso math is forbidden in non-archive code. Verification: `Grep "(x-y)*0.5", "wx + 2*wy"` over `FS1/Assets/Scripts/**/*.cs` excluding `*TopDown.cs` returns 0 matches.

`IGridCoordinateService` API (6 methods):

- `WorldToCell(Vector3) -> Vector3Int`
- `CellToWorld(Vector3Int) -> Vector3`
- `CellToCenterWorld(Vector3Int) -> Vector3` (for snapping spawn / preview positions)
- `WorldAabbToCandidateCellBounds(Bounds, int z = 0) -> BoundsInt` (samples all 4 AABB corners — iso AABB does not map to a rectangle in cell space)
- `MakeFootprintBounds(Vector3Int anchor, Vector2Int size, int z = 0) -> BoundsInt`
- `EnumerateCells(BoundsInt) -> IEnumerable<Vector3Int>`

Scope: `Lifetime.Scoped` per scene. Singleton classes MUST NOT cache the instance past `OnDestroy`.

## Y-sort Rules

- Camera: `transparencySortMode = CustomAxis`, axis `(0, 1, 0)`. Authoritative source is the URP 2D Renderer Data asset (`m_TransparencySortMode = 4`, axis `(0,1,0)`); `CameraTransparencySortSetup` is a runtime safety net.
- Sorting Layers (top-to-bottom draw order): `Ground` < `GameplayYSort` < `Foreground` < `UI`.
- Per-Tilemap settings: visual ground layers may use `TilemapRenderer.Mode = Chunk`; any Y-sorted tilemap MUST use `Mode = Individual`. `TilemapRendererValidator` warns at scene load if violated.
- Per-SpriteRenderer settings: `sortingLayerName = SortingLayerUtil.GameplayYSort`, `spriteSortPoint = SpriteSortPoint.Pivot`. Mari sprite pivot is set to foot-center via the Sprite Editor (the runtime `Sprite.Create` slicing was removed in favor of `Resources.LoadAll<Sprite>` so the editor pivot reaches runtime).

## Character

| Item | Value |
|---|---|
| Sprite Size | 150x162 px (sheet: 750x648, 5 cols x 4 rows) |
| PPU | 200 |
| Size Relative to Tile | ~0.75 x 0.8 tiles |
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

## Related Documents

- [facility_anchor_convention.md](facility_anchor_convention.md) — Sprite pivot + world-placement rules
- [ai_facility_image_postprocessing.md](ai_facility_image_postprocessing.md) — AI image post-processing (alpha stripping, crop/fit, footprint inference)

## Island Design System

### AI Reference Art Pipeline

The island is designed using a two-stage AI-assisted pipeline:

1. **Reference Art Map**: AI generates a detailed island illustration composed for isometric quarter-view (Hay Day / classic isometric farm-sim style)
   - This is NOT used directly in-game — it serves as a visual reference
   - Shows terrain variety, tree/rock placement, elevation, paths, NPC settlements, etc.
   - Style reference: `reference/stardew_valley/` is **legacy top-down** — kept for feature technique reference (translucent occlusion etc.), not for view style targets

2. **Claude Analysis → Feature Map**: Claude analyzes the reference art to extract:
   - Region types (meadow, forest, rocky, beach, water, etc.)
   - Object density per region (dense trees, sparse rocks, etc.)
   - Elevation hints (coastal flat, inland hills, highland cliffs)
   - NPC settlement locations
   - Player starting area

3. **Procedural Generation**: Code uses the feature map to:
   - Assign ground tile variants per region (weighted random)
   - Spawn clearable objects at appropriate densities
   - Place elevation transitions (slopes/stairs)
   - Define player expansion boundaries

### Elevation System

Characters cannot jump. Different terrain heights require stairs/slopes to traverse.

| Area | Elevation | Terrain |
|---|---|---|
| Beach, Dock | 0 | Sand |
| Coastal plains, Player start | 1 | Grass |
| Inland hills, Jungle | 2 | Jungle / Grassland |
| Highlands | 3 | Rocky Terrain |

Slope tiles are auto-placed at elevation boundaries where adjacent tiles differ by 1 level.

### Ground Tiles

Each ground tile is 64x64 px. Multiple variants per terrain type for natural variety.

| Terrain | Variants | Description |
|---|---|---|
| Grass (lush) | 4+ | Dense green grass, default meadow |
| Grass (sparse) | 4+ | Thinner grass, some dirt showing |
| Grass (flowers) | 4+ | Grass with wildflowers (yellow, pink, white) |
| Dirt | 4+ | Bare earth, farm-ready soil |
| Farm soil | 2+ | Tilled dark brown farmland |
| Sand | 4+ | Beach sand with shells, pebbles |
| Rocky ground | 4+ | Stone surface, gravel, cracks |
| Jungle floor | 4+ | Dark green, fallen leaves, ferns, moss |
| Water (shallow) | 4+ | Turquoise, wave ripples, caustics |
| Water (deep) | 4+ | Dark navy, deep wave patterns |
| Dirt path | 4+ | Packed earth walking path |
| Stone path | 2+ | Cobblestone/flagstone path |
| Wood plank | 2+ | Dock/pier wooden boards |
| Cliff edge | 4 dir | Elevation boundary edge (N/S/E/W) |
| Slope/stairs | 4 dir | Walkable elevation transition (N/S/E/W) |

### Terrain Transitions

Where two terrain types meet, transition tiles blend them naturally:
- Grass ↔ Sand (shoreline)
- Grass ↔ Jungle (forest edge)
- Grass ↔ Rocky (highland edge)
- Sand ↔ Water (waterline)
- Water ↔ DeepWater (depth change)

Transitions use RuleTile to auto-select based on neighboring tile types.

### Clearable Objects (Facility System)

Natural obstacles are placed ON TOP of ground tiles as **facilities** (using the existing facility system). This allows them to be interacted with, have HP, and be removed by tools.

| Object | Tile Size | Tool | Drop | Biome |
|---|---|---|---|---|
| Palm tree | 1x1 (sprite 1x2) | Axe | Wood, Coconut | Beach, Coastal |
| Broad-leaf tree | 1x1 (sprite 1x2) | Axe | Wood, Sap | Grassland, Jungle |
| Pine tree | 1x1 (sprite 1x2) | Axe | Wood, Pine cone | Highland |
| Small rock | 1x1 | Pickaxe | Stone | All |
| Medium boulder | 1x1 | Pickaxe | Stone, Ore | Rocky, Highland |
| Large boulder | 2x1 | Pickaxe | Stone, Ore, Gems | Rocky |
| Bush | 1x1 | Axe | Wood, Berries | Grassland, Jungle |
| Tall grass | 1x1 | Scythe | Fiber, Seeds | All land |
| Tree stump | 1x1 | Axe | Wood | All land |
| Fallen log | 2x1 | Axe | Wood | Forest, Jungle |
| Reeds | 1x1 | Scythe | Fiber | Water edge |

**Rules:**
- Objects use footprint/sprite size separation (same as buildings)
- Each object has HP — multiple hits required for larger objects
- Clearing reveals the ground tile underneath → flat ground for building
- Objects may regrow over time on unoccupied, un-built tiles
- Spawn density varies by region (40-60% coverage in forests, 10-20% in meadows)

### NPC Settlements

NPC settlements are NOT rigid zone boundaries. They are small clusters of:
- 1-3 houses (facility objects)
- A small farm plot (tilled soil tiles)
- Optionally a shop stall (facility object)

Scattered around the outer island (5-6 settlements), blending into the natural landscape. NPC count and placement can be adjusted independently of terrain.

### Player Expansion

- Player starts in a small cleared area near the south coast (~8-10% of land)
- Can expand up to 10x initial size by investing resources
- Expansion is defined by region boundaries, NOT by the AI reference image
- Expansion reveals new terrain (with clearable objects to remove before building)

## Passability System

`PassabilityManager` (pure C#, scene-scoped via VContainer) manages tile blocking via a dedicated invisible collider tilemap.

- `Tilemap-Collider` GameObject (child of `Grid`) holds `Tilemap` + `TilemapCollider2D` + `CompositeCollider2D` + static `Rigidbody2D`. No `TilemapRenderer` is added — the collider tilemap is invisible.
- `PassabilityManager.Block(BoundsInt)` writes a blocker `Tile` (`Assets/Art/Tiles/Plains/Isometric/Colliders/ColliderTiles/cube08-a.asset`, wired via `HomesteadLifetimeScope.blockerTile`) into the bounds. `Unblock(BoundsInt)` clears them. Both raise `BlockChanged`.
- `IsPassable(Vector3Int)` simply tests `!colliderTilemap.HasTile(cell)`.
- `FacilitySpawner` calls `Block` for `!IsPassable` facilities; `BuildPlacementService.TryConfirm` calls `Block` after a placement is confirmed; `FacilityEditController` calls `Unblock` on entering edit mode and `Block` on exit.
- `ObjectSpawner` (trees/rocks/grass) does NOT block — these are visual decoration only to avoid invisible blockers under user-walkable cells.
- The map perimeter is painted with the same blocker tile in `Tilemap-Collider` to bound Mari to the play area.

### Blocking Tile Spec

The blocker `Tile` asset must use a 64×64 px sprite at PPU=64 with `colliderType = Tile.ColliderType.Grid`. A 1×1 px PPU=1 tile produces zero collision because the composite collider ignores its near-zero geometry.

## Character Collider

- **Type**: CircleCollider2D
- **Radius**: 0.25 units
- **Offset**: `(0, -0.6)` — positioned at the character's feet
- Keeps the collision point at ground level, consistent with the foot pivot used for Y-sort

## Implementation Gotchas

### Sorting Layers
- Setting `sortingLayerName` to a layer that doesn't exist in `ProjectSettings/TagManager.asset` (`m_SortingLayers`) makes sprites completely invisible with no error. `TilemapRendererValidator` warns at scene load if any of `Ground / GameplayYSort / Foreground / UI` are missing.

### TilemapRenderer Mode for Y-sort
- Any tilemap on `GameplayYSort` MUST set `TilemapRenderer.mode = Individual`. The default `Chunk` mode batches tiles into a single mesh and breaks per-tile Y-sort. `TilemapRendererValidator` warns at scene load when violated.

### Character Collider Placement
- The `CircleCollider2D` must sit at the character's feet (offset `-0.6` from the sprite-renderer center) so collision aligns with the foot-pivot Y-sort reference. A center-placed collider produces collision a tile away from where the player visually stands.

### Sprite Pivot vs Runtime Slicing
- The Sprite Editor `.meta` pivot only takes effect when Unity itself slices the sprite. Manual `Sprite.Create(..., new Vector2(...))` ignores the asset pivot. Mari's frames are loaded via `Resources.LoadAll<Sprite>("Art/Characters/SDNPCAnim_Mari")` so the editor-set foot pivot reaches the runtime sprite.

### Tilemap Residual Data
- Tile data lives in the scene file. Repainting code must `ClearAllTiles()` first; stale tiles from previous edits otherwise persist after scene load.

### Iso Diamond Overlays
- Square overlay sprites (e.g. legacy `GreenBox32`/`RedBox32`) misalign on iso cells. Use diamond-shaped 64×32 sprites with pivot `(0.5, 0.5)` (e.g. `GreenIsoBox`/`RedIsoBox`) so each overlay matches a single iso cell exactly.
