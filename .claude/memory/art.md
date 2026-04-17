---
name: Art Rules
description: FS1 art style, sprite spec, asset pipeline, and references
type: reference
---

# Art Rules

## Art Style

- **View**: 2D quarter-view (isometric) diamond grid + isometric-composed sprites
- **Reference games**: 에브리타운, classic isometric farm-sims (see `FS1/CLIENT_ARCHITECTURE.md` §12 for policy)
- **Tone**: Cute, hand-painted, soft pastel colors
- **Legacy TopDown**: the old "2D top-down orthographic + Pseudo-3D (3/4 view) / Stardew Valley style" policy is deprecated. Code path still works but is not the art target.

## Tile Spec

- Tile: 64x64 px, PPU=64 (1 tile = 1 Unity unit)
- Grid: **isometric diamond grid** (cellSize 1 × 0.5, 2:1 ratio)
- Full spec: `tile_grid_system.md` (`.claude/memory/`)

## Character Spec

- Sprite sheet: 1 sheet per character
- Frame size: 150x162 px, PPU=100
- Mari sheet: 750x648 (5 cols x 4 rows, 19 frames)
- Animation order: idle(3) → walk(6) → walk_back(6) → touch(4)

## Facility/Object Spec

- All facilities: **NxM tile** units, pixel width = tile count x 64px
- No width/height restrictions
- **Footprint (collision) and sprite size are separate**
  - Footprint: base tiles that are impassable (e.g. 2x2)
  - Sprite: can extend above footprint for roof/height (e.g. 2x2 footprint, 2x3 sprite)
  - Characters walk behind the upper portion (Y-sort rendering)
- **Isometric quarter-view composition**: sprites drawn at a 3/4 angle aligned to the isometric diamond grid — front walls and roof visible from the isometric camera angle, diamond-aligned depth

## Island Art Pipeline (AI-Generated)

Two-stage AI-assisted pipeline:

1. **Reference Art Map**: AI generates a detailed island illustration composed for isometric quarter-view (NOT used in-game directly)
   - Shows terrain variety, tree/rock placement, elevation, paths, NPC settlements
   - `reference/stardew_valley/` is **legacy top-down reference** — kept only for feature techniques (e.g. translucent occlusion), not for view style
2. **Claude Analysis → Feature Map**: Claude analyzes the art to extract region types, object densities, elevation
3. **Procedural Generation**: Code uses feature map for tile variants + object spawning

### Ground Tiles
Multiple variants per terrain for natural variety (15+ terrain types). Full spec: `tile_grid_system.md`

### Clearable Objects (Facility System)
Trees, rocks, bushes, tall grass are placed ON TOP of ground tiles as **facilities** (not separate GameObjects).
- Uses existing facility system: footprint/sprite separation, HP, tool interaction
- Player clears with tools (axe, pickaxe, scythe) → flat ground → can build
- Spawn density varies by region (forests 40-60%, meadows 10-20%)
- May regrow on unoccupied tiles over time

### Tree Sprite Sizes

| Tree Type | Width | Height | Note |
|---|---|---|---|
| Palm tree | 192 px | varies | Tight crop, height depends on design |
| Broad-leaf tree | 192 px | varies | Tight crop, height depends on design |
| Pine tree | 128 px | varies | Narrower silhouette, tight crop |

- Width is fixed per type; height is not constrained (tight crop to content)
- All object sprites processed for transparency (white background removed)

### Elevation
4 levels (0=beach, 1=coastal, 2=jungle/grassland, 3=rocky). Slope tiles auto-placed at boundaries. Characters cannot jump.

## AI Image Processing

When using AI-generated images (Gemini, ChatGPT, etc.), **always read** `ai_image_processing.md` first for cropping, background removal, watermark handling, and resizing procedures.

## Asset Sources

- **Original assets**: `reference/nami/art_from_unity/` (isometric quarter-view sprites from previous project)
- These are **already aligned with the current view policy** (isometric quarter-view) — usable as-is, no conversion needed
