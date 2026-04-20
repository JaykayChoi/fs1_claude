# Tile & Grid System Specification

## Basic Settings

| Item | Value | Note |
|---|---|---|
| Tile Image Size | **64x64 px** | RGBA, transparent background |
| Pixels Per Unit (PPU) | **64** | 1 tile = 1 Unity unit |
| Grid Cell Size | **1 x 1** (TopDown) / **1 x 0.5** (QV archive) | TopDown = square; QV = isometric diamond (2:1) |
| Grid Cell Layout | **Rectangle** (TopDown) / **Isometric** (QV archive) | Authored at scene level; `RuntimeGridSwitcher` deleted |
| Camera | **Orthographic** | size = 10 |
| View Style | **2D TopDown (Rectangle grid) — primary** | QuarterView lives under `*QV.cs` suffix + `MainSceneQV.unity` as frozen archive (2026-04-19) |
| Archive policy | `*QV` types carry `[System.Obsolete(...)]` and `#pragma warning disable 618` — do NOT extend; all new features go on TopDown only |
| Rendering | **Y-sort** | Characters walk behind upper portion of buildings |

## Character

| Item | Value |
|---|---|
| Sprite Size | 150x162 px (sheet: 750x648, 5 cols x 4 rows) |
| PPU | 200 |
| Size Relative to Tile | ~0.75 x 0.8 tiles |
| Management | 1 sprite sheet per character |

## Camera Visible Area (Orthographic Size = 10)

Tile counts below are **isometric cells** (diamonds at cellSize 1 × 0.5). Because the isometric cell is half-height, vertical cell count roughly doubles compared to the old square grid.

| Resolution | Horizontal (cells) | Vertical (cells) |
|---|---|---|
| 1920x1080 (16:9) | ~35.6 | 40 |
| 1080x1920 (9:16, mobile portrait) | ~11.25 | 40 |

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

- [ground_map_system.md](ground_map_system.md) — How to change ground map image or resize the map
- [facility_anchor_convention.md](facility_anchor_convention.md) — Sprite pivot + world-placement rules for TopDown rectangular grid (and QV archive)
- [facility_sprite_prompt_template.md](facility_sprite_prompt_template.md) — AI image-generation prompt template for TopDown facility sprites
- [ai_image_postprocessing.md](ai_image_postprocessing.md) — AI image post-processing (alpha stripping, crop/fit, footprint inference)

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

PassabilityManager manages tile blocking for water, objects, and buildings via a dedicated collider tilemap layer.

- **Water tiles**: marked impassable at the tilemap level
- **Objects/buildings**: footprint tiles written to the collider tilemap on spawn/placement
- **Collider tilemap**: a separate invisible tilemap layer with TilemapCollider2D + CompositeCollider2D used exclusively for physics blocking
- Passability is updated dynamically when clearable objects are removed or buildings are placed/demolished

### Changing Map Size

> **Rule: `islandWidth` and `islandHeight` MUST be multiples of 4 (e.g. 60, 64, 68).**
>
> **Why:** `IslandSectionRenderer.BuildSections()` uses integer division `tilesPerCol = mapWidth / gridCols` with `gridCols = 4`. When `mapWidth` is not divisible by 4, the 4 sections cover fewer world units than `mapWidth`, while `halfW = mapWidth/2` stays at the full value. Result: the rendered map image is shifted (e.g. `mapWidth=62` → sections span −31 to +29 instead of ±31, shifting center to (−1, −1)). The passability grid stays centered at (0, 0), so collision visibly drifts right/up relative to the map.
>
> **How to apply:** when editing `islandWidth`/`islandHeight` in `MainScene.unity` (`IslandTilemapBuilder` component) or procedural fallbacks, pick values from `{..., 56, 60, 64, 68, 72, ...}`. Also update `FLAT_WORLD_W`/`FLAT_WORLD_H` in `tools/python/generate_passability.py` to the same value before regenerating `passability.json`.

### Passability Grid Size Limit

> **Rule: passability grid dim ≤ ~2 × islandWidth (empirical per-map max).**
>
> **Why:** Unity's `TilemapCollider2D` on an iso layout (`cellSize 1×0.5`) exhibits a wrap-around bug at a grid-size threshold that depends on map size. Tested safe maxes: `islandWidth=60 → grid 120`, `islandWidth=64 → grid 148`. Above the threshold, tiles at the upper-right of the iso diamond visually relocate to the lower-left. Confirmed reproducible even with `CompositeCollider2D` removed, so the bug is in `TilemapCollider2D` or `Tilemap` core.
>
> **How to apply:** pick the passability grid size conservatively (`2 × islandWidth` or slightly more if empirically verified). Full details, investigation, and alternative approaches documented in `unsolved_problem/iso_tilemap_collider_wrap_bug.md`.

### Unblocking Tiles Under Objects (Dock, Bridge, etc.)

Objects placed over water (dock, future bridge) need their iso cells unblocked so the player can walk on them.

- `IslandTilemapBuilder.UnblockDockTiles()` runs after `BlockImpassableTiles()` in `BuildIsland()`
- Finds `GameObject.Find("Dock")`, gets `SpriteRenderer.bounds` (world-space AABB), converts AABB corners to iso cell coords via `gx = wx + 2·wy`, `gy = −wx + 2·wy`, then iterates the cell bounding box and calls `pm.SetPassable()` for cells whose world centers lie inside the AABB
- **Do NOT treat world-space bounds coordinates as iso cell indices directly** — that creates a misaligned diamond-shaped passable hole far from the Dock (historic bug, fixed 2026-04-19)
- Any new walkable-over-water object should follow the same pattern: find by name, get world AABB, convert to iso cells

## Y-Sort Rendering

Characters and objects use Y-sort to simulate depth in the isometric quarter-view composition.

- **sortingOrder** is set manually: `sortingOrder = -(int)(y * 100)`
- Character uses **foot position** as Y reference (not center): offset applied at `(0, -0.6)` relative to sprite center
- Facilities/objects sort by their bottom tile's Y coordinate
- Higher Y value (further up the screen) = lower sort order = rendered behind lower objects

## Character Collider

- **Type**: CircleCollider2D
- **Radius**: 0.25 units
- **Offset**: `(0, -0.6)` — positioned at the character's feet
- Keeps the collision point at ground level, consistent with Y-sort foot reference

## Implementation Gotchas

Lessons learned during tile system development. Reference when modifying tile/object/collision code.

### Y-Sort
- `TransparencySortMode.CustomAxis` was unreliable (flickering, incorrect ordering). **Use manual sortingOrder instead.**
- Character and objects must use the same sortingOrder formula. Character uses foot position offset.

### Sorting Layers
- Setting `sortingLayerName` to a layer that doesn't exist in Unity's TagManager makes sprites **completely invisible** with no error. Always verify the layer exists in ProjectSettings/TagManager.asset (`m_SortingLayers`).

### Blocking Tile Spec (PassabilityManager)
- Blocking tiles for CompositeCollider2D must be **64x64 px, PPU=64** with `colliderType = Tile.ColliderType.Grid`.
- Using 1x1 px PPU=1 results in zero collision — the composite collider ignores it.

### Character Collider Placement
- Collider must be at **feet position** (offset -0.6), not sprite center. Center-placed collider causes collision 1 tile away from where the player visually is.

### Tilemap Residual Data
- Changing tilemap code doesn't clear tiles saved in the scene file. Always call `ClearAllTiles()` at the start of `BuildIsland()` to prevent stale data from previous builds.

### Object Spawning Near Water
- Water tiles are blocked by PassabilityManager. Objects spawned on adjacent land tiles create impassable pockets.
- Trees must check `HasBlockedNeighbor()` before spawning to avoid placing near water edges.
- `SpawnAt()` checks `PassabilityManager.IsBlocked()` to skip water tiles entirely.

### Tree Spacing
- Trees reserve 4 adjacent tiles in `occupiedTiles` to guarantee at least 1-tile gap. Without this, trees form impassable walls.
- 2-pass spawning in each region: trees first (with adjacency reservation), then rocks/grass/debris.
