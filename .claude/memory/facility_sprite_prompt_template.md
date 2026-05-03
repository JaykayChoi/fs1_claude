---
name: Facility Sprite Prompt Template (DEPRECATED)
description: TopDown-era AI image-generation prompt template for facility sprites. Not valid for the current QuarterView setup. DO NOT READ for active work.
type: reference
---

> **DEPRECATED — DO NOT READ.** This prompt template was tuned for the TopDown rectangular-grid view (now archived). The active QuarterView setup needs isometric diamond-fitted sprites instead, which require a different prompt. Kept only for revival reference.

# Facility Sprite Prompt Template (TopDown — archive)

This is the working prompt template for generating facility sprites that matched the FS1 TopDown game style.

## Size Policy

**Do not fix the tile footprint before generating.** Generate the sprite first with no size constraint, then decide the footprint by looking at the result. Visual quality comes first — the footprint is fitted to the art, not the other way around. Once the output looks good, infer the tile size from the image and run post-processing.

## When to use
- User asks to generate a new facility / building sprite for the game (hut, house, cottage, factory, shop, etc.).
- Always ask the user for: (1) building type/theme, (2) roof/wall color hint if any, (3) special features (chimney, awning, signage). Footprint is decided after generation.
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
| 2026-04-19 | Small hut, 3×4 | hut / 192×256 / portrait 3:4 / 3 / 4 / warm honey-brown | `reference/daily/260419/Facility_House_1_need_crop.png` → cropped to `FS1/Assets/Resources/Art/Facility/Facility_Hut_1.png` |

## Known-failing variants (do NOT use)

- **Strict 90° overhead ("roof-only")** — produces a pure aerial roof with no door/windows, looks like a map tile not a building. Rejected by user 2026-04-19.
- **Explicit "3/4 view"** keyword alone (without the "slightly angled so the front wall and door are visible" qualifier) → AI drifts into full isometric quarter-view.
- **Mentioning "farm-sim"** without the "top-down 2D" qualifier → AI frequently defaults to isometric Stardew-building look. Always keep both qualifiers together.

## Post-processing after generation

See `.claude/memory/ai_facility_image_postprocessing.md` for the full technique catalog (alpha stripping, tight crop, fit-and-place, footprint inference). Short checklist:

1. **Download** to `reference/daily/<YYMMDD>/` folder for provenance.
2. **Strip background** — AI cannot produce alpha, so the image arrives with a solid white (or painted vignette) background. Use `tools/python/strip_and_fit_facility.py --bg-mode solid-color` for solid white, or `--bg-mode dark-vignette` for painted backgrounds.
3. **Fit** to target pixel size via the same script: `--width WIDTH_PX --height HEIGHT_PX`. Script handles tight-crop + preserve-aspect + bottom-center alignment automatically (pivot convention).
4. **Place** at `FS1/Assets/Resources/Art/Facility/Facility_{Name}_1.png`, following the existing `Facility_<Name>_<Variant>.png` naming convention.
5. **Anchor**: see `.claude/memory/facility_anchor_convention.md` — facility sprites use pivot `(0.5, 0)` (bottom-center), and the **footprint (collision) is typically SMALLER than the sprite bounds** (roof peak extends above the footprint, front decoration may extend below). Inspect the sprite's actual wall base to decide footprint cells.
6. **Register** in `FS1/Assets/CmsRawData/Facility.csv` with `Width × Height` = footprint cells (= collision). The CMS has no separate sprite-size column; sprite PNG dimensions are derived from the asset file and may exceed `Width*64 × Height*64` when the roof peak extends above the footprint.

---

## Example: 2x2 Farm Field Tile (Ground Tile)

Validated 2026-04-21. Note: ground tiles use strict 90° top-down (no 3/4 tilt).

```
A tilled farm field ground sprite for a top-down 2D farming simulation game.
The sprite represents a 2x2 area of farmland, visually divided into 4 equal sections
by subtle soil ridges or furrow edges — not hard borders, just a light natural separation.
The overall piece looks cohesive as one unified field.

Design:
- Tilled tropical soil with neat plow furrow rows
- Warm reddish-brown earth tones with subtle texture variation
- Slightly moist, fertile-looking soil
- Soft hand-painted texture with gentle highlights
- Light natural lines dividing the 4 sections, like low soil ridges

Style:
- Hand-painted 2D game asset
- Stardew Valley / Hay Day inspired cozy aesthetic
- Soft warm colors, slightly stylized
- NOT pixel art, NOT realistic, NOT isometric
- Top-down flat ground view (strictly 90° overhead)

Background:
- Solid pure WHITE (#FFFFFF) background
- No shadows outside tile boundaries
- DO NOT attempt transparent / alpha — produce solid white instead

CRITICAL:
- Strictly top-down 90° overhead view, flat ground only
- No perspective tilt, no 3/4 angle
- Section dividers must be subtle — a gentle ridge or line, not a wall or hard grid
```

---

## Example: Windmill Flour Mill (Facility, size TBD)

Validated 2026-04-21. Footprint decided after seeing the result.

```
A windmill flour mill for a top-down 2D farming simulation game.
Set in a post-apocalyptic Polynesian island world — after an AGI revolution,
volcanic eruptions, and an ice age, survivors rebuilt using local craftsmanship
and tropical materials.

View:
Top-down 3/4 view (Stardew Valley style), slightly angled so the front wall
and entrance are visible. NOT a strict 90-degree top-down view.

The windmill fills about 90% of the canvas, centered.

Design:
- Cylindrical stone tower base made of dark volcanic basalt bricks,
  rough but well-built and sturdy
- Thatched roof cap in dried tropical palm leaves, slightly conical
- Four windmill sails made of sturdy tropical hardwood frames
  with tightly woven palm-fiber cloth panels, clean and well-maintained
- Bright cream-colored sail cloth, slightly sun-bleached but intact and taut
- A small wooden entrance door at the front with a carved Polynesian pattern
- Neatly tied rope rigging connecting the sails to the cap
- A few grain sacks stacked near the base
- Subtle flour dust drifting from a small side vent

Style:
- Storybook illustration style — charming, whimsical, and delightful
- Hand-painted 2D game asset with soft brush strokes and warm colors
- Stardew Valley / Hay Day inspired cozy aesthetic
- Pastel-leaning palette: warm sandy tones, soft greens, creamy whites
- Rounded shapes, gentle curves — everything looks friendly and inviting
- The kind of building a child would draw in a fairy tale
- NOT pixel art, NOT realistic, NOT isometric, NOT grimdark

Lighting:
- Soft warm sunlight from top-left
- Gentle cheerful shadows — nothing harsh or moody

Background:
- Solid pure WHITE (#FFFFFF) background, completely uniform
- No environment, no ground, no grass, no shadow on the ground
- DO NOT attempt transparent / alpha — produce solid white instead

CRITICAL:
- Must show both the stone tower AND the windmill sails prominently
- Slight perspective tilt only — no extreme angle
- Sails should extend above the roofline naturally
- No isometric grid
```

---

## Example: Bakehouse (Facility, size TBD)

Validated 2026-04-21. Footprint decided after seeing the result.

```
A bakehouse for a top-down 2D farming simulation game.
Set in a post-apocalyptic Polynesian island world — after an AGI revolution,
volcanic eruptions, and an ice age, survivors rebuilt using local craftsmanship
and tropical materials.

View:
Top-down 3/4 view (Stardew Valley style) — slightly angled so the front wall
and door are clearly visible at the bottom of the sprite.
The roof is visible from above, but the FRONT WALL WITH DOOR must be
prominently shown — not hidden or too narrow.
NOT isometric. NOT a diamond-grid perspective.

The bakehouse fills about 90% of the canvas, centered.

Design:
- Solid brick walls in warm terracotta-red, neatly laid with visible mortar lines
- A gabled roof with rounded clay roof tiles in warm reddish-brown
- A short wide chimney on the roof with a cheerful puff of white smoke rising
- A wide wooden front door, slightly open — warm golden light spilling out
- A small wooden sign above the door with a carved bread loaf
- Window with a wooden shutter, a fresh loaf cooling on the sill
- Decorative brick arch framing the doorway
- A few baskets of tropical grain or bread rolls near the entrance

Style:
- Storybook illustration style — charming, whimsical, and delightful
- Hand-painted 2D game asset with soft brush strokes and warm colors
- Stardew Valley / Hay Day inspired cozy aesthetic
- Warm pastel palette: terracotta red, golden yellows, creamy whites, sandy browns
- Rounded shapes, gentle curves — everything looks friendly and inviting
- The kind of building a child would draw in a fairy tale
- NOT pixel art, NOT realistic, NOT isometric, NOT grimdark

Lighting:
- Soft warm sunlight from top-left
- Warm golden glow from inside the doorway
- Gentle cheerful shadows — nothing harsh or moody

Background:
- Solid pure WHITE (#FFFFFF) background, completely uniform
- No environment, no ground, no grass, no shadow on the ground
- DO NOT attempt transparent / alpha — produce solid white instead

CRITICAL:
- The front wall and door MUST be clearly visible and readable
- Roof visible from above, front wall below — both prominent
- Slight downward tilt only — no extreme overhead angle
- Absolutely NO isometric diamond perspective
- No isometric grid
```

---

## Example: Wheat Growth Overlay — Stage 1 (Sprouts)

Validated 2026-04-21. Overlay on top of Facility_Cropland. Plants only, no soil. 128×128px.

```
A top-down 2D game sprite of wheat seedlings ONLY — no soil, no ground, no field.
Just the plants themselves on a white background, to be used as an overlay layer.
The sprite covers a 2x2 grid area. Each section shows many tiny green sprouts
densely spread across the area.

Design:
- Many tiny bright green sprouts filling all 4 sections — at least 8-10 per section
- Each sprout is a small pair of leaves or a single short blade
- Sprouts are small and low but numerous, covering the area densely
- NO soil, NO dirt, NO ground texture whatsoever

Style:
- Storybook illustration style — charming and delightful
- Hand-painted 2D game asset, soft warm colors
- Stardew Valley / Hay Day cozy aesthetic
- NOT pixel art, NOT realistic, NOT isometric
- Strictly top-down 90° overhead view

Background:
- Solid pure WHITE (#FFFFFF), completely uniform
- Plants float on white — no ground beneath them
- DO NOT attempt transparent / alpha — produce solid white instead

CRITICAL:
- Strictly top-down 90° overhead view only
- NO soil, NO dirt, NO field, NO ground — plants only
- Sprouts are small but plentiful — stage 1 of 4
```

---

## Example: Wheat Growth Overlay — Stage 2 (Young Plants)

Validated 2026-04-21. Overlay on top of Facility_Cropland. Plants only, no soil. 128×128px.

```
A top-down 2D game sprite of young wheat plants ONLY — no soil, no ground, no field.
Just the plants themselves on a white background, to be used as an overlay layer.
The sprite covers a 2x2 grid area.

Design:
- Young wheat blades, taller and fuller than stage 1, spread across all 4 sections
- Bright to medium green, thin upright blades in clusters
- More leaf mass than stage 1, clearly growing
- NO soil, NO dirt, NO ground texture whatsoever

Style:
- Storybook illustration style — charming and delightful
- Hand-painted 2D game asset, soft warm colors
- Stardew Valley / Hay Day cozy aesthetic
- NOT pixel art, NOT realistic, NOT isometric
- Strictly top-down 90° overhead view

Background:
- Solid pure WHITE (#FFFFFF), completely uniform
- Plants float on white — no ground beneath them
- DO NOT attempt transparent / alpha — produce solid white instead

CRITICAL:
- Strictly top-down 90° overhead view only
- NO soil, NO dirt, NO field, NO ground — plants only
- Clearly bigger than stage 1 but not yet mature — stage 2 of 4
```

---

## Example: Wheat Growth Overlay — Stage 3 (Nearly Mature)

Validated 2026-04-21. Overlay on top of Facility_Cropland. Plants only, no soil. 128×128px.

```
A top-down 2D game sprite of nearly mature wheat plants ONLY — no soil, no ground, no field.
Just the plants themselves on a white background, to be used as an overlay layer.
The sprite covers a 2x2 grid area.

Design:
- Dense tall wheat stalks covering all 4 sections, yellow-green color
- Small wheat heads beginning to form at the tips
- Stalks are tall and closely packed, slightly bending
- NO soil, NO dirt, NO ground texture whatsoever

Style:
- Storybook illustration style — charming and delightful
- Hand-painted 2D game asset, soft warm colors
- Stardew Valley / Hay Day cozy aesthetic
- NOT pixel art, NOT realistic, NOT isometric
- Strictly top-down 90° overhead view

Background:
- Solid pure WHITE (#FFFFFF), completely uniform
- Plants float on white — no ground beneath them
- DO NOT attempt transparent / alpha — produce solid white instead

CRITICAL:
- Strictly top-down 90° overhead view only
- NO soil, NO dirt, NO field, NO ground — plants only
- Nearly full height, transitioning to yellow — stage 3 of 4
```

---

## Example: Wheat Growth Overlay — Stage 4 (Harvest Ready)

Validated 2026-04-21. Overlay on top of Facility_Cropland. Plants only, no soil. 128×128px.

```
A top-down 2D game sprite of fully mature golden wheat ONLY — no soil, no ground, no field.
Just the plants themselves on a white background, to be used as an overlay layer.
The sprite covers a 2x2 grid area.

Design:
- Dense fully grown golden wheat stalks with plump wheat heads at the tips
- Rich warm gold and amber colors, lush and abundant
- Stalks fill all 4 sections completely
- NO soil, NO dirt, NO ground texture whatsoever

Style:
- Storybook illustration style — charming and delightful
- Hand-painted 2D game asset, soft warm colors
- Stardew Valley / Hay Day cozy aesthetic
- Rich golden palette: warm gold, amber, light yellow
- NOT pixel art, NOT realistic, NOT isometric
- Strictly top-down 90° overhead view

Background:
- Solid pure WHITE (#FFFFFF), completely uniform
- Plants float on white — no ground beneath them
- DO NOT attempt transparent / alpha — produce solid white instead

CRITICAL:
- Strictly top-down 90° overhead view only
- NO soil, NO dirt, NO field, NO ground — plants only
- Fully golden and harvest-ready — stage 4 of 4
```

---

## Related
- `.claude/memory/ai_facility_image_postprocessing.md` — alpha stripping, crop/fit, footprint inference techniques
- `.claude/memory/facility_anchor_convention.md` — pivot / CellToWorld placement rules for TopDown rectangular grid (including sprite-vs-footprint separation)
- `.claude/memory/tile_grid_system.md` — full tile/grid spec
- `.claude/memory/art.md` — overall art direction and pipeline
