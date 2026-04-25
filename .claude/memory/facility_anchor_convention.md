---
name: Facility Anchor Convention
description: Sprite pivot and world-placement rules for facility/object sprites on TopDown rectangular grid. Also documents the legacy QV (isometric) convention for archive reference.
type: reference
---

# Facility Anchor Convention

## Context

When FS1 used the QuarterView isometric grid, a multi-tile facility was anchored by the **bottom vertex** of its front-most diamond cell, and sprite pivots were tuned to that vertex.

After the switch back to TopDown (Rectangle grid, `cellSize = (1, 1, 0)`), the anchor convention is different because:
- Unity's `Tilemap.CellToWorld(cell)` returns the **bottom-left corner** of the cell for Rectangle layout (not a vertex like iso does).
- Footprint cells are axis-aligned squares, not diamonds, so "bottom vertex" has no meaning.
- The sprite has no isometric height extension — its pixel dimensions match the footprint exactly (width_tiles × 64 px by depth_tiles × 64 px).

This document is the single source of truth for where a facility sprite is anchored and how `FacilitySpawner` positions it.

## TopDown (Rectangle) Convention — CURRENT

### Footprint data
- Stored as `(originCell, widthTiles, depthTiles)` where **`originCell` is the bottom-left tile of the footprint**.
- Footprint occupies cells `(originCell.x .. originCell.x + widthTiles - 1, originCell.y .. originCell.y + depthTiles - 1)`. That is: x grows rightward on screen, y grows upward on screen (toward "behind" in topdown 3/4 view).

### Sprite pivot
- Pivot is `(0.5, 0)` — **bottom-center of the sprite texture** (in Unity pixel-space: `(spriteWidth * 0.5, 0)`).
- Rationale: pivot-at-foot keeps Y-sort correct (character standing just south of the building renders in front; character north of the building renders behind), and matches the character's own `(0, -0.6)` foot offset pattern.

### World placement
Given `originCell = (cx, cy)`, `widthTiles = w`, `depthTiles = d`, Unity `grid.cellSize = (sx, sy, 0) = (1, 1, 0)`:

```
worldPos.x = grid.CellToWorld(originCell).x + w * sx * 0.5   // center-x of footprint
worldPos.y = grid.CellToWorld(originCell).y                   // bottom edge of footprint
worldPos.z = 0
```

The sprite's `(0.5, 0)` pivot ends up at `worldPos`, so the sprite's bottom-edge sits flush with the bottom edge of the bottom row of footprint cells, and its horizontal center aligns with the footprint's horizontal center.

This matches the simplified code in `FS1/Assets/Scripts/Game/World/FacilitySpawner.cs` (post-TopDown restoration, Step 4).

### CMS data model (authoritative)

The Facility CMS (`FS1/Assets/CmsRawData/Facility.csv`) defines each facility with just these placement-relevant fields:

| Column | Meaning |
|--------|---------|
| `Width` | Footprint width in tiles — **this is the collision width** |
| `Height` | Footprint depth in tiles — **this is the collision depth** |
| `Sprite` | Sprite asset name under `FS1/Assets/Resources/Art/Facility/` (no extension) |
| `IsPassable` | Whether characters can walk over the footprint cells |

**There is no separate "sprite size" column.** `Width × Height` = footprint = collision; that is the single source of truth for placement math. The sprite PNG dimensions are independent and **may exceed `Width*64 × Height*64`** — extra pixels above the footprint represent roof that visually extends beyond the collision area.

### Sprite pixel dimensions (sprite PNG may be larger than footprint)
For a facility with CMS `Width × Height` tiles:
```
footprintWidthPx  = Width  * 64     (PPU = 64, 1 tile = 64 px)
footprintHeightPx = Height * 64
```
The sprite PNG **width is typically** `Width * 64` (no lateral overhang needed for most buildings). The sprite PNG **height may exceed** `Height * 64` when the building has a pitched roof whose peak rises above the wall base — the extra pixels render above the footprint without affecting collision.

Example: the `Facility_House_1` row has `Width=3, Height=3, Sprite=Facility_House_1`. The PNG file is `192 × 256 px` (3 × 4 tiles visual) but only the bottom `192 × 192 px` (3 × 3 tiles) corresponds to collision cells. The top `64 px` is the roof peak, visually extending above the footprint into the tile space north of the house, rendered behind any character there via Y-sort.

### How the engine places it
1. `FacilitySpawner` reads CMS `Width × Height` → claims that many cells starting from the facility's origin cell (bottom-left of footprint).
2. Spawns the sprite GameObject with pivot `(0.5, 0)` at `worldPos = CellToWorld(origin) + (Width * 0.5, 0, 0)`.
3. The sprite's bottom edge is flush with the footprint's bottom edge. Any PNG pixels above row `Height*64 - 1` (measured from the PNG's own bottom) automatically render above the footprint with no extra bookkeeping — Unity's SpriteRenderer + Y-sort handles it.
4. `PassabilityManager` blocks exactly the `Width × Height` footprint cells unless `IsPassable=TRUE`.

This is the same "footprint ≠ sprite PNG bounds" pattern the QV archive uses — only the exact pixel-height extension differs per building. See `.claude/memory/art.md` Facility/Object Spec and `.claude/memory/ai_facility_image_postprocessing.md` for how to derive `Width × Height` from a generated sprite.

### Occupied-cell enumeration (for passability / placement checks)
```
for ix in [0 .. w-1]:
  for iy in [0 .. d-1]:
    occupiedCell = (cx + ix, cy + iy)
```
All occupied cells are marked impassable in `PassabilityManager` on facility spawn, and unmarked on demolish.

### Y-sort
`sortingOrder = -(int)(transform.position.y * 100)`, where `transform.position.y` equals the facility's pivot y (bottom of footprint). Higher y (building placed further north on the map) → lower sortingOrder → renders behind objects with lower y. Same formula as character Y-sort (see `tile_grid_system.md`).

### Visual diagram (footprint 3×4, anchor at bottom-left cell `A`)

```
World y (up)
 ^
 |    +----+----+----+
 |    | .  | .  | .  |  cy+3 (top/back row)
 |    +----+----+----+
 |    | .  | .  | .  |  cy+2
 |    +----+----+----+
 |    | .  | .  | .  |  cy+1
 |    +----+----+----+
 |    | A  | .  | .  |  cy   (bottom/front row — contains origin cell A at cx)
 |    +----+----+----+
 |     cx  cx+1 cx+2
 +------------------------> World x (right)

Pivot (0.5, 0) sits at the bottom-center of the footprint:
  pivotWorldX = CellToWorld((cx, cy)).x + 1.5 * 1.0 = (cx + 1.5) in world units
  pivotWorldY = CellToWorld((cx, cy)).y            = cy          in world units
```

## Legacy QuarterView (Isometric) Convention — ARCHIVE ONLY

Only applies to code paths inside `*QV.cs` files and `MainSceneQV.unity`. DO NOT use for new TopDown work.

- `grid.cellSize = (1, 0.5, 0)` — isometric diamond, 2:1 ratio.
- `grid.CellToWorld(cell)` returns the **bottom vertex** of the diamond cell.
- A facility's anchor cell is the **front-most diamond** of its footprint (the one closest to the camera).
- Sprite pivot was bottom-center of the sprite texture, aligned to that bottom vertex.
- Sprites were authored with **height extension** above the footprint (e.g. 2×2 footprint with 2×3 sprite) to simulate 3D roof/walls.
- World placement (per pre-restoration `FacilitySpawner.cs:161`): `CellToWorld(anchor)` directly, no horizontal shift — because the bottom vertex of the anchor diamond is already the horizontal center of the footprint diamond.

If you find yourself needing this convention, you are editing QV-archived code. Stop and verify that the TopDown counterpart is the correct target instead.

## Quick reference table

| Aspect | TopDown (Rectangle) — current | QV (Isometric) — archive |
|--------|-------------------------------|---------------------------|
| `cellSize` | `(1, 1, 0)` | `(1, 0.5, 0)` |
| `CellToWorld(cell)` returns | bottom-LEFT corner of square cell | bottom VERTEX of diamond cell |
| Anchor cell of footprint | bottom-left tile | front-most diamond |
| Sprite pivot (Unity) | `(0.5, 0)` — bottom-center | `(0.5, 0)` — bottom-center |
| Sprite pixel width | `widthTiles × 64` | `widthTiles × 64` |
| Sprite pixel height | `depthTiles × 64` (no extension) | `depthTiles × 64` **plus** optional height extension for roof |
| World X shift at spawn | `+ width × cellSize.x × 0.5` | no shift (vertex already center) |
| World Y shift at spawn | `0` (pivot is at bottom) | `0` |

## Where this is enforced in code

- `FS1/Assets/Scripts/Game/World/FacilitySpawner.cs` — TopDown: direct CellToWorld + width-based x-center shift.
- `FS1/Assets/Scripts/Game/World/FacilitySpawnerQV.cs` — QV archive: iso diamond vertex anchor.
- `FS1/Assets/Scripts/Game/World/IslandObjectSpawner.cs` — same TopDown pattern for spawned objects (trees, rocks, bushes).
- `FS1/Assets/Scripts/Game/World/PassabilityManager.cs` — consumes occupied-cell set per the convention above.

## Related
- `.claude/memory/facility_sprite_prompt_template.md` — AI prompt template for generating facility sprites
- `.claude/memory/ai_facility_image_postprocessing.md` — alpha stripping, crop/fit, footprint inference techniques
- `.claude/memory/tile_grid_system.md` — full tile/grid spec
- `.omc/plans/topdown-restoration-plan.md` — architecture decision context
