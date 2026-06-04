"""Homestead sea tile wave-animation frame generator.

Derives N animation frames per water tile (tile_11..tile_18) from the current
CoastIsometric art. Four independent, individually toggleable motion layers:

  1. undulation : squiggle marks sway in place (per-squiggle direction)
  2. fade       : squiggle marks fade toward the water color and back
  3. foam       : shoreline foam band pushes toward the sand and recedes
                  (boundary tiles 11-14 only)
  4. shimmer    : flat water base brightness modulates, IDENTICAL curve across
                  all tiles per frame index (synchronized-clock requirement)

Motion envelope is sin(pi * i / (N-1)): exactly 0 at frame 0 and frame N-1, so
both endpoints are pixel-identical to the source art. This satisfies the
AnimatedTile static-display contract (Unity renders the LAST frame when not
playing) and the loop-closure acceptance assertions.

Pixels classified as sand, sidewall (outside the iso diamond), or any
unrecognized blend are NEVER modified — asserted programmatically per frame.

Usage:
  python homestead_sea_wave_frames.py [--no-undulation] [--no-fade]
      [--no-foam] [--no-shimmer] [--frames 8]
      [--undulation-amp 2.0] [--fade-amp 0.6] [--foam-amp 3.0]
      [--shimmer-amp 5.0] [--out-dir DIR]

After generation, run the Unity builder: FS1 > Homestead Sea Wave Tiles...
"""

import argparse
import math
import os
import sys

import numpy as np
from PIL import Image

TILE_DIR = os.path.join(
    os.path.dirname(os.path.abspath(__file__)), "..", "..",
    "FS1", "Assets", "Content", "Homestead", "Art", "Tiles", "CoastIsometric")
TILE_DIR = os.path.normpath(TILE_DIR)

TILE_IDS = list(range(11, 19))          # 11-14 boundary (sand+foam), 15-18 sea
BOUNDARY_IDS = {11, 12, 13, 14}

WATER = np.array([155, 188, 196], dtype=np.int16)   # exact flat water base
SAND = np.array([198, 166, 109], dtype=np.int16)    # sand reference
TILE_W, TILE_H, DIAMOND_H = 512, 333, 256


def build_masks(rgb, alpha):
    """Classify pixels. Returns (water, squiggle, foam, mutable) bool masks.

    Anything not in `mutable` is static and asserted unchanged across frames.
    """
    h, w, _ = rgb.shape
    ys, xs = np.mgrid[0:h, 0:w]
    metric = (np.abs(xs - w / 2.0) / (w / 2.0)
              + np.abs(ys - DIAMOND_H / 2.0) / (DIAMOND_H / 2.0))
    diamond = metric <= 1.0
    # Interior zone for MOTION layers: squiggles/foam touching the diamond
    # edge stay static, or mid-cycle frames would mismatch the neighboring
    # tile's continuation of the same mark (visible seam flicker).
    interior = metric <= 0.95
    opaque = alpha > 0

    water = diamond & opaque & np.all(rgb == WATER, axis=-1)

    r = rgb[..., 0].astype(np.int16)
    g = rgb[..., 1].astype(np.int16)
    b = rgb[..., 2].astype(np.int16)

    # Cream foam family: (251,249,223)-ish — yellowish white, blue pulled down.
    foam = diamond & opaque & (r >= 235) & (g >= 235) & (b >= 205) & (b <= 240)

    # Squiggles: light blue-white strokes (sea) or pure white (boundary).
    # (186,209,215), (210,225,228), (241,246,247), (255,255,255) + AA blends.
    # Restricted to the interior zone — edge highlights/marks never move.
    squiggle = (interior & opaque & ~foam & ~water
                & (r >= 180) & (g >= 200) & (b >= 205))

    foam = foam & interior

    # Shimmer-only zone: EVERY exact-base-color pixel, anywhere in the tile.
    # The sidewall's top band is exactly the water base color and peeks 1px
    # at cell seams in-game; if it stayed static while the diamond shimmered,
    # a faint lattice would pulse over the sea at shimmer peak. Darker
    # sidewall bands differ in color and remain static.
    base_anywhere = opaque & np.all(rgb == WATER, axis=-1)

    mutable = water | foam | squiggle | base_anywhere
    return water, squiggle, foam, mutable


def label_components(mask):
    """4-connected component labeling via BFS (squiggle pixel count is small)."""
    h, w = mask.shape
    labels = np.zeros((h, w), dtype=np.int32)
    comps = []
    pixels = np.argwhere(mask)
    for y0, x0 in pixels:
        if labels[y0, x0]:
            continue
        cid = len(comps) + 1
        stack = [(int(y0), int(x0))]
        labels[y0, x0] = cid
        comp = []
        while stack:
            y, x = stack.pop()
            comp.append((y, x))
            for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                ny, nx = y + dy, x + dx
                if 0 <= ny < h and 0 <= nx < w and mask[ny, nx] and not labels[ny, nx]:
                    labels[ny, nx] = cid
                    stack.append((ny, nx))
        comps.append(comp)
    return comps


def comp_direction(seed):
    """Deterministic per-component sway direction (no random module)."""
    a = (seed * 2654435761) & 0xFFFFFFFF
    angle = (a % 360) * math.pi / 180.0
    return math.cos(angle), 0.5 * math.sin(angle)   # iso: damp vertical


def comp_fade_weight(seed):
    a = ((seed + 7) * 40503) & 0xFFFF
    return 0.4 + 0.6 * (a % 100) / 99.0             # 0.4 .. 1.0


def generate_tile_frames(tid, n_frames, opts):
    src_path = os.path.join(TILE_DIR, f"tile_{tid}.png")
    img = Image.open(src_path).convert("RGBA")
    src = np.array(img, dtype=np.uint8)
    rgb, alpha = src[..., :3].astype(np.int16), src[..., 3]

    water, squiggle, foam, mutable = build_masks(rgb, alpha)
    static = ~mutable
    comps = label_components(squiggle)

    # Foam shove direction: from water centroid toward sand-side (boundary only).
    foam_dir = (0.0, 0.0)
    if tid in BOUNDARY_IDS and foam.any():
        sandish = np.all(np.abs(rgb - SAND) < 40, axis=-1)
        wy, wx = np.argwhere(water).mean(axis=0)
        sy, sx = np.argwhere(sandish).mean(axis=0)
        vx, vy = sx - wx, sy - wy
        norm = math.hypot(vx, vy) or 1.0
        foam_dir = (vx / norm, vy / norm)

    frames = []
    water_rgb = WATER.astype(np.uint8)
    for i in range(n_frames):
        env = math.sin(math.pi * i / (n_frames - 1))
        if env < 1e-9:
            env = 0.0          # exact rest at both endpoints (loop closure)
        out = src.copy()

        # --- layer 3: foam push/pull (boundary tiles only) ---
        if opts.foam and tid in BOUNDARY_IDS and foam.any() and env > 0:
            dx = int(round(opts.foam_amp * env * foam_dir[0]))
            dy = int(round(opts.foam_amp * env * foam_dir[1]))
            if dx or dy:
                out[foam] = np.concatenate([water_rgb, [255]])
                fy, fx = np.nonzero(foam)
                ny, nx = fy + dy, fx + dx
                ok = (ny >= 0) & (ny < TILE_H) & (nx >= 0) & (nx < TILE_W)
                ok &= mutable[ny.clip(0, TILE_H - 1), nx.clip(0, TILE_W - 1)]
                out[ny[ok], nx[ok]] = src[fy[ok], fx[ok]]

        # --- layers 1+2: squiggle undulation + fade ---
        for ci, comp in enumerate(comps):
            ux, uy = comp_direction(tid * 1000 + ci)
            sdx = int(round(opts.und_amp * env * ux)) if opts.undulation else 0
            sdy = int(round(opts.und_amp * env * uy)) if opts.undulation else 0
            f = opts.fade_amp * env * comp_fade_weight(tid * 1000 + ci) \
                if opts.fade else 0.0
            if not (sdx or sdy or f > 1e-9):
                continue
            for (y, x) in comp:
                out[y, x] = np.concatenate([water_rgb, [255]])
            for (y, x) in comp:
                ny, nx = y + sdy, x + sdx
                if 0 <= ny < TILE_H and 0 <= nx < TILE_W and mutable[ny, nx]:
                    c = src[y, x, :3].astype(np.float32)
                    c = c + (WATER.astype(np.float32) - c) * f
                    out[ny, nx, :3] = c.astype(np.uint8)
                    out[ny, nx, 3] = src[y, x, 3]

        # --- layer 4: water-color shimmer (identical curve across tiles) ---
        if opts.shimmer:
            delta = int(round(opts.shimmer_amp * env))
            cur = out[..., :3].astype(np.int16)
            is_water_now = np.all(cur == WATER, axis=-1) & mutable
            out[..., :3][is_water_now] = np.clip(
                WATER + delta, 0, 255).astype(np.uint8)

        # --- assertions ---
        if not np.array_equal(out[static], src[static]):
            raise AssertionError(
                f"tile_{tid} frame {i}: static region modified")
        frames.append(out)

    if not np.array_equal(frames[0], src):
        raise AssertionError(f"tile_{tid}: frame 0 != source")
    if not np.array_equal(frames[-1], src):
        raise AssertionError(f"tile_{tid}: last frame != source (loop closure)")
    return frames


def main():
    p = argparse.ArgumentParser(
        description=("Generate Homestead sea-wave animation frames from the "
                     "current CoastIsometric tile art. Four independent "
                     "layers; disable any with --no-* flags. After running, "
                     "build tiles in Unity: FS1 > Homestead Sea Wave Tiles..."))
    p.add_argument("--no-undulation", dest="undulation", action="store_false",
                   help="disable layer 1: squiggle in-place sway")
    p.add_argument("--no-fade", dest="fade", action="store_false",
                   help="disable layer 2: squiggle fade in/out")
    p.add_argument("--no-foam", dest="foam", action="store_false",
                   help="disable layer 3: shoreline foam push/pull (tiles 11-14)")
    p.add_argument("--no-shimmer", dest="shimmer", action="store_false",
                   help="disable layer 4: water base color shimmer")
    p.add_argument("--frames", type=int, default=8,
                   help="frames per tile (default 8)")
    p.add_argument("--undulation-amp", dest="und_amp", type=float, default=2.0,
                   help="squiggle sway amplitude in px (default 2.0)")
    p.add_argument("--fade-amp", type=float, default=0.6,
                   help="squiggle fade strength 0..1 (default 0.6)")
    p.add_argument("--foam-amp", type=float, default=3.0,
                   help="foam push amplitude in px (default 3.0)")
    p.add_argument("--shimmer-amp", type=float, default=5.0,
                   help="water brightness amplitude 0..255 (default 5.0)")
    p.add_argument("--out-dir", default=os.path.join(TILE_DIR, "WaveFrames"),
                   help="output folder (default CoastIsometric/WaveFrames)")
    opts = p.parse_args()

    if opts.frames < 3:
        print("ERROR: --frames must be >= 3", file=sys.stderr)
        return 1

    os.makedirs(opts.out_dir, exist_ok=True)
    layers = [name for name, on in (
        ("undulation", opts.undulation), ("fade", opts.fade),
        ("foam", opts.foam), ("shimmer", opts.shimmer)) if on]
    print(f"Layers ON : {', '.join(layers) if layers else '(none)'}")
    print(f"Frames    : {opts.frames} per tile, tiles 11-18")
    print(f"Output    : {opts.out_dir}")

    total = 0
    for tid in TILE_IDS:
        frames = generate_tile_frames(tid, opts.frames, opts)
        for i, arr in enumerate(frames):
            out_path = os.path.join(opts.out_dir, f"tile_{tid}_wave_{i}.png")
            Image.fromarray(arr, "RGBA").save(out_path)
            total += 1
        print(f"  tile_{tid}: {len(frames)} frames OK "
              f"(frame0==source, last==source, static region untouched)")

    print(f"\nDone: {total} PNGs written.")
    print("NEXT STEP: open Unity and run  FS1 > Homestead Sea Wave Tiles...  "
          "(Generate & Build) to rebuild the AnimatedTile assets.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
