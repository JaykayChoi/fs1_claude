"""Procedural water-wake painter for the MOVING homestead ship (Facility_Ship_2).

The moving ship always travels bow-first toward the dock lane's minus direction (screen
down-left): HomesteadShipArrivalBinder derives both the arrival start and the departure
exit on the same +laneX axis, so the ship "flows through the dock in one direction" and a
baked directional wake is always correct. The wake elements:

  - STERN WAKE: a fading V of foam trailing behind the stern along the +lane screen axis
    (2:1 iso, up-right), with a traveling ripple inside the V;
  - BOW WAVE: a foam mound pushed ahead of the cutwater (down-left);
  - WATERLINE FOAM: a thin animated foam line running along the hull-bottom arc.

All foam is painted UNDER the ship sprite (the hull occludes it), in 4 phases matching the
4 pennant animation frames — pennant_frames.py calls paint_wake(base, k) per frame, so the
foam shimmers at the same 6 fps / wind-gust cadence as the pennant with zero runtime code.
The BASE Facility_Ship_2.png stays wake-free: it is the no-controller fallback, and the
Animator drives m_Sprite from its first frame, so the wake appears with the animation.

Geometry: the sprite canvas is world-aligned, so the lane axis projects to the fixed
screen direction (+0.894, -0.447) (image y down). Lateral spread uses the other iso cell
axis. The stern/bow anchor points are derived from the hull-bottom arc via the silhouette
helpers shared with ship_shadow_rework.py — they adapt automatically if the art changes.

Run standalone for a preview:  python tools/python/ship_wake.py
Writes 4 phase previews + an animated gif to .omc/state/ship-shadow-work/.
"""

import os

import numpy as np
from PIL import Image

from ship_shadow_rework import ship_support, support_bottom, hull_arc

# Foam color: near-white with a cold touch, matching the pale cyan sea family.
FOAM_RGB = (240, 250, 252)
# Peak foam alpha. Foam is additive atmosphere, not solid paint — 200 reads clearly on the
# pale sea while still letting it through.
FOAM_ALPHA = 200

# Trailing direction of the wake on screen = +lane axis of the iso grid (cell +x projects
# to (+0.5, +0.25) world = 2:1 up-right on screen; image y is flipped).
AX, AY = 0.894, -0.447
# Lateral axis of the water plane = the other iso cell axis (+cell y), projected.
BX, BY = -0.894, -0.447

# Stern wake: length along the lane (px). 72 fades out ~10 px before the canvas's right
# edge (stern x ~310 + 72*0.894 ≈ 374), so the trail never cuts off at the border.
WAKE_LEN = 72.0
# V half-width grows as spread * distance + W0. The wake is a FILLED foam fan (see
# paint_wake), so the spread is kept tight — a wide flare of solid foam reads as a slick,
# not a wake.
WAKE_SPREAD = 0.30
WAKE_W0 = 4.0
# Ripple wavelength inside the fan (px along the lane); crests travel backward per phase.
RIPPLE_LEN = 26.0
# Churn: the bright turbulence burst right behind the stern (gaussian length along the
# lane). This is what visually attaches the trail to the hull.
CHURN_LEN = 12.0

# Bow wave: foam mound center this many px ahead of the cutwater, with the given
# along/lateral gaussian radii. Sized to read as the ship PUSHING water aside.
BOW_AHEAD = 5.0
BOW_RA = 6.0
BOW_RB = 16.0
# Bow anchor search: only silhouette pixels within this many px above the hull's deepest
# point count as "near the waterline" — it keeps the search off the bowsprit, which is
# even further ahead along the motion axis but hangs in the air.
BOW_WATERLINE_BAND = 60

# Waterline foam line: vertical thickness falloff (px below the hull-bottom arc) and the
# wavelength of its traveling brightness modulation (px along the arc).
SIDE_THICK = 3.5
SIDE_WAVELEN = 34.0
SIDE_STRENGTH = 0.8  # relative to FOAM_ALPHA

FRAMES = 4


def _value_noise(h, w):
    """Deterministic per-pixel speckle in [0.82, 1.0] — breaks up mathematically smooth
    gradients so the foam reads organic. Pure function of pixel position (reproducible)."""
    yy, xx = np.mgrid[0:h, 0:w].astype(np.float64)
    n = np.sin(xx * 12.9898 + yy * 78.233) * 43758.5453
    return 0.82 + 0.18 * (n - np.floor(n))


def paint_wake(base, k, frames=FRAMES):
    """Composite phase-k wake foam UNDER the ship sprite.

    base: HxWx4 uint8 RGBA of the moving ship (shadow already baked in).
    k: frame index 0..frames-1 -> ripple phase k/frames of a full cycle.
    Returns (out_rgba_uint8, changed_mask) where changed_mask marks every pixel that
    differs from base — pennant_frames.py uses it to scope its byte-identity assert.
    """
    h, w = base.shape[:2]
    phase = 2.0 * np.pi * k / frames

    support = ship_support(base)
    bottom = support_bottom(support)
    arc_x, arc_y = hull_arc(bottom)
    # Stern = trailing end of the hull-bottom arc (the ship moves bow-first, down-left).
    sx, sy = float(arc_x[-1]), float(arc_y[-1]) - 2.0
    # Bow = the silhouette pixel furthest ALONG THE MOTION DIRECTION near the waterline —
    # the cutwater's water contact. The arc's left end is unreliable here (it can stop on
    # rigging-adjacent columns far above the stem), and the unrestricted extreme point
    # would be the airborne bowsprit tip, hence the waterline band filter.
    deepest = float(np.max(arc_y))
    sup_y, sup_x = np.where(support)
    near_wl = sup_y >= deepest - BOW_WATERLINE_BAND
    ahead_score = -AX * sup_x[near_wl] - AY * sup_y[near_wl]
    lead = int(np.argmax(ahead_score))
    bx = float(sup_x[near_wl][lead])
    by = float(sup_y[near_wl][lead]) - 1.0

    yy, xx = np.mgrid[0:h, 0:w].astype(np.float64)
    det = AX * BY - AY * BX

    def plane_coords(px0, py0):
        """Invert pixel offset = a*(AX,AY) + b*(BX,BY) around an anchor point."""
        dx = xx - px0
        dy = yy - py0
        a = (dx * BY - dy * BX) / det
        b = (AX * dy - AY * dx) / det
        return a, b

    intensity = np.zeros((h, w), np.float64)

    # ── Stern wake fan (drawn UNDER the ship) ──
    # A FILLED foam fan, not two thin arm lines: a triangular wash whose density falls
    # off from the centerline, with a traveling ripple riding inside it and a bright
    # churn burst right behind the stern so the trail visibly originates at the hull.
    # (The first thin-arms design read as two detached white streaks — artificial.)
    a, b = plane_coords(sx, sy)
    fade = np.clip(1.0 - a / WAKE_LEN, 0.0, 1.0) ** 1.2
    fade *= np.clip(a / 3.0 + 1.0, 0.0, 1.0)          # short fade-in just behind the stern
    arm = WAKE_SPREAD * np.maximum(a, 0.0) + WAKE_W0  # fan half-width at distance a
    lat = np.abs(b) / np.maximum(arm, 1e-3)           # 0 centerline .. 1 fan edge
    ripple = 0.5 + 0.5 * np.sin(2.0 * np.pi * a / RIPPLE_LEN - phase)
    fan = np.clip(1.0 - lat ** 1.6, 0.0, 1.0) * (0.62 + 0.38 * ripple) * 0.85
    churn = np.exp(-((np.maximum(a, 0.0) / CHURN_LEN) ** 2)) \
        * np.clip(1.0 - lat ** 2, 0.0, 1.0)
    intensity = np.maximum(intensity, fade * np.maximum(fan, churn))

    # ── Bow wave (drawn UNDER the ship) ──
    a2, b2 = plane_coords(bx, by)
    ahead = -a2  # distance ahead of the cutwater, along the motion direction
    pulse = 0.85 + 0.15 * np.sin(phase + np.pi / 2.0)
    bow = np.exp(-(((ahead - BOW_AHEAD) / BOW_RA) ** 2) - ((b2 / BOW_RB) ** 2)) * pulse
    intensity = np.maximum(intensity, bow)

    # ── Waterline foam line along the hull-bottom arc (drawn OVER the ship) ──
    # Over, not under: under the ship it lands beneath the baked contact-shadow skirt and
    # washes out to gray; over the ship it laps 1-2 px onto the hull's bottom edge, which
    # is exactly what moving water against a hull looks like.
    line = np.zeros((h, w), np.float64)
    n = len(arc_x)
    for i in range(n):
        x = int(arc_x[i])
        y0 = arc_y[i] - 1.0
        end_fade = min(1.0, min(i, n - 1 - i) / 18.0)
        # Bow-weighted: the foam is strongest where the hull CUTS the water (arc index 0
        # is the bow end) and tapers toward the stern, where the fan takes over.
        bow_weight = 1.25 - 0.6 * (i / float(n - 1))
        trav = 0.55 + 0.45 * np.sin(2.0 * np.pi * i / SIDE_WAVELEN + phase)
        ylo = max(0, int(y0) - 1)
        yhi = min(h - 1, int(y0 + SIDE_THICK) + 1)
        for y in range(ylo, yhi + 1):
            t = abs(y - y0) / SIDE_THICK
            v = SIDE_STRENGTH * bow_weight * end_fade * trav * max(0.0, 1.0 - t * t)
            if v > line[y, x]:
                line[y, x] = v

    # Organic speckle + hard fade at the canvas border (no clipped foam at the edge).
    noise = _value_noise(h, w)
    border = np.clip(np.minimum(np.minimum(xx, w - 1 - xx),
                                np.minimum(yy, h - 1 - yy)) / 6.0, 0.0, 1.0)
    under_a = np.clip(intensity * noise * border * FOAM_ALPHA, 0, 255).astype(np.uint8)
    over_a = np.clip(line * noise * border * FOAM_ALPHA, 0, 255).astype(np.uint8)

    # Manual compositing restricted to foam pixels. PIL's alpha_composite would also
    # rewrite the hidden RGB of fully transparent pixels and round semi-alpha RGB across
    # the whole canvas — ~92k changed pixels of pure noise, which would make the
    # changed-mask (and pennant_frames' byte-identity assert scoped by it) useless.
    out = base.copy()
    _blend_under(out, under_a)
    _blend_over(out, over_a)
    changed = np.any(out != base, axis=2)
    return out, changed


def _blend_under(px, foam_a):
    """src-over with the SHIP on top: foam shows only through transparency, in-place."""
    m = foam_a > 0
    fa = foam_a[m].astype(np.float64) / 255.0
    ba = px[:, :, 3][m].astype(np.float64) / 255.0
    out_a = ba + fa * (1.0 - ba)
    safe = np.maximum(out_a, 1e-6)
    for c in range(3):
        src = px[:, :, c][m].astype(np.float64)
        px[:, :, c][m] = np.round(
            (src * ba + FOAM_RGB[c] * fa * (1.0 - ba)) / safe).astype(np.uint8)
    px[:, :, 3][m] = np.round(out_a * 255.0).astype(np.uint8)


def _blend_over(px, foam_a):
    """src-over with the FOAM on top: foam laps onto whatever is beneath, in-place."""
    m = foam_a > 0
    fa = foam_a[m].astype(np.float64) / 255.0
    ba = px[:, :, 3][m].astype(np.float64) / 255.0
    out_a = fa + ba * (1.0 - fa)
    safe = np.maximum(out_a, 1e-6)
    for c in range(3):
        dst = px[:, :, c][m].astype(np.float64)
        px[:, :, c][m] = np.round(
            (FOAM_RGB[c] * fa + dst * ba * (1.0 - fa)) / safe).astype(np.uint8)
    px[:, :, 3][m] = np.round(out_a * 255.0).astype(np.uint8)


def main():
    work = ".omc/state/ship-shadow-work"
    os.makedirs(work, exist_ok=True)
    # Prefer the in-progress reworked sprite if present (pre --apply), else the asset.
    src = f"{work}/Facility_Ship_2_new.png"
    if not os.path.exists(src):
        src = "FS1/Assets/Content/Homestead/Art/Facility/Facility_Ship_2.png"
    base = np.array(Image.open(src).convert("RGBA"))
    sea = (174, 215, 214, 255)
    gif = []
    for k in range(FRAMES):
        out, changed = paint_wake(base, k)
        bg = Image.new("RGBA", (base.shape[1], base.shape[0]), sea)
        bg.alpha_composite(Image.fromarray(out))
        bg.save(f"{work}/wake_phase_{k}.png")
        gif.append(bg.resize((bg.width, bg.height), Image.NEAREST).convert("P"))
        print(f"phase {k}: changed px {int(changed.sum())}")
    gif[0].save(f"{work}/wake_preview.gif", save_all=True, append_images=gif[1:],
                duration=160, loop=0)
    print("previews written to", work)


if __name__ == "__main__":
    main()
