---
name: AI Facility Image Post-Processing
description: Techniques and tools for converting AI-generated facility sprite images (solid-background) into game-ready transparent PNG sprites with correct footprint/pivot placement.
type: reference
---

> **Scope:** This document is for **facility sprites only** — buildings, manufactories, and animated world objects placed on the tile grid. For general AI image processing (UI icons, items, misc), see [`ai_image_processing.md`](ai_image_processing.md).

# AI Image Post-Processing for Facility Sprites

AI image generators (ChatGPT / Gemini / Midjourney / DALL-E / Stable Diffusion) cannot produce PNGs with alpha transparency. Every generated image arrives as opaque RGB on a solid or painted background. This document captures the pipeline for converting these outputs into game-ready sprites that match our footprint/pivot conventions.

## Pipeline Overview

```
 AI image (opaque RGB)
         │
         ▼
┌──────────────────────┐
│  1. Background strip │  solid-color flood fill OR HSV-value mask
└──────────────────────┘
         │
         ▼
┌──────────────────────┐
│  2. Mask cleanup     │  largest component, fill interior holes
└──────────────────────┘
         │
         ▼
┌──────────────────────┐
│  3. Tight crop       │  shrink to bounding box of opaque pixels
└──────────────────────┘
         │
         ▼
┌──────────────────────┐
│  4. Fit to canvas    │  preserve aspect, bottom-center align
└──────────────────────┘
         │
         ▼
┌──────────────────────┐
│  5. Footprint infer  │  (optional) detect wall-base row for CMS data
└──────────────────────┘
         │
         ▼
  RGBA PNG + footprint metadata
```

## Tools in this repo

- **`tools/python/strip_and_fit_facility.py`** — runs steps 1–4 in one command. Supports `--bg-mode solid-color` and `--bg-mode dark-vignette`.
- **`tools/python/process_facility_sprite.py`** — (optional legacy helper; may be consolidated into `strip_and_fit_facility.py`).

## Step 1 — Background Stripping

### Choose the mode based on how the prompt was written

**`--bg-mode solid-color`** — RECOMMENDED for new generations.
- Prompt the AI with: `Solid pure WHITE (#FFFFFF) background, completely uniform`.
- Script samples the 4 corner pixels, averages them, then flood-fills from each corner with an RGB-distance tolerance (default `--bg-tolerance 30`).
- **Flood-fill from corners** (not global threshold) preserves pure-white patches INSIDE the building (windows, signs, shutters, chimney tops) because they are not connected to the border.
- Works on any uniform background color (white, light gray, chroma-key green, etc.) — it always samples corners at runtime.

**`--bg-mode dark-vignette`** — legacy / fallback for old painted-background outputs.
- Uses HSV Value + Saturation thresholds (`--v-min`, `--s-min`) to distinguish bright hut from dark painted background.
- Less reliable — may clip dark shadows on the hut, may miss bright background patches.
- Use only when the source image has a gradient / painted background (cannot be re-generated with white bg).

### Prompt-side guidance

When asking an AI to generate a new facility asset:
- **Always** request `Solid pure WHITE (#FFFFFF) background, completely uniform`.
- Explicitly state: `DO NOT attempt transparent / alpha — produce solid white instead`.
- Add to negative prompt: `gradient background, vignette, painted scene, shadows on ground, grass, path, environment`.
- See `facility_sprite_prompt_template.md` for the full validated prompt.

## Step 2 — Mask Cleanup

Two standard operations applied after the initial foreground mask:

### Keep largest connected component
Iterative 4-neighbor flood fill to find every connected component, retain only the largest. Removes stray islands (AI sometimes adds tiny decorative sparkles, stray grass blades, or a signature glyph far from the main subject).

### Fill interior holes
Flood-fill all background pixels reachable from the border → anything NOT reached is an interior hole → set those to foreground. Fixes the case where rembg / flood-fill over-penetrates into legitimate bright patches (window panes, light-colored roof tiles).

## Step 3 — Tight Crop

```
alpha = output[:, :, 3]
ys, xs = where(alpha > threshold)
bbox = (ys.min(), ys.max(), xs.min(), xs.max())
cropped = output[bbox]
```

Threshold: `alpha > 10` by default. Raise to `> 128` if you want to ignore faint anti-aliased pixel halos.

## Step 4 — Fit to Target Canvas

Critical for pivot alignment. The convention (see `facility_anchor_convention.md`):
- Pivot `(0.5, 0)` = bottom-center of the sprite.
- When Unity places the sprite at `worldPos`, the sprite's bottom edge aligns with `worldPos.y`.
- Therefore the building's FRONT WALL BASE must be at (or very near) the bottom of the PNG canvas.

### Algorithm

```python
scale = min(target_w / content_w, target_h / content_h)   # preserve aspect, no upscale beyond bounds
new_w = round(content_w * scale)
new_h = round(content_h * scale)
canvas = new RGBA(target_w, target_h, alpha=0)
x = (target_w - new_w) // 2   # horizontal center
y = target_h - new_h           # BOTTOM align (critical for pivot)
canvas.paste(resized_content, (x, y))
```

### Known failure modes

- **Bottom padding sneaks in**: if the cropped content has stray dim pixels near its bottom (shadow wisps, faint grass), the bbox extends too far and the building sits above the sprite bottom after bottom-align. Check `row fill%` for the bottom 8 rows of the output — if they're under ~40%, re-run with a higher alpha crop threshold (or tighter bg-mode).
- **Aspect mismatch**: if the AI image content is 3:3.3 but target is 3:4, the resize leaves empty rows at top (fine — that represents roof absent peak OR empty sky — footprint should still be inferred from actual content).
- **AI adds environment** despite prompt: if the generation bled grass/path into the lower rows, it gets flood-filled OUT (if white bg is still visible between the hut and the grass) — but if grass is ATTACHED to the hut's bottom edge, it stays in. Regenerate is safer than trying to post-process around this.

## Step 5 — Footprint Inference (Optional but Recommended)

The sprite's pixel dimensions typically overshoot the actual building footprint:
- Roof peak extends ABOVE the footprint (rows near the top are sparse / transparent).
- Front decoration may extend BELOW the wall base (minor overhang, steps, shadows).
- Only the CENTER vertical range contains the actual wall body whose ground projection = footprint.

### Wall-base detection heuristic

Compute per-row opaque-pixel count (`row_fill = count(alpha > 128, axis=1)`). Scan from the BOTTOM upward:
1. Find the first row with `row_fill >= 0.80 * max(row_fill)` — this is the bottom of the main building body.
2. Find the first row from the TOP with the same threshold — this is the top of the main body (roof starts above this row).
3. The footprint height (in cells) is roughly `(bottom_row - top_row) / 64` rounded to the nearest integer.

For width, do the column-wise version.

### Default canvas size rule (IMPORTANT)

**Go big by default.** Buildings should look substantial and fill the tile grid with visual weight. A sprite that looks too small or timid in the editor is wrong — enlarge it.

**Reference benchmark:** Bakehouse (CSV 4×3) → sprite **358×358 px** (~40% larger than the bare footprint canvas of 256×192). This is the target visual density to aim for.

**Minimum canvas** (starting point, not the target):
- Canvas height = `(footprintHeightTiles + 1) * 64` — adds 1 roof tile above footprint
- Canvas width  = `footprintWidthTiles * 64`

**If the building looks small in the editor, enlarge immediately** — increase canvas by 20–40% and re-run `strip_and_fit_facility.py`. Canvas size does NOT need to be a multiple of 64; free sizes like 270×270 or 358×358 are fine. The sprite size sets the visual scale; the CSV footprint sets the collision, independently.

#### Proactive size check

After placing a facility in the editor:
- Does the building visually dominate its footprint tiles? → Good.
- Does it look undersized or "floating" in the grid? → **Enlarge canvas by 30–50% and replace**.
- Does the building clearly need more collision area (physically large structure)? → **Also increase CSV Width/Height** and update canvas to match.

#### Exceptions — no roof tile / no enlargement

| Type | Examples | Rule |
|------|----------|------|
| **Flat/tile-type** | Cropland, paved ground, rice paddy | Sprite = footprint exactly (`Width*64 × Height*64`). No vertical extension — these are ground-level with no height to Y-sort behind. |
| **Small flat decorations** | Flower pots, small stones, flat holiday items | Use visual judgment. If no meaningful height, skip the +1 tile. If it has a pole, trunk, or stem, add it. |
| **Animated single-row objects** | Reed, grass swaying | Sprite height = visual content height only; no extra roof tile. |

### When to change CSV footprint vs. sprite canvas

Both levers are valid and should be used aggressively when a building looks wrong:

| Situation | Fix |
|-----------|-----|
| Building looks too small on its tiles | **Enlarge canvas 30–50%** — do this first before any other adjustment |
| Building is clearly a large structure but CSV is too small | **Increase CSV Width/Height** (e.g. 3×3 → 4×4) AND enlarge canvas to match |
| Building body ≈ 0–0.5 tiles taller than footprint | Normal — adds visual depth, no change needed |
| Building body 1+ tiles taller than footprint | Increase CSV `Height` by 1 to give it more collision area, or accept it as visual-only overflow |
| Building much narrower than CSV `Width` | Reduce CSV `Width` to match actual visual footprint |
| Aspect ratio badly distorted on canvas | Change CSV to match image proportions, re-run script |

When neither approach gives a good fit, **regenerate the image** with a better prompt.

**CMS schema (`FS1/Assets/CmsRawData/Facility.csv`):** the only placement columns are `Width`, `Height`, `Sprite`, `IsPassable`. `Width × Height` IS the footprint AND the collision area — no separate sprite-size column exists. The sprite PNG pixel dimensions are derived from the asset file itself and may exceed `Width*64 × Height*64` for buildings with roof peaks extending above the footprint.

Example written to CSV:
```
OID,No,ItemNo,FacilityType,Image,MaterialItemNos,MaterialItemQtys,Width,Height,Sprite,IsPassable
1,1,1000,House,,"(1)","",3,3,Facility_House_1,FALSE
```
Even though `Facility_House_1.png` is `192 × 256 px` on disk, `Width=3, Height=3` is correct because collision only applies to the bottom 3×3 tile area; the roof peak in the sprite's top 64 px is a visual-only extension.

## Verification checklist

Before marking a facility sprite as done:

- [ ] Output is exactly `targetW × targetH` RGBA PNG
- [ ] Top-left and top-right corner pixels have `alpha == 0`
- [ ] Bottom row(s) have high `row_fill%` (wall base flush with sprite bottom) — required for correct pivot placement
- [ ] No stray islands (largest-component step ran)
- [ ] No interior holes (fill-interior step ran)
- [ ] Footprint cells inferred AND recorded in CMS data separately from sprite dimensions
- [ ] Unity picks up the file: `unity-cli refresh_unity --compile request` → zero errors
- [ ] A quick in-Editor placement test confirms characters can walk behind the building (Y-sort) and are blocked by the footprint cells (PassabilityManager)

## Troubleshooting

| Symptom | Likely cause | Fix |
|---------|--------------|-----|
| Whole output is 99% opaque including corners | Solid-color flood fill found no matching corner color | Check source corner pixel — likely NOT white. Sample manually and pass `--bg-tolerance` higher OR use `dark-vignette` mode |
| Building cropped or clipped at edges | Source content bled to the image border | AI prompt needs `building fills 80% of canvas, centered` — regenerate |
| Bottom of sprite has empty rows after fit | Stray faint pixels in source bottom | Raise `--alpha-crop-threshold` (if script exposes it) OR manually clip bottom N rows before fit |
| Window panes / bright walls punched out | Flood-fill tolerance too high OR largest-component step removed internal content | Lower `--bg-tolerance` OR disable `--keep-largest` and rely on fill-interior-holes |
| "Works in editor but collision wrong in-game" | Footprint definition in CSV doesn't match actual wall area | Re-run footprint inference, update CMS data |

## Creating Animated Facilities (Multi-Frame)

Some facilities have multiple animation frames (e.g., windmill rotating, bakehouse smoke, reed swaying). The runtime system auto-detects animation via a `.controller` file — no CMS column change needed.

### File naming convention

```
Facility_{Name}_1.png   ← frame 1
Facility_{Name}_2.png   ← frame 2
Facility_{Name}_3.png   ← frame 3
Facility_{Name}.anim    ← AnimationClip
Facility_{Name}.controller  ← AnimatorController (triggers animation mode)
```

All files go in `FS1/Assets/Resources/Art/Facility/`. The CMS `sprite` column stores `Facility_{Name}` (base name, no number).

### How FacilitySpawner detects animation

```
Resources.Load<RuntimeAnimatorController>("Art/Facility/Facility_{Name}")
  → .controller found → add Animator component → Unity plays .anim clip
  → not found      → Resources.Load<Texture2D>(...) → static sprite
```

### Step-by-step: adding a new animated facility

**1. Process frames** — **do NOT use `strip_and_fit_facility.py` per-frame independently** for animated sets. Each frame may have different content height (e.g. frame 1 has less smoke than frame 3), causing each frame to scale differently and the building body to appear at different sizes across the animation.

Instead, use a **common scale** derived from the largest content bounding box:

```python
# Strip background and crop each frame individually
cropped_frames = [strip_and_crop(f) for f in source_files]

# Find max dimensions across ALL frames
max_w = max(f.shape[1] for f in cropped_frames)
max_h = max(f.shape[0] for f in cropped_frames)

# Common scale: fit the LARGEST frame into target canvas
common_scale = min(target_w / max_w, target_h / max_h)

# Apply same scale to every frame → building body is identical size in all frames
for cropped in cropped_frames:
    new_w = int(round(cropped.shape[1] * common_scale))
    new_h = int(round(cropped.shape[0] * common_scale))
    # resize, paste bottom-center on target canvas
```

Frames with less content (shorter smoke, smaller decoration) will have **more empty space at the top** — this is correct. The building base is always bottom-aligned and the same pixel size.

Reference implementation used for `Facility_Bakehouse_1~3.png`:
- Frame 1 (1228×951): fitted to 224×173px, 19px top padding
- Frame 2 (1221×1035): fitted to 223×189px, 3px top padding
- Frame 3 (1225×1053): fitted to 223×192px, 0px top padding (largest frame, sets the scale)

**2. Create .meta files** — one per PNG, key fields:
```yaml
guid: {unique_guid}          # python3 -c "import uuid; print(uuid.uuid4().hex)"
spritePixelsToUnits: 64
spritePivot: {x: 0.5, y: 0}  # bottom-center anchor
textureType: 8               # Sprite
```

**3. Get sprite fileID** — for single-sprite textures the fileID is always `21300000`.

**4. Create `Facility_{Name}.anim`** — AnimationClip YAML (3fps loop example):
```yaml
%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!74 &7400000
AnimationClip:
  m_Name: Facility_{Name}
  serializedVersion: 7
  m_PPtrCurves:
  - curve:
    - time: 0
      value: {fileID: 21300000, guid: {GUID_frame1}, type: 3}
    - time: 0.33333334
      value: {fileID: 21300000, guid: {GUID_frame2}, type: 3}
    - time: 0.6666667
      value: {fileID: 21300000, guid: {GUID_frame3}, type: 3}
    attribute: m_Sprite
    path:
    classID: 212
    script: {fileID: 0}
  m_SampleRate: 3
  m_AnimationClipSettings:
    m_LoopTime: 1
    m_StopTime: 1
  # ... (see Facility_Bakehouse.anim for full template)
```

**5. Create `Facility_{Name}.controller`** — AnimatorController YAML referencing the clip GUID:
```yaml
m_Motion: {fileID: 7400000, guid: {GUID_of_anim_file}, type: 2}
# ... (see Facility_Bakehouse.controller for full template)
```

**6. Create `.meta` files** for `.anim` and `.controller`:
```yaml
# .anim.meta
NativeFormatImporter:
  mainObjectFileID: 7400000

# .controller.meta
NativeFormatImporter:
  mainObjectFileID: 9100000
```

**7. Adjust frame timing** — change `m_SampleRate` and keyframe times as needed:
| FPS | Frame interval | Times for 3 frames |
|-----|---------------|-------------------|
| 2   | 0.5s          | 0, 0.5, 1.0 → StopTime: 1.5 |
| 3   | 0.333s        | 0, 0.333, 0.667 → StopTime: 1.0 |
| 4   | 0.25s         | 0, 0.25, 0.5 → StopTime: 0.75 |

### Reference files

Use these as copy-paste templates:
- `FS1/Assets/Resources/Art/Facility/Facility_Bakehouse.anim`
- `FS1/Assets/Resources/Art/Facility/Facility_Bakehouse.controller`

## Related

- `tools/python/strip_and_fit_facility.py` — the post-processing script
- `.claude/memory/facility_sprite_prompt_template.md` — AI prompt that feeds into this pipeline
- `.claude/memory/facility_anchor_convention.md` — pivot/footprint/world-placement convention
- `.claude/memory/art.md` — overall art rules
- `.claude/memory/tile_grid_system.md` — tile/grid spec
