---
name: Facility Anchor Convention
description: Sprite pivot and world-placement rules for facility/object sprites on the active QuarterView isometric grid, plus the archived TopDown rectangular convention.
type: reference
---

# Facility Anchor Convention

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

`SortingLayerName = "GameplayYSort"`, `SpriteSortPoint = Pivot`. Custom Axis `(0, 1, 0)` on the camera sorts by `transform.y` descending — higher world y draws first (behind), lower world y draws last (in front). The facility's pivot at the south vertex means the building draws in front of anything to its north and behind anything to its south. No manual `sortingOrder` math needed for facilities. (PlayerController is an exception — it sets `sortingOrder` manually every frame; see `tile_grid_system.md`.)

### Coordinate transforms

All cell ↔ world conversion goes through `IGridCoordinateService` (scene-scoped, registered in `HomesteadLifetimeScope`). Manual iso math (`(x-y)*0.5`, `wx + 2*wy`, etc.) is forbidden in non-archive code.

| Method | Use |
|--------|-----|
| `WorldToCell(worldPos)` | Mouse/click → grid cell |
| `CellToWorld(cell)` | Cell anchor (south vertex) for facility positioning |
| `CellToCenterWorld(cell)` | Cell center for character/object positioning, hover preview |
| `MakeFootprintBounds(anchor, size)` | Convert (anchor, w×h) to `BoundsInt` for passability ops |
| `WorldAabbToCandidateCellBounds(bounds)` | Sprite AABB → candidate cells (samples 4 corners — iso AABB ≠ rect cell range) |
| `EnumerateCells(bounds)` | Iterate all cells in a `BoundsInt` |

## Archive: TopDown (Rectangle) Convention

TopDown lives under `FS1/Assets/Scripts/Game/World/Archive/*TopDown.cs` files and `IslandScene.unity`, all annotated `[System.Obsolete]`. Do not extend.

- `grid.cellSize = (1, 1, 0)` — square cells.
- `grid.CellToWorld(cell)` returns the bottom-left corner of the cell.
- A facility's anchor cell is the bottom-left tile of the footprint.
- Sprite pivot is bottom-center; world placement uses `CellToWorld(origin) + (Width × cellSize.x × 0.5, 0, 0)` to center the sprite over the footprint.
- `Y-sort` was manual: `sortingOrder = -(int)(transform.position.y * 100)`. The QV-active path replaces this with Custom Axis transparency sort.
- Tree/object spawn used `IslandObjectSpawnerTopDown` and `PassabilityManagerTopDown.Instance` (a singleton MonoBehaviour). Both are archived.

## Quick reference table

| Aspect | QuarterView — current | TopDown — archive |
|--------|------------------------|--------------------|
| `cellSize` | `(1, 0.5, 1)` | `(1, 1, 0)` |
| `CellToWorld(cell)` returns | south vertex of diamond | bottom-left corner of square |
| Anchor cell of footprint | south-most diamond | bottom-left tile |
| Sprite pivot | `(0.5, 0)` bottom-center | `(0.5, 0)` bottom-center |
| World placement | `CellToWorld(origin)` directly | `CellToWorld(origin) + (W*0.5, 0, 0)` |
| Y-sort | Custom Axis `(0, 1, 0)`, automatic | Manual `sortingOrder` from `transform.y` |
| Passability API | DI-injected `PassabilityManager.Block(BoundsInt)` / `Unblock(BoundsInt)` | Static `PassabilityManagerTopDown.Instance.SetBlocked/SetPassable(x, y)` |

## Where this is enforced

- `FS1/Assets/Scripts/Game/World/Homestead/FacilitySpawner.cs` — QV-active.
- `FS1/Assets/Scripts/Game/World/Archive/FacilitySpawnerTopDown.cs` — archive.
- `FS1/Assets/Scripts/Game/World/Homestead/PassabilityManager.cs` — QV-active (pure C#, DI).
- `FS1/Assets/Scripts/Game/World/Archive/PassabilityManagerTopDown.cs` — archive (MonoBehaviour singleton).
- `FS1/Assets/Scripts/Game/World/Coords/GridCoordinateService.cs` — `IGridCoordinateService` implementation (`Lifetime.Scoped`). Namespace `FS1.Game.World.Coords` (avoids collision with `UnityEngine.Grid`).
- `FS1/Assets/Scripts/Game/World/Homestead/FacilityEditController.cs` — edit-mode flow (drag-move uses `grid.CellToWorld`).

## Related

- [tile_grid_system.md](tile_grid_system.md) — full tile/grid spec, coordinate-transform rules, Y-sort rules
- [client.md](client.md) — view-mode policy
- [ai_facility_image_postprocessing.md](ai_facility_image_postprocessing.md) — alpha stripping, crop/fit, footprint inference
