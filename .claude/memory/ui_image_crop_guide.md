# UI Icon Tight-Crop Guide

How to import an AI-generated icon PNG (e.g. files under `reference/ai_generated_img/icon/`) into a UI Toolkit medal button so it fills the button like the existing `icon-harvest-all.png` does.

## The Problem

AI-generated icon PNGs usually ship as a large square canvas (e.g. 1254×1254) with the medal artwork centered and surrounded by transparent padding plus a soft drop-shadow / glow that fades out into the alpha=0 area.

Unity's sprite auto-trim picks the bounding box of every pixel with `alpha > 0`, which catches the soft glow. The resulting sprite rect is much larger than the visible medal, so `-unity-background-scale-mode: scale-to-fit` shrinks the medal to fit that oversized rect inside the button, leaving an empty border between the artwork and the button frame.

`scale-and-crop` and tweaking the `.meta` `rect:` field do NOT fix this reliably — Unity recomputes the sprite rect from the source PNG's alpha bounds on every reimport (`AssetDatabase.ForceReserializeAssets` reverts manual rect edits).

The robust fix is to crop the PNG file itself to the *solid* medal bbox before Unity imports it, the same way `icon-harvest-all.png` was authored.

## Procedure

1. **Locate the source PNG.** Reference assets live under `reference/ai_generated_img/icon/<name>.png`. Do not modify the reference file; treat it as the untouched source.

2. **Compute the solid alpha bbox** with Python + PIL + numpy. Use `alpha >= 128` as the solid-pixel threshold to skip the soft glow.

   ```bash
   python -c "from PIL import Image; import numpy as np; \
   im = Image.open('C:/work/fs1_claude/reference/ai_generated_img/icon/<name>.png'); \
   a = np.array(im.split()[-1]); ys, xs = np.where(a >= 128); \
   print(f'bbox x=[{xs.min()},{xs.max()}] y=[{ys.min()},{ys.max()}] w={xs.max()-xs.min()+1} h={ys.max()-ys.min()+1}')"
   ```

3. **Crop and save into Unity Resources.** Crop using `im.crop((left, top, right, bottom))` where `right = xmax + 1`, `bottom = ymax + 1`. Save directly into `FS1/Assets/Resources/Art/UI/Icons/icon-<kebab-name>.png` (overwriting if it exists).

   ```bash
   python -c "from PIL import Image; \
   Image.open('C:/work/fs1_claude/reference/ai_generated_img/icon/<name>.png') \
   .crop((<left>, <top>, <xmax+1>, <ymax+1>)) \
   .save('C:/work/fs1_claude/FS1/Assets/Resources/Art/UI/Icons/icon-<kebab-name>.png')"
   ```

4. **Delete the stale `.meta`** so Unity regenerates a fresh GUID and a fresh sprite rect matching the new tight PNG.

   ```bash
   rm FS1/Assets/Resources/Art/UI/Icons/icon-<kebab-name>.png.meta
   ```

   Do NOT copy `icon-harvest-all.png.meta` and rename it — duplicate GUIDs cause asset conflicts.

5. **Refresh and verify.**

   ```bash
   unity-cli editor refresh --ignore-version-mismatch
   unity-cli exec "var sp=UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(\"Assets/Resources/Art/UI/Icons/icon-<kebab-name>.png\"); var tex=UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(\"Assets/Resources/Art/UI/Icons/icon-<kebab-name>.png\"); return $\"tex={tex.width}x{tex.height} rect={sp.rect}\";" --ignore-version-mismatch
   ```

   Expected result: `tex=<W>x<H> rect=(x:0.00, y:0.00, width:<W>, height:<H>)` — the sprite rect spans the whole texture because the PNG itself is now tight.

## Button USS

For medal buttons whose artwork is a full circular medallion (matches `.main-hud__medal-btn`'s 108×108 / 135×135 circle), the artwork already has its own brass border. Suppress the USS-painted brass background so it doesn't peek around the artwork:

```css
#main-hud__<feature>-button {
    background-image: url("../../../Resources/Art/UI/Icons/icon-<kebab-name>.png");
    background-color: rgba(0, 0, 0, 0);
    border-width: 0;
}
```

Leave `-unity-background-scale-mode` at the default (`scale-to-fit` inherited from `.main-hud__medal-btn`). With a tight PNG, scale-to-fit fills the button without distortion.

## Notes

- `numpy` may emit harmless MINGW-W64 / `RuntimeWarning` lines on Windows — they do not affect the bbox computation.
- If the artwork is rectangular rather than circular, the same procedure works; the button will simply render the non-square sprite letterboxed inside the round button frame, which is usually undesirable for medal buttons. Prefer roughly-square source artwork for these buttons.
- The reference source PNG under `reference/` is never modified. Cropping always produces a new file under `FS1/Assets/Resources/Art/UI/Icons/`.
