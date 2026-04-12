---
name: Art Rules
description: FS1 art style, sprite spec, asset pipeline, and references
type: reference
---

# Art Rules

## Art Style

- **View**: 2D top-down orthographic grid + Pseudo-3D sprites
- **Reference games**: Stardew Valley, RPG Maker style
- **Tone**: Cute, hand-painted, soft pastel colors

## Tile Spec

- Tile: 64x64 px, PPU=64 (1 tile = 1 Unity unit)
- Grid: orthographic square grid (NOT isometric diamond)
- Full spec: `tile_grid_system.md` (`.claude/memory/`)

## Character Spec

- Sprite sheet: 1 sheet per character
- Frame size: 150x162 px, PPU=100
- Mari sheet: 750x648 (5 cols x 4 rows, 19 frames)
- Animation order: idle(3) → walk(6) → walk_back(6) → touch(4)

## Facility/Object Spec

- All facilities: **NxM tile** units, pixel width = tile count x 64px
- No width/height restrictions
- **Footprint (collision) and sprite size are separate** (Stardew Valley style)
  - Footprint: base tiles that are impassable (e.g. 2x2)
  - Sprite: can extend above footprint for roof/height (e.g. 2x2 footprint, 2x3 sprite)
  - Characters walk behind the upper portion (Y-sort rendering)
- **3/4 perspective**: front wall visible + roof from slight overhead angle + slight side depth

## Island Art Pipeline (AI-Generated)

Two-stage AI-assisted pipeline:

1. **Reference Art Map**: AI generates a detailed Stardew Valley-style island illustration (NOT used in-game directly)
   - Shows terrain variety, tree/rock placement, elevation, paths, NPC settlements
   - Reference images: `reference/stardew_valley/`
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
- These need conversion to top-down orthographic before use
