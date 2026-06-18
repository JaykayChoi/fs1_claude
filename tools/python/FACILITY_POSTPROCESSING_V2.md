# Facility Post-Processing v2

Turn a raw AI-generated facility image into a game-ready sprite that sits inside its
tile footprint with a grass "yard" margin. This is the **floorless-cottage** recipe
established by `Facility_Brewery`.

## Scope

For **land buildings** that stand on a grass plot and have **no painted ground
tile of their own** — the 3×3 Manufactory / Pen / House style facilities (Mill, Smelter,
Blacksmith, Bakery, GlassWorkshop, …) and larger floorless buildings via `--footprint`
(e.g. the 5×5 Storage).

**Not** for ships or docks (6×6, in water — they do not sit on a grass yard). Process
those separately.

## Why it differs from the old floor-tile pipeline

The old `strip_and_fit` / floor-tile flow assumed a painted isometric ground tile and
cropped/V-carved tightly against it. The v2 art has none, so:

- The source already has a transparent background → **no white-bg flood-fill**, only a
  faint-noise alpha threshold.
- **No isometric V-crop** — there is no floor diamond to carve, and it would slice the
  corner props (barrels, crates).
- The building is **inset** inside its plot: scaled to a fraction of the canvas width and
  seated above the bottom, so the transparent margin renders as the **grass yard** and the
  building never spills past the tile. Collision/passability stays the full N×N footprint
  (CMS `Width`×`Height`), unchanged.

## Canvas, PPU, pivot

```
PPU      = 64 * scale          # 1x -> 64,  2x -> 128
canvas   = (W*PPU) x (D*PPU)   # e.g. 3x3 @ 2x -> 384x384
pivot    = BottomCenter (0.5, 0)
```

`worldBounds == (W, D)` is the invariant that proves the sprite still fits the tiles. Use
**2x** for detailed art that looks muddy at 1x (the brewery does). See
`.claude/rules/FACILITY_ANCHOR.md` for the engine-side anchoring rules.

## Workflow (per facility — always do the visual pick)

Defaults are starting points, not answers: a tall building vs. a squat one needs a
different `base_y`. Never batch-apply fixed defaults.

1. **Preview** candidate yard amounts with the footprint diamond overlaid on grass:
   ```
   python tools/python/facility_postprocessing_v2.py preview \
       --name Facility_Mill --source reference/ai_img/facility/new/Facility_Mill.png
   ```
   → `.omc/state/facility_pp/Facility_Mill_montage.png` (+ per-candidate PNGs). The white
   line is the real 3×3 plot boundary.

2. **Pick** a `yard` from the montage. If the building floats or its base pokes out the
   front, re-preview with a different `--base-y` (and `--x-offset` for a side-jutting prop
   like the brewery's hanging sign).

3. **Apply** the chosen values — writes the asset PNG, records the choice in
   `facility_profiles.json`, and prints the import command to run next:
   ```
   python tools/python/facility_postprocessing_v2.py apply \
       --name Facility_Mill --source reference/ai_img/facility/new/Facility_Mill.png \
       --yard 0.72 --base-y 0.911
   ```

4. **Fix import settings + verify** by running the command `apply` printed. It sets
   spriteMode=Single, alignment=BottomCenter, PPU=64×scale, reimports, and asserts
   `bounds == footprint` plus Addressables registration (`addr=… / Art_Facility`).
   - A brand-new file gets a default-wrong meta, so this step is **mandatory**, not
     optional. Confirm `addr` is not `NOT REGISTERED` — the auto-registrar only fires on a
     real import (see `.claude/rules/ADDRESSABLES.md`).
   - In a running Play session the old sprite is cached; restart Play mode / re-enter the
     homestead to see the new art live.

### Re-running later

`apply --name X` with no tuning flags reads the recorded profile and reproduces the exact
same PNG. That is what makes the batch repeatable.

## Parameters

| Flag | Meaning | Default | Tuning |
|------|---------|---------|--------|
| `--name` | Sprite/asset name (`Facility_Mill`) → output `…/Art/Facility/<name>.png` | — | — |
| `--source` | Raw AI image path | profile | — |
| `--footprint` | `WxD` tiles | `3x3` | `W` must match CMS `Width`; `D` may be less than CMS `Height` to trim unused transparent space at the top (large footprints only — see FACILITY_AI_IMG_IMPORT_GUIDE.md §4) |
| `--scale` | 1 (PPU 64) or 2 (PPU 128) | `2` | 2 for detailed art |
| `--yard` (apply) / `--yards` (preview) | building width as fraction of canvas | apply: profile · preview: `0.82,0.72,0.62` | ↑ bigger building / smaller yard, ↓ smaller / roomier |
| `--base-y` | building-bottom seat as fraction of canvas height | `0.911` | ↑ building forward (less front yard), ↓ back (more) |
| `--x-offset` | horizontal nudge (px) for asymmetric props | `0` | counter a side-jutting sign/chimney |
| `--noise` | alpha noise threshold | `20` | raise if source corners have speckle |

## Files

| Path | Role |
|------|------|
| `tools/python/facility_postprocessing_v2.py` | The tool (image processing only). |
| `tools/python/facility_profiles.json` | Per-facility chosen params (source of truth for re-runs). |
| `.omc/state/facility_pp/` | Ephemeral preview montages / candidates. |
| `FS1/Assets/Content/Homestead/Art/Facility/<name>.png` | Output asset. |

## Reference: footprints

Square footprints (`Width`==`Height` in `FS1/Assets/Editor/CmsRawData/Facility.csv`):
3×3 workshops/pens/house, 4×4 cropland, 5×5 storage, 6×6 dock/ship, 2×2 / 1×1
decorations & trees. v2's default 3×3 covers the workshop set; pass `--footprint` for
the others (ships/docks excluded — see Scope).
