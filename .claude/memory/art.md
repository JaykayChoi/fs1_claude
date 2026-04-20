---
name: Art Rules
description: FS1 art style, sprite spec, asset pipeline, and references
type: reference
---

# Art Rules

## Art Style

- **View**: 2D top-down + pseudo-3D (3/4 view) — buildings show roof AND front wall with slight angle; ground is flat rectangular grid
- **Reference games**: Stardew Valley, Hay Day — cozy farm-sim top-down
- **Tone**: Cute, hand-painted, soft pastel colors
- **Archived QuarterView**: the previous isometric diamond grid style is preserved under `*QV.cs` suffix + `MainSceneQV.unity` only. Do NOT author new assets in QV style. See `.omc/plans/topdown-restoration-plan.md` for the pivot history.

## Tile Spec

- Tile: 64x64 px, PPU=64 (1 tile = 1 Unity unit)
- Grid: **isometric diamond grid** (cellSize 1 × 0.5, 2:1 ratio)
- Full spec: `tile_grid_system.md` (`.claude/memory/`)

## Character Spec

- Sprite sheet: 1 sheet per character
- Frame size: 150x162 px, PPU=200
- Mari sheet: 750x648 (5 cols x 4 rows, 19 frames)
- Animation order: idle(3) → walk(6) → walk_back(6) → touch(4)

## Facility/Object Spec

- All facilities: **NxM tile** units, sprite pixel size = `widthTiles × 64` by `depthTiles × 64`
- **TopDown (current):** sprite fills the footprint exactly — no height extension above footprint. 3/4 tilt is baked into the artwork itself (front wall visible at the sprite's bottom edge).
- **Anchor**: pivot `(0.5, 0)` (bottom-center) aligned to the footprint's bottom row center. Full rules: [facility_anchor_convention.md](facility_anchor_convention.md).
- **Y-sort**: characters walk behind buildings whose pivot y is greater (further up on screen).
- **QV archive:** see `facility_anchor_convention.md` for the legacy isometric rule (footprint with height-extended sprite on diamond grid). Do not use for new art.
- **AI prompt template** for new facility sprites: [facility_sprite_prompt_template.md](facility_sprite_prompt_template.md)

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

## Asset Folder Structure

```
FS1/Assets/Resources/Art/
├── UI/
│   ├── Icons/          # HUD button icons (unfold, event, mail, inven, extra-menu, construct)
│   └── Backgrounds/    # UI background images
├── Items/              # Resource/item icons (gold, diamond, pop)
├── Facility/           # Facility & world object sprites
├── Objects/            # Miscellaneous object sprites
├── Map/                # Map-related assets
├── Sections/           # Section/region assets
├── Tiles/              # Ground tile sprites
└── Characters/         # Character sprite sheets
```

- **UI/Icons/**: Button image assets for the HUD top-right and bottom-right buttons
- **Items/**: Resource icons used in the HUD resource row (top-left)
- **Facility/**: Facility sprites (NxM tile footprint, AI-generated, processed per `ai_image_processing.md`)

## Asset Sources

- **Original assets**: `reference/nami/art_from_unity/` (isometric quarter-view sprites from previous project)
- These are **already aligned with the current view policy** (isometric quarter-view) — usable as-is, no conversion needed
