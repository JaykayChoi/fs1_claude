"""Import the shadow-free ship originals and bake the contact shadow + wake.

Source art: reference/ai_img/ship/homestead1.png (docked ship, furled sails) and
homestead2.png (moving ship, unfurled sails) — 1449x1086 RGBA, transparent background,
NO baked shadow, hull fully painted down to the keel. The two sources are co-registered
(near-identical content bboxes), so one shared transform keeps the docked<->moving sprite
swap pixel-aligned.

This replaces the legacy-shadow-removal pipeline (ship_shadow_rework.py) for these
sources: with clean art there is nothing to remove or re-cut — only the normalization and
the paint stages run:

  1. NORMALIZE: kill semi-transparent junk (alpha<20), crop both sources with their UNION
     content bbox (preserves co-registration), LANCZOS-resize and place so the hull lands
     exactly where the legacy art's hull was (opaque bbox x 28..341, bottom y 358 on the
     384x384 canvas) — the docked ship keeps its alignment with the pier with no scene or
     CMS change.
  2. SHADOW: a Facility_Dock-style drop shadow (see paint_dock_shadow) — the reference
     the ships must visually match, since they sit right next to the pier in-scene.
  3. FRAMES: the 8 Anim_* frame PNGs are overwritten with identical copies of their base
     as a SAFE INTERMEDIATE state (identical frames render as a static ship while keeping
     the Animator controllers valid). After running this script with --apply, ALWAYS run
     tools/python/pennant_frames.py and copy its 8 frames over the Assets ones to restore
     the waving-pennant animation. (A procedural water wake was tried in the frames and
     rejected for quality — do not re-add.)

Run:  python tools/python/ship_import_clean.py            # preview to .omc/state only
      python tools/python/ship_import_clean.py --apply    # also write the Assets PNGs
"""

import os
import sys

import numpy as np
from PIL import Image

from ship_shadow_rework import ship_support, support_bottom, hull_arc

SRC_DIR = "reference/ai_img/ship"
ASSET_DIR = "FS1/Assets/Content/Homestead/Art/Facility"
WORK_DIR = ".omc/state/ship-shadow-work"

# (source file, asset base name, docked?) — homestead1 is the docked ship, 2 the moving.
SHIPS = [
    ("homestead1.png", "Facility_Ship", True),
    ("homestead2.png", "Facility_Ship_2", False),
]

CANVAS = 384
# Legacy hull placement on the canvas (opaque bbox of the original art): the new hull is
# scaled/placed to these so the in-scene dock alignment is untouched.
TARGET_X0 = 28
TARGET_X1 = 341
TARGET_BOTTOM_Y = 358
# Content threshold for the source crop; below 20 alpha is generation junk and killed.
ALPHA_JUNK = 20
ALPHA_CONTENT = 50


def load_normalized():
    """Load both sources, apply the SHARED crop/scale/placement, return 384x384 arrays."""
    imgs = []
    boxes = []
    for fname, _, _ in SHIPS:
        img = Image.open(f"{SRC_DIR}/{fname}").convert("RGBA")
        px = np.array(img)
        px[px[:, :, 3] < ALPHA_JUNK] = (0, 0, 0, 0)
        al = px[:, :, 3]
        ys, xs = np.where(al > ALPHA_CONTENT)
        boxes.append((xs.min(), xs.max(), ys.min(), ys.max()))
        imgs.append(px)
    # Union bbox: both ships cropped identically so they stay co-registered.
    x0 = min(b[0] for b in boxes)
    x1 = max(b[1] for b in boxes)
    y0 = min(b[2] for b in boxes)
    y1 = max(b[3] for b in boxes)
    src_w = x1 - x0 + 1
    src_h = y1 - y0 + 1
    scale = (TARGET_X1 - TARGET_X0 + 1) / float(src_w)
    out_w = int(round(src_w * scale))
    out_h = int(round(src_h * scale))
    paste_x = TARGET_X0
    paste_y = TARGET_BOTTOM_Y - out_h + 1
    print(f"union bbox {x0}..{x1} x {y0}..{y1}, scale {scale:.4f}, "
          f"placed at ({paste_x},{paste_y}) size {out_w}x{out_h}")

    results = []
    for px in imgs:
        crop = Image.fromarray(px[y0:y1 + 1, x0:x1 + 1])
        resized = crop.resize((out_w, out_h), Image.LANCZOS)
        canvas = Image.new("RGBA", (CANVAS, CANVAS), (0, 0, 0, 0))
        canvas.paste(resized, (paste_x, paste_y), resized)
        results.append(np.array(canvas))
    return results


# ── Directional cast shadow (light at the screen's UPPER-LEFT) ─────────────────────────
# Project convention for this project's iso scenes: light upper-left, shadows fall to the
# LOWER-RIGHT (screen). The shadow is the ship's lower silhouette projected onto the
# water: a pixel h px above the waterline lands SHEAR*h to the right and FLATTEN*h below
# the waterline — so the hull's shape sweeps away to the SE instead of dropping straight
# down (which reads as a noon/overhead light).
# Not pure black and only moderately opaque (per the iso-art convention: darkened
# background tone at ~20-40%); near-neutral dark so it sits on the cyan sea without
# clashing with the pier's warm shadow next door. 100 (~39%) — a water shadow should stay
# airy and translucent.
SHADOW_RGB = (28, 32, 33)
SHADOW_ALPHA = 100
# Depth of the shadow band below the waterline curve (px) at the hull's middle.
# 17 * the 2:1 shear puts the band's far corner ~34 px to the right — within the
# conventional 0.3-0.7 tile shadow length at PPU 64.
SHADOW_DROP = 17.0
# Horizontal lean per px of band depth. 2.0 = exactly the iso tile's lower-right edge
# direction (screen 2:1), the most stable-looking cast direction on a diamond grid.
SHADOW_SKEW = 2.0
# Columns over which the drop tapers toward the bow end (rounded cap). The stern end
# does NOT taper — the shadow runs PAST it (light from the upper-left).
SHADOW_BOW_TAPER = 30
# Front-to-back asymmetry: depth scale at the bow end (light side hugs the hull) growing
# to 1.0 at the stern (shadow side stretches away) — the ship is long and pointed, and a
# uniform band reads as a round blob.
SHADOW_BOW_DEPTH = 0.55
# How far the band continues beyond the stern (px), with a rounded decaying tip — the
# long tail is what sells the low upper-left light.
SHADOW_STERN_EXT = 44
# Mast-height hint: a faint elongated lobe along the cast direction past the stern,
# standing in for the masts/rigging shadow (a true projection would run far off the 384
# canvas; this saturating hint stays inside it). Center offset is from the stern
# waterline point, sigmas are along/perpendicular to the SE cast axis.
MAST_LOBE_ALPHA = 52
MAST_LOBE_OFFSET = 22.0
MAST_LOBE_SIGMA_ALONG = 26.0
MAST_LOBE_SIGMA_PERP = 7.5
# Box-blur passes over the finished alpha: a water shadow reads best with very soft edges.
SHADOW_BLUR_PASSES = 4


def paint_cast_shadow(canvas_shape, xs, ys):
    """RGBA layer: one clean shadow mass leaning to the lower-right (light upper-left).

    A true silhouette projection of a ship this detailed throws detached slivers (the
    aftercastle wall, poles) that read as artifacts, so this is the artist's version
    instead: the waterline band sheared along the iso tile's lower-right edge into a
    single parallelogram mass — bow end rounded short (closest to the light), stern end
    running past the hull (away from the light).
    """
    h, w = canvas_shape
    alpha = np.zeros((h, w), np.float64)
    n = len(xs)
    ext = int(SHADOW_STERN_EXT)
    for i in range(n + ext):
        if i < n:
            x = int(xs[i])
            y0 = ys[i]
            # Rounded cap at the bow only; the stern keeps full depth into the extension.
            bow_end = i
            taper = min(1.0, bow_end / float(SHADOW_BOW_TAPER))
            taper = taper * taper * (3.0 - 2.0 * taper)
            # Bow-to-stern depth ramp: tight under the bow (light side), deepest at the
            # stern — the asymmetry that makes the mass read long and directional.
            depth_ramp = SHADOW_BOW_DEPTH + (1.0 - SHADOW_BOW_DEPTH) * (i / float(n - 1))
            drop = SHADOW_DROP * depth_ramp * (0.25 + 0.75 * taper)
            a_col = SHADOW_ALPHA * min(1.0, bow_end / 6.0)
        else:
            # Past the stern: flat waterline, depth and opacity decay to a rounded tip.
            # Linear-ish decay (not quadratic) keeps the tail long and tapered.
            x = int(xs[-1]) + (i - n + 1)
            y0 = ys[-1]
            t = (i - n + 1) / float(ext)
            decay = (1.0 - t) ** 1.3
            drop = SHADOW_DROP * decay
            a_col = SHADOW_ALPHA * decay
            if x >= w or drop < 1.0:
                break
        # 2 px of tuck above the curve closes the seam against the hull's AA edge; below
        # the curve each row leans right by SKEW px per px of depth.
        for y in range(max(0, int(y0) - 2), min(h - 1, int(y0 + drop)) + 1):
            d = max(0, y - y0)
            sx = int(round(x + SHADOW_SKEW * d))
            if 0 <= sx < w:
                alpha[y, sx] = max(alpha[y, sx], a_col)
                # Double-write one neighbor so the 2:1 stepping leaves no pinholes.
                if sx + 1 < w:
                    alpha[y, sx + 1] = max(alpha[y, sx + 1], a_col)

    # Mast-height hint: faint elongated lobe along the SE cast axis past the stern. The
    # axis on screen is the iso tile's lower-right edge direction (2:1).
    ax, ay = 0.894, 0.447
    cx = float(xs[-1]) + MAST_LOBE_OFFSET * ax
    cy = float(ys[-1]) + MAST_LOBE_OFFSET * ay
    yy, xx = np.mgrid[0:h, 0:w].astype(np.float64)
    du = (xx - cx) * ax + (yy - cy) * ay
    dv = -(xx - cx) * ay + (yy - cy) * ax
    lobe = MAST_LOBE_ALPHA * np.exp(
        -((du / MAST_LOBE_SIGMA_ALONG) ** 2) - ((dv / MAST_LOBE_SIGMA_PERP) ** 2))
    alpha = np.maximum(alpha, lobe)

    # Canvas-border fade: the longer tail + lobe may approach the right edge; fading the
    # last few px guarantees no hard clip line ever shows in game.
    border = np.minimum(np.minimum(xx, w - 1 - xx), np.minimum(yy, h - 1 - yy))
    alpha *= np.clip(border / 6.0, 0.0, 1.0)

    for _ in range(SHADOW_BLUR_PASSES):
        padded = np.pad(alpha, 1, mode="constant")
        alpha = sum(padded[dy:dy + h, dx:dx + w]
                    for dy in range(3) for dx in range(3)) / 9.0

    layer = np.zeros((h, w, 4), np.uint8)
    layer[:, :, 0] = SHADOW_RGB[0]
    layer[:, :, 1] = SHADOW_RGB[1]
    layer[:, :, 2] = SHADOW_RGB[2]
    layer[:, :, 3] = np.clip(alpha, 0, 255).astype(np.uint8)
    return layer


def bake_shadow(px):
    """Directional cast shadow under the clean hull -> composited array."""
    support = ship_support(px)
    bottom = support_bottom(support)
    xs, ys = hull_arc(bottom)
    shadow = paint_cast_shadow(px.shape[:2], xs, ys)
    out = Image.fromarray(shadow)
    out.alpha_composite(Image.fromarray(px))
    print(f"  shadow arc x {xs[0]}..{xs[-1]}, deepest y {int(max(ys))}")
    return np.array(out)


def make_preview(arr, path):
    sea = (174, 215, 214, 255)
    bg = Image.new("RGBA", (arr.shape[1], arr.shape[0]), sea)
    bg.alpha_composite(Image.fromarray(arr))
    bg.resize((bg.width * 2, bg.height * 2), Image.NEAREST).save(path)


def main():
    os.makedirs(WORK_DIR, exist_ok=True)
    apply_to_assets = "--apply" in sys.argv
    normalized = load_normalized()
    for (_, asset, docked), px in zip(SHIPS, normalized):
        final = bake_shadow(px)
        Image.fromarray(final).save(f"{WORK_DIR}/{asset}_new.png")
        make_preview(final, f"{WORK_DIR}/{asset}_preview2x.png")
        if not apply_to_assets:
            continue
        Image.fromarray(final).save(f"{ASSET_DIR}/{asset}.png")
        print(f"  applied -> {ASSET_DIR}/{asset}.png")
        # Pennant redo pending: identical frames keep the controllers valid while
        # rendering as static ships. No wake (rejected for quality).
        prefix = "Anim_Facility_Ship" if docked else "Anim_Facility_Ship2"
        for k in range(4):
            Image.fromarray(final).save(f"{ASSET_DIR}/{prefix}_{k + 1}.png")
        print("  frames: 4 static copies (pennant postponed)")
    if not apply_to_assets:
        print("preview only - rerun with --apply to overwrite the Assets PNGs")


if __name__ == "__main__":
    main()
