"""
Strip the painted background from an AI-generated facility image and fit it
to a target pixel size (e.g. 192x256 for a 3x4 facility).

Supports two background-removal modes via --bg-mode:

  dark-vignette (default):
    Uses HSV-value + saturation heuristics — suitable for AI-generated assets
    where the background is a dark painted vignette and the foreground building
    is significantly brighter.

  solid-color:
    Suitable for images with a uniform/solid background (e.g. white).
    Pipeline:
      1. Sample the 4 corner pixels (top-left, top-right, bottom-left,
         bottom-right) and average them to detect the background color.
      2. Build a binary mask: a pixel is background if its per-channel RGB
         distance from the detected color is < --bg-tolerance (default 30).
      3. Flood-fill from the 4 corners only (not a global threshold) to avoid
         masking internal patches that happen to match the background color
         (e.g. white windows or signs inside the building).
      4. Invert flood-fill result to get the foreground mask.
      5. Apply the same post-mask cleanup: keep largest component, fill
         interior holes.

After mask construction the rest of the pipeline is identical for both modes:
  tight crop → bottom-centered fit into target canvas → save RGBA PNG.

Usage:
    python tools/python/strip_and_fit_facility.py \\
        --input reference/260419/Facility_House_1_need_crop.png \\
        --output FS1/Assets/Resources/Art/Facility/Facility_House_1.png \\
        --width 192 --height 192

    # Solid-color (white) background:
    python tools/python/strip_and_fit_facility.py \\
        --input reference/260419/Gemini_Generated_Image_5f534o5f534o5f53.png \\
        --output FS1/Assets/Resources/Art/Facility/Facility_House_1.png \\
        --width 192 --height 192 \\
        --bg-mode solid-color
"""
import argparse
from pathlib import Path
import numpy as np
from PIL import Image


# ---------------------------------------------------------------------------
# Mask builders
# ---------------------------------------------------------------------------

def build_foreground_mask_dark_vignette(
    rgba: np.ndarray, v_min: int = 110, s_min: int = 35
) -> np.ndarray:
    """Return uint8 mask (0=background, 255=foreground) using HSV heuristics."""
    rgb = rgba[:, :, :3].astype(np.float32)
    # Compute HSV manually (V = max channel, S = (max-min)/max)
    v = rgb.max(axis=2)
    mn = rgb.min(axis=2)
    s = np.where(v > 0, (v - mn) / np.maximum(v, 1), 0) * 255.0
    fg = ((v >= v_min) | (s >= s_min)).astype(np.uint8) * 255
    return fg


def _flood_fill_background(seed_mask: np.ndarray, bg_pixels: np.ndarray) -> np.ndarray:
    """Flood-fill from seeds where bg_pixels==True, staying within bg_pixels.

    Returns a boolean array: True where reachable background was found.
    """
    h, w = bg_pixels.shape
    reachable = np.zeros((h, w), dtype=bool)
    # Seed from the 4 corners
    seeds = []
    for sy, sx in [(0, 0), (0, w - 1), (h - 1, 0), (h - 1, w - 1)]:
        if bg_pixels[sy, sx] and not reachable[sy, sx]:
            seeds.append((sy, sx))

    stack = seeds[:]
    while stack:
        y, x = stack.pop()
        if y < 0 or y >= h or x < 0 or x >= w:
            continue
        if reachable[y, x] or not bg_pixels[y, x]:
            continue
        reachable[y, x] = True
        stack.append((y + 1, x))
        stack.append((y - 1, x))
        stack.append((y, x + 1))
        stack.append((y, x - 1))
    return reachable


def build_foreground_mask_solid_color(
    rgba: np.ndarray, bg_tolerance: int = 30
) -> np.ndarray:
    """Return uint8 mask (0=background, 255=foreground) for solid-color backgrounds.

    Steps:
      1. Sample 4 corners and average → detected background color.
      2. Per-pixel max-channel distance from bg color → background candidate map.
      3. Flood-fill from 4 corners only (avoids masking interior white patches).
      4. Invert to get foreground.
    """
    h, w = rgba.shape[:2]
    rgb = rgba[:, :, :3].astype(np.float32)

    # 1. Detect background color from corners
    corners = [
        rgb[0, 0],
        rgb[0, w - 1],
        rgb[h - 1, 0],
        rgb[h - 1, w - 1],
    ]
    bg_color = np.mean(corners, axis=0)  # shape (3,)

    # 2. Per-channel absolute distance; pixel is bg candidate if ALL channels close
    dist = np.abs(rgb - bg_color)  # (h, w, 3)
    bg_candidate = (dist.max(axis=2) < bg_tolerance)  # (h, w) bool

    # 3. Flood-fill from 4 corners through bg candidates
    reachable_bg = _flood_fill_background(None, bg_candidate)

    # 4. Foreground = NOT reachable background
    fg = (~reachable_bg).astype(np.uint8) * 255
    return fg


# ---------------------------------------------------------------------------
# Shared mask cleanup
# ---------------------------------------------------------------------------

def keep_largest_component(mask: np.ndarray) -> np.ndarray:
    """Keep only the largest connected 4-neighbor component in the mask."""
    h, w = mask.shape
    visited = np.zeros_like(mask, dtype=bool)
    best_size = 0
    best_mask = np.zeros_like(mask)

    for sy in range(h):
        for sx in range(w):
            if mask[sy, sx] == 0 or visited[sy, sx]:
                continue
            stack = [(sy, sx)]
            cells = []
            while stack:
                y, x = stack.pop()
                if y < 0 or y >= h or x < 0 or x >= w:
                    continue
                if visited[y, x] or mask[y, x] == 0:
                    continue
                visited[y, x] = True
                cells.append((y, x))
                stack.append((y + 1, x))
                stack.append((y - 1, x))
                stack.append((y, x + 1))
                stack.append((y, x - 1))
            if len(cells) > best_size:
                best_size = len(cells)
                best_mask = np.zeros_like(mask)
                for y, x in cells:
                    best_mask[y, x] = 255
    return best_mask


def fill_interior_holes(mask: np.ndarray) -> np.ndarray:
    """Fill any holes inside the foreground by flood-filling from the border."""
    h, w = mask.shape
    bg_reachable = np.zeros_like(mask, dtype=bool)
    stack = []
    for x in range(w):
        if mask[0, x] == 0:
            stack.append((0, x))
        if mask[h - 1, x] == 0:
            stack.append((h - 1, x))
    for y in range(h):
        if mask[y, 0] == 0:
            stack.append((y, 0))
        if mask[y, w - 1] == 0:
            stack.append((y, w - 1))
    while stack:
        y, x = stack.pop()
        if y < 0 or y >= h or x < 0 or x >= w:
            continue
        if bg_reachable[y, x] or mask[y, x] != 0:
            continue
        bg_reachable[y, x] = True
        stack.append((y + 1, x))
        stack.append((y - 1, x))
        stack.append((y, x + 1))
        stack.append((y, x - 1))
    filled = mask.copy()
    filled[(mask == 0) & (~bg_reachable)] = 255
    return filled


# ---------------------------------------------------------------------------
# Canvas helpers
# ---------------------------------------------------------------------------

def tight_crop_to_alpha(img_rgba: np.ndarray, alpha_thresh: int = 10) -> np.ndarray:
    alpha = img_rgba[:, :, 3]
    ys, xs = np.where(alpha > alpha_thresh)
    if len(xs) == 0:
        return img_rgba
    y0, y1 = int(ys.min()), int(ys.max()) + 1
    x0, x1 = int(xs.min()), int(xs.max()) + 1
    return img_rgba[y0:y1, x0:x1]


def fit_into_canvas(
    content_rgba: np.ndarray, target_w: int, target_h: int
) -> np.ndarray:
    """Resize preserving aspect, paste onto transparent canvas, bottom-center aligned."""
    ch, cw = content_rgba.shape[:2]
    scale = min(target_w / cw, target_h / ch)
    new_w = max(1, int(round(cw * scale)))
    new_h = max(1, int(round(ch * scale)))
    pil = Image.fromarray(content_rgba, mode="RGBA").resize(
        (new_w, new_h), Image.LANCZOS
    )
    canvas = Image.new("RGBA", (target_w, target_h), (0, 0, 0, 0))
    x = (target_w - new_w) // 2
    y = target_h - new_h  # bottom-aligned
    canvas.paste(pil, (x, y), pil)
    return np.array(canvas)


# ---------------------------------------------------------------------------
# Entry point
# ---------------------------------------------------------------------------

def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--input", required=True)
    ap.add_argument("--output", required=True)
    ap.add_argument("--width", type=int, required=True)
    ap.add_argument("--height", type=int, required=True)
    ap.add_argument(
        "--bg-mode",
        choices=["dark-vignette", "solid-color"],
        default="dark-vignette",
        help="Background removal mode: 'dark-vignette' (HSV heuristics, default) or "
             "'solid-color' (corner-sampled flood-fill for uniform backgrounds).",
    )
    # dark-vignette mode options
    ap.add_argument("--v-min", type=int, default=110,
                    help="[dark-vignette] HSV Value threshold")
    ap.add_argument("--s-min", type=int, default=35,
                    help="[dark-vignette] HSV Saturation threshold")
    # solid-color mode options
    ap.add_argument("--bg-tolerance", type=int, default=30,
                    help="[solid-color] Per-channel distance threshold for background "
                         "detection (default 30)")
    ap.add_argument("--keep-largest", action="store_true", default=True,
                    help="Keep only the largest connected component")
    ap.add_argument("--no-keep-largest", dest="keep_largest", action="store_false")
    ap.add_argument("--preview-mask", default=None,
                    help="Optional path to save the raw foreground mask for debugging")
    args = ap.parse_args()

    src_path = Path(args.input)
    dst_path = Path(args.output)
    assert src_path.exists(), f"Input not found: {src_path}"

    pil_src = Image.open(src_path).convert("RGBA")
    src_rgba = np.array(pil_src)

    if args.bg_mode == "solid-color":
        h, w = src_rgba.shape[:2]
        rgb = src_rgba[:, :, :3].astype(np.float32)
        corners = [rgb[0, 0], rgb[0, w - 1], rgb[h - 1, 0], rgb[h - 1, w - 1]]
        bg_color = np.mean(corners, axis=0)
        print(f"Detected background color (avg of 4 corners): "
              f"R={bg_color[0]:.0f} G={bg_color[1]:.0f} B={bg_color[2]:.0f}")
        mask = build_foreground_mask_solid_color(src_rgba, bg_tolerance=args.bg_tolerance)
    else:
        mask = build_foreground_mask_dark_vignette(src_rgba, v_min=args.v_min, s_min=args.s_min)

    if args.keep_largest:
        mask = keep_largest_component(mask)
    mask = fill_interior_holes(mask)

    stripped = src_rgba.copy()
    stripped[:, :, 3] = mask

    if args.preview_mask:
        Image.fromarray(mask).save(args.preview_mask)

    cropped = tight_crop_to_alpha(stripped)
    fitted = fit_into_canvas(cropped, args.width, args.height)

    dst_path.parent.mkdir(parents=True, exist_ok=True)
    Image.fromarray(fitted, mode="RGBA").save(dst_path, format="PNG")

    alpha = fitted[:, :, 3]
    opaque = int((alpha > 10).sum())
    total = args.width * args.height
    print(f"Source: {src_path} ({pil_src.size})")
    print(f"Cropped content: {cropped.shape[1]}x{cropped.shape[0]}")
    print(f"Output: {dst_path} ({args.width}x{args.height})")
    print(f"Opaque fill: {opaque}/{total} = {opaque / total * 100:.1f}%")


if __name__ == "__main__":
    main()
