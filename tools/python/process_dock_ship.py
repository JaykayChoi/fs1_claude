import os
import numpy as np
from PIL import Image

SRC_DIR = 'C:/work/fs1_claude/reference/ai_img/facility/new'
DST_DIR = 'C:/work/fs1_claude/FS1/Assets/Content/Homestead/Art/Facility'
TARGETS = ['Facility_Dock.png', 'Facility_Ship.png']
OUTPUT_SIZE = 384  # 6 tiles x 64 PPU


def tight_crop(img_rgba):
    arr = np.array(img_rgba)
    alpha = arr[:, :, 3]
    ys, xs = np.where(alpha > 10)
    if len(ys) == 0:
        return img_rgba
    return Image.fromarray(arr[int(ys.min()):int(ys.max()) + 1,
                               int(xs.min()):int(xs.max()) + 1])


def fit_bottom_flush(cropped):
    cw, ch = cropped.size
    if cw >= ch:
        # Landscape/square: fill width, bottom-flush
        new_w = OUTPUT_SIZE
        new_h = max(1, int(ch * OUTPUT_SIZE / cw))
        scaled = cropped.resize((new_w, new_h), Image.LANCZOS)
        canvas = Image.new('RGBA', (OUTPUT_SIZE, OUTPUT_SIZE), (0, 0, 0, 0))
        canvas.paste(scaled, (0, OUTPUT_SIZE - new_h), scaled)
    else:
        # Portrait: fill height, center horizontally, bottom-flush
        new_h = OUTPUT_SIZE
        new_w = max(1, int(cw * OUTPUT_SIZE / ch))
        scaled = cropped.resize((new_w, new_h), Image.LANCZOS)
        canvas = Image.new('RGBA', (OUTPUT_SIZE, OUTPUT_SIZE), (0, 0, 0, 0))
        paste_x = (OUTPUT_SIZE - new_w) // 2
        canvas.paste(scaled, (paste_x, 0), scaled)
    return canvas


def main():
    for fn in TARGETS:
        src = os.path.join(SRC_DIR, fn)
        dst = os.path.join(DST_DIR, fn)
        if not os.path.exists(src):
            print(f'  [SKIP] {fn} — source not found')
            continue
        if os.path.exists(dst):
            os.remove(dst)
        img = Image.open(src).convert('RGBA')
        cropped = tight_crop(img)
        final = fit_bottom_flush(cropped)
        final.save(dst, 'PNG')
        print(f'  [OK]  {fn}  ({cropped.size[0]}x{cropped.size[1]} -> {OUTPUT_SIZE}x{OUTPUT_SIZE})')


if __name__ == '__main__':
    main()
