"""
Re-tone the Homestead water to a flat reference-game sea color, keeping iso geometry.
Companion to process_coast_grass_tiles.py / process_coast_sand_tiles.py.

Scope: full sea tiles (15-18) and the WATER half of the SandSea blend tiles (11-14).

Mask = the BLUE water (b > r) of the top face. Only the blue is flattened to one tone,
so the white FOAM (b <= r) and the tan sand are KEPT. Flattening the water removes the
per-tile gradient that gridded; foam/sand are sparse/separate so they don't grid.
Then add_waves() draws sparse white wave-cap dashes (iso-diagonal) on the flat water.

Run:  python tools/python/process_coast_sea_tiles.py   (run AFTER the sand pass)
"""
import warnings; warnings.filterwarnings('ignore')
import math
import random
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter
import numpy as np

TILE_DIR = Path('C:/work/fs1_claude/FS1/Assets/Content/Homestead/Art/Tiles/CoastIsometric')
BACKUP = Path('C:/work/fs1_claude/reference/ai_img/tiles/_backup_original')
SEA = ['tile_15.png', 'tile_16.png', 'tile_17.png', 'tile_18.png']     # full water
SANDSEA = ['tile_11.png', 'tile_12.png', 'tile_13.png', 'tile_14.png']  # water half only

TARGET = (155, 188, 196)            # ORIGINAL sea water MEDIAN (dominant tone, not dull mean)
CANVAS_W, CANVAS_H = 512, 333
DIAMOND = [(256, 0), (512, 128), (256, 256), (0, 128)]
WAVES_PER_TILE = 6                  # sparse white wave-cap dashes per water tile


def add_waves(img: Image.Image, seed: int) -> Image.Image:
    """Sparse white wave-cap dashes on the flat water. Oriented along the iso 2:1
    diagonal (slope -0.5) so they read as lying ON the tilted water plane, not
    screen-horizontal (which would look wrong in quarter-view). Drawn on a transparent
    overlay and alpha-composited so the water stays fully opaque. Positions are
    deterministic per tile (seed) and scattered, so the 4 variants do not form a
    repeating grid (sparse marks don't grid). Placed only on flat sea water (so on a
    SandSea tile they land only in the water half, never on sand/foam)."""
    a = np.array(img)
    al = a[:, :, 3]
    diff = np.abs(a[:, :, :3].astype(int) - np.array(TARGET)).sum(2)
    water = (al > 200) & (diff < 28)                 # the flat sea-water region
    overlay = Image.new('RGBA', img.size, (0, 0, 0, 0))
    od = ImageDraw.Draw(overlay)
    rng = random.Random(seed)
    placed = tries = 0
    while placed < WAVES_PER_TILE and tries < 300:
        tries += 1
        x = rng.randint(40, 455)
        y = rng.randint(14, 242)
        L = rng.randint(20, 30)
        x2, y2 = x + L, int(y - 0.5 * L)             # iso slope end point
        if not (0 <= y2 < CANVAS_H and x2 < CANVAS_W):
            continue
        if not (water[y, x] and water[y2, x2]):      # both ends on water -> stays clear of edges/foam
            continue
        pts = [(x + i, y - 0.5 * i + 2 * math.sin(i * 0.4)) for i in range(0, L, 2)]
        for w, alpha in [(3, 80), (2, 140), (1, 220)]:   # soft layered white
            od.line(pts, fill=(255, 255, 255, alpha), width=w, joint='curve')
        placed += 1
    return Image.alpha_composite(img, overlay)


def water_mask(shell: Image.Image) -> np.ndarray:
    """BLUE water pixels of the top face only (b > r). This flattens the water to a
    uniform tone (removing the per-tile gradient that grids) while KEEPING the white
    foam (b <= r) and the tan sand (b < r) untouched -- so the shoreline foam stays."""
    a = np.array(shell)
    al = a[:, :, 3]
    r, g, b = a[:, :, 0].astype(int), a[:, :, 1].astype(int), a[:, :, 2].astype(int)
    poly = Image.new('L', (CANVAS_W, CANVAS_H), 0)
    ImageDraw.Draw(poly).polygon(DIAMOND, fill=255)
    region = (np.array(poly) > 0)
    region[:128] = True                                  # rows 0..127: top overhang, no sidewall
    return (al > 120) & region & (b > r)                 # blue water -> flatten; foam/sand kept


def process(shell_path: Path, seed: int) -> Image.Image:
    shell = Image.open(shell_path).convert('RGBA')
    a = np.array(shell)
    m = water_mask(shell)
    out = a.copy()
    for ch in range(3):
        out[:, :, ch] = np.where(m, TARGET[ch], a[:, :, ch])

    # Seam guard: grow the new water a couple px into the transparent border so
    # neighbouring diamonds overlap (same reasoning as the grass/sand passes).
    al = out[:, :, 3]
    r, g, b = out[:, :, 0].astype(int), out[:, :, 1].astype(int), out[:, :, 2].astype(int)
    sea = (al > 160) & (b >= TARGET[2] - 30) & (b > r)
    dil = np.array(Image.fromarray((sea * 255).astype('uint8'), 'L').filter(ImageFilter.MaxFilter(5)))
    fill = (dil > 0) & (al < 60)
    for ch in range(3):
        out[:, :, ch] = np.where(fill, TARGET[ch], out[:, :, ch])
    out[:, :, 3] = np.where(fill, 255, out[:, :, 3])
    return add_waves(Image.fromarray(out, 'RGBA'), seed)


def main() -> None:
    print(f'target sea tone = {TARGET}')
    BACKUP.mkdir(parents=True, exist_ok=True)
    # Full sea: read from clean backup. SandSea: read CURRENT to preserve the already-
    # applied solid sand half (recolour only the water half).
    for name in SEA + SANDSEA:
        tile_path = TILE_DIR / name
        bak = BACKUP / name
        if not bak.exists():
            Image.open(tile_path).save(bak)
        src = bak if name in SEA else tile_path
        seed = int(name.split('_')[1].split('.')[0])     # tile number -> deterministic scatter
        process(src, seed).save(tile_path, format='PNG')
        print(f'  [OK] {name}')
    print(f'Done. Re-toned {len(SEA) + len(SANDSEA)} water tiles (flat + iso wave dashes; foam kept).')


if __name__ == '__main__':
    main()
