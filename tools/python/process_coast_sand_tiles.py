"""
Re-tone the 4 Homestead sand ground tiles (tile_7..tile_10) to the reference-game
sand color, keeping the iso block geometry. Companion to process_coast_grass_tiles.py.

Sand differs from grass: the whole diamond TOP is sand (tan), and the grass-green
colour key does not apply. So we mask the top face GEOMETRICALLY (the rhombus, plus
the tan overhang in the top rows) and SHIFT it to the reference sand tone with an
additive offset -- this preserves the original top-face shading gradient and pebble
speckle while recolouring. All four variants shift to the SAME target mean, so they
tile uniformly (no grid), exactly like the grass. The darker soil sidewall is kept.

A seam guard grows the new sand a few px past the silhouette so adjacent diamonds
overlap (same reasoning as the grass: edge-to-edge iso tiles otherwise show hairline
seams under a light, smooth surface).

Run:  python tools/python/process_coast_sand_tiles.py
"""
import warnings; warnings.filterwarnings('ignore')
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter
import numpy as np

REF = Path('C:/work/fs1_claude/reference/ai_img/tiles/reference_game_sand_tile.png')
TILE_DIR = Path('C:/work/fs1_claude/FS1/Assets/Content/Homestead/Art/Tiles/CoastIsometric')
BACKUP = Path('C:/work/fs1_claude/reference/ai_img/tiles/_backup_original')
# tile_7-10 = full sand. tile_5-6 = GrassSand blend: their SAND half must match the
# new full-sand tone too, or the grasssand->sand boundary shows a tone step. The
# tan-only mask (below) recolours just their sand, leaving the already-restyled grass.
TILES = ['tile_5.png', 'tile_6.png', 'tile_7.png', 'tile_8.png', 'tile_9.png', 'tile_10.png',
         'tile_11.png', 'tile_12.png', 'tile_13.png', 'tile_14.png']

CANVAS_W, CANVAS_H = 512, 333
DIAMOND = [(256, 0), (512, 128), (256, 256), (0, 128)]   # iso top face: N, E, S, W


def target_color() -> np.ndarray:
    """Flatten to the ORIGINAL sand mean color. Using the original tone (not the
    lighter reference swatch) keeps '원래 색' while the uniform fill removes the
    per-tile gradient that was showing as a diamond grid."""
    return np.array([198.0, 166.0, 109.0])   # original sand MEDIAN (dominant tone, not dull mean)


def sand_mask(shell: Image.Image, mode: str) -> np.ndarray:
    """Mask of the SAND surface to solid-fill, by tile type. Must cover the WHOLE sand
    surface -- including the dark/gray pebble speckles -- or those un-filled spots
    remain as dark dots. So we do NOT key on tan chroma (that missed the pebbles).
      - 'full'      : the entire top face (no other terrain present).
      - 'grasssand' : top face minus the grass (green) half.
      - 'sandsea'   : top face minus the water (blue) and foam (bright-neutral) half.
    The region constraint (rhombus + top overhang) excludes the soil sidewall."""
    a = np.array(shell)
    al = a[:, :, 3]
    r, g, b = a[:, :, 0].astype(int), a[:, :, 1].astype(int), a[:, :, 2].astype(int)
    poly = Image.new('L', (CANVAS_W, CANVAS_H), 0)
    ImageDraw.Draw(poly).polygon(DIAMOND, fill=255)
    region = np.array(poly) > 0
    region[:128] = True                                      # rows 0..127: top overhang, no sidewall
    opaque = al > 120
    if mode == 'full':
        return opaque & region
    if mode == 'grasssand':
        grass = (g > r) & (g > b)                            # green half -> keep
        return opaque & region & ~grass
    # sandsea: keep blue water + bright near-white foam, fill the rest (sand+pebbles)
    blue = b > r
    foam = (b > 195) & (g > 195) & (r > 195)
    return opaque & region & ~blue & ~foam


def process(shell_path: Path, target: np.ndarray, mode: str) -> Image.Image:
    shell = Image.open(shell_path).convert('RGBA')
    a = np.array(shell).astype(np.int16)
    m = sand_mask(shell, mode)

    # Solid fill: paint the sand surface a single flat target tone (removes the
    # original pebble speckle and the top-face gradient -> clean "단색" sand, uniform
    # across all tiles = no grid). The shaded soil sidewall is outside the mask, so it
    # keeps its 3D shading.
    out = a.copy()
    tgt = np.round(target).astype(np.int16)
    for ch in range(3):
        out[:, :, ch] = np.where(m, tgt[ch], a[:, :, ch])
    out = out.astype('uint8')

    # Seam guard: grow the new sand a couple px into the transparent border so
    # neighbouring diamonds overlap and no hairline seam shows.
    al = out[:, :, 3]
    r, g, b = out[:, :, 0].astype(int), out[:, :, 1].astype(int), out[:, :, 2].astype(int)
    sand = (al > 160) & (r > g) & (g >= b) & (r > 180)
    dil = np.array(Image.fromarray((sand * 255).astype('uint8'), 'L').filter(ImageFilter.MaxFilter(5)))
    fill = (dil > 0) & (al < 60)
    tgt = target.astype(int)
    for ch in range(3):
        out[:, :, ch] = np.where(fill, tgt[ch], out[:, :, ch])
    out[:, :, 3] = np.where(fill, 255, out[:, :, 3])
    return Image.fromarray(out, 'RGBA')


def main() -> None:
    target = target_color()
    print(f'target sand tone = ({target[0]:.0f},{target[1]:.0f},{target[2]:.0f})')
    BACKUP.mkdir(parents=True, exist_ok=True)
    for name in TILES:
        tile_path = TILE_DIR / name
        bak = BACKUP / name
        if not bak.exists():                                 # preserve the pristine original
            Image.open(tile_path).save(bak)
        # GrassSand tiles (5-6) carry the already-applied new grass, so read the
        # CURRENT tile and recolour only their sand. All other sand/SandSea tiles have
        # no grass, so read the pristine BACKUP -> clean, idempotent, and the SandSea
        # foam/water stays original (untouched) for the later sea pass.
        src_path = tile_path if name in ('tile_5.png', 'tile_6.png') else bak
        if name in ('tile_5.png', 'tile_6.png'):
            mode = 'grasssand'
        elif name in ('tile_11.png', 'tile_12.png', 'tile_13.png', 'tile_14.png'):
            mode = 'sandsea'
        else:
            mode = 'full'
        out = process(src_path, target, mode)
        out.save(tile_path, format='PNG')
        print(f'  [OK] {name} ({mode})')
    print(f'Done. Re-toned {len(TILES)} sand tiles.')


if __name__ == '__main__':
    main()
