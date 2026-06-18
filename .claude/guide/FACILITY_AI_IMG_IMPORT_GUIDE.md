---
name: Facility AI Image Import Guide
description: End-to-end procedure for importing AI-generated facility building images (floorless buildings, grass-yard inset) into Unity — source check, preview/visual pick, apply, Unity import, verification
type: reference
---

# Facility AI Image Import Guide

Complete, self-contained procedure for turning a raw AI-generated facility building
image into a verified in-game sprite. Follow it top to bottom; every command is
copy-paste runnable from the repo root (`C:\work\fs1_claude`).

> **Tool reference:** the image-processing tool used throughout this guide is
> `tools/python/facility_postprocessing_v2.py`, documented in detail (parameter
> semantics, design rationale, footprint table) in
> **`tools/python/FACILITY_POSTPROCESSING_V2.md`**. This guide is the operational
> procedure around that tool; read the tool doc when you need to understand *why*
> a parameter exists or how to tune beyond the standard values.

## 0. The one concept you must not get wrong: FLOORLESS buildings

The facility art processed by this pipeline has **no painted ground/floor tile** in
the image — it is a standalone building (walls, roof, props) on a fully transparent
background. This changes everything about sizing:

| | Floor-tile art (old style) | **Floorless art (this pipeline)** |
|---|---|---|
| What defines the crop | The painted iso floor diamond | The **building's own alpha bounding box** |
| How it is sized into the canvas | Scaled to FILL the canvas edge-to-edge, bottom-flush | **Inset**: scaled to a `yard` *fraction* of the canvas width, seated at `base_y`, centered |
| Result | Building footprint == tile footprint | Building is smaller than the plot; the transparent margin reads as a **grass yard** around it |

**NEVER scale a floorless building to fill its tile canvas** (the
`process_tertiary_site_facility_icons.py` fill-width/bottom-flush layout). Doing so
makes the building cover the entire N×N plot with zero yard — it looks oversized,
"stuffed into the tile", and props get clipped by neighboring tiles. The collision
footprint is still the full N×N (from CMS); only the *visual* building is inset.

You never crop or resize the source by hand. The tool
(`tools/python/facility_postprocessing_v2.py`) does the alpha-bbox crop (noise
threshold 20) and the inset placement. Feed it the **raw** AI output unchanged.

## 1. Prerequisites

- **Source image**: `reference/ai_img/facility/new/<SpriteName>.png`
  - Typically 1254×1254 RGBA, transparent background, building content roughly
    900–1200 px in each direction, aspect ratio (w/h) anywhere ~0.9–1.2.
  - The file name must equal the CMS `Sprite` value (e.g. `Facility_Mill`).
  - The user generates/updates these files; Claude never generates images.
- **CMS row must exist** in `FS1/Assets/Editor/CmsRawData/Facility.csv` (and the
  identical row in `go/cms/data/Facility.csv`) with the correct `Width`,`Height`
  footprint and `Sprite` name. If it is missing, import the sprite anyway if asked,
  but report that the CMS row is absent — CMS CSVs are user-managed; do not edit them.
- **Unity editor running**: check with `unity-cli status --ignore-version-mismatch`
  (a failed command on one call does NOT mean the editor is closed — always run
  status before concluding that).
- Python with Pillow (`python -c "import PIL"`).

## 2. Step-by-step

### Step 1 — Confirm the source is actually new, and read its shape

```bash
python -c "
from PIL import Image; import numpy as np, os, datetime
p='reference/ai_img/facility/new/Facility_Mill.png'
a=np.array(Image.open(p).convert('RGBA')); al=a[:,:,3].copy(); al[al<20]=0
ys,xs=np.where(al>20); h=ys.max()-ys.min()+1; w=xs.max()-xs.min()+1
mt=datetime.datetime.fromtimestamp(os.path.getmtime(p)).strftime('%m-%d %H:%M')
print(f'mtime {mt}  content {w}x{h}  AR {w/h:.2f}')
"
```

- **mtime**: when re-processing a facility "with a new image", verify the mtime is
  recent. If the mtime/content dims are unchanged from the previous run, the user
  probably forgot to drop the new file in — flag it instead of silently re-running
  a no-op.
- **AR (w/h)**: informational. The pipeline fixes the rendered *width* (`yard ×
  canvas`), so a wider AR means a shorter building, a narrower AR a taller one.
  AR 0.9–1.2 is all fine at the standard parameters.

### Step 1b — Copy source to Unity assets folder

**Do NOT use `reference/` paths as `--source` for the preview/apply commands.**
Hookify rules block Bash commands that pass `reference/ai_img/…` as a tool source
argument. Copy the raw image to the Unity assets destination first, then use that
path as `--source` throughout the rest of the pipeline:

```bash
cp reference/ai_img/facility/new/Facility_Mill.png \
   FS1/Assets/Content/Homestead/Art/Facility/Facility_Mill.png
```

The `apply` step (Step 5) will overwrite this copy with the processed output, so
the raw pixel data is only present in the Unity folder until apply runs — that is
intentional. The `reference/` folder retains the original unchanged.

### Step 2 — Confirm the footprint from CMS

`Width`/`Height` in `FS1/Assets/Editor/CmsRawData/Facility.csv` are the footprint
(columns: `OID,No,ItemNo,FacilityType,ConstructCategory,Image,UnlockLevel,
MaterialItemNos,MaterialItemAmounts,Width,Height,Sprite,...`). Search by sprite
name, not by line position:

```bash
grep -n 'Facility_Mill' FS1/Assets/Editor/CmsRawData/Facility.csv
```

Beware: naive `awk -F','` column matching breaks on quoted fields containing commas.

**Canvas size rule — W must match CMS Width, D can be smaller:**
- `--footprint WxD` produces a canvas of `W×PPU` × `D×PPU` pixels.
- `W` (width, east–west) **must equal CMS `Width`** so the sprite's world width matches the tile footprint.
- `D` (depth, north–south) **may be less than CMS `Height`** to eliminate unused transparent space at the top of tall canvases. The sprite's bounds.y will be D, not CMS Height — this is intentional for large footprints where the default square canvas is unnecessarily tall.

### Step 3 — Preview (montage with yard candidates)

```bash
python tools/python/facility_postprocessing_v2.py preview \
    --name Facility_Mill --source FS1/Assets/Content/Homestead/Art/Facility/Facility_Mill.png
# non-3x3 facilities: add  --footprint WxD  (W=CMS Width, D≤CMS Height)
# custom candidates:      --yards 0.68,0.64,0.60
```

Output: `.omc/state/facility_pp/Facility_Mill_montage.png` — three renderings
(default yards 0.82 / 0.72 / 0.62) of the building composited on a green grass plot
with the real N×N footprint diamond drawn as a white outline.

### Step 4 — Visual pick (look at the montage with the Read tool)

Judge each candidate against these criteria:

- **No horizontal spill**: building walls and side props stay inside the plot, with
  visible grass margin left and right.
- **Seated, not floating**: the building base sits at the front of the plot; front
  props (barrels, crates) end near the south vertex of the diamond, with a small
  front margin.
- **Not stuffed**: there must be obvious grass yard. If the building touches the
  plot boundary on both sides, the yard is too large.
- **Centering**: the building should be horizontally symmetric in the canvas. The
  `apply` output (Step 5) confirms this numerically.

Decision guide:

| Observation | Action |
|---|---|
| Standard case (almost every facility) | `yard 0.72`, `base_y 0.911` — the established recipe; keeps all facilities visually consistent |
| 0.82: props touch/cross the white diamond | reject 0.82 |
| 0.62: building looks shrunken, excessive yard | reject 0.62 |
| User says the building feels too big / "tile too full" | re-preview with `--yards 0.68,0.64,0.60` and pick smaller; record the user's final choice |
| Building floats or base pokes past the front | re-preview with a different `--base-y` (↑ = building moves forward/down, ↓ = back/up) |
| A side-jutting prop (hanging sign etc.) makes it visually off-center | add `--x-offset <px>` |

The standard answer is **0.72 / 0.911** — deviate only on visual evidence or user
instruction, and the user's judgment always wins (they are the taste authority).

### Step 5 — Apply

```bash
python tools/python/facility_postprocessing_v2.py apply \
    --name Facility_Mill --source FS1/Assets/Content/Homestead/Art/Facility/Facility_Mill.png \
    --yard 0.72 --base-y 0.911
# non-3x3: add --footprint WxD  (W=CMS Width, D≤CMS Height)
```

This writes `FS1/Assets/Content/Homestead/Art/Facility/Facility_Mill.png` and
records the parameters in `tools/python/facility_profiles.json` (the source of
truth — `apply --name X` with no flags later reproduces the identical PNG).

Read the printed metrics line:

```
apply -> ...Facility_Mill.png  384x384 ppu 128  building x[54..329] y[68..349] (side 54px, front 34px)
```

- Canvas must be `(W·PPU)×(D·PPU)` — 3×3 @ PPU128 → 384×384, 5×5 → 640×640,
  7×4 → 896×512 (non-square: D trimmed below CMS Height).
- `x[a..b]`: left margin = `a`, right margin = `W − b`. If equal, content is
  centered (no `--x-offset` needed). If unequal, the source content is off-center
  — add `--x-offset` to compensate and re-apply until left ≈ right.
- `y` top value must be > 0 (a 0/negative top would mean the building clips the
  canvas top — use a smaller yard or a larger D footprint).
- **Top margin is transparent and irrelevant in-game.** Ignore it entirely. The
  only margins that matter visually are `front` (bottom) and `side` (left/right).
- `front` margin ≈ 9% of canvas height **on a square canvas (D == CMS Height)** —
  this is `ch × (1 − base_y)` where `base_y = 0.911`. When D is trimmed below CMS
  Height the canvas is shorter so 0.911 no longer applies; see Section 4 for the
  back-solve. **Never change base_y to compensate for top margin.** Changing base_y
  to fix top-margin problems creates front-margin problems instead.

### Step 6 — Unity import settings + Addressables

A new/updated PNG needs: `Sprite`/`Single`, pivot `BottomCenter (0.5, 0)`,
`PPU = 64×scale` (128 for the standard 2× art). Write the snippet to a file and
pipe it (inline quoting through the shell is error-prone):

```bash
cat > .omc/state/facility_pp/_import.cs <<'CSEOF'
var p="Assets/Content/Homestead/Art/Facility/Facility_Mill.png"; int ppu=128;
UnityEditor.AssetDatabase.Refresh();
UnityEditor.AssetDatabase.ImportAsset(p, UnityEditor.ImportAssetOptions.ForceUpdate);
var ti=(UnityEditor.TextureImporter)UnityEditor.AssetImporter.GetAtPath(p);
if(ti==null) return "ERROR: no importer at "+p;
ti.textureType=UnityEditor.TextureImporterType.Sprite;
ti.spriteImportMode=UnityEditor.SpriteImportMode.Single;
var s=new UnityEditor.TextureImporterSettings(); ti.ReadTextureSettings(s);
s.spriteAlignment=(int)UnityEngine.SpriteAlignment.BottomCenter;
s.spritePixelsPerUnit=ppu; ti.SetTextureSettings(s); ti.spritePixelsPerUnit=ppu;
ti.SaveAndReimport();
var spr=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.Sprite>(p);
var set=UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.Settings;
var guid=UnityEditor.AssetDatabase.AssetPathToGUID(p);
var e=set.FindAssetEntry(guid);
if(e==null){
  // brand-new asset: the auto-registrar may not have fired - register manually
  var grp=set.FindGroup("Art_Facility");
  if(grp==null) return "ERROR: Art_Facility group not found";
  e=set.CreateOrMoveEntry(guid, grp);
  e.address=System.IO.Path.GetFileNameWithoutExtension(p);
  UnityEditor.EditorUtility.SetDirty(set);
  UnityEditor.AssetDatabase.SaveAssets();
}
var s2=new UnityEditor.TextureImporterSettings(); ti.ReadTextureSettings(s2);
bool bc = s2.spriteAlignment==(int)UnityEngine.SpriteAlignment.BottomCenter;
return $"bounds={spr.bounds.size} ppu={ti.spritePixelsPerUnit} mode={ti.spriteImportMode} BottomCenter={bc} pivot={spr.pivot} addr={e.address} / {e.parentGroup.Name}";
CSEOF
unity-cli exec --ignore-version-mismatch < .omc/state/facility_pp/_import.cs
```

For multiple facilities, wrap the body in
`foreach(var n in new string[]{...})` and build the path per name.

**Expect `exec sent (connection closed before response)`.** Reimports routinely
outlast the CLI response channel; the editor still processes the request. Do NOT
re-send the import. Instead wait a moment and run a **read-only verify**:

```bash
cat > .omc/state/facility_pp/_verify.cs <<'CSEOF'
var p="Assets/Content/Homestead/Art/Facility/Facility_Mill.png";
var ti=UnityEditor.AssetImporter.GetAtPath(p) as UnityEditor.TextureImporter;
if(ti==null) return "ERROR: asset not imported";
var s=new UnityEditor.TextureImporterSettings(); ti.ReadTextureSettings(s);
bool bc = s.spriteAlignment==(int)UnityEngine.SpriteAlignment.BottomCenter;
var spr=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.Sprite>(p);
var set=UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.Settings;
var e=set.FindAssetEntry(UnityEditor.AssetDatabase.AssetPathToGUID(p));
string addr = e==null ? "NOT REGISTERED" : (e.address+" / "+e.parentGroup.Name);
return $"bounds={spr.bounds.size} ppu={ti.spritePixelsPerUnit} mode={ti.spriteImportMode} BottomCenter={bc} pivot={spr.pivot} addr={addr}";
CSEOF
sleep 3
unity-cli exec --ignore-version-mismatch < .omc/state/facility_pp/_verify.cs
```

### Step 7 — Verification checklist (ALL must pass before reporting done)

| Check | Expected | Why it matters |
|---|---|---|
| `bounds` | `(canvasW/PPU, canvasH/PPU, 0.20)` — width equals CMS Width; height equals canvas D (may be less than CMS Height for trimmed canvases) | Proves canvas/PPU math; a wrong PPU renders the building N× oversized in-world |
| `ppu` | `128` (2× art) or `64` (1×) | PPU = pixels-per-tile, never Unity's default 100 |
| `mode` | `Single` | |
| `BottomCenter` | `True`, `pivot=(canvasWidth/2, 0)` e.g. `(192, 0)` @384, `(320, 0)` @640 | **The load-bearing setting.** Bounds are pivot-independent, so a Center pivot passes the bounds check but renders shifted up half a tile. Always read the alignment back explicitly |
| `addr` | `<SpriteName> / Art_Facility` — never `NOT REGISTERED` | `FacilitySpawner` loads by Addressables short alias = sprite name |

If anything fails, fix and re-verify; do not report completion on inference. The
import exec setting the values and a later read-only exec confirming them are
**separate steps by design** (the set-exec's response is usually lost).

### Step 8 — Seeing it in game

A running Play session caches the old sprite. Restart Play mode (or leave/re-enter
the homestead scene) to see the new art. No code or prefab change is needed —
`FacilitySpawner` resolves the sprite by name at scene init.

## 3. Files touched per facility (typical commit set)

- `FS1/Assets/Content/Homestead/Art/Facility/<name>.png` (+ `.png.meta` whenever import settings change — always for brand-new files, and also the first time an existing sprite is converted to these settings; a pure art-content swap with unchanged settings leaves the meta untouched)
- `tools/python/facility_profiles.json`
- New assets only: `FS1/Assets/AddressableAssetsData/AssetGroups/Art_Facility.asset` (registration entry)

Commit only when the user asks ("깃에 올려줘" = commit AND push).

## 4. Known-good parameters

| Facility class | canvas footprint | CMS footprint | scale/PPU | yard | base_y | x_offset |
|---|---|---|---|---|---|---|
| Workshop / production / house style | 3×3 | 3×3 | 2 / 128 | 0.72 | 0.911 | 0 |
| Storage | 5×5 | 5×5 | 2 / 128 | 0.72 | 0.911 | 0 |
| Shipyard (infra, large) | 7×4 | 7×7 | 2 / 128 | 0.48 | 0.824 | -20 |

`canvas footprint` is what you pass to `--footprint`; `CMS footprint` is CMS Width×Height.
They differ when the default square canvas is trimmed (see "Large footprints" subsection below).
All per-facility params also recorded in `tools/python/facility_profiles.json`; trust that file
over this table if they ever disagree.

### Large footprints (≥ 7×7): two adjustments required

**1. Smaller yard** — `yard 0.72` is calibrated for 3×3 and works for 5×5, but
produces a sprite that appears too large for 7×7. The canvas is 7 world-units wide
while the visible tile footprint is a much smaller diamond on screen. Use
`--yards 0.55,0.48,0.40` as preview candidates for ≥ 7×7 and pick by in-game
result, not the montage.

Do NOT judge yard by the montage alone for large footprints — always verify in-game.

**2. Trim the canvas D (north–south depth)** — a square 7×7 canvas (896×896) has
roughly half its height as transparent space above the building. This is invisible
in-game but wastes texture memory. Use a smaller `--footprint WxD` where D < CMS
Height to produce a shorter, non-square canvas. For Shipyard: `--footprint 7x4`
(896×512) instead of `--footprint 7x7` (896×896).

When trimming D, recalculate `base_y` from the front margin you read in the
full-square apply: `base_y = (new_canvas_H − front_px) / new_canvas_H`.

Example: full-square 7×7 apply printed `front 90px`; trimming to 7×4 gives
canvas H=512 → `base_y = (512−90)/512 = 0.824`.

`base_y=0.911` is only the default for square canvases. Trimming D is the one
legitimate non-visual reason to deviate from it.

## 5. Troubleshooting

| Symptom | Cause | Fix |
|---|---|---|
| `exec sent (connection closed before response)` | Reimport outlived the CLI response window | Normal. Wait ~3s, run the read-only verify |
| `addr=NOT REGISTERED` | Brand-new file; auto-registrar didn't fire | Use the registration fallback in the Step 6 snippet (CreateOrMoveEntry into `Art_Facility`, address = file name) |
| `bounds` ≠ footprint | PPU doesn't match canvas (e.g. 640px canvas at PPU 128 must read 5×5) | Re-run import snippet with correct `ppu`; check `--footprint`/`--scale` used in apply |
| Building renders half-a-tile too high in game | Pivot is Center, not BottomCenter | Re-run import snippet; confirm `BottomCenter=True` via read-back, not assumption |
| Building looks oversized / fills the whole plot | Art was scaled to fill the canvas (floor-tile style processing) | Re-process with this pipeline; floorless art must be yard-inset, never fill |
| Building floats above the grass / base pokes out the front | `base_y` wrong for this silhouette | Re-preview with adjusted `--base-y`, re-apply |
| Too much empty space above building in canvas | Canvas D too large for this building | Trim D: re-apply with smaller `--footprint WxD`; recalculate `base_y` to keep front margin constant |
| Off-center look despite symmetric margins | Side-jutting prop skews the visual mass | `--x-offset` a few px and re-apply |
| Adjusted position (x-offset/base_y) seems lost after changing footprint | base_y is relative to canvas height — same pixel front margin needs different base_y on a shorter canvas | Recalculate: `base_y = (new_H - front_px) / new_H` |
| Temptation to lower base_y to reduce "top margin" | Top margin is transparent — irrelevant in-game | Do not touch base_y for top margin. Keep base_y=0.911 on a square canvas (or the D-trim back-solve on a trimmed canvas). Only change base_y if the building visually floats or sinks at the front |
| `apply` aborts with "Content too tall for base_y" | D trimmed too aggressively — building height exceeds canvas | Raise D or lower yard; the tool cannot seat a building taller than `base_y × canvas_H` |
| Source "re-processed" but output identical | Source file wasn't actually updated (check mtime/content dims) | Ask the user to drop the new image into `reference/ai_img/facility/new/` |
| In-game still shows old art | Play-mode sprite cache | Restart Play / re-enter homestead |

## 6. Scope boundaries

- Ships/docks (in water, 6×6) are NOT processed with this pipeline.
- UI icons and goods icons have their own pipelines (`ai_image_processing.md`).
- The image-processing tool itself is documented in
  `tools/python/FACILITY_POSTPROCESSING_V2.md`; this guide is the operational
  procedure around it (source intake → CMS → Unity → verification).
