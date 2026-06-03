"""
Re-skin the 4 Homestead grass ground tiles (tile_1..tile_4) with a new soft
painterly pastel grass texture, keeping the existing isometric block geometry.

Why re-skin instead of build-from-scratch:
  The CoastIsometric tiles are 512x333 iso blocks: a 512x256 diamond TOP FACE
  (vertices N(256,0) E(512,128) S(256,256) W(0,128)) sitting on a brown soil
  SIDEWALL that fills the rows below. Import meta is locked to this exact size
  (PPU 512, pivot (0.5, 0.2312)=south vertex, Point filter). By replacing ONLY
  the diamond top face and preserving each original tile's sidewall + alpha
  silhouette, the new PNGs drop into the existing TileCatalog / scene with zero
  rewiring -- the .meta, GUIDs, Tile assets and 7400-cell-per-variant placement
  all stay valid. We just overwrite the pixels.

Projection:
  A flat top-down square of grass maps onto the iso diamond by rotate 45 + squash
  Y 2:1. A square of side 512/sqrt(2) ~= 362 rotated 45 has a 512-wide bbox; its
  corners land at the bbox edge midpoints, which after a resize to 512x256 become
  exactly N/E/S/W. So: crop 362x362 -> rotate 45 (expand) -> resize 512x256 ->
  paste inside the rhombus mask over the original shell.

4 variants:
  Four different source crops + 0/90/180/270 pre-rotations so the four tiles read
  as distinct and break visible repetition across the ~7400 cells each covers.
  The grass source is seamless and busy, so independent diamond crops tile without
  hard seams -- exactly how the originals work.

Run:  python tools/python/process_coast_grass_tiles.py
"""
import warnings; warnings.filterwarnings('ignore')
from pathlib import Path
from PIL import Image, ImageFilter, ImageEnhance

SRC = Path('C:/work/fs1_claude/reference/ai_img/tiles/ai2.png')
TILE_DIR = Path('C:/work/fs1_claude/FS1/Assets/Content/Homestead/Art/Tiles/CoastIsometric')
BACKUP = Path('C:/work/fs1_claude/reference/ai_img/tiles/_backup_original')

CANVAS_W, CANVAS_H = 512, 333          # full tile canvas (unchanged)
DIAMOND_W, DIAMOND_H = 512, 256        # iso top face bbox
WORK = 362                             # 512 / sqrt(2), pre-rotation working square

# Scale / look controls (tuned to match the soft painterly reference at GAME scale):
#   The source packs a whole meadow into 1254px; mapping a 362px region onto one
#   tile makes detail tiny/busy on screen. SRC_CROP < WORK zooms IN (we magnify a
#   smaller source region up to WORK), so each tile shows fewer, BIGGER daisies and
#   broader strokes -- closer to the reference. Blur softens high-freq noise into a
#   painterly base; the mild desaturate pulls the neon-yellow toward a calmer green.
SRC_CROP = 362                         # = WORK: native scale (uniform texture, scale agnostic)
SOFTEN = 0.3                           # minimal -> source is already smooth/flat
SATURATION = 1.0                       # colour handled by COLOR_MATCH, not desaturation
# Shift the source's mean RGB to the reference-game sage. An additive per-channel
# offset to this mean also lands the right saturation (~0.36), so no separate
# desaturate is needed. The source (grass_uniform) is near-uniform, so little clips.
COLOR_MATCH = (195, 201, 129)          # reference-game grass tone (ref 095425 / 125251)

# Rhombus (top face) corners: North, East, South, West.
DIAMOND = [(256, 0), (512, 128), (256, 256), (0, 128)]

# Per-variant: source crop top-left + pre-rotation. NO per-variant brightness: with
# only 4 tiles placed by hash%4 across ~30k cells, a per-tile tone multiplier becomes
# a regular diagonal light/dark CHECKER, not organic field variation -- it makes the
# repeat worse. A uniform low-frequency base (SOFTEN) is what hides the 4-tile repeat.
# Crop origins MUST satisfy origin + SRC_CROP <= source size (clamped defensively in
# make_diamond too). Source grass_uniform is 1254x1254; spread the 4 crops + 90-deg
# turns. The texture is near-uniform, so the variants barely differ -- which is the
# point: nothing distinct at tile edges or between variants means no visible grid.
# tile_1-4 = full grass. tile_5-6 = GrassSand blend (grass half + sand half): the same
# pipeline works because reskin's colour-keyed mask recolours ONLY the grass-green
# pixels and leaves the tan sand + soil untouched, so only the grass half is restyled
# (the new uniform grass then matches the full-grass field at the shared edge).
VARIANTS = [
    ('tile_1.png',   40,   40,    0),
    ('tile_2.png',  850,   40,   90),
    ('tile_3.png',   40,  850,  180),
    ('tile_4.png',  850,  850,  270),
    ('tile_5.png',  450,  100,    0),
    ('tile_6.png',  120,  450,    0),
]


def make_diamond(src: Image.Image, cx: int, cy: int, pre_rot: int) -> Image.Image:
    """Zoom + grade a square grass crop, then project onto the 512x256 iso diamond.

    Returns an OPAQUE grass image. The 45-deg rotate leaves transparent (0,0,0,0)
    corners; PIL's resize does NOT premultiply alpha, so it would blend that black
    RGB into the diamond's edge and bake a dark anti-aliased fringe -- invisible under
    the old dark grass, but a black seam under light pastel. We fill the rotated
    corners with the crop's mean grass colour BEFORE the resize so every edge blends
    grass->grass. The diamond's shape is applied later by the rhombus/colour mask in
    reskin(), so this image does not need its own alpha.
    """
    cx = max(0, min(cx, src.width - SRC_CROP))                  # clamp in-bounds: an
    cy = max(0, min(cy, src.height - SRC_CROP))                 # OOB crop pads with black
    crop = src.crop((cx, cy, cx + SRC_CROP, cy + SRC_CROP)).convert('RGB')
    crop = crop.resize((WORK, WORK), Image.BICUBIC)              # magnify (zoom in)
    if SOFTEN:
        crop = crop.filter(ImageFilter.GaussianBlur(SOFTEN))    # painterly softening
    crop = ImageEnhance.Color(crop).enhance(SATURATION)         # calm the neon-yellow
    # Use lossless transpose (not rotate) for the 90-deg variant turns: PIL's
    # rotate() bicubic-samples past the image edge and fills the margin with BLACK,
    # baking opaque-black wedges that show as dark seams in the iso tessellation.
    # transpose is an exact pixel remap -- no resampling, no fill.
    if pre_rot == 90:
        crop = crop.transpose(Image.Transpose.ROTATE_90)
    elif pre_rot == 180:
        crop = crop.transpose(Image.Transpose.ROTATE_180)
    elif pre_rot == 270:
        crop = crop.transpose(Image.Transpose.ROTATE_270)
    rgba = crop.convert('RGBA').rotate(45, expand=True, resample=Image.BICUBIC)
    mean = crop.resize((1, 1), Image.BICUBIC).getpixel((0, 0))   # mean grass colour
    bg = Image.new('RGBA', rgba.size, mean + (255,))
    rgba = Image.alpha_composite(bg, rgba)                       # corners -> grass, fully opaque
    return rgba.resize((DIAMOND_W, DIAMOND_H), Image.BICUBIC)     # squash Y 2:1, no dark fringe


def reskin(shell_path: Path, diamond: Image.Image, full_bleed: Image.Image) -> Image.Image:
    """Replace the shell's grass with new grass; keep only the brown soil + alpha."""
    import numpy as np
    shell = Image.open(shell_path).convert('RGBA')

    # Compose the new top: full-bleed grass underlay (covers the grass-top areas that
    # fall outside the projected diamond -- the lower edges and the green overhang lip)
    # with the precise projected diamond on top of the main rhombus.
    top = full_bleed.copy()
    top.alpha_composite(diamond, (0, 0))

    # COLOR-keyed grass mask: recolor EVERY grass-green pixel of the original tile
    # (diamond top + its lower SE/SW edges + the thin green lip overhanging the soil +
    # the top tufts), and keep only the brown soil sidewall. A geometric rhombus mask
    # left ~18k green pixels (rows 128-292: the lip + lower edges) un-recolored; under
    # the old dark grass that ring was invisible, but under the light pastel it renders
    # as a dark zig-zag seam between tiles. Keying on green vs brown removes it.
    a = np.array(shell)
    r, g, b, al = (a[:, :, 0].astype(int), a[:, :, 1].astype(int),
                   a[:, :, 2].astype(int), a[:, :, 3])
    # Key on COLOUR at ANY alpha: g>=r excludes the brown soil at every brightness, so
    # we can drop the opacity gate and recolour the grass silhouette's semi-transparent
    # ANTI-ALIASED edge too (al as low as ~8). Leaving those partial-alpha edge pixels
    # at their original dark-green is exactly what produced the dark zig-zag seams: dark
    # AA edges from neighbouring tiles overlap and read as black against pastel grass.
    grass = (al > 8) & (g >= r) & (g > b) & (g > 40)        # green-dominant, any alpha
    mask = Image.fromarray((grass * 255).astype('uint8'), 'L')
    mask = mask.filter(ImageFilter.MaxFilter(3))            # dilate 1px over the AA edge

    out = Image.composite(top, shell, mask)
    out.putalpha(shell.getchannel('A'))   # original silhouette as the base

    # --- Seam guard ---------------------------------------------------------
    # Adjacent diamond tops meet edge-to-edge (1 cell = 512px = the sprite width),
    # so sub-pixel rasterization leaves hairline TRANSPARENT gaps between tiles.
    # The original dark-green art hid those gaps by color; light pastel grass makes
    # them read as dark zig-zag seams. Fix by growing the GRASS a few px BEYOND the
    # silhouette (a grass skirt) so neighbours overlap and cover the gap. Grow grass
    # only -- never the soil -- and only into currently-transparent border pixels, so
    # the soil sidewall and the tile's own grass/soil boundary are untouched.
    arr = np.array(out)
    r2, g2, b2, a2 = (arr[:, :, 0].astype(int), arr[:, :, 1].astype(int),
                      arr[:, :, 2].astype(int), arr[:, :, 3])
    grass_now = (((a2 > 160) & (g2 >= r2) & (g2 > b2) & (g2 > 110)) * 255).astype('uint8')
    grass_dil = np.array(Image.fromarray(grass_now, 'L').filter(ImageFilter.MaxFilter(5)))
    fb = np.array(full_bleed)
    fill = (grass_dil > 0) & (a2 < 60)     # new skirt pixels just outside the silhouette
    for ch in range(3):
        arr[:, :, ch] = np.where(fill, fb[:, :, ch], arr[:, :, ch])
    arr[:, :, 3] = np.where(fill, 255, arr[:, :, 3])
    return Image.fromarray(arr, 'RGBA')


def color_match(src: Image.Image, target: tuple) -> Image.Image:
    """Additive per-channel shift so the source's mean RGB equals `target`.
    On a near-uniform source this also lands the target saturation."""
    import numpy as np
    a = np.array(src)
    rgb = a[:, :, :3].astype(np.int16)
    mean = rgb.reshape(-1, 3).mean(0)
    off = np.array(target, dtype=np.int16) - mean.astype(np.int16)
    a[:, :, :3] = np.clip(rgb + off, 0, 255).astype('uint8')
    return Image.fromarray(a, 'RGBA')


def main() -> None:
    src = Image.open(SRC).convert('RGBA')
    src = color_match(src, COLOR_MATCH)
    # Full-bleed underlay, graded like the tiles so the recolored top-edge tufts
    # match. Sampled from a SRC_CROP region (same zoom as the tiles) for tone parity.
    # Separate, clamped x/y centres: the source need not be square, so a single
    # width-based centre would read out of bounds vertically and pad black.
    ccx = min(max(src.width // 2, SRC_CROP // 2), src.width - SRC_CROP // 2)
    ccy = min(max(src.height // 2, SRC_CROP // 2), src.height - SRC_CROP // 2)
    full_bleed = src.crop((ccx - SRC_CROP // 2, ccy - SRC_CROP // 2,
                           ccx + SRC_CROP // 2, ccy + SRC_CROP // 2)).convert('RGB')
    full_bleed = full_bleed.filter(ImageFilter.GaussianBlur(SOFTEN))
    full_bleed = ImageEnhance.Color(full_bleed).enhance(SATURATION)
    full_bleed = full_bleed.resize((CANVAS_W, CANVAS_H), Image.BICUBIC).convert('RGBA')

    BACKUP.mkdir(parents=True, exist_ok=True)
    for name, cx, cy, rot in VARIANTS:
        tile_path = TILE_DIR / name
        # Back up the original once (don't clobber an existing backup).
        bak = BACKUP / name
        if not bak.exists():
            Image.open(tile_path).save(bak)

        diamond = make_diamond(src, cx, cy, rot)
        # Reskin from the pristine BACKUP, never the live tile: re-running must start
        # from the clean original so the pass is idempotent and can't accumulate
        # artifacts from a previous (buggy) output.
        out = reskin(bak, diamond, full_bleed)
        out.save(tile_path, format='PNG')
        print(f'  [OK] {name}  crop=({cx},{cy}) rot={rot}  -> {out.size}')

    print(f'Done. Re-skinned 4 grass tiles. Backups in {BACKUP}')


if __name__ == '__main__':
    main()
