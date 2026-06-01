"""
Process Facility_Brewery.png:
  1. Remove white background (corner flood-fill)
  2. Detect isometric slope from the top-right edge of the building
  3. Apply isometric V-crop at bottom — trims non-sharp corners using detected slope
  4. Tight crop
  5. Fill width + bottom-flush fit into 192x192 canvas
  6. Save to FS1/Assets/Content/Homestead/Art/Facility/Facility_Brewery.png
"""
import numpy as np
from PIL import Image
from pathlib import Path

SRC = Path('C:/work/fs1_claude/reference/ai_img/facility/new/Facility_Brewery.png')
DST = Path('C:/work/fs1_claude/FS1/Assets/Content/Homestead/Art/Facility/Facility_Brewery.png')
OUTPUT_SIZE = 192  # 3 tiles x 64 PPU


def remove_white_bg(rgba: np.ndarray, tolerance: int = 30) -> np.ndarray:
    """Flood-fill white background from 4 corners and make it transparent."""
    h, w = rgba.shape[:2]
    rgb = rgba[:, :, :3].astype(np.float32)
    bg = np.mean([rgb[0, 0], rgb[0, w - 1], rgb[h - 1, 0], rgb[h - 1, w - 1]], axis=0)
    candidate = np.abs(rgb - bg).max(axis=2) < tolerance
    reached = np.zeros((h, w), dtype=bool)
    stack = [(y, x) for y, x in [(0, 0), (0, w - 1), (h - 1, 0), (h - 1, w - 1)]
             if candidate[y, x]]
    while stack:
        y, x = stack.pop()
        if 0 <= y < h and 0 <= x < w and not reached[y, x] and candidate[y, x]:
            reached[y, x] = True
            stack += [(y + 1, x), (y - 1, x), (y, x + 1), (y, x - 1)]
    out = rgba.copy()
    out[reached, 3] = 0
    return out


def tight_bbox(alpha: np.ndarray, thresh: int = 10):
    ys, xs = np.where(alpha > thresh)
    if not len(ys):
        return None
    return int(ys.min()), int(ys.max()), int(xs.min()), int(xs.max())


def detect_iso_slope(alpha: np.ndarray, thresh: int = 10) -> float:
    """
    Detect the isometric slope from the descending top-right edge of the building.
    Scans columns from x_center rightward and measures how fast the topmost visible
    pixel descends — that's the iso edge slope (should be ~0.5 for 2:1 iso).
    """
    h, w = alpha.shape
    x_c = w // 2
    xs, ys = [], []
    for x in range(x_c, w):
        vis = np.where(alpha[:, x] > thresh)[0]
        if len(vis):
            xs.append(x)
            ys.append(int(vis[0]))
    if len(xs) < 10:
        print('  slope detection: too few points, using default 0.5')
        return 0.5
    # Use the first third (closest to center) for cleaner reading
    n = max(5, len(xs) // 3)
    slope = float(abs(np.polyfit(np.array(xs[:n], float),
                                 np.array(ys[:n], float), 1)[0]))
    slope = max(0.3, min(0.7, slope))
    return slope


def apply_iso_v_crop(arr: np.ndarray, slope: float, thresh: int = 10) -> np.ndarray:
    """
    Trim the bottom of the sprite to a sharp isometric V-point.

    The nadir (south tip of the V) is found from the bottommost pixel in the
    center band of the image — the point closest to the iso tile's south vertex.
    Pixels below the line  y_threshold(x) = y_nadir - |x - x_center| * slope
    are made transparent.
    """
    alpha = arr[:, :, 3]
    h, w = arr.shape[:2]
    bb = tight_bbox(alpha, thresh)
    if bb is None:
        return arr
    y_top, y_bot, x_left, x_right = bb
    x_center = (x_left + x_right) / 2.0

    # South tip = bottommost pixel in center band (10% of content width)
    band = max(1, (x_right - x_left) // 10)
    cx0 = max(0, int(x_center) - band)
    cx1 = min(w, int(x_center) + band + 1)
    c_ys = np.where(alpha[:, cx0:cx1].max(axis=1) > thresh)[0]
    y_nadir = int(c_ys.max()) if len(c_ys) else y_bot

    # Vectorized cut
    ys_g = np.arange(h)[:, None]
    xs_g = np.arange(w)[None, :]
    cut = ys_g > (y_nadir - np.abs(xs_g - x_center) * slope)
    out = arr.copy()
    out[cut, 3] = 0
    return out


def fill_width_bottom_flush(arr: np.ndarray, size: int) -> np.ndarray:
    """Scale to fill full width, bottom-flush on a transparent square canvas."""
    h, w = arr.shape[:2]
    new_w = size
    new_h = max(1, int(round(h * size / w)))
    if new_h > size:
        raise ValueError(f'Content too tall after crop: {w}x{h} → {new_w}x{new_h} > {size}')
    pil = Image.fromarray(arr, 'RGBA').resize((new_w, new_h), Image.LANCZOS)
    canvas = Image.new('RGBA', (size, size), (0, 0, 0, 0))
    canvas.paste(pil, (0, size - new_h), pil)
    return np.array(canvas)


def main():
    img = Image.open(SRC).convert('RGBA')
    arr = np.array(img)
    print(f'Source: {SRC}')
    print(f'  Original size: {img.size}')

    # Step 1: Remove white background
    arr = remove_white_bg(arr, tolerance=30)

    # Step 2: Tight crop to bounding box
    bb = tight_bbox(arr[:, :, 3])
    if bb is None:
        print('ERROR: no foreground found after bg removal')
        return
    y0, y1, x0, x1 = bb
    arr = arr[y0:y1 + 1, x0:x1 + 1]
    print(f'  After bg removal crop: {x1 - x0 + 1}x{y1 - y0 + 1}')

    # Step 3: Detect iso slope from top-right edge
    slope = detect_iso_slope(arr[:, :, 3])
    print(f'  Detected iso slope: {slope:.4f}  (expected ~0.5 for 2:1 iso)')

    # Step 4: Apply isometric V-crop at bottom
    arr = apply_iso_v_crop(arr, slope)

    # Step 5: Tight crop again
    bb = tight_bbox(arr[:, :, 3])
    if bb is None:
        print('ERROR: no foreground after V-crop')
        return
    y0, y1, x0, x1 = bb
    arr = arr[y0:y1 + 1, x0:x1 + 1]
    print(f'  After V-crop: {x1 - x0 + 1}x{y1 - y0 + 1}')

    # Step 6: Fit to canvas
    out = fill_width_bottom_flush(arr, OUTPUT_SIZE)

    # Step 7: Save
    DST.parent.mkdir(parents=True, exist_ok=True)
    Image.fromarray(out, 'RGBA').save(DST, format='PNG')

    fill = int((out[:, :, 3] > 10).sum())
    total = OUTPUT_SIZE * OUTPUT_SIZE
    print(f'  Output: {DST}')
    print(f'  Canvas: {OUTPUT_SIZE}x{OUTPUT_SIZE}  fill={fill}/{total} ({fill / total * 100:.1f}%)')
    print('Done.')


if __name__ == '__main__':
    main()
