---
name: AI Image Processing Guide
description: How to process AI-generated images for game use — cropping, background removal, watermark removal, resizing
type: reference
---

# AI Image Processing Guide

> **Scope:** General techniques for any AI-generated image (UI, items, misc).

## MUST READ before using any AI-generated image in the game.

## 1. Background Removal

AI images may have white, near-white, or semi-transparent backgrounds.

### Check background type first:
```python
from PIL import Image
import numpy as np

img = Image.open('input.png').convert('RGBA')
pixels = np.array(img)

# Check corners
print('Top-left:', pixels[0,0])        # [R,G,B,A]
print('Alpha range:', pixels[:,:,3].min(), '-', pixels[:,:,3].max())
```

- **Alpha=0 everywhere in corners** → already transparent, but may have semi-transparent artifacts
- **Alpha=255 with white RGB** → white background, needs removal
- **Alpha=255 with colored RGB** → colored background, needs removal

### Remove background:
```python
# For transparent bg with semi-transparent artifacts:
pixels[pixels[:,:,3] < 20] = [0,0,0,0]  # kill near-transparent pixels

# For white background:
r, g, b = pixels[:,:,0], pixels[:,:,1], pixels[:,:,2]
white_mask = (r > 220) & (g > 220) & (b > 220)
pixels[white_mask, 3] = 0
```

## 2. Cropping (Tight Crop)

AI images typically have large empty margins. Standard `getbbox()` fails when there are semi-transparent pixels scattered around.

### Correct method — use alpha threshold:
```python
alpha = pixels[:,:,3]
THRESHOLD = 50  # ignore pixels with alpha < 50

rows = np.where(alpha.max(axis=1) > THRESHOLD)[0]
cols = np.where(alpha.max(axis=0) > THRESHOLD)[0]
y0, y1 = rows[0], rows[-1] + 1
x0, x1 = cols[0], cols[-1] + 1

cropped = img.crop((x0, y0, x1, y1))
```

### DO NOT use `img.getbbox()` alone — it catches semi-transparent artifacts and gives a bbox that's nearly the full image size.

### Centering non-square content on a square canvas (icons)

When producing a square icon (e.g. 256×256) from a cropped image whose width and height differ, the longer axis determines the scale. The shorter axis gets equal padding on both sides.

**Rules:**
1. Scale the cropped image so the **longer side fills the canvas** (with optional breathing room, e.g. 92%).
2. The **shorter side** is centered — padding on both sides of that axis must be equal.
3. The **longer side** has minimal or zero padding.

For example, a cropped image that is wider than tall (916×756):
- Width is the longer axis → scale width to fill (or near-fill) the canvas.
- Height is shorter → center vertically with equal top/bottom padding.
- Left/right padding is zero or minimal.

```python
cw, ch = cropped.size
target = 256

# Scale by the LONGER axis so it fills the canvas edge-to-edge
scale = target / max(cw, ch)
new_w = int(cw * scale)
new_h = int(ch * scale)
resized = cropped.resize((new_w, new_h), Image.LANCZOS)

# Center on transparent square canvas — the shorter axis gets equal padding
canvas = Image.new('RGBA', (target, target), (0, 0, 0, 0))
paste_x = (target - new_w) // 2
paste_y = (target - new_h) // 2
canvas.paste(resized, (paste_x, paste_y), resized)
```

## 3. Resizing to Tile Grid

Sprites must fit the tile grid: 1 tile = PPU pixels (PPU = 64×scale).

```python
# Example: 4 tiles wide × 6 tiles tall at 1x (PPU 64)
tile_w, tile_h = 4, 6
target_w = tile_w * 64  # 256px
target_h = tile_h * 64  # 384px
resized = cropped.resize((target_w, target_h), Image.LANCZOS)
```

> **Does NOT apply to floorless facility buildings.** Resize-to-fill assumes the
> art's own extent should cover the whole tile rect (ground tiles, floor-tile art).
> Floorless building sprites are instead *inset* into their canvas with a grass-yard
> margin — see §9a.

## 4. Gemini Watermark Removal (only when user requests)

**Do NOT auto-remove watermarks. Only remove when the user explicitly asks.**

Gemini adds a sparkle icon in the bottom-right corner.

### Method: copy clean area from nearby and paste over watermark
```python
# For images where bottom-right is ocean/uniform area:
patch = 200  # adjust based on watermark size
src = img.crop((0, h - patch, patch, h))  # copy from bottom-LEFT
img.paste(src, (w - patch, h - patch))     # paste over bottom-RIGHT
```

### Script available: `tools/python/remove_watermark.py`
```bash
python tools/python/remove_watermark.py input_dir/ output_dir/
python tools/python/remove_watermark.py single_file.png output_file.png
```

**Note:** Current watermark size setting is 180px. May need adjustment if watermark is larger/smaller.

## 5. Full Processing Pipeline (typical)

```python
from PIL import Image
import numpy as np

# 1. Load
img = Image.open('ai_output.png').convert('RGBA')
pixels = np.array(img)

# 2. Kill semi-transparent artifacts
pixels[pixels[:,:,3] < 20] = [0,0,0,0]

# 3. Tight crop
alpha = pixels[:,:,3]
rows = np.where(alpha.max(axis=1) > 50)[0]
cols = np.where(alpha.max(axis=0) > 50)[0]
img2 = Image.fromarray(pixels)
cropped = img2.crop((cols[0], rows[0], cols[-1]+1, rows[-1]+1))

# 4. Resize to target tile dimensions (fill-the-rect art only — NOT floorless
#    facility buildings; those go through facility_postprocessing_v2.py, see §9a)
resized = cropped.resize((TILE_W * 64, TILE_H * 64), Image.LANCZOS)

# 5. Save under the Addressables-managed folder for the asset's category
resized.save('FS1/Assets/Content/.../output.png')
```

## 6. Common Pitfalls

| Issue | Cause | Fix |
|-------|-------|-----|
| `getbbox()` returns nearly full image | Semi-transparent pixels in margins | Use alpha threshold (>50) method |
| White halo around sprite | White bg not fully removed | Lower threshold to 200-220 |
| Blurry after resize | Lanczos smoothing at small sizes | Use `Image.NEAREST` for pixel art |
| Watermark still visible | Patch size too small | Increase `WM_WIDTH`/`WM_HEIGHT` |
| Colors change after processing | Mode conversion issue | Always use `.convert('RGBA')` |

## 7. Unity Texture Import Settings

After placing the processed image under `FS1/Assets/Content/...` (matching the Addressables-managed subfolder for its category), set the import settings and register it in the corresponding Addressables group.

> **Facility building sprites are NOT covered by this minimal example** — they
> additionally require BottomCenter pivot and PPU = 64×scale, plus bounds/
> registration verification. Use the §9a pipeline and meta settings for those.

Generic example (UI art, icons):
```
unity-cli exec "
var imp = (UnityEditor.TextureImporter)UnityEditor.AssetImporter.GetAtPath(\"Assets/Content/Shared/Art/Items/YOUR_FILE.png\");
imp.textureType = UnityEditor.TextureImporterType.Sprite;
imp.spritePixelsPerUnit = 64;
imp.filterMode = UnityEngine.FilterMode.Bilinear;  // Point for pixel art
imp.textureCompression = UnityEditor.TextureImporterCompression.Uncompressed;
imp.SaveAndReimport();
"
```

### Source image size rule

Always resize the source PNG to the actual display size BEFORE importing into Unity. Do NOT import a large source (e.g. 512×512) and rely on `maxTextureSize` to shrink it at import time — this wastes texture memory and can cause visual artifacts (blurry edges, aliasing).

| Display size | Source PNG size | maxTextureSize |
|---|---|---|
| 32×32 (UI icon) | 64×64 | 64 |
| 48×48 (UI icon) | 64×64 | 64 |
| Facility building | produced at final canvas size by the §9a pipeline — feed it the raw AI source, never pre-resize | match output canvas |

Use the full processing pipeline (§5) — artifact removal, tight crop, LANCZOS resize — to produce the final-size PNG. The import `maxTextureSize` should match or be close to the source dimensions, not be used as a downscaling mechanism.

## 8. Goods Icon Processing

**Script:** `tools/python/process_goods_icons.py`

Dedicated script that finds `ItemType=Goods` rows in the CMS `Item.csv` whose PNG
is missing under `FS1/Assets/Content/Shared/Art/Items/`, and processes them from
`reference/ai_img/icon/new/`.

### Processing pipeline

1. Parse `Item.csv` → filter rows with `ItemType=Goods` and a non-empty `Image` field
2. Check whether `FS1/Assets/Content/Shared/Art/Items/{Image}.png` already exists
   → only missing ones are targeted
3. Load the source from `reference/ai_img/icon/new/{Image}.png` (1254×1254 RGBA,
   transparent background)
4. **Tight crop** — crop to the bounding box of pixels with alpha > 10
5. **Add padding** — calibrated against `Item_Bread.png` (100×100 canvas, 97×97
   content → ~1.5% per side)
   - `canvas = ceil(longer_side / 0.97)`
   - Place the content centered on the canvas → the shorter side automatically
     gets more padding
6. **Resize to 100×100** — LANCZOS (this is the actual PNG size, not a meta-file
   setting)
7. Save to the destination (never overwrites an existing file)

### Padding rule (when the aspect ratio isn't 1:1)

- Longer side: `canvas / longer_side ≈ 1/0.97` → about 1.5% per side
- Shorter side: since the canvas size is derived from the longer side, padding
  is automatically larger
- The output is always square → resized to 100×100

### Running it

```bash
python tools/python/process_goods_icons.py
```

Example output:
```
Found 104 missing Goods item icons
  [OK]             Item_Rye.png  (865x1204 -> 100x100)
  [OK]             Item_Barley.png  (1042x1131 -> 100x100)
  ...
Done. processed=104  skipped=0  not_found=0
```

Re-run whenever new Goods items are added — files that already exist are skipped.

## 9. Facility Icon Processing

> **Note:** The scripts below are reference tools for specific facility categories — not mandatory for all imports. Choose the appropriate script based on the facility's tile size and type.

### 9a. Facility BUILDING sprites (floorless — workshops, storage, house style)

**Pipeline:** `tools/python/facility_postprocessing_v2.py` (workflow doc:
`tools/python/FACILITY_POSTPROCESSING_V2.md`). This is the ONLY correct pipeline
for facility building sprites whose art has **no painted ground tile** (the
3×3 workshop/production set, 5×5 Storage, house-style buildings).

Full step-by-step procedure (source drop folder, script invocation, Unity
import, verification): `.claude/guide/FACILITY_AI_IMG_IMPORT_GUIDE.md`.

Key properties (full rationale in the workflow doc):

- The building is cropped to its **alpha bounding box** and **inset** into the tile
  canvas: scaled to a `yard` fraction of the canvas width (standard `0.72`) and
  seated at `base_y` (standard `0.911`). The transparent margin renders as the
  grass yard around the building.
- Canvas = `(W·PPU)×(D·PPU)` where `PPU = 64×scale` (standard scale 2 → PPU 128,
  3×3 → 384×384, 5×5 → 640×640).
- **Do NOT scale floorless building art to fill the canvas** (the §9-style
  fill-width/bottom-flush layout). A filled canvas means zero yard — the building
  covers the entire N×N plot, reads oversized, and its props collide visually with
  neighboring tiles. `process_tertiary_site_facility_icons.py` uses that filled
  layout and must not be used for floorless building sprites.

### Unity .meta settings for facility sprites (mandatory)

Unity generates default metas (Center pivot, PPU 100) for new sprites. Facility
sprites MUST be corrected per `FACILITY_ANCHOR.md`:

| Setting | Value |
|------|-----|
| Sprite Mode | Single (`spriteMode: 1`) |
| Pivot | Bottom Center (`alignment: 7`) |
| Sprite Pivot | (0.5, 0) |
| Pixels Per Unit | **pixels-per-tile = 64×scale** (64 for 1× art, 128 for 2× art) — never a fixed value, never Unity's default 100 |

Apply and verify via `unity-cli exec` (write the C# to a file and pipe it via
stdin — inline shell quoting is error-prone). After importing, read back and
confirm: `bounds == (Width, Height)`, `spriteAlignment == BottomCenter`, and the
Addressables entry exists (`addr = <name> / Art_Facility`). Bounds are
pivot-independent — a Center pivot passes the bounds check but places the building
half a tile too high in game, so the alignment must be read back explicitly.

If the exec returns `exec sent (connection closed before response)`, the editor
usually still processed the reimport — wait a moment and confirm with a read-only
exec instead of re-sending the import.

### USS url() path rule

USS `url()` must use **relative paths** from the USS file location, not absolute `/` paths. Absolute `/` resolves relative to `Assets/`, which silently misses files under `Resources/` or other subdirectories and shows a yellow exclamation icon at runtime.

```css
/* WRONG — resolves to Assets/Art/UI/, misses Resources/ */
background-image: url('/Art/UI/chat-icon.png');

/* CORRECT — relative from Scripts/UI/Main/ to Resources/Art/UI/ */
background-image: url("../../../Resources/Art/UI/chat-icon.png");
```
