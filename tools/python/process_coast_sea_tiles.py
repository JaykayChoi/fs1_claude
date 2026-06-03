"""
Re-tone the Homestead water to a flat reference-game sea color, keeping iso geometry.
Companion to process_coast_grass_tiles.py / process_coast_sand_tiles.py.

Scope: full sea tiles (15-18) and the WATER half of the SandSea blend tiles (11-14).
The foam (white shoreline band) is intentionally DROPPED for now (filled with sea
blue) per the current decision -- it can be re-added later as a separate pass.

Mask = the top-face region (rhombus + top-row overhang) that is NOT tan sand. That
captures the blue water AND the white foam (both non-tan) and excludes the sand half
of a blend tile (tan, already solid-filled by the sand pass) and the soil sidewall
(below/outside the rhombus). The masked area is solid-filled with one flat sea tone,
so every water tile is uniform -> no grid, exactly like the grass/sand passes.

Run:  python tools/python/process_coast_sea_tiles.py   (run AFTER the sand pass)
"""
import warnings; warnings.filterwarnings('ignore')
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


def process(shell_path: Path) -> Image.Image:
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
    return Image.fromarray(out, 'RGBA')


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
        process(src).save(tile_path, format='PNG')
        print(f'  [OK] {name}')
    print(f'Done. Re-toned {len(SEA) + len(SANDSEA)} water tiles (foam dropped).')


if __name__ == '__main__':
    main()
