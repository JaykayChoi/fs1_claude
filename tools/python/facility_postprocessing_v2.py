"""
facility_postprocessing_v2.py — reusable post-processor for floorless-cottage
facility art (the "v2" recipe established by Facility_Brewery).

WHAT IT IS FOR
  Land workshop buildings that sit on a grass plot and have NO painted ground
  tile of their own (3x3 Manufactory/Pen/House style). The building is inset
  inside its NxN tile footprint with a grass "yard" margin so it does not spill
  past the plot. NOT for ships/docks (they sit in water, not on a grass yard).

RECIPE (differs from the old floor-tile pipeline)
  - Source already has a transparent background -> no white-bg flood-fill,
    only threshold faint alpha noise.
  - NO isometric V-crop (there is no floor diamond to carve; it would slice
    corner props).
  - Scale the building to `yard` fraction of the canvas width and sit its
    bottom at `base_y` fraction of the canvas height -> transparent margin on
    the sides and front renders as the grass yard. Collision/passability is
    still the full NxN footprint (CMS), unchanged.

CANVAS / PPU
  PPU = 64 * scale (1x -> 64, 2x -> 128).  canvas = (W*PPU) x (D*PPU).
  Pivot is bottom-center (alignment BottomCenter / (0.5, 0)).
  See .claude/rules/FACILITY_ANCHOR.md and FACILITY_POSTPROCESSING_V2.md.

WORKFLOW (per facility — never skip the visual pick)
  1. preview:  python facility_postprocessing_v2.py preview --name Facility_Mill \
                   --source reference/ai_img/facility/new/Facility_Mill.png
     -> montage of yard options with the footprint diamond overlaid on grass.
  2. User picks a yard (and, if the building sits too high/low, a base_y).
  3. apply:    python facility_postprocessing_v2.py apply --name Facility_Mill \
                   --source <same> --yard 0.72 --base-y 0.911
     -> writes the asset PNG, records the choice in facility_profiles.json,
        and prints the unity-cli command that fixes import settings + verifies.
  4. Run that printed unity-cli command (sets Single/BottomCenter/PPU, asserts
     world bounds == footprint, confirms Addressables registration).

  Re-running the whole batch later:  `apply --name X` with no tuning flags reads
  the recorded profile and reproduces the exact same output.
"""
import argparse
import json
import warnings
from pathlib import Path

warnings.filterwarnings('ignore')
import numpy as np
from PIL import Image, ImageDraw

ROOT = Path('C:/work/fs1_claude')
ASSET_DIR = ROOT / 'FS1/Assets/Content/Homestead/Art/Facility'
PROFILES = Path(__file__).with_name('facility_profiles.json')
PREVIEW_DIR = ROOT / '.omc/state/facility_pp'
DEFAULT_NOISE = 20
DEFAULT_YARDS = [0.82, 0.72, 0.62]


# ---------------------------------------------------------------------------
# image core
# ---------------------------------------------------------------------------

def load_clean_content(path: Path, noise: int) -> np.ndarray:
    a = np.array(Image.open(path).convert('RGBA'))
    alpha = a[:, :, 3].copy()
    alpha[alpha < noise] = 0
    a[:, :, 3] = alpha
    ys, xs = np.where(alpha > noise)
    if not len(ys):
        raise ValueError(f'{path} is fully transparent after noise threshold {noise}.')
    return a[ys.min():ys.max() + 1, xs.min():xs.max() + 1]


def footprint_diamond(W: int, D: int, ppu: int):
    """Return (canvas_w, canvas_h, [S,E,N,Wc]) texture-pixel points of the
    NxN iso footprint diamond. Pivot (south vertex) at bottom-center."""
    cw, ch = W * ppu, D * ppu
    world = {
        'S': (0.0, 0.0),
        'E': (W * 0.5, W * 0.25),
        'N': ((W - D) * 0.5, (W + D) * 0.25),
        'Wc': (-D * 0.5, D * 0.25),
    }
    def to_px(wx, wy):
        return (cw / 2 + wx * ppu, ch - wy * ppu)
    pts = [to_px(*world[k]) for k in ('S', 'E', 'N', 'Wc')]
    return cw, ch, pts


def place(content: np.ndarray, cw: int, ch: int, yard: float,
          base_y: float, x_offset: int) -> np.ndarray:
    """Scale building to `yard` of width, center (+x_offset), bottom at base_y*ch."""
    H, W = content.shape[:2]
    scale = (yard * cw) / W
    nw, nh = max(1, round(W * scale)), max(1, round(H * scale))
    top = round(base_y * ch) - nh
    if top < 0:
        raise ValueError(
            f'Content too tall for base_y={base_y}: needs {nh}px but only '
            f'{round(base_y * ch)}px above the seat. Lower --yard or raise --base-y.')
    pil = Image.fromarray(content, 'RGBA').resize((nw, nh), Image.LANCZOS)
    cv = Image.new('RGBA', (cw, ch), (0, 0, 0, 0))
    cv.alpha_composite(pil, ((cw - nw) // 2 + x_offset, top))
    return np.array(cv)


def grass_overlay(arr: np.ndarray, pts) -> Image.Image:
    bg = Image.new('RGBA', (arr.shape[1], arr.shape[0]), (120, 170, 90, 255))
    bg.alpha_composite(Image.fromarray(arr, 'RGBA'))
    ov = Image.new('RGBA', bg.size, (0, 0, 0, 0))
    ImageDraw.Draw(ov).line(pts + [pts[0]], fill=(255, 255, 255, 220), width=2)
    return Image.alpha_composite(bg, ov)


# ---------------------------------------------------------------------------
# profiles
# ---------------------------------------------------------------------------

def read_profiles() -> dict:
    if PROFILES.exists():
        return json.loads(PROFILES.read_text(encoding='utf-8'))
    return {}


def write_profile(name: str, entry: dict):
    data = read_profiles()
    data[name] = entry
    PROFILES.write_text(json.dumps(data, indent=2, ensure_ascii=False) + '\n',
                        encoding='utf-8')


# ---------------------------------------------------------------------------
# commands
# ---------------------------------------------------------------------------

def cmd_preview(a):
    W, D = a.footprint
    ppu = 64 * a.scale
    content = load_clean_content(Path(a.source), a.noise)
    cw, ch, pts = footprint_diamond(W, D, ppu)
    PREVIEW_DIR.mkdir(parents=True, exist_ok=True)
    yards = a.yards or DEFAULT_YARDS
    tiles = []
    for y in yards:
        arr = place(content, cw, ch, y, a.base_y, a.x_offset)
        Image.fromarray(arr, 'RGBA').save(PREVIEW_DIR / f'{a.name}_y{int(y*100)}_{cw}.png')
        tiles.append((f'yard {y:.2f}', grass_overlay(arr, pts).resize((cw, ch), Image.NEAREST)))
    pad, gap = 24, 8
    M = Image.new('RGBA', (len(tiles) * cw + (len(tiles) + 1) * gap, ch + pad + gap),
                  (50, 50, 55, 255))
    d = ImageDraw.Draw(M)
    for i, (lab, img) in enumerate(tiles):
        x = gap + i * (cw + gap)
        M.alpha_composite(img, (x, pad))
        d.text((x + 4, pad - 16), lab, fill=(255, 255, 255, 255))
    out = PREVIEW_DIR / f'{a.name}_montage.png'
    M.convert('RGB').save(out)
    print(f'preview -> {out}  (footprint {W}x{D}, ppu {ppu}, canvas {cw}x{ch}, base_y {a.base_y})')
    print('suggested profile entry once you pick a yard:')
    print(json.dumps({a.name: {'footprint': [W, D], 'scale': a.scale, 'yard': yards[len(yards)//2],
                               'base_y': a.base_y, 'x_offset': a.x_offset, 'noise': a.noise,
                               'source': a.source}}, indent=2, ensure_ascii=False))


def cmd_apply(a):
    prof = read_profiles().get(a.name, {})
    src = a.source or prof.get('source')
    W, D = a.footprint or tuple(prof.get('footprint', (3, 3)))
    scale = a.scale or prof.get('scale', 2)
    yard = a.yard if a.yard is not None else prof.get('yard')
    base_y = a.base_y if a.base_y is not None else prof.get('base_y')
    x_offset = a.x_offset if a.x_offset is not None else prof.get('x_offset', 0)
    noise = a.noise if a.noise is not None else prof.get('noise', DEFAULT_NOISE)
    if src is None or yard is None or base_y is None:
        raise SystemExit(
            f'No params for {a.name}. Run `preview` and pick a yard/base_y first, '
            f'then pass --source/--yard/--base-y (or add a profiles.json entry). '
            f'apply never falls back to fixed defaults.')
    ppu = 64 * scale
    content = load_clean_content(Path(src), noise)
    cw, ch, _ = footprint_diamond(W, D, ppu)
    arr = place(content, cw, ch, yard, base_y, x_offset)
    out = ASSET_DIR / f'{a.name}.png'
    out.parent.mkdir(parents=True, exist_ok=True)
    Image.fromarray(arr, 'RGBA').save(out, format='PNG')
    write_profile(a.name, {'footprint': [W, D], 'scale': scale, 'yard': yard,
                           'base_y': base_y, 'x_offset': x_offset, 'noise': noise,
                           'source': str(src)})
    ys, xs = np.where(arr[:, :, 3] > noise)
    print(f'apply -> {out}  {cw}x{ch} ppu {ppu}  '
          f'building x[{xs.min()}..{xs.max()}] y[{ys.min()}..{ys.max()}] '
          f'(side {xs.min()}px, front {ch - 1 - ys.max()}px)')
    print(f'profile recorded in {PROFILES.name}')
    print('\nNEXT: fix import settings + verify (run this):')
    print(unity_cmd(a.name, scale, W, D))


def unity_cmd(name: str, scale: int, W: int, D: int) -> str:
    """One reusable unity-cli command: sets Single/BottomCenter/PPU, reimports,
    asserts world bounds == footprint, confirms Addressables registration."""
    rel = f'Assets/Content/Homestead/Art/Facility/{name}.png'
    cs = (
        f'var p="{rel}"; int ppu={64 * scale}; '
        'UnityEditor.AssetDatabase.Refresh(); '
        'UnityEditor.AssetDatabase.ImportAsset(p, UnityEditor.ImportAssetOptions.ForceUpdate); '
        'var ti=(UnityEditor.TextureImporter)UnityEditor.AssetImporter.GetAtPath(p); '
        'if(ti==null) return "ERROR: no importer at "+p+" (asset not found/imported)"; '
        'ti.textureType=UnityEditor.TextureImporterType.Sprite; '
        'ti.spriteImportMode=UnityEditor.SpriteImportMode.Single; '
        'var s=new UnityEditor.TextureImporterSettings(); ti.ReadTextureSettings(s); '
        's.spriteAlignment=(int)UnityEngine.SpriteAlignment.BottomCenter; '
        's.spritePixelsPerUnit=ppu; ti.SetTextureSettings(s); ti.spritePixelsPerUnit=ppu; '
        'ti.SaveAndReimport(); '
        'var spr=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.Sprite>(p); '
        'var set=UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.Settings; '
        'var e=set.FindAssetEntry(UnityEditor.AssetDatabase.AssetPathToGUID(p)); '
        'string addr = e==null ? "NOT REGISTERED" : (e.address + " / " + e.parentGroup.Name); '
        f'return $"bounds={{spr.bounds.size}} (expect {W}x{D}) addr={{addr}}";'
    )
    return f"echo '{cs}' | unity-cli exec --ignore-version-mismatch"


def footprint_arg(v: str):
    w, _, d = v.lower().partition('x')
    return (int(w), int(d))


def main():
    p = argparse.ArgumentParser(description='Facility floorless-cottage post-processor (v2).')
    sub = p.add_subparsers(dest='cmd', required=True)
    for cmd in ('preview', 'apply'):
        sp = sub.add_parser(cmd)
        sp.add_argument('--name', required=True, help='Sprite/asset name, e.g. Facility_Mill')
        sp.add_argument('--source', help='Raw AI image path')
        sp.add_argument('--footprint', type=footprint_arg, default=None,
                        help='WxD tiles (default 3x3)')
        sp.add_argument('--scale', type=int, choices=(1, 2), default=None,
                        help='1x (PPU64) or 2x (PPU128, default)')
        sp.add_argument('--base-y', dest='base_y', type=float, default=None,
                        help='Building-bottom seat as fraction of canvas height (default 0.911)')
        sp.add_argument('--x-offset', dest='x_offset', type=int, default=None,
                        help='Horizontal nudge in px for asymmetric props (default 0)')
        sp.add_argument('--noise', type=int, default=None, help='Alpha noise threshold (default 20)')
        if cmd == 'preview':
            sp.add_argument('--yards', type=lambda s: [float(x) for x in s.split(',')],
                            default=None, help='Comma list of yard fractions (default 0.82,0.72,0.62)')
        else:
            sp.add_argument('--yard', type=float, default=None, help='Chosen yard fraction')
    a = p.parse_args()
    if a.cmd == 'preview':
        # preview needs concrete values now; apply instead pulls unset ones from the profile
        if a.footprint is None:
            a.footprint = (3, 3)
        if a.scale is None:
            a.scale = 2
        if a.base_y is None:
            a.base_y = 0.911
        if a.x_offset is None:
            a.x_offset = 0
        if a.noise is None:
            a.noise = DEFAULT_NOISE
        cmd_preview(a)
    else:
        cmd_apply(a)


if __name__ == '__main__':
    main()
