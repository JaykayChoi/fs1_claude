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
- Full spec: `tile_grid_system.md` (project root)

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

## Asset Sources

- **Original assets**: `reference/nami/art_from_unity/` (isometric quarter-view sprites from previous project)
- These need conversion to top-down orthographic before use
