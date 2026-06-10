"""Rebuild the baked water shadow under the two homestead ship sprites.

Problem with the legacy art: both Facility_Ship.png and Facility_Ship_2.png carry a
hand-painted drop shadow that is (a) very dark (alpha mean ~180), (b) offset far to the
LOWER-LEFT of the hull even though the art's light source is the upper-left (sail
highlights), and (c) clipped flat against the canvas bottom edge (y=383). On the pale
homestead sea it reads as the ship floating in mid-air. Other facility sprites carry no
baked shadow at all, so the ship's heavy blob is also stylistically inconsistent.

Pipeline, per ship:
  1. REMOVE the legacy shadow geometrically ("the ship rests ON the water"): build a
     silhouette-support mask, then unconditionally wipe everything BELOW each column's
     support bottom and everything LEFT/RIGHT of each row's support extent (the blob wraps
     around the hull on all open sides). Color rules alone cannot do this — see
     ship_support() for why.
  2. PAINT a two-part contact shadow:
       - a SKIRT that hugs the hull's bottom curve (per-column vertical falloff from the
         silhouette line), so the soft edge follows the bow/keel/stern arc exactly;
       - a wider, fainter POOL ellipse under the hull center for the "water darkening".
     Slight SE (down-right) bias matches the art's upper-left light. Cool blue-gray tint
     instead of black so it reads as shaded water.
  3. COMPOSITE the cleaned ship back over the shadow layer.

Run:  python tools/python/ship_shadow_rework.py            # preview only
      python tools/python/ship_shadow_rework.py --apply    # also overwrite the Assets PNGs

Outputs (always) to .omc/state/ship-shadow-work/:
  <name>_new.png       — final sprite (transparent bg)
  <name>_preview.png   — before | after side-by-side over the sea color, 2x nearest

After --apply, regenerate the 8 pennant animation frames (they must stay byte-identical
to the base outside the animated regions): python tools/python/pennant_frames.py
"""

import os
import sys

import numpy as np
from PIL import Image

ASSET_DIR = "FS1/Assets/Content/Homestead/Art/Facility"
WORK_DIR = ".omc/state/ship-shadow-work"
SHIPS = ["Facility_Ship", "Facility_Ship_2"]

# ── Legacy-shadow removal ──────────────────────────────────────────────────────────────
# Only y >= this is wiped: the legacy blob (incl. its faint fringe behind the stern, up to
# y ~170) lives below; the pennant (y 8..60) and the upper rigging web sit safely above.
REMOVE_Y_MIN = 150
# Rows/columns of anti-aliasing kept beyond the silhouette so edges stay soft instead of
# cut to a hard aliased line. The wipe beyond this is unconditional, so the grace rows are
# the only surviving edge feather.
AA_GRACE_PX = 2

# ── New contact shadow ─────────────────────────────────────────────────────────────────
# Cool blue-gray: shaded WATER, not a black hole. Matches the pale cyan sea tone family.
SHADOW_RGB = (22, 38, 56)
# Skirt = the rim hugging the hull bottom curve, in TWO layers. The original art was
# painted to sit on a big dark blob, so its hull bottom is near-black mottled paint that
# was never meant to touch bright sea directly — a light skirt leaves a harsh ragged
# contrast line. The CORE layer is a strong, tight water-contact darkening the dark hull
# melts into (recreating what the blob provided, but hugging the waterline); the OUTER
# layer fades that into the sea.
SKIRT_CORE_ALPHA = 170
SKIRT_CORE_RY = 7
SKIRT_ALPHA = 100
SKIRT_RY = 16
# Horizontal feather length (px) at the bow/stern ends of the skirt arc.
SKIRT_FEATHER = 26
# Pool = the wide soft darkening under the hull — the main readable "shadow". 110 is the
# visibility middle ground: the legacy blob (alpha ~180+) read clearly but was far too
# heavy; the first rework (60) disappeared against the pale sea. RY 20 with the center
# ~2 px below the waterline keeps the whole pool inside the canvas (deepest ~357 + 2 + 20
# = 379 < 383 — no clipped flat edge like the legacy art, which ran off y=383).
POOL_ALPHA = 110
POOL_RY = 20
POOL_RX_MARGIN = 32
# SE bias of the pool center (px): the art is lit from the upper-left, so the shadow leans
# slightly down-right. Kept subtle — it is a water shadow, not a ground cast.
POOL_BIAS_X = 10
POOL_BIAS_Y = 2
# Falloff sharpness for the pool: alpha = PEAK * (1 - d^2)^FALLOFF over normalized
# elliptical distance d. 1.4 keeps a broad visible core with a soft, band-free edge.
POOL_FALLOFF = 1.4

# ── Waterline band (boot-stripe) ───────────────────────────────────────────────────────
# The hull paint just above the waterline is mottled dark-on-brown — texture that
# originally dissolved into the legacy shadow blob and, once the blob is gone, reads as a
# chewed/smeared edge against the bright sea. A deliberate boot-stripe fixes it: the band
# is tangentially smoothed (along the waterline curve) to even out the blotches, then
# darkened toward a consistent near-black, so the bottom reads as one intentional painted
# waterline. Height of the band above the curve (px) — must cover the full mottled lower
# strake (~10-12 px), not just the edge rows, or the blotches above the stripe still read
# as a chewed edge.
BAND_H = 11.0
# Target hue of the stripe (dark warm brown-black, matches the hull's darkest paint).
BAND_RGB = (28, 23, 19)
# Max blend strength toward BAND_RGB at the curve (fades to 0 at the band's top edge).
BAND_DARKEN = 0.62
# Max tangential-smoothing blend at the curve.
BAND_SMOOTH = 0.7

# Arc extraction: walking outward from the deepest hull column, stop when the bottom rises
# more than this above the deepest point (aftercastle / rigging territory) ...
ARC_MAX_RISE = 75
# ... or when adjacent columns jump more than this (the smooth hull curve breaks at the
# rope-under-the-bowsprit and at the aftercastle's vertical edge).
ARC_MAX_STEP = 6


def saturation(rgb):
    """Per-pixel max(R,G,B)-min(R,G,B) as int array — cheap stand-in for HSV saturation."""
    mx = rgb.max(axis=2).astype(int)
    mn = rgb.min(axis=2).astype(int)
    return mx - mn


def run3(mask, axis):
    """Pixels that belong to a run of >= 3 consecutive True values along the given axis."""
    a = mask & np.roll(mask, 1, axis=axis) & np.roll(mask, 2, axis=axis)
    # Kill the roll wrap-around at the leading edge.
    if axis == 0:
        a[:2, :] = False
    else:
        a[:, :2] = False
    return a | np.roll(a, -1, axis=axis) | np.roll(a, -2, axis=axis)


def ship_support(px):
    """Boolean mask of pixels that anchor the ship's silhouette.

    Why not color rules alone: large parts of the hull are slightly semi-transparent
    (alpha bimodal at exactly 255 and 253), the hull's dark waterline stripe and the bow
    front are just as dark and neutral as the shadow, and the shadow blob itself contains
    fully OPAQUE dark strokes under the keel. The discriminators that hold up:
      - alpha == 255 is ship art (the smooth shadow gradient itself never reaches 255;
        its few opaque debris strokes are killed by the run filter below);
      - alpha == 253 is ambiguous and needs a color gate: hull stripe pixels are brownish
        (sat p50 ~30) or lit, shadow pixels near-neutral dark (sat p50 ~2-7);
      - silhouette support requires a RUN of >= 3 core pixels (vertically OR horizontally):
        solid art and rigging lines (~3 px thick) form runs; the scattered shadow specks
        that pass the gates do not, so they cannot droop the silhouette into the blob.
    """
    alpha = px[:, :, 3].astype(int)
    rgb = px[:, :, :3].astype(int)
    lum = rgb.mean(axis=2)
    sat = saturation(px[:, :, :3])
    core = (alpha == 255) | ((alpha >= 253) & ((sat >= 12) | (lum >= 80)))
    return run3(core, axis=0) | run3(core, axis=1)


def support_bottom(support):
    """Per-column bottom-most support y (-1 where none), max-filtered +/-2 columns so a
    column whose lowest pixels narrowly miss the support rules borrows its neighbors'
    deeper bottom instead of exposing its own hull bottom to the wipe."""
    h, w = support.shape
    has = support.any(axis=0)
    bottom = (h - 1) - np.argmax(support[::-1, :], axis=0)
    bottom[~has] = -1
    padded = np.pad(bottom, 2, constant_values=-1)
    return np.max(np.stack([padded[i:i + w] for i in range(5)]), axis=0)


def remove_legacy_shadow(px, support, bottom_y):
    """Wipe everything outside the silhouette, in-place; returns the mask for debugging.

    The wipe is UNCONDITIONAL (no alpha or color guard): the ship rests ON the water, so
    anything below its per-column bottom — or beyond its per-row left/right extent — is
    legacy shadow/reflection, including the opaque debris strokes an "opaque = ship" guard
    would wrongly keep. The blob wraps around the hull (below, lower-left lobe, and a
    fringe hugging the stern's right edge), hence the three-sided wipe.
    """
    alpha = px[:, :, 3]
    h, w = alpha.shape
    yy = np.arange(h)[:, None]
    xx = np.arange(w)[None, :]

    below = yy > (bottom_y[None, :] + AA_GRACE_PX)

    has_row = support.any(axis=1)
    left_x = np.argmax(support, axis=1)
    right_x = (w - 1) - np.argmax(support[:, ::-1], axis=1)
    left_x[~has_row] = w  # no support in the row -> everything is outside
    right_x[~has_row] = -1
    outside_row = (xx < (left_x[:, None] - AA_GRACE_PX)) | (xx > (right_x[:, None] + AA_GRACE_PX))

    band = np.zeros(alpha.shape, bool)
    band[REMOVE_Y_MIN:, :] = True
    mask = band & (below | outside_row) & (alpha > 0)
    px[mask] = (0, 0, 0, 0)
    return mask


def dilate(mask, iterations):
    """Binary dilation with a 3x3 cross (diamond growth), pure numpy — no scipy dep."""
    m = mask.copy()
    for _ in range(iterations):
        grown = m.copy()
        grown[1:, :] |= m[:-1, :]
        grown[:-1, :] |= m[1:, :]
        grown[:, 1:] |= m[:, :-1]
        grown[:, :-1] |= m[:, 1:]
        m = grown
    return m


def feather_cut_edges(px):
    """Soften the wipe's cut line, in-place.

    The hull-edge pixels that blended INTO the legacy shadow are dark brown-gray mixes
    that qualify as silhouette support, so the wipe leaves them as a ragged 2-4 px dark
    stubble along the (previously smooth) hull boundary. Re-feather it: dark, lowish-sat
    pixels touching full transparency lose most of their alpha, the second ring loses a
    little. Bright art (sails) and saturated art (ropes, lit planks) are excluded, so this
    only acts on the shadow-blend stubble and the hull's own dark outline — both of which
    should fade out, exactly like anti-aliasing would.
    """
    alpha = px[:, :, 3].astype(int)
    rgb = px[:, :, :3].astype(int)
    lum = rgb.mean(axis=2)
    sat = saturation(px[:, :, :3])
    transparent = alpha == 0
    band = np.zeros(alpha.shape, bool)
    band[REMOVE_Y_MIN:, :] = True

    # Pass 1 — alpha box-blur on the outer boundary band, REDUCE-only (min with the
    # original so coverage never grows outward). Averaging with the surrounding zeros
    # knocks down 1-2 px tufts hard and turns the binary cut into a gradient, regardless
    # of the tuft's color — this is what catches the saturated brown blend stubs that the
    # color-classed pass below must leave alone.
    a = px[:, :, 3].astype(np.float32)
    padded = np.pad(a, 1, mode="constant")
    blur = sum(padded[dy:dy + a.shape[0], dx:dx + a.shape[1]]
               for dy in range(3) for dx in range(3)) / 9.0
    edge_band = band & ~transparent & dilate(transparent, 2)
    px[edge_band, 3] = np.minimum(a[edge_band], blur[edge_band]).astype(np.uint8)

    # Pass 2 — extra fade for the dark, lowish-sat stubble class (shadow-blend mixes and
    # the hull's own dark outline), which should sit visually BEHIND the water surface.
    ring1 = dilate(transparent, 1) & ~transparent
    ring2 = dilate(transparent, 2) & ~transparent & ~ring1
    alpha = px[:, :, 3].astype(int)
    cls = band & (lum < 75) & (sat < 50)
    m1 = ring1 & cls
    m2 = ring2 & cls
    px[m1, 3] = (alpha[m1] * 0.45).astype(np.uint8)
    px[m2, 3] = (alpha[m2] * 0.75).astype(np.uint8)


def hull_arc(bottom_y):
    """The hull-bottom arc as (xs, ys): the contiguous stretch of the silhouette bottom
    around the deepest column, cut where the curve rises into rigging (ARC_MAX_RISE) or
    breaks smoothness (ARC_MAX_STEP — the rope under the bowsprit bottoms out at hull-like
    depth but joins with a jump, as does the aftercastle's vertical edge)."""
    w = len(bottom_y)
    deepest_x = int(np.argmax(bottom_y))
    deepest_y = bottom_y[deepest_x]
    lo = deepest_x
    while lo - 1 >= 0 and bottom_y[lo - 1] >= 0 \
            and deepest_y - bottom_y[lo - 1] <= ARC_MAX_RISE \
            and abs(int(bottom_y[lo - 1]) - int(bottom_y[lo])) <= ARC_MAX_STEP:
        lo -= 1
    hi = deepest_x
    while hi + 1 < w and bottom_y[hi + 1] >= 0 \
            and deepest_y - bottom_y[hi + 1] <= ARC_MAX_RISE \
            and abs(int(bottom_y[hi + 1]) - int(bottom_y[hi])) <= ARC_MAX_STEP:
        hi += 1
    xs = np.arange(lo, hi + 1)
    ys = bottom_y[lo:hi + 1].astype(float)
    # Double moving-average smoothing (+/-3, twice) so the curve is genuinely smooth —
    # it is used both by the shadow skirt AND as the re-cut line for the hull's waterline
    # edge (clip_hull_waterline), so any residual staircase would show up as a jagged
    # water contact at close zoom.
    for _ in range(2):
        pad = np.pad(ys, 3, mode="edge")
        ys = np.convolve(pad, np.ones(7) / 7.0, mode="valid")
    return xs, ys


def clip_hull_waterline(px, xs, ys):
    """Re-cut the hull's bottom edge against the SMOOTHED arc curve, in-place.

    The wipe keeps the raw pixel silhouette, and along the waterline that silhouette is a
    ragged staircase of dark blend tufts (hull paint that originally faded INTO the legacy
    shadow) — at close zoom it reads as a chewed, smeared edge no amount of feathering
    fixes. Geometry fixes it: the hull's true water contact IS the smoothed arc, so for
    every arc column the alpha is ramped out across a ~3 px smoothstep band centered on
    the curve and hard-zeroed below it. Tufts hanging under the curve are cut, tufts
    crossing it get a clean anti-aliased fade, and the contact-shadow skirt painted right
    under the same curve closes the seam.
    """
    h = px.shape[0]
    alpha = px[:, :, 3].astype(np.float64)
    for i in range(len(xs)):
        x = int(xs[i])
        y0 = ys[i]
        ylo = max(0, int(y0) - 3)
        for y in range(ylo, h):
            # t: 0 at y0-1.5 (full art) -> 1 at y0+1.5 (transparent); smoothstep between.
            t = np.clip((y - (y0 - 1.5)) / 3.0, 0.0, 1.0)
            if t <= 0.0:
                continue
            f = 1.0 - (t * t * (3.0 - 2.0 * t))
            if f <= 0.0:
                # Hard zero from y0+1.5 down to the canvas bottom: everything below the
                # curve in an arc column is water (tufts, wipe leftovers, grace rows).
                px[y:, x, 3] = 0
                break
            a = alpha[y, x] * f
            px[y, x, 3] = np.uint8(a)


def side_edge(support, x_start, y_start, side, max_rows=110):
    """Trace the hull's steep side boundary upward from a bottom-arc corner.

    Walks rows from y_start upward taking each row's outermost support column on the
    given side ('left' = bow front, 'right' = stern). Stops when the edge jumps more
    than ARC_MAX_STEP between rows — that is where the hull edge ends and detached
    features (the bowsprit rigging on the left, deck-level art on the right) take over
    as the row extreme. Returns (rows, xs_smooth) with the same double moving-average
    smoothing as the bottom arc.
    """
    rows = []
    edge = []
    x_prev = x_start
    y = int(y_start)
    for _ in range(max_rows):
        y -= 1
        if y < 0:
            break
        cols = np.where(support[y])[0]
        if len(cols) == 0:
            break
        x = int(cols.min() if side == "left" else cols.max())
        if abs(x - int(x_prev)) > ARC_MAX_STEP:
            break
        rows.append(y)
        edge.append(float(x))
        x_prev = x
    if len(rows) < 8:
        return np.array([], int), np.array([])
    edge = np.array(edge)
    for _ in range(2):
        pad = np.pad(edge, 3, mode="edge")
        edge = np.convolve(pad, np.ones(7) / 7.0, mode="valid")
    return np.array(rows, int), edge


def clip_hull_sides(px, support, xs, ys):
    """Re-cut the hull's steep lower-side edges (bow front, stern slope), in-place.

    The bottom-arc clip (clip_hull_waterline) only covers bottom-facing columns; the
    ragged blend tufts continue UP the bow's leading edge and the stern's trailing slope,
    where the boundary is steeper than ~45 deg and a per-column cut cannot follow it.
    Same idea transposed: per ROW, ramp the alpha out across a 3 px smoothstep band
    centered on the smoothed side curve. Only a bounded strip (12 px) outside the curve
    is zeroed — the walk already stopped before rows where detached art (bowsprit
    rigging) becomes the row extreme, and the strip keeps the cut local regardless.
    """
    w = px.shape[1]
    alpha = px[:, :, 3].astype(np.float64)
    for side, x_corner, y_corner in (
            ("left", xs[0], ys[0]), ("right", xs[-1], ys[-1])):
        rows, edge = side_edge(support, x_corner, y_corner, side)
        for i in range(len(rows)):
            y = rows[i]
            x0 = edge[i]
            sgn = 1.0 if side == "left" else -1.0
            for x in range(max(0, int(x0) - 12), min(w, int(x0) + 13)):
                # d: signed distance INTO the ship from the curve; full art at >= +1.5,
                # transparent at <= -1.5 (12 px strip outside is zeroed by the clamp).
                d = sgn * (x - x0)
                t = np.clip((d + 1.5) / 3.0, 0.0, 1.0)
                f = t * t * (3.0 - 2.0 * t)
                if f >= 1.0:
                    continue
                px[y, x, 3] = np.uint8(alpha[y, x] * f)


def paint_waterline_band(px, xs, ys):
    """Paint the boot-stripe over the hull's bottom band, in-place (see BAND_* consts).

    Two passes per band pixel, both weighted by closeness to the curve:
      1. tangential smoothing — average RGB along the curve direction (samples at
         x+k follow the curve's local rise) to even out the mottled paint;
      2. darken toward BAND_RGB so the band reads as one consistent painted waterline.
    Only solid hull pixels (alpha > 60) are touched, so the anti-aliased edge ramp from
    clip_hull_waterline keeps its colors. The band feathers out toward both arc ends so
    it never ends in a hard vertical cut at the bow/stern.
    """
    h, w = px.shape[:2]
    n = len(xs)
    rgb = px[:, :, :3].astype(np.float64)
    alpha = px[:, :, 3].astype(np.float64)
    out = rgb.copy()
    for i in range(n):
        x = int(xs[i])
        y0 = ys[i]
        end_fade = min(1.0, min(i, n - 1 - i) / 20.0)
        if end_fade <= 0.0:
            continue
        for y in range(max(0, int(y0 - BAND_H)), min(h - 1, int(y0)) + 1):
            if alpha[y, x] <= 60:
                continue
            # 0 at the band's top edge -> 1 at the curve.
            wgt = np.clip(1.0 - (y0 - y) / BAND_H, 0.0, 1.0) * end_fade
            if wgt <= 0.0:
                continue
            # Tangential average: neighbor columns sampled at the same depth below the
            # curve, so the smoothing follows the waterline instead of bleeding across it.
            acc = np.zeros(3)
            cnt = 0.0
            for k in range(-5, 6):
                j = i + k
                if j < 0 or j >= n:
                    continue
                xx = int(xs[j])
                yy = int(round(y + (ys[j] - y0)))
                if 0 <= yy < h and alpha[yy, xx] > 60:
                    acc += rgb[yy, xx]
                    cnt += 1.0
            base = rgb[y, x]
            if cnt > 0:
                base = base + (acc / cnt - base) * (BAND_SMOOTH * wgt)
            dark = np.array(BAND_RGB, np.float64)
            out[y, x] = base + (dark - base) * (BAND_DARKEN * (wgt ** 1.2))
    px[:, :, :3] = np.clip(np.round(out), 0, 255).astype(np.uint8)


def paint_contact_shadow(canvas_shape, xs, ys):
    """RGBA layer: skirt hugging the arc + fainter pool ellipse under the hull center."""
    h, w = canvas_shape
    alpha = np.zeros((h, w), float)

    # ── Skirt: per-column vertical falloff below the (smoothed) silhouette line, with a
    # horizontal feather toward both arc ends so it does not start/stop abruptly.
    n = len(xs)
    for i in range(n):
        x = xs[i]
        end_dist = min(i, n - 1 - i)
        feather = min(1.0, end_dist / float(SKIRT_FEATHER))
        if feather <= 0.0:
            continue
        y0 = ys[i]
        # 2 px of rise above the line lets the skirt tuck under the hull's AA edge.
        ylo = max(0, int(y0) - 2)
        yhi = min(h - 1, int(y0) + SKIRT_RY)
        for y in range(ylo, yhi + 1):
            t_outer = max(0.0, (y - y0) / float(SKIRT_RY))
            a = SKIRT_ALPHA * max(0.0, 1.0 - t_outer * t_outer) ** 1.3
            t_core = max(0.0, (y - y0) / float(SKIRT_CORE_RY))
            if t_core < 1.0:
                a = max(a, SKIRT_CORE_ALPHA * max(0.0, 1.0 - t_core * t_core) ** 1.1)
            a *= feather
            if a > alpha[y, x]:
                alpha[y, x] = a

    # ── Pool: rotated soft ellipse. Axis direction from a clamped line fit over the arc —
    # the arc is a U-curve so an unconstrained fit lands near 0; the painted waterline runs
    # bow-low (left) to stern-high (right), so clamp to that art direction.
    slope = float(np.clip(np.polyfit(xs, ys, 1)[0], -0.15, 0.0))
    cx = (xs[0] + xs[-1]) / 2.0 + POOL_BIAS_X
    cy = float(np.interp(cx, xs, ys)) + POOL_BIAS_Y
    rx = (xs[-1] - xs[0]) / 2.0 + POOL_RX_MARGIN
    theta = np.arctan(slope)
    cos_t, sin_t = np.cos(theta), np.sin(theta)
    yy, xx = np.mgrid[0:h, 0:w].astype(float)
    dx = xx - cx
    dy = yy - cy
    u = dx * cos_t + dy * sin_t
    v = -dx * sin_t + dy * cos_t
    d2 = (u / rx) ** 2 + (v / POOL_RY) ** 2
    pool = POOL_ALPHA * np.clip(1.0 - d2, 0.0, 1.0) ** POOL_FALLOFF
    alpha = np.maximum(alpha, pool)

    layer = np.zeros((h, w, 4), np.uint8)
    layer[:, :, 0] = SHADOW_RGB[0]
    layer[:, :, 1] = SHADOW_RGB[1]
    layer[:, :, 2] = SHADOW_RGB[2]
    layer[:, :, 3] = alpha.astype(np.uint8)
    return layer


def make_preview(before, after):
    """Side-by-side over the homestead sea color, 2x nearest for inspection."""
    sea = (174, 215, 214, 255)
    w, h = before.size
    board = Image.new("RGBA", (w * 2 + 12, h), sea)
    bg1 = Image.new("RGBA", (w, h), sea)
    bg1.alpha_composite(before)
    bg2 = Image.new("RGBA", (w, h), sea)
    bg2.alpha_composite(after)
    board.paste(bg1, (0, 0))
    board.paste(bg2, (w + 12, 0))
    return board.resize((board.width * 2, board.height * 2), Image.NEAREST)


def process(name, apply_to_assets):
    src_path = f"{ASSET_DIR}/{name}.png"
    before = Image.open(src_path).convert("RGBA")
    px = np.array(before)

    support = ship_support(px)
    bottom_y = support_bottom(support)
    removed = remove_legacy_shadow(px, support, bottom_y)
    feather_cut_edges(px)
    xs, ys = hull_arc(bottom_y)
    clip_hull_waterline(px, xs, ys)
    clip_hull_sides(px, support, xs, ys)
    paint_waterline_band(px, xs, ys)
    shadow = paint_contact_shadow(px.shape[:2], xs, ys)

    # Composite cleaned ship OVER the shadow layer so the hull occludes the skirt's tuck
    # rows and the upper half of the pool — only the water rim below the hull stays visible.
    out = Image.fromarray(shadow)
    out.alpha_composite(Image.fromarray(px))

    out.save(f"{WORK_DIR}/{name}_new.png")
    make_preview(before, out).save(f"{WORK_DIR}/{name}_preview.png")
    print(f"{name}: removed {int(removed.sum())} legacy px, "
          f"arc x {xs[0]}..{xs[-1]}, deepest y {int(max(ys))}")
    if apply_to_assets:
        out.save(src_path)
        print(f"{name}: applied -> {src_path}")


def main():
    os.makedirs(WORK_DIR, exist_ok=True)
    apply_to_assets = "--apply" in sys.argv
    for name in SHIPS:
        process(name, apply_to_assets)
    if not apply_to_assets:
        # Plain ASCII: the Windows console (cp949) cannot print an em-dash.
        print("preview only - rerun with --apply to overwrite the Assets PNGs")


if __name__ == "__main__":
    main()
