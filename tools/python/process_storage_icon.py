# Processor for the top-bar storage icon candidates
# (reference/ai_img/icon/new/storage1..4.png).
# Follows .claude/memory/ai_image_processing.md:
#   1. remove white background if opaque; kill semi-transparent artifacts (alpha < 20)
#   2. tight crop via alpha-threshold bbox (alpha > 50)
#   3. center on a square canvas, longer axis fills, resize to 64x64
#      (display size is 46px in the top-bar pill -> 64px source per the
#      source-image-size rule; do NOT ship oversized textures)
#   4. save as FS1/Assets/Resources/Art/UI/Icons/icon-storage{n}.png
#      (USS url() static-reference folder; kebab-case matches its siblings)
from PIL import Image
import numpy as np

SRC_DIR = r'C:\work\fs1_claude\reference\ai_img\icon\new'
DST_DIR = r'C:\work\fs1_claude\FS1\Assets\Resources\Art\UI\Icons'
TARGET = 64

import os
os.makedirs(DST_DIR, exist_ok=True)

for n in range(1, 5):
    src = os.path.join(SRC_DIR, f'storage{n}.png')
    dst = os.path.join(DST_DIR, f'icon-storage{n}.png')

    img = Image.open(src).convert('RGBA')
    pixels = np.array(img)

    # Remove opaque white background if present; otherwise just kill the
    # near-transparent halo artifacts AI generators leave around edges.
    corner = pixels[0, 0]
    if corner[3] == 255 and corner[0] > 220 and corner[1] > 220 and corner[2] > 220:
        r, g, b = pixels[:, :, 0], pixels[:, :, 1], pixels[:, :, 2]
        white_mask = (r > 220) & (g > 220) & (b > 220)
        pixels[white_mask, 3] = 0
    pixels[pixels[:, :, 3] < 20] = [0, 0, 0, 0]

    # Tight crop — alpha-threshold bbox (NOT getbbox(), which catches artifacts).
    alpha = pixels[:, :, 3]
    rows = np.where(alpha.max(axis=1) > 50)[0]
    cols = np.where(alpha.max(axis=0) > 50)[0]
    cropped = Image.fromarray(pixels).crop((cols[0], rows[0], cols[-1] + 1, rows[-1] + 1))

    # Square canvas: longer axis fills edge-to-edge, shorter axis centered.
    cw, ch = cropped.size
    scale = TARGET / max(cw, ch)
    new_w = int(cw * scale)
    new_h = int(ch * scale)
    resized = cropped.resize((new_w, new_h), Image.LANCZOS)
    canvas = Image.new('RGBA', (TARGET, TARGET), (0, 0, 0, 0))
    canvas.paste(resized, ((TARGET - new_w) // 2, (TARGET - new_h) // 2), resized)
    canvas.save(dst)
    print(f'storage{n}: cropped {cropped.size} -> saved {dst} {canvas.size}')
