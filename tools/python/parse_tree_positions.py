"""
Parse red dot positions from a tree position reference image
and generate DefaultFacility.csv entries.

Usage:
    python parse_tree_positions.py <tree_pos_image> <map_size> <output_csv>

Example:
    python parse_tree_positions.py reference/260412/tree_pos.png 192 go/cms/data/DefaultFacility.csv
"""

import sys
import random
from PIL import Image
import numpy as np


def find_red_clusters(pixels, min_cluster_size=3):
    """Find clusters of red pixels and return their centroids."""
    h, w = pixels.shape[:2]
    red_mask = (pixels[:, :, 0] > 180) & (pixels[:, :, 1] < 80) & (pixels[:, :, 2] < 80)

    visited = np.zeros_like(red_mask, dtype=bool)
    centroids = []

    for sy in range(h):
        for sx in range(w):
            if red_mask[sy, sx] and not visited[sy, sx]:
                stack = [(sy, sx)]
                comp_pixels = []
                while stack:
                    cy, cx = stack.pop()
                    if cy < 0 or cy >= h or cx < 0 or cx >= w:
                        continue
                    if visited[cy, cx] or not red_mask[cy, cx]:
                        continue
                    visited[cy, cx] = True
                    comp_pixels.append((cy, cx))
                    stack.extend([(cy - 1, cx), (cy + 1, cx), (cy, cx - 1), (cy, cx + 1)])

                if len(comp_pixels) >= min_cluster_size:
                    avg_y = sum(p[0] for p in comp_pixels) / len(comp_pixels)
                    avg_x = sum(p[1] for p in comp_pixels) / len(comp_pixels)
                    centroids.append((avg_y, avg_x))

    return centroids


def main():
    if len(sys.argv) < 4:
        print("Usage: python parse_tree_positions.py <tree_pos_image> <map_size> <output_csv>")
        sys.exit(1)

    image_path = sys.argv[1]
    map_size = int(sys.argv[2])
    output_path = sys.argv[3]

    img = Image.open(image_path).convert("RGB")
    pixels = np.array(img)
    h, w = pixels.shape[:2]
    print(f"Image: {w}x{h}, Map: {map_size}x{map_size}")

    centroids = find_red_clusters(pixels)
    print(f"Clusters found: {len(centroids)}")

    # Convert pixel coords to world tile coords (Y-flip)
    scale = w / map_size
    half = map_size // 2

    random.seed(42)
    trees = []
    for cy, cx in centroids:
        tile_x = int(cx / scale) - half
        tile_y = int((h - cy) / scale) - half
        facility_no = random.randint(1, 4)
        trees.append((tile_x, tile_y, facility_no))

    print(f"Trees: {len(trees)}")
    print(f"X range: {min(t[0] for t in trees)} to {max(t[0] for t in trees)}")
    print(f"Y range: {min(t[1] for t in trees)} to {max(t[1] for t in trees)}")

    # Generate CSV
    csv_lines = ["OID,No,FacilityNo,PosX,PosY,IsOwned"]
    for i, (x, y, fno) in enumerate(trees, 1):
        csv_lines.append(f"{i},{i},{fno},{x},{y},0")

    csv_content = "\n".join(csv_lines) + "\n"
    with open(output_path, "w") as f:
        f.write(csv_content)

    print(f"CSV saved: {output_path} ({len(trees)} entries)")


if __name__ == "__main__":
    main()
