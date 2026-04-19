"""
Parse a map image into a passability JSON file for runtime use.
Uses HSV-based classification (more robust than palette matching for painted/illustrated maps).

Usage:
    python generate_passability.py <map_image> <width> <height> <output_json>

Example:
    python generate_passability.py reference/260409/map_v4_v2.png 60 60 FS1/Assets/Resources/Data/passability.json

HSV thresholds derived from map_v4_v2.png color sampling:
  Grass:      H 60-150, S>0.5,  V>0.6  (yellow-green, H~76)
  Sand:       H 20-60,  S>0.35, V>0.45 (warm yellow, H~38-45)
  Water:      H 150-185,S>0.3,  V>0.45 (cyan-teal, H~158-184)
  DeepWater:  H 185-220,S>0.65, V>0.3  (dark blue-cyan, H~185-212)
  Pale land:  low S (<0.20), high V (>0.5) -> Grass (fog/mist on land)
  Very dark:  V<0.30 -> DeepWater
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

    # Low saturation → pale land (fog, mist, haze over grass)
    if s < 0.20:
        return GRASS if v > 0.50 else DEEP_WATER

    # Blue-cyan-teal range: water or deep water
    if 150.0 <= h_deg <= 220.0:
        # Darker or more blue-shifted → deep water
        if h_deg >= 185.0 or v < 0.55:
            return DEEP_WATER
        return WATER

    # Yellow-green → grass
    if 60.0 <= h_deg < 150.0:
        return GRASS

    # Warm yellow-orange → sand
    if 20.0 <= h_deg < 60.0:
        return SAND

    # Anything else dark/blue wraps around (H near 0 or >220)
    return DEEP_WATER


# Flat world extent covered by the section renderer (matches islandWidth /
# islandHeight in Unity). The iso passability grid can be larger than this,
# but each iso cell is mapped to the image via this flat extent. Overridable
# via the optional 5th and 6th CLI arguments (flat_w flat_h).
FLAT_WORLD_W = 60
FLAT_WORLD_H = 60


def sample_tile(pixels, src_w, src_h, x, y, target_w, target_h):
    """Sample the dominant tile type for iso grid cell (x, y) in a target_w x
    target_h iso passability grid. Iso cell index (x, y) represents the
    iso grid cell at (x - target_w/2, y - target_h/2). That cell has world
    position via the isometric CellToWorld transform (cellSize 1, 0.5):
        world.x = (cellX - cellY) * 0.5
        world.y = (cellX + cellY) * 0.25
    The world position is mapped to an image pixel through the section
    renderer's flat-rect placement (world extent = FLAT_WORLD_W × FLAT_WORLD_H).
    """
    iso_half_w = target_w * 0.5
    iso_half_h = target_h * 0.5

    cell_x = x - iso_half_w + 0.5
    cell_y = y - iso_half_h + 0.5

    # Iso world position (diamond center)
    wx = (cell_x - cell_y) * 0.5
    wy = (cell_x + cell_y) * 0.25

    # Flat world (image placement) -> image pixel (Y-flip).
    flat_half_w = FLAT_WORLD_W * 0.5
    flat_half_h = FLAT_WORLD_H * 0.5
    img_scale_x = src_w / FLAT_WORLD_W
    img_scale_y = src_h / FLAT_WORLD_H

    cx = (wx + flat_half_w) * img_scale_x
    cy = (flat_half_h - wy) * img_scale_y

    # Sub-sample in an area sized to one iso cell's world footprint
    # (1 × 0.5 world units), scaled to image pixels.
    sub_w = img_scale_x * 1.0
    sub_h = img_scale_y * 0.5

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

    img = Image.open(map_path).convert("RGB")
    pixels = np.array(img)
    src_h, src_w = pixels.shape[:2]
    scale_x = src_w / target_w
    scale_y = src_h / target_h
    print(f"Source: {src_w}x{src_h}, Target grid: {target_w}x{target_h}")

    # Classify each tile using HSV (sampled at iso cell positions)
    tiles = np.zeros((target_w, target_h), dtype=int)
    for y in range(target_h):
        for x in range(target_w):
            tiles[x, y] = sample_tile(
                pixels, src_w, src_h, x, y, target_w, target_h)

    # Majority vote cleanup (3x3 neighborhood)
    cleaned = np.copy(tiles)
    for x in range(target_w):
        for y in range(target_h):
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
