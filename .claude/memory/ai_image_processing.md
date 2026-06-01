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

Sprites must fit the tile grid: PPU=64, so 1 tile = 64px.

```python
# Example: 4 tiles wide × 6 tiles tall
tile_w, tile_h = 4, 6
target_w = tile_w * 64  # 256px
target_h = tile_h * 64  # 384px
resized = cropped.resize((target_w, target_h), Image.LANCZOS)
```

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

# 4. Resize to target tile dimensions
resized = cropped.resize((TILE_W * 64, TILE_H * 64), Image.LANCZOS)

# 5. Save
resized.save('FS1/Assets/Content/Homestead/Art/Facility/output.png')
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

After placing the processed image under `FS1/Assets/Art/...` (matching the Addressables-managed subfolder for its category), set the import settings and register it in the corresponding Addressables group:
```
unity-cli exec "
var imp = (UnityEditor.TextureImporter)UnityEditor.AssetImporter.GetAtPath(\"Assets/Content/Homestead/Art/Facility/YOUR_FILE.png\");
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
| 1 tile (facility) | PPU×tiles (e.g. 256×384) | match source |

Use the full processing pipeline (§5) — artifact removal, tight crop, LANCZOS resize — to produce the final-size PNG. The import `maxTextureSize` should match or be close to the source dimensions, not be used as a downscaling mechanism.

## 8. Goods Icon Processing

**Script:** `tools/python/process_goods_icons.py`

CMS `Item.csv`에서 `ItemType=Goods`인 항목 중 `FS1/Assets/Content/Shared/Art/Items/`에 PNG가 없는 것들을 `reference/ai_img/icon/new/`에서 찾아 처리하는 전용 스크립트.

### 처리 파이프라인

1. `Item.csv` 파싱 → `ItemType=Goods` + `Image` 필드가 있는 행 필터
2. `FS1/Assets/Content/Shared/Art/Items/{Image}.png` 존재 여부 확인 → 없는 것만 대상
3. `reference/ai_img/icon/new/{Image}.png` 에서 소스 로드 (1254×1254 RGBA, 투명 배경)
4. **Tight crop** — alpha > 10 픽셀의 bounding box로 잘라냄
5. **Padding 추가** — `Item_Bread.png` 기준 (100×100에서 content 97×97 → 양쪽 ~1.5%)
   - `canvas = ceil(longer_side / 0.97)`
   - content를 canvas 중앙에 배치 → 짧은 쪽은 자동으로 더 많은 패딩
6. **100×100으로 리사이즈** — LANCZOS (메타파일이 아닌 실제 PNG 크기)
7. 목적지에 저장 (기존 파일 덮어쓰기 없음)

### 패딩 규칙 (비율이 1:1이 아닌 경우)

- 긴 쪽: `canvas / longer_side ≈ 1/0.97` → 약 1.5% per side
- 짧은 쪽: canvas 크기가 긴 쪽 기준으로 정해지므로 자동으로 패딩이 더 커짐
- 결과물은 항상 정사각형 → 100×100 리사이즈

### 실행

```bash
python tools/python/process_goods_icons.py
```

출력 예시:
```
Found 104 missing Goods item icons
  [OK]             Item_Rye.png  (865x1204 -> 100x100)
  [OK]             Item_Barley.png  (1042x1131 -> 100x100)
  ...
Done. processed=104  skipped=0  not_found=0
```

새 Goods 아이템이 추가될 때마다 재실행하면 됨 — 이미 있는 파일은 스킵.

## 9. Facility Icon Processing

> **Note:** The scripts below are reference tools for specific facility categories — not mandatory for all imports. Choose the appropriate script based on the facility's tile size and type.

### 9a. Tertiary Site Production Facilities (3×3 tiles, 192×192)

**Script:** `tools/python/process_tertiary_site_facility_icons.py`

생산 시설물(Bakery, Brewery, Blacksmith 등 3×3 타일 시설)을 위한 전용 스크립트. `reference/ai_img/facility/new/`의 PNG를 처리해 `FS1/Assets/Content/Homestead/Art/Facility/`에 임포트. 기존 파일이 있으면 덮어씀.

**처리 파이프라인**

1. `reference/ai_img/facility/new/` 전체 PNG 로드 (1254×1254 RGBA, 투명 배경)
2. **Tight crop** — alpha > 10 픽셀의 bounding box로 잘라냄
3. **좌우 채움 + 바닥 붙임** — content를 192px 폭으로 스케일, 하단 기준 배치
   - `scale = 192 / content_width`
   - 캔버스 192×192, 위쪽에만 투명 패딩
   - 조건: content_height × scale ≤ 192 (모든 파일 가능)
4. **192×192으로 리사이즈** — LANCZOS (실제 PNG 크기)
5. 목적지에 저장 (기존 파일 삭제 후 덮어쓰기)

**레이아웃 규칙**

- `left=0`, `right=0`, `bottom=0` — 좌우·바닥에 공백 없음
- `top` — 이미지 비율에 따라 자동 결정 (Bakery 2px ~ CharcoalKiln 46px)
- content가 width보다 height가 더 큰 경우 불가능 → 해당 이미지는 스크립트가 ValueError 발생

```bash
python tools/python/process_tertiary_site_facility_icons.py
```

새 3×3 생산 시설 이미지가 추가될 때마다 재실행.

### Unity .meta 설정 (필수)

새로 임포트한 시설 스프라이트는 Unity가 기본값(Center pivot, PPU=100)으로 meta를 생성함. 반드시 아래 설정으로 수정해야 함 (`FACILITY_ANCHOR.md` 규칙):

| 설정 | 값 |
|------|-----|
| Sprite Mode | Single (`spriteMode: 1`) |
| Pivot | Bottom Center (`alignment: 7`) |
| Sprite Pivot | (0.5, 0) |
| Pixels Per Unit | 64 |

**unity-cli로 일괄 수정:**

```bash
unity-cli exec --ignore-version-mismatch "
var names = new string[]{ \"Facility_A\", \"Facility_B\" }; // 대상 파일명
var sb = new System.Text.StringBuilder();
foreach (var name in names) {
    var path = \"Assets/Content/Homestead/Art/Facility/\" + name + \".png\";
    var imp = (UnityEditor.TextureImporter)UnityEditor.AssetImporter.GetAtPath(path);
    if (imp == null) { sb.AppendLine(\"NOT FOUND: \" + path); continue; }
    imp.textureType = UnityEditor.TextureImporterType.Sprite;
    imp.spriteImportMode = UnityEditor.SpriteImportMode.Single;
    imp.spritePixelsPerUnit = 64;
    var s = new UnityEditor.TextureImporterSettings();
    imp.ReadTextureSettings(s);
    s.spriteAlignment = 7;
    s.spritePivot = new UnityEngine.Vector2(0.5f, 0f);
    imp.SetTextureSettings(s);
    imp.SaveAndReimport();
    sb.AppendLine(\"OK: \" + name);
}
return sb.ToString();
"
```

meta 설정 누락 시: pivot이 Center로 적용되어 건물이 타일 위에 잘못 배치됨 (피봇 문제).

### USS url() path rule

USS `url()` must use **relative paths** from the USS file location, not absolute `/` paths. Absolute `/` resolves relative to `Assets/`, which silently misses files under `Resources/` or other subdirectories and shows a yellow exclamation icon at runtime.

```css
/* WRONG — resolves to Assets/Art/UI/, misses Resources/ */
background-image: url('/Art/UI/chat-icon.png');

/* CORRECT — relative from Scripts/UI/Main/ to Resources/Art/UI/ */
background-image: url("../../../Resources/Art/UI/chat-icon.png");
```
