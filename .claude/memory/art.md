---
name: Art Rules
description: FS1 art style and AI image pipeline (manual reference — sprite specs and asset folder live in rules/)
type: reference
---

# Art Rules

For tile/sprite specs and Y-sort rules, see `.claude/rules/TILE_GRID.md`. For facility anchor math, see `.claude/rules/FACILITY_ANCHOR.md`. For asset folder policy, see `.claude/rules/CLIENT_RULE.md` (§2 Folder Structure).

## Art Style

- **View**: 2D QuarterView (isometric) — buildings show roof AND front wall on a 2:1 diamond grid
- **Reference games**: Hay Day, classic isometric farm-sim
- **Tone**: Cute, hand-painted, soft pastel colors

## Island Art Pipeline (AI-Generated)

Two-stage AI-assisted pipeline:

1. **Reference Art Map**: AI generates a detailed island illustration (top-down farm-sim style, NOT used in-game directly)
   - Shows terrain variety, tree/rock placement, elevation, paths, NPC settlements
   - `reference/stardew_valley/` is kept only for feature technique reference (e.g. translucent occlusion), not for view style
2. **Claude Analysis → Feature Map**: Claude analyzes the art to extract region types, object densities, elevation
3. **Procedural Generation**: Code uses feature map for tile variants + object spawning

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

When using AI-generated images (Gemini, ChatGPT, etc.), **always read** `.claude/guide/ai_image_processing.md` first for cropping, background removal, watermark handling, and resizing procedures.

## Asset Sources

- **Original assets**: `reference/nami/art_from_unity/` (sprites from previous project — isometric quarter-view style, usable as-is)
