---
paths:
  - "FS1/Assets/Scripts/Game/World/Homestead/**/*.cs"
  - "FS1/Assets/Content/Homestead/Art/Facility/**"
---

# Facility Anchor Convention

Sprite pivot and world-placement rules for facility/object sprites on the QuarterView isometric grid.

## Active: QuarterView (Isometric)

`HomesteadScene.unity` uses an isometric grid (`cellSize = (1, 0.5, 1)`). Multi-tile facilities are anchored at their footprint's bottom (south) vertex.

### Footprint data

- Stored as `(originCell, widthTiles, depthTiles)` in CMS where `originCell` is the south-most cell of the diamond footprint.
- Footprint occupies cells `(originCell.x .. originCell.x + widthTiles - 1, originCell.y .. originCell.y + depthTiles - 1)`. In iso, increasing `x` moves NE and increasing `y` moves NW; `originCell` is the southernmost cell of the resulting diamond shape.

### World placement

Given `originCell = (cx, cy)`, Unity `grid.cellSize = (1, 0.5, 1)`:

```
worldPos = grid.CellToWorld(originCell);
```

`grid.CellToWorld` on an isometric grid returns the **bottom (south) vertex** of the anchor cell's diamond. Because an iso footprint diamond narrows to a single point at the south regardless of dimensions, no width-dependent offset is needed:

- 1×1 facility at `(0, 0)` → sprite foot at world `(0, 0, 0)`.
- 2×2 facility at `(0, 0)` → sprite foot also at world `(0, 0, 0)` (south corner of cell `(0,0)`, which is the southernmost vertex of the 4-cell diamond footprint).

The sprite's `(0.5, 0)` pivot ends up at `worldPos`, so the sprite's bottom-center sits at the south vertex of the footprint and extends upward and laterally to cover the diamond.

### Animator vs static sprite fallback

`FacilitySpawner` pre-loads all facility art at scene init via `IAssetLoader.TryLoadCachedAsync` (Addressables group `Art_Facility`, short alias = `{Sprite}`). `SpawnFacility` then resolves the visual from cache in this order:
1. `controllerCache[Sprite]` — if a `.controller` asset is registered, attach an `Animator` and play it (clip frames swap automatically).
2. Else `spriteCache[Sprite]` — static sprite from the imported `.png`.
3. Else `FS1.Core.Utility.PlaceholderSprites.For(code)` — runtime-generated tinted iso diamond placeholder.

### CMS data model (authoritative)

`FS1/Assets/Editor/CmsRawData/Facility.csv`:

| Column | Meaning |
|--------|---------|
| `Width` | Footprint width in cells (collision width) |
| `Height` | Footprint depth in cells (collision depth) |
| `Sprite` | Sprite or animator-controller asset name under `FS1/Assets/Content/Homestead/Art/Facility/` (no extension); also the Addressables short alias |
| `IsPassable` | Whether characters can walk over the footprint cells |
| `IsMovable` | Whether the user can long-press to enter edit mode and move/keep/remove the facility |

There is no separate "sprite size" column. `Width × Height` = footprint = collision; that is the single source of truth for placement math. The sprite PNG dimensions are independent and may exceed `Width*64 × Height*64` — extra pixels above the footprint represent roof/canopy that visually extends beyond the collision area while still respecting Y-sort.

### Engine flow

1. `FacilitySpawner` reads CMS `Width × Height` for each facility entry.
2. Spawns the facility prefab via `IObjectResolver.Instantiate(facilityPrefab, facilityRoot)`.
3. Sets sprite/Animator. SpriteRenderer uses `sortingLayerName = "GameplayYSort"` and `spriteSortPoint = SpriteSortPoint.Pivot`.
4. Positions: `instance.transform.position = grid.CellToWorld(anchor)` where `anchor = (PosX, PosY, 0)`.
5. If `!IsPassable`, calls `passability.Block(grid.MakeFootprintBounds(anchor, (Width, Height)))` to mark the cells impassable on the collider tilemap.
6. If `IsMovable && State >= Placed`, attaches `BoxCollider2D` (sized from `SpriteRenderer.bounds`) + `FacilityClickHandler` for long-press edit-mode entry.

### Y-sort

`SortingLayerName = "GameplayYSort"`, `SpriteSortPoint = Pivot`. Custom Axis `(0, 1, 0)` on the camera sorts by `transform.y` descending — higher world y draws first (behind), lower world y draws last (in front). The facility's pivot at the south vertex means the building draws in front of anything to its north and behind anything to its south. No manual `sortingOrder` math needed for facilities. (PlayerController is an exception — it sets `sortingOrder` manually every frame.)

### Coordinate transforms

All cell ↔ world conversion goes through `IGridCoordinateService` (scene-scoped, registered in `HomesteadLifetimeScope`). Manual iso math (`(x-y)*0.5`, `wx + 2*wy`, etc.) is forbidden.

| Method | Use |
|--------|-----|
| `WorldToCell(worldPos)` | Mouse/click → grid cell |
| `CellToWorld(cell)` | Cell anchor (south vertex) for facility positioning |
| `CellToCenterWorld(cell)` | Cell center for character/object positioning, hover preview |
| `MakeFootprintBounds(anchor, size)` | Convert (anchor, w×h) to `BoundsInt` for passability ops |
| `WorldAabbToCandidateCellBounds(bounds)` | Sprite AABB → candidate cells (samples 4 corners — iso AABB ≠ rect cell range) |
| `EnumerateCells(bounds)` | Iterate all cells in a `BoundsInt` |

### Sprite Import Settings (.meta)

Every facility sprite under `Content/Homestead/Art/Facility/` MUST use these import settings:

| Setting | Value | Unity .meta key |
|---------|-------|-----------------|
| Sprite Mode | Single | `spriteMode: 1` |
| Pivot | Bottom Center | `alignment: 7` |
| Sprite Pivot | (0.5, 0) | `spritePivot: {x: 0.5, y: 0}` |
| Pixels Per Unit | pixels-per-tile | `spritePixelsToUnits: 64` (1×) or `128` (2×) |

**PPU = the sprite's pixels-per-tile, NOT a fixed 64.** The world footprint must stay `Width × Height` tiles, so `texturePixels / PPU = footprintTiles` on each axis. A W×D facility uses a `(W·PPU)×(D·PPU)` canvas:
- **1× resolution** → PPU **64** (3×3 → 192×192, 3×4 → 192×256).
- **2× resolution** (for detailed art that looks muddy at 1×) → PPU **128** (3×3 → 384×384). `Facility_Brewery` uses this.

If you double the canvas without doubling PPU, the building renders 2× oversized in-world. Verify with `LoadAssetAtPath<Sprite>(path).bounds.size` — it must equal `(Width, Height)` world units.

`FacilitySpawner` places `transform.position` at `grid.CellToWorld(anchor)` — the south vertex of the anchor cell. A center pivot (`alignment: 0`, Unity's default) shifts the sprite upward by half its height, causing it to straddle 4 tiles instead of anchoring at the correct cell's bottom vertex.

After importing new facility sprites, verify the `.meta` file. Unity defaults to `alignment: 0` + PPU 100 — both must be overridden to match the project convention (alignment 7, pivot (0.5,0), PPU = pixels-per-tile).

To prepare floorless-cottage facility art (crop + grass-yard inset + correct canvas/PPU) and apply these import settings in one verified step, use the post-processing pipeline: `tools/python/facility_postprocessing_v2.py` (workflow in `tools/python/FACILITY_POSTPROCESSING_V2.md`).

## Where this is enforced

- `FS1/Assets/Scripts/Game/World/Homestead/FacilitySpawner.cs`
- `FS1/Assets/Scripts/Game/World/Homestead/PassabilityManager.cs` (pure C#, DI)
- `FS1/Assets/Scripts/Game/World/Coords/GridCoordinateService.cs` — `IGridCoordinateService` implementation (`Lifetime.Scoped`). Namespace `FS1.Game.World.Coords` (avoids collision with `UnityEngine.Grid`).
- `FS1/Assets/Scripts/Game/World/Homestead/FacilityEditController.cs` — edit-mode flow (drag-move uses `grid.CellToWorld`).
