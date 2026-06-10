# Generate 4 waving-pennant frames per ship by warping ONLY the flag-cloth
# region with a traveling sine displacement. Every pixel outside the cloth
# region stays byte-identical to the base sprite (verified by a diff check).
# Run AFTER tools/python/ship_import_clean.py --apply (which overwrites the 8
# frame PNGs with static copies), then copy the generated frames over the
# Assets ones.
#
# Cloth region (measured on the ship_import_clean bases — both ships are
# co-registered so one set of constants serves both): the swallow-tail pennant
# spans x 205..278, y 28..64; the mast pole occupies x 196..205, y 6..64. The
# crow's nest (y 63+, x up to 209) pokes into the region's low-x corner, but
# the hoist ramp keeps displacement ~0 there, so it stays visually static.
import numpy as np
from PIL import Image
import os

SRC = r"C:\work\fs1_claude\FS1\Assets\Content\Homestead\Art\Facility"
OUT = r"C:\work\fs1_claude\.omc\state\pennant-work"

# Cloth region bounds (source-pixel coords, end-exclusive).
RX0, RX1 = 205, 284   # hoist edge .. just past the fly end
RY0, RY1 = 22, 70     # headroom above/below the cloth for displacement

HOIST_X = 205         # amplitude is 0 here (cloth stays attached to the pole)
FLY_X = 278           # amplitude is max here (free fly end)
A_MAX = 3.5           # max vertical displacement in px
WAVELEN = 55.0        # traveling wave length in px
FRAMES = 4

def premultiply(rgba):
    f = rgba.astype(np.float64)
    a = f[..., 3:4] / 255.0
    out = np.empty_like(f)
    out[..., :3] = f[..., :3] * a
    out[..., 3] = f[..., 3]
    return out

def unpremultiply(pm):
    out = np.empty_like(pm)
    a = pm[..., 3:4] / 255.0
    safe = np.maximum(a, 1e-6)
    out[..., :3] = np.clip(pm[..., :3] / safe, 0, 255)
    out[..., 3] = np.clip(pm[..., 3], 0, 255)
    # Fully transparent pixels: zero RGB to keep output deterministic.
    out[..., :3] *= (a > 0)
    return np.round(out).astype(np.uint8)

def warp_region(region_rgba, phase):
    """Vertically displace each column by a hoist-ramped traveling sine.
    Bilinear sampling on premultiplied RGBA (clean edges, no dark fringe)."""
    h, w = region_rgba.shape[:2]
    pm = premultiply(region_rgba)
    out = np.zeros_like(pm)
    for cx in range(w):
        d = (RX0 + cx) - HOIST_X
        ramp = min(max(d / (FLY_X - HOIST_X), 0.0), 1.0) ** 1.2
        off = A_MAX * ramp * np.sin(2 * np.pi * d / WAVELEN - phase)
        # Output row y samples input row y - off (inverse mapping).
        src_y = np.arange(h) - off
        y0 = np.floor(src_y).astype(int)
        t = (src_y - y0)[:, None]
        y0c = np.clip(y0, 0, h - 1)
        y1c = np.clip(y0 + 1, 0, h - 1)
        # Rows sampled from outside the region are transparent.
        valid0 = ((y0 >= 0) & (y0 <= h - 1))[:, None]
        valid1 = ((y0 + 1 >= 0) & (y0 + 1 <= h - 1))[:, None]
        col = pm[:, cx, :]
        out[:, cx, :] = col[y0c] * (1 - t) * valid0 + col[y1c] * t * valid1
    return unpremultiply(out)

for name, frame_prefix in [("Facility_Ship", "Anim_Facility_Ship"),
                           ("Facility_Ship_2", "Anim_Facility_Ship2")]:
    base = np.array(Image.open(os.path.join(SRC, name + ".png")).convert("RGBA"))
    region = base[RY0:RY1, RX0:RX1].copy()

    for k in range(FRAMES):
        phase = 2 * np.pi * k / FRAMES
        warped = warp_region(region, phase)
        frame = base.copy()
        frame[RY0:RY1, RX0:RX1] = warped
        Image.fromarray(frame).save(os.path.join(OUT, f"{frame_prefix}_{k+1}.png"))

        # AC1 check: everything outside the cloth region is byte-identical.
        check = frame.copy()
        check[RY0:RY1, RX0:RX1] = base[RY0:RY1, RX0:RX1]
        assert np.array_equal(check, base), "pixels leaked outside cloth region!"

    # Preview GIF: 4x nearest crop of the mast top, 140 ms per frame.
    crops = []
    for k in range(FRAMES):
        img = Image.open(os.path.join(OUT, f"{frame_prefix}_{k+1}.png"))
        crops.append(img.crop((170, 0, 300, 80)).resize((520, 320), Image.NEAREST))
    crops[0].save(os.path.join(OUT, f"{frame_prefix}_preview.gif"),
                  save_all=True, append_images=crops[1:], duration=140, loop=0,
                  disposal=2)
    print(f"{name}: 4 frames + preview gif written")

print("done")
