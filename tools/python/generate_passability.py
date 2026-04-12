"""
Parse a map image into a passability JSON file for runtime use.
Mimics ZoneMapParser's palette matching + majority vote cleanup.

Usage:
    python generate_passability.py <map_image> <width> <height> <output_json>

Example:
    python generate_passability.py reference/260409/map_v4.png 192 192 FS1/Assets/Resources/Data/passability.json
"""

import sys
import json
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

# Palette: (R, G, B) -> TileType
# Must stay in sync with ZoneMapParser.cs Palette
PALETTE = [
    ((2, 7, 107), DEEP_WATER), ((0, 0, 128), DEEP_WATER),
    ((20, 53, 91), DEEP_WATER), ((22, 56, 87), DEEP_WATER),
    ((15, 40, 75), DEEP_WATER),

    ((66, 134, 197), WATER), ((65, 131, 191), WATER),
    ((68, 136, 204), WATER), ((27, 102, 124), WATER),
    ((40, 120, 140), WATER), ((50, 150, 160), WATER),
    ((80, 180, 170), WATER), ((100, 202, 181), WATER),
    ((116, 209, 178), WATER), ((142, 205, 174), WATER),
    ((90, 192, 176), WATER), ((64, 167, 166), WATER),
    ((59, 161, 165), WATER),

    ((224, 192, 0), SAND), ((255, 215, 0), SAND),
    ((166, 165, 76), SAND), ((190, 175, 70), SAND),
    ((200, 180, 90), SAND), ((252, 221, 139), SAND),
    ((248, 217, 134), SAND), ((246, 218, 135), SAND),
    ((230, 210, 120), SAND),

    ((11, 251, 6), GRASS), ((0, 255, 0), GRASS),
    ((127, 147, 48), GRASS), ((128, 148, 49), GRASS),
    ((159, 204, 53), GRASS), ((147, 189, 52), GRASS),
    ((140, 180, 50), GRASS), ((170, 210, 60), GRASS),
    ((131, 70, 23), GRASS), ((139, 69, 19), GRASS),
    ((160, 151, 64), GRASS),

    ((211, 167, 106), DIRT_PATH), ((222, 184, 135), DIRT_PATH),
    ((218, 170, 106), DIRT_PATH),

    ((64, 64, 64), CLIFF),
    ((192, 192, 192), STAIRS),
    ((139, 0, 0), DOCK),
]

TYPE_NAMES = {
    0: "Water", 1: "DeepWater", 2: "Sand", 3: "Grass",
    4: "Dirt", 5: "DirtPath", 6: "Dock", 7: "Cliff", 8: "Stairs",
}


def find_closest(r, g, b):
    best_dist = 999999
    best_type = DEEP_WATER
    for (pr, pg, pb), ttype in PALETTE:
        dist = (r - pr) ** 2 + (g - pg) ** 2 + (b - pb) ** 2
        if dist < best_dist:
            best_dist = dist
            best_type = ttype
    return best_type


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

    # Parse
    tiles = np.zeros((target_w, target_h), dtype=int)
    for y in range(target_h):
        for x in range(target_w):
            sx = min(int(x * scale_x + scale_x * 0.5), src_w - 1)
            # Flip Y: tile y=0 is bottom (south), image y=0 is top.
            sy = min(int((target_h - 1 - y) * scale_y + scale_y * 0.5), src_h - 1)
            r, g, b = pixels[sy, sx]
            tiles[x, y] = find_closest(int(r), int(g), int(b))

    # Majority vote cleanup (3x3)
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

    # Save JSON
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
