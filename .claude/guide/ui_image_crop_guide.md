# UI Icon Tight-Crop Guide (non-sticker icons)

How to turn an AI-generated icon PNG into a tightly-cropped PNG that fills a UI
Toolkit button/element the way `-unity-background-scale-mode: scale-to-fit`
expects, for icons that are **not** part of the sticker SVG pipeline.

## Which workflow?

- **HUD sticker-style icon** (cream die-cut halo, dark outline, warm flat
  fills — the top-right/medal-button icon set) → use
  `.claude/guide/ICON_SVG_GUIDE.md`. That pipeline is SOURCE OF TRUTH for its
  14 outputs; **never hand-edit them** — edit `final_icons.mjs` and re-run the
  pipeline instead.
- **Any other / one-off UI icon** (e.g. the close / return-home / tray-expand
  family, or a new single-purpose icon that isn't part of the sticker set) →
  use this guide's AI-generate-then-crop flow.

## The Problem

AI-generated icon PNGs usually ship as a large square canvas (e.g. 1254×1254) with the artwork centered and surrounded by transparent padding plus a soft drop-shadow / glow that fades out into the alpha=0 area.

Unity's sprite auto-trim picks the bounding box of every pixel with `alpha > 0`, which catches the soft glow. The resulting sprite rect is much larger than the visible icon, so `-unity-background-scale-mode: scale-to-fit` shrinks the icon to fit that oversized rect inside the button, leaving an empty border between the artwork and the button frame.

`scale-and-crop` and tweaking the `.meta` `rect:` field do NOT fix this reliably — Unity recomputes the sprite rect from the source PNG's alpha bounds on every reimport (`AssetDatabase.ForceReserializeAssets` reverts manual rect edits).

The robust fix is to crop the PNG file itself to the *solid* icon bbox before Unity imports it, the same way `icon-close.png` / `icon-return-home.png` / `icon-tray-expand.png` were authored.

## Procedure

1. **Locate the source PNG.** Reference assets live under
   `reference/ai_img/icon/new/<name>.png` for icons awaiting processing, and
   `reference/ai_img/icon/backup/<name>.png` for older AI sources kept for
   reference. Do not modify the reference file; treat it as the untouched
   source. Source filenames don't necessarily match the shipped `icon-*`
   name — e.g. `reference/ai_img/icon/new/comback.png` is the source for
   `icon-return-home.png`, `top_expand.png` for `icon-tray-expand.png`.

2. **Compute the solid alpha bbox** with Python + PIL + numpy. Use `alpha >= 128` as the solid-pixel threshold to skip the soft glow.

   ```bash
   python -c "from PIL import Image; import numpy as np; \
   im = Image.open('C:/work/fs1_claude/reference/ai_img/icon/new/<name>.png'); \
   a = np.array(im.split()[-1]); ys, xs = np.where(a >= 128); \
   print(f'bbox x=[{xs.min()},{xs.max()}] y=[{ys.min()},{ys.max()}] w={xs.max()-xs.min()+1} h={ys.max()-ys.min()+1}')"
   ```

3. **Crop and save into Unity Resources.** Crop using `im.crop((left, top, right, bottom))` where `right = xmax + 1`, `bottom = ymax + 1`. Save directly into `FS1/Assets/Resources/Art/UI/Icons/icon-<kebab-name>.png` (overwriting if it exists).

   ```bash
   python -c "from PIL import Image; \
   Image.open('C:/work/fs1_claude/reference/ai_img/icon/new/<name>.png') \
   .crop((<left>, <top>, <xmax+1>, <ymax+1>)) \
   .save('C:/work/fs1_claude/FS1/Assets/Resources/Art/UI/Icons/icon-<kebab-name>.png')"
   ```

4. **Delete the stale `.meta`** so Unity regenerates a fresh GUID and a fresh sprite rect matching the new tight PNG.

   ```bash
   rm FS1/Assets/Resources/Art/UI/Icons/icon-<kebab-name>.png.meta
   ```

   Do NOT copy an existing icon's `.meta` and rename it — duplicate GUIDs cause asset conflicts.

5. **Refresh and verify.**

   ```bash
   unity-cli editor refresh --ignore-version-mismatch
   unity-cli exec "var sp=UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(\"Assets/Resources/Art/UI/Icons/icon-<kebab-name>.png\"); var tex=UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(\"Assets/Resources/Art/UI/Icons/icon-<kebab-name>.png\"); return $\"tex={tex.width}x{tex.height} rect={sp.rect}\";" --ignore-version-mismatch
   ```

   Expected result: `tex=<W>x<H> rect=(x:0.00, y:0.00, width:<W>, height:<H>)` — the sprite rect spans the whole texture because the PNG itself is now tight.

## Button USS

The exact styling depends on the consuming element (a 108×108 medal button, a smaller tray toggle, a 60×60 shared close button, …) — check the existing selector for the icon's button before writing a new one. Two recurring patterns:

- If the artwork already carries its own outline/border (no separate chrome needed), suppress the USS-painted background so it doesn't peek around the artwork: `background-color: rgba(0, 0, 0, 0); border-width: 0;`.
- Leave `-unity-background-scale-mode` at `scale-to-fit` (the common default) so a tight PNG fills the element without distortion, preserving its natural aspect ratio.

## Notes

- `numpy` may emit harmless MINGW-W64 / `RuntimeWarning` lines on Windows — they do not affect the bbox computation.
- If the artwork is rectangular rather than square, the same procedure works; a round button frame will letterbox the non-square sprite, which is usually undesirable for circular buttons. Prefer roughly-square source artwork for those.
- The reference source PNG under `reference/` is never modified. Cropping always produces a new file under `FS1/Assets/Resources/Art/UI/Icons/`.
