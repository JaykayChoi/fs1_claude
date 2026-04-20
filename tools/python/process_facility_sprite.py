"""
process_facility_sprite.py — Reusable facility sprite processor for FS1 TopDown art pipeline.

Usage:
    python process_facility_sprite.py --input <src.png> --output <dst.png> [--width 192] [--height 256]

Pipeline:
    1. Load source image (any size, RGBA or RGB).
    2. Strip background to transparent:
       - Try rembg (AI-based, highest quality) first.
       - Fall back to threshold flood-fill from the four image corners if rembg unavailable.
    3. Auto-crop to content bounding box with a 2-pixel safety margin.
    4. Resize to --width x --height canvas, preserving aspect ratio:
       - Content is centered horizontally.
       - Content bottom edge is flush with canvas bottom edge.
       (Pivot convention: (0.5, 0) — bottom-center. See .claude/memory/facility_anchor_convention.md)
    5. Save as PNG with alpha channel.

Anchor / pivot spec:  .claude/memory/facility_anchor_convention.md
    Sprite pivot in Unity: (0.5, 0)  — bottom-center of texture.
    Canvas size for a w×d tile footprint: (w*64, d*64) px.  E.g. 3×4 → 192×256.
"""

import argparse
import sys
from pathlib import Path

from PIL import Image, ImageChops


# ---------------------------------------------------------------------------
# Background removal
# ---------------------------------------------------------------------------

def _remove_bg_rembg(img: Image.Image) -> Image.Image:
    from rembg import remove  # type: ignore
    return remove(img)


def _floodfill_corner(img_rgba: Image.Image, tolerance: int = 30) -> Image.Image:
    """
    Flood-fill background starting from all four corners.
    Pixels whose RGB distance from the corner seed color is <= tolerance
    are made transparent.  Uses a BFS iterative approach (no recursion limit issues).
    """
    import numpy as np

    data = img_rgba.copy().convert("RGBA")
    arr = __import__("numpy").array(data, dtype=__import__("numpy").uint8)

    h, w = arr.shape[:2]
    visited = __import__("numpy").zeros((h, w), dtype=bool)
    alpha_mask = __import__("numpy").zeros((h, w), dtype=bool)

    corners = [(0, 0), (0, w - 1), (h - 1, 0), (h - 1, w - 1)]

    import numpy as np  # noqa: F811 (re-import for clarity)

    def color_dist(pixel_rgb, seed_rgb):
        return float(np.sqrt(np.sum((pixel_rgb.astype(int) - seed_rgb.astype(int)) ** 2)))

    from collections import deque

    for cy, cx in corners:
        if visited[cy, cx]:
            continue
        seed_rgb = arr[cy, cx, :3]
        queue = deque()
        queue.append((cy, cx))
        visited[cy, cx] = True
        while queue:
            py, px = queue.popleft()
            if color_dist(arr[py, px, :3], seed_rgb) <= tolerance:
                alpha_mask[py, px] = True
                for dy, dx in [(-1, 0), (1, 0), (0, -1), (0, 1)]:
                    ny, nx = py + dy, px + dx
                    if 0 <= ny < h and 0 <= nx < w and not visited[ny, nx]:
                        visited[ny, nx] = True
                        queue.append((ny, nx))

    arr[alpha_mask, 3] = 0
    return Image.fromarray(arr, "RGBA")


def remove_background(img: Image.Image) -> Image.Image:
    """Try rembg first; fall back to flood-fill."""
    try:
        result = _remove_bg_rembg(img)
        print("[bg-removal] rembg succeeded", file=sys.stderr)
        return result
    except ImportError:
        print("[bg-removal] rembg not available, using flood-fill", file=sys.stderr)

    if img.mode != "RGBA":
        img = img.convert("RGBA")
    result = _floodfill_corner(img, tolerance=30)
    print("[bg-removal] flood-fill done", file=sys.stderr)
    return result


# ---------------------------------------------------------------------------
# Auto-crop
# ---------------------------------------------------------------------------

def autocrop(img: Image.Image, margin: int = 2) -> Image.Image:
    """Crop to non-transparent bounding box + margin pixels on each side."""
    if img.mode != "RGBA":
        img = img.convert("RGBA")
    r, g, b, a = img.split()
    bbox = a.getbbox()
    if bbox is None:
        raise ValueError("Image is fully transparent after background removal — check tolerance.")
    x0 = max(0, bbox[0] - margin)
    y0 = max(0, bbox[1] - margin)
    x1 = min(img.width, bbox[2] + margin)
    y1 = min(img.height, bbox[3] + margin)
    print(f"[autocrop] bbox={bbox}  with margin → ({x0},{y0},{x1},{y1})", file=sys.stderr)
    return img.crop((x0, y0, x1, y1))


# ---------------------------------------------------------------------------
# Resize + place on canvas (bottom-center anchor)
# ---------------------------------------------------------------------------

def place_on_canvas(content: Image.Image, canvas_w: int, canvas_h: int) -> Image.Image:
    """
    Fit content inside canvas_w x canvas_h preserving aspect ratio.
    Horizontal: centered.
    Vertical: bottom-aligned (bottom edge of content = bottom of canvas).
    Pivot convention: (0.5, 0) — see .claude/memory/facility_anchor_convention.md
    """
    cw, ch = content.size
    scale = min(canvas_w / cw, canvas_h / ch)
    new_w = round(cw * scale)
    new_h = round(ch * scale)
    resized = content.resize((new_w, new_h), Image.LANCZOS)

    canvas = Image.new("RGBA", (canvas_w, canvas_h), (0, 0, 0, 0))
    paste_x = (canvas_w - new_w) // 2          # horizontally centered
    paste_y = canvas_h - new_h                  # bottom-aligned
    canvas.paste(resized, (paste_x, paste_y), resized)
    print(f"[canvas] resized content to {new_w}x{new_h}, pasted at ({paste_x},{paste_y})", file=sys.stderr)
    return canvas


# ---------------------------------------------------------------------------
# Main
# ---------------------------------------------------------------------------

def main():
    parser = argparse.ArgumentParser(description="Process a facility sprite for FS1 TopDown art pipeline.")
    parser.add_argument("--input", required=True, help="Source image path (any size PNG/JPG).")
    parser.add_argument("--output", required=True, help="Output PNG path.")
    parser.add_argument("--width", type=int, default=192, help="Output canvas width in pixels (default 192).")
    parser.add_argument("--height", type=int, default=256, help="Output canvas height in pixels (default 256).")
    args = parser.parse_args()

    src = Path(args.input)
    dst = Path(args.output)

    if not src.exists():
        print(f"ERROR: input file not found: {src}", file=sys.stderr)
        sys.exit(1)

    dst.parent.mkdir(parents=True, exist_ok=True)

    print(f"[load] {src}", file=sys.stderr)
    img = Image.open(src)
    print(f"[load] original size={img.size} mode={img.mode}", file=sys.stderr)

    img_nobg = remove_background(img)
    img_cropped = autocrop(img_nobg, margin=2)
    print(f"[crop] cropped size={img_cropped.size}", file=sys.stderr)

    result = place_on_canvas(img_cropped, args.width, args.height)

    result.save(str(dst), "PNG")
    print(f"[save] saved to {dst}  size={result.size}", file=sys.stderr)

    # Verify
    check = Image.open(str(dst))
    alpha_min = check.split()[3].getextrema()[0]
    print(f"[verify] final size={check.size} alpha_min={alpha_min}", file=sys.stderr)
    if check.size != (args.width, args.height):
        print(f"ERROR: size mismatch! expected ({args.width},{args.height})", file=sys.stderr)
        sys.exit(1)
    if alpha_min != 0:
        print("WARNING: alpha_min != 0 — background may not be fully transparent", file=sys.stderr)
    print("[done] OK", file=sys.stderr)


if __name__ == "__main__":
    main()
