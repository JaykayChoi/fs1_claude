"""
TopDown (Rectangle grid) passability generator.
Parse a map image into a passability JSON file for runtime use.
Uses HSV-based classification (more robust than palette matching for painted/illustrated maps).

This is the PRIMARY version for the TopDown Rectangle-grid layout (cellSize 1x1).
The QuarterView (isometric) variant is archived in generate_passability_qv.py.

Usage:
    python generate_passability.py <map_image> <width> <height> <output_json>

Example:
    python generate_passability.py reference/260409/map_v4_v2.png 60 60 FS1/Assets/Resources/Data/passability.json

Rectangle-grid coordinate mapping:
    Each tile (gx, gy) is a 1x1 axis-aligned cell at integer world coordinates.
    World position of cell center: (gx - halfW + 0.5, gy - halfH + 0.5)
    No 4-multiple constraint needed (iso collider wrap bug does not apply to Rectangle grid).

HSV thresholds derived from map_v4_v2.png / map_v5.png sampling:
  Very dark:  V<0.30 -> DeepWater
  Water hue first (checked before low-sat fallback so pale shallow water isn't
                   miscategorized as grass):
    H 150-185, S>=0.15 -> Water (cyan-teal incl. shallow/pale)
    H 185-220, S>=0.15 -> DeepWater (dark blue-cyan)
    H 150-185, V<0.55  -> DeepWater (darker shoreline water)
  Pale land:  S<0.15, V>0.5  -> Grass (true fog/mist, very low sat)
  Grass:      H 60-150         -> Grass (yellow-green)
  Sand:       H 20-60          -> Sand (warm yellow/orange)
  Wrap:       anything else    -> DeepWater
"""

import sys
import json
import colorsys
from PIL import Image
import numpy as np


# TileType enum values matching C# TileType.cs
WATER = 0
DEEP_WATER = 1
SAND = 2
GRASS = 3
DIRT = 4
DIRT_PATH = 5
DOCK = 6
CLIFF = 7
STAIRS = 8

TYPE_NAMES = {
    0: "Water", 1: "DeepWater", 2: "Sand", 3: "Grass",
    4: "Dirt", 5: "DirtPath", 6: "Dock", 7: "Cliff", 8: "Stairs",
}


def classify_hsv(r, g, b):
    h, s, v = colorsys.rgb_to_hsv(r / 255.0, g / 255.0, b / 255.0)
    h_deg = h * 360.0

    # Very dark → deep water
    if v < 0.30:
        return DEEP_WATER

    # Blue-cyan-teal hue range: water or deep water
    # Check BEFORE low-saturation fallback so pale/shallow water (S ~0.15–0.25)
    # isn't misclassified as grass.
    if 150.0 <= h_deg <= 220.0 and s >= 0.15:
        # Darker or more blue-shifted → deep water
        if h_deg >= 185.0 or v < 0.55:
            return DEEP_WATER
        return WATER

    # Very low saturation → pale land (fog, mist, haze over grass)
    if s < 0.15:
        return GRASS if v > 0.50 else DEEP_WATER

    # Yellow-green → grass
    if 60.0 <= h_deg < 150.0:
        return GRASS

    # Warm yellow-orange → sand
    if 20.0 <= h_deg < 60.0:
        return SAND

    # Anything else dark/blue wraps around (H near 0 or >220)
    return DEEP_WATER


# Flat world extent covered by the section renderer (matches islandWidth /
# islandHeight in Unity). Overridable via optional 5th and 6th CLI arguments
# (flat_w flat_h).
FLAT_WORLD_W = 80
FLAT_WORLD_H = 80


def sample_tile(pixels, src_w, src_h, x, y, target_w, target_h):
    """Sample the dominant tile type for Rectangle grid cell (x, y) in a
    target_w x target_h passability grid.

    Rectangle-grid math (cellSize 1x1):
        cell center in grid-local coords: (x - halfW + 0.5, y - halfH + 0.5)
        This maps directly to world space (no isometric transform needed).
    The world position is mapped to an image pixel through the section
    renderer's flat-rect placement (world extent = FLAT_WORLD_W x FLAT_WORLD_H).
    """
    half_w = target_w * 0.5
    half_h = target_h * 0.5

    # World position of this cell's center (Rectangle grid: 1:1 mapping)
    wx = x - half_w + 0.5
    wy = y - half_h + 0.5

    # Flat world (image placement) -> image pixel (Y-flip: Unity Y-up, image Y-down)
    flat_half_w = FLAT_WORLD_W * 0.5
    flat_half_h = FLAT_WORLD_H * 0.5
    img_scale_x = src_w / FLAT_WORLD_W
    img_scale_y = src_h / FLAT_WORLD_H

    cx = (wx + flat_half_w) * img_scale_x
    cy = (flat_half_h - wy) * img_scale_y

    # Sub-sample in an area sized to one Rectangle cell's world footprint
    # (1 x 1 world units), scaled to image pixels.
    sub_w = img_scale_x * 1.0
    sub_h = img_scale_y * 1.0

    votes = {}
    steps = (-0.35, -0.175, 0.0, 0.175, 0.35)
    for fx in steps:
        for fy in steps:
            sx = int(cx + fx * sub_w)
            sy = int(cy + fy * sub_h)
            if sx < 0:
                sx = 0
            elif sx >= src_w:
                sx = src_w - 1
            if sy < 0:
                sy = 0
            elif sy >= src_h:
                sy = src_h - 1
            r, g, b = pixels[sy, sx]
            t = classify_hsv(int(r), int(g), int(b))
            votes[t] = votes.get(t, 0) + 1

    water_votes = votes.get(WATER, 0) + votes.get(DEEP_WATER, 0)
    # Bias toward blocking water: if >= 20% of sub-samples are water, call it water.
    if water_votes * 5 >= 25:
        if votes.get(DEEP_WATER, 0) >= votes.get(WATER, 0):
            return DEEP_WATER
        return WATER

    return max(votes, key=votes.get)


def main():
    if len(sys.argv) < 5:
        print("Usage: python generate_passability.py <map_image> <width> <height> <output_json>")
        sys.exit(1)

    map_path = sys.argv[1]
    target_w = int(sys.argv[2])
    target_h = int(sys.argv[3])
    out_path = sys.argv[4]

    if len(sys.argv) >= 7:
        global FLAT_WORLD_W, FLAT_WORLD_H
        FLAT_WORLD_W = int(sys.argv[5])
        FLAT_WORLD_H = int(sys.argv[6])

    img = Image.open(map_path).convert("RGB")
    pixels = np.array(img)
    src_h, src_w = pixels.shape[:2]
    print(f"Source: {src_w}x{src_h}, Target grid: {target_w}x{target_h}, Flat world: {FLAT_WORLD_W}x{FLAT_WORLD_H}")

    # Classify each tile using HSV (sampled at Rectangle cell positions)
    tiles = np.zeros((target_w, target_h), dtype=int)
    for y in range(target_h):
        for x in range(target_w):
            tiles[x, y] = sample_tile(
                pixels, src_w, src_h, x, y, target_w, target_h)

    # Majority vote cleanup (3x3 neighborhood)
    # Preserve water: small ponds/streams (1–2 cells) would otherwise get
    # overridden by surrounding grass. Once a cell is classified Water or
    # DeepWater, keep it as water — this biases toward safer collision.
    cleaned = np.copy(tiles)
    for x in range(target_w):
        for y in range(target_h):
            if tiles[x, y] in (WATER, DEEP_WATER):
                continue
            counts = {}
            for dx in range(-1, 2):
                for dy in range(-1, 2):
                    nx, ny = x + dx, y + dy
                    if 0 <= nx < target_w and 0 <= ny < target_h:
                        t = int(tiles[nx, ny])
                        counts[t] = counts.get(t, 0) + 1
            cleaned[x, y] = max(counts, key=counts.get)

    # (Morphological closing removed — it over-blocked coastal sand/grass.
    # The 5x5 sub-sample vote with 20% water bias in sample_tile is enough
    # to mark water features without needing a post-pass.)

    # Save JSON (column-major: index = x * height + y, matches C# LoadPassabilityJson)
    data = {
        "width": target_w,
        "height": target_h,
        "tiles": cleaned.flatten().tolist(),
    }
    with open(out_path, "w") as f:
        json.dump(data, f)

    # Stats
    from collections import Counter
    c = Counter(cleaned.flatten().tolist())
    print("Tile counts:")
    for t, cnt in sorted(c.items()):
        print(f"  {TYPE_NAMES.get(t, t)}: {cnt}")
    print(f"JSON saved: {out_path}")


if __name__ == "__main__":
    main()
