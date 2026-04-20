---
name: Facility Sprite Prompt Template
description: AI image-generation prompt template for TopDown-view facility sprites. Use when the user asks for a new building/structure sprite.
type: reference
---

# Facility Sprite Prompt Template (TopDown)

This is the working prompt template for generating facility sprites that match the FS1 TopDown game style. It was validated by the user (2026-04-19) after an earlier "strict 90° roof-only" variant produced an unwanted ceiling-only result.

## When to use
- User asks to generate a new facility / building sprite for the game (hut, house, cottage, factory, shop, etc.).
- Always ask the user for: (1) building type/theme, (2) footprint in tiles (width × depth), (3) roof/wall color hint if any, (4) special features (chimney, awning, signage).
- Derive the image resolution from footprint: `imageWidth = widthTiles × 64`, `imageHeight = depthTiles × 64` (PPU=64).
- Follow the **3:4 portrait hint** only when the footprint ratio is actually 3:4; adjust `--ar` to match the real footprint ratio.

## Validated prompt (verbatim, slots shown in `{BRACES}`)

```
A cozy small wooden {BUILDING_TYPE} for a top-down 2D farming simulation game.

View:
Top-down 3/4 view (Stardew Valley style), slightly angled so the front wall and door are visible.
NOT a strict 90-degree top-down view.

Image size: exactly {WIDTH_PX}x{HEIGHT_PX} pixels ({ASPECT_HINT}).
The {BUILDING_TYPE} fills about 90% of the canvas, centered.

Design:
- Small rectangular {BUILDING_TYPE} (about {WIDTH_TILES} tiles wide × {DEPTH_TILES} tiles tall)
- Pitched roof with a visible ridge line
- Wooden shingles in {ROOF_PALETTE}
- Small chimney on the roof
- FRONT WALL is partially visible at the bottom
- A simple wooden door at the front center
- 1–2 small windows with shutters
- Optional small awning above the door
{EXTRA_FEATURES}

Style:
- Hand-painted 2D game asset
- Stardew Valley inspired cozy aesthetic
- Soft pastel colors
- Clean readable shapes, slightly stylized proportions
- NOT pixel art, NOT realistic

Lighting:
- Soft directional light from top-left
- Gentle shadow under the roof eaves

Background:
- Solid pure WHITE (#FFFFFF) background, completely uniform
- Absolutely no environment, no ground, no grass, no path, no shadow on the ground
- DO NOT attempt transparent / alpha — produce solid white instead (alpha will be added in post-processing)

CRITICAL:
- Must show both roof AND front wall
- Slight perspective tilt only (no extreme angle)
- No full top-down roof-only view
- No isometric grid
```

## Slot filling guide

| Slot | How to fill | Example |
|------|-------------|---------|
| `{BUILDING_TYPE}` | hut, cabin, cottage, farmhouse, barn, shed, shop, workshop, windmill | "hut" |
| `{WIDTH_PX}` | `widthTiles * 64` | `192` (for 3 tiles) |
| `{HEIGHT_PX}` | `depthTiles * 64` | `256` (for 4 tiles) |
| `{ASPECT_HINT}` | text hint matching the ratio | "portrait 3:4", "landscape 5:3", "square 2:2" |
| `{WIDTH_TILES}` | numeric footprint width | `3` |
| `{DEPTH_TILES}` | numeric footprint depth | `4` |
| `{ROOF_PALETTE}` | tone per building purpose | "warm honey-brown or soft terracotta" (default); "mossy green" (forester); "slate gray" (stone workshop); "cream and blue" (coastal) |
| `{EXTRA_FEATURES}` | one-line bullets as needed | "- Small sign by the door"; "- Water barrel beside the wall"; "- Smoke rising from chimney" |

## Known-working examples

| Date | Target | Filled slots | Output |
|------|--------|--------------|--------|
| 2026-04-19 | Small hut, 3×4 | hut / 192×256 / portrait 3:4 / 3 / 4 / warm honey-brown | `reference/260419/Facility_House_1_need_crop.png` → cropped to `FS1/Assets/Resources/Art/Facility/Facility_Hut_1.png` |

## Known-failing variants (do NOT use)

- **Strict 90° overhead ("roof-only")** — produces a pure aerial roof with no door/windows, looks like a map tile not a building. Rejected by user 2026-04-19.
- **Explicit "3/4 view"** keyword alone (without the "slightly angled so the front wall and door are visible" qualifier) → AI drifts into full isometric quarter-view.
- **Mentioning "farm-sim"** without the "top-down 2D" qualifier → AI frequently defaults to isometric Stardew-building look. Always keep both qualifiers together.

## Post-processing after generation

See `.claude/memory/ai_image_postprocessing.md` for the full technique catalog (alpha stripping, tight crop, fit-and-place, footprint inference). Short checklist:

1. **Download** to `reference/<YYMMDD>/` folder for provenance.
2. **Strip background** — AI cannot produce alpha, so the image arrives with a solid white (or painted vignette) background. Use `tools/python/strip_and_fit_facility.py --bg-mode solid-color` for solid white, or `--bg-mode dark-vignette` for painted backgrounds.
3. **Fit** to target pixel size via the same script: `--width WIDTH_PX --height HEIGHT_PX`. Script handles tight-crop + preserve-aspect + bottom-center alignment automatically (pivot convention).
4. **Place** at `FS1/Assets/Resources/Art/Facility/Facility_{Name}_1.png`, following the existing `Facility_<Name>_<Variant>.png` naming convention.
5. **Anchor**: see `.claude/memory/facility_anchor_convention.md` — facility sprites use pivot `(0.5, 0)` (bottom-center), and the **footprint (collision) is typically SMALLER than the sprite bounds** (roof peak extends above the footprint, front decoration may extend below). Inspect the sprite's actual wall base to decide footprint cells.
6. **Register** in `FS1/Assets/CmsRawData/Facility.csv` with `Width × Height` = footprint cells (= collision). The CMS has no separate sprite-size column; sprite PNG dimensions are derived from the asset file and may exceed `Width*64 × Height*64` when the roof peak extends above the footprint.

## Related
- `.claude/memory/ai_image_postprocessing.md` — alpha stripping, crop/fit, footprint inference techniques
- `.claude/memory/facility_anchor_convention.md` — pivot / CellToWorld placement rules for TopDown rectangular grid (including sprite-vs-footprint separation)
- `.claude/memory/tile_grid_system.md` — full tile/grid spec
- `.claude/memory/art.md` — overall art direction and pipeline
