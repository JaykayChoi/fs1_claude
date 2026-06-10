---
name: Homestead Coast Tile Redesign
description: Session handoff — homestead ground/coast tile art redesign (grass→sage, solid sand/sea, the tile-seam root causes, the Python pipeline, and version map v0/v1/v2)
type: reference
---

# Homestead Coast Ground Tile Redesign — Handoff

Redesign of the homestead ground (the isometric `CoastIsometric` tiles) to a soft
cottagecore look. Grass was the original goal; it grew to cover the whole coast
(grass → sand → sea + foam). This file is a context handoff (history + decisions
kept intentionally, by request) so work can resume after a context compact.

## Version map (user-defined reference screenshots)

- **v0** — state BEFORE this session (the shipped original). Screenshot
  `Pictures/Screenshots/스크린샷 2026-06-03 175526.png`. Original `CoastIsometric`
  art: saturated green grass, warm tan sand, cyan/blue water + white foam. Each tile
  is a 3D iso block (diamond top + soil/water sidewall) with per-tile shading detail.
  Visible tile-edge "lines" (two causes — see below).
- **v1** — **CURRENT (chosen — "option 3").** Screenshot `…184737.png` (now also
  with foam). Grass = new sage; sand & sea = **original MEDIAN colors, flat/uniform**;
  **foam kept**; **zero tile lines**. The sand/sea lose their fine per-tile detail
  (flattened) but that was barely visible at game zoom. This is what is on disk.
- **v2** — the "match the reference game" variant (NOT current). Screenshot
  `…181210.png`. Grass sage; sand = light reference tan `(218,188,136)`; sea = bright
  reference sky-blue `(139,215,253)` solid; foam dropped.
- **v0_1** — TRIED then REJECTED. New sage grass + EXACT original sand/sea/foam +
  Uncompressed. Fixed the compression dashes but the iso-block diamond-EDGE lines
  remained (only reduced by overscan, not eliminated). Rejected in favor of v1.

## Current state (v1) — exactly what is on disk

`FS1/Assets/Content/Homestead/Art/Tiles/CoastIsometric/tile_1..18.png` (512×333,
PPU 512, pivot (0.5,0.2312)), all set to **Uncompressed RGBA32** in their `.meta`:

| Tiles | Terrain | v1 content |
|------|---------|-----------|
| 1–4 | Grass | NEW sage `ai2` grass, uniform (color-matched to `195,201,129`) |
| 5–6 | GrassSand | NEW sage grass half + flat sand `(198,166,109)` half |
| 7–10 | Sand | flat `(198,166,109)` (original median) |
| 11–14 | SandSea | flat sand `(198,166,109)` + flat water `(155,188,196)` + **foam kept** + iso wave dashes |
| 15–18 | Sea | flat water `(155,188,196)` + **sparse iso wave dashes** |

Uniform tops (zero lines) using the ORIGINAL median colors; foam preserved. All 18
uncompressed. **Sea wave dashes**: the flat water looked too plain, so the sea pass
draws sparse white wave-cap dashes oriented along the iso 2:1 diagonal (slope -0.5,
so they read as lying on the tilted water plane — NOT screen-horizontal like a
top-view game). They are drawn on a transparent overlay (water stays opaque),
deterministically scattered per tile (no grid), only on flat sea water. Kept the
SUBTLE setting (WAVES_PER_TILE=6, len 20–30, alpha 80/140/220) — a bolder variant was
tried and rejected.

To rebuild v1 from a clean checkout: run all three passes in order —
`process_coast_grass_tiles.py` → `process_coast_sand_tiles.py` →
`process_coast_sea_tiles.py` — then set all 18 tiles to Uncompressed RGBA32 and
reimport. Targets are baked into the scripts (sand 198,166,109; sea 155,188,196).

## The chronic "lines between tiles" — TWO independent root causes

This was the hardest part. BOTH must be fixed or lines remain:

1. **DXT texture compression.** Tiles imported as `AutomaticCompressed` → block
   artifacts at the high-contrast diamond edges → dashed seams. These appear ONLY
   in-engine (an exact offline pixel composite is clean). **Fix: Uncompressed
   RGBA32** on all 18 tiles' import settings.
2. **Iso-block diamond-EDGE content.** The tiles have a darker edge along the
   diamond silhouette (the 3D-block side/edge); between the light sand/sea tops it
   shows as thin diamond-grid lines. Compression-independent and visible even at
   EXACT integer placement offline (so it is content, not rendering, and NOT a
   center gradient — tile centers are flat). The original game had this too; it was
   masked when the tops were dark/busy. Verified by direct comparison: the NEW grass
   tessellates perfectly clean while the untouched ORIGINAL sand/sea show the lines.
   **Fix: regenerate the top as a UNIFORM surface** (flat color fill + seam-guard
   overscan), exactly how the grass pipeline builds a clean diamond. Edge-extend +
   overscan alone (keeping the original textured top) only REDUCES the lines, not
   eliminates — full removal needs the uniform top.

Uncompressed alone leaves the edge grid (this is why reverting to original art
brought lines back); uniform-but-compressed leaves the dashes. The clean result
needs BOTH: Uncompressed + uniform top.

### Structural trade-off (decided)

On this iso-block tilemap you cannot keep BOTH the original fine per-tile detail
(pebbles/ripples) AND get zero edge lines — a clean edge needs a uniform top.
Decision: **option 3** — flatten sand/sea to their original MEDIAN colors (uniform,
zero lines) and KEEP the foam (sparse white marks don't grid). Fine pebble/ripple
detail is sacrificed; at game zoom it was barely visible anyway.

## Other hard-won learnings / gotchas

- **Solid-fill by REGION, not by color.** Keying the fill on "tan" left dark/gray
  pebble pixels unfilled → dark dots. Fill the whole top-face geometrically (full
  sand) or by terrain-exclusion (blend tiles), so every pixel including pebbles is
  covered.
- **MEDIAN, not MEAN, for the target color.** The mean is dragged dull/gray by dark
  depth/shadow/pebble pixels; the median is the perceived dominant color. (Sand mean
  193,161,107 looked dull; median 198,166,109 matches v0. Sea mean 141,171,178 was
  gray; median 155,188,196 is the right soft cyan.)
- **Iso geometry**: diamond top face = rhombus N(256,0) E(512,128) S(256,256)
  W(0,128); sidewall hangs below. cell→screen for a faithful offline tessellation:
  `+x → (+256,-128)`, `+y → (-256,-128)`, sprite pivot at px (256,256), draw
  back-to-front (high x+y first).
- **A faithful offline tessellation matches in-engine exactly** (use it for fast
  iteration) — EXCEPT the compression artifact, which is GPU-side only.
- **PIL pipeline traps** (all caused black/dark seam pixels until fixed):
  - `Image.rotate(90/180/270, BICUBIC)` pads the margin with black → use
    `transpose(ROTATE_*)` for 90° turns.
  - Out-of-bounds `crop` pads with black → clamp crop origin to the source size.
  - Non-premultiplied `resize` of an RGBA with transparent-black corners bleeds black
    into the diamond's AA edge → fill the rotated corners with grass color BEFORE
    resizing.
  - `reskin` must read the shell from the **clean backup**, never the previous
    output, or artifacts accumulate (idempotency).
- **Visual ground tilemap is decoupled from passability** (`Tilemap-Collider` is
  separate), so reskinning the visual tiles does not affect collision.

## Structural trade-off (why v1 is flat)

On a per-cell iso tilemap with solid terrains you can pick **two of three**:
{smooth surface, organic per-tile detail, no grid}. v0 had detail → it grids.
v1 chose smooth + no-grid → uniform color (original detail/gradient/pebbles/ripples
removed; foam and sparse marks are fine because high-freq sparse features don't grid).
A truly continuous look (like a non-tiled reference image) is impossible without
re-architecting the ground rendering away from per-cell diamonds.

## Architecture facts

- Ground render = isometric diamond `Tilemap` (`HomesteadScene.unity`, baked). Tile→
  terrain in `SettlementRuleBasedTileMapBuilder.ResolveTileId`: grass `1+hash%4`
  (1–4), grasssand `5+x%2` (5–6), sand `7+x%4` (7–10), sandsea `11+x%4` (11–14),
  sea `15+hash%4` (15–18).
- `CoastIsometric/TileCatalog.asset` maps tileId → `TileBase`. Each grass variant is
  painted on ~7400 cells in the baked scene.

## Pipeline scripts (`tools/python/`)

- `process_coast_grass_tiles.py` — grass 1–6. Projects `ai2.png` onto the iso
  diamond, color-matches to sage `(195,201,129)`, 4 variants, seam-guard. Recolors
  only grass-green pixels (keeps sand on blend tiles). Reads from backup.
- `process_coast_sand_tiles.py` — sand on 5–14. Solid-fills the sand surface to
  `(198,166,109)` by mode (`full` geometric / `grasssand` ¬green / `sandsea`
  ¬blue¬foam). Reads backup for 7–14, current for 5–6 (keep grass).
- `process_coast_sea_tiles.py` — water on 11–18. Fills blue water (`b>r`) to
  `(155,188,196)`; keeps foam (white) and sand. Reads backup for 15–18, current for
  11–14 (keep sand).
- Sources: `reference/ai_img/tiles/{ai2.png, reference_game_sand_tile.png,
  reference_game_sea_tile.png}`. Clean originals: `reference/ai_img/tiles/_backup_original/`.
- Re-run order if regenerating: grass → sand → sea. After editing PNGs, set/keep
  Uncompressed RGBA32 and reimport.

## Decision journey (history, condensed)

1. Goal: grass floor → soft cottagecore pastel. Deep-interview locked: keep 3D iso
   block format; deliver an AI prompt for a FLAT seamless texture, author does the
   iso projection/tiling in Python.
2. Grass iterations: busy → over-soft/flat/bright → quilting (a per-variant
   brightness multiplier was itself a checker; removed). Learned the grid is
   structural to per-cell tiles (the original tiles grid too).
3. User supplied references: `reference_game_tile.png`, then `grass_uniform.png`,
   then `ai2.png` (final grass — uniform fine texture → no grid).
4. Fixed a long chain of black/seam bugs (the PIL traps above).
5. Extended to sand (solid), then sea (solid, foam dropped) = the v2 reference-color
   look.
6. User asked to revert sand/sea to original color + restore foam. Lines came back →
   discovered the SECOND cause (per-tile gradient) layered on the compression cause.
7. Fixed with Uncompressed + uniform flatten; used median (not mean) for correct
   color; foam kept = v1.
8. Tried **v0_1** (exact original sand/sea + new grass + Uncompressed). Compression
   dashes gone, but the iso-block diamond-EDGE lines remained. Diagnosed via offline:
   the lines are content at the diamond edges (not gradient — centers are flat); the
   new grass is clean only because its top is freshly regenerated as a uniform
   diamond. Edge-extend + overscan reduced but did not eliminate.
9. User chose **option 3 = v1 (current)**: flatten sand/sea to original MEDIAN colors
   (uniform top → zero lines) and KEEP foam. Re-ran sand + sea passes. Final.

## Pending / open options

- v1 sea/sand colors are the original medians. Could push brighter/more saturated if
  desired (just raise the targets).
- Sidewall colors are still original (not retoned).
- Foam is kept as-is (the user earlier considered a separate non-repeating foam layer
  — not needed for v1 since original foam reads fine).
- **Not yet committed to git.** v1 disk diff: `tile_1..18.png` content changed
  (grass reskin + sand/sea flatten) and ALL `tile_1..18.png.meta` changed
  (Uncompressed RGBA32). Plus `tools/python/process_coast_{grass,sand,sea}_tiles.py`
  and `.omc/specs/deep-interview-homestead-grass-tile-restyle.md`.
- Consider adding the two gotchas (ground tiles must be Uncompressed RGBA32; uniform
  fill removes the per-tile grid) to `.claude/rules/TILE_GRID.md`.

See also `[[art]]`, `.claude/rules/TILE_GRID.md`, `.claude/rules/FACILITY_ANCHOR.md`.
