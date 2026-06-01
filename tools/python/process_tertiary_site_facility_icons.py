import math
import os
import numpy as np
from PIL import Image

SRC_DIR      = 'C:/work/fs1_claude/reference/ai_img/facility/new'
DST_DIR      = 'C:/work/fs1_claude/FS1/Assets/Content/Homestead/Art/Facility'
OUTPUT_SIZE = 192


def tight_crop(img_rgba):
    arr   = np.array(img_rgba)
    alpha = arr[:, :, 3]
    ys, xs = np.where(alpha > 10)
    if len(ys) == 0:
        return img_rgba
    return Image.fromarray(arr[int(ys.min()):int(ys.max()) + 1,
                               int(xs.min()):int(xs.max()) + 1])


def fill_width_bottom_flush(cropped):
    # Scale to fill full width (left=0, right=0), bottom-flush (bottom=0)
    cw, ch = cropped.size
    new_w  = OUTPUT_SIZE
    new_h  = max(1, int(ch * OUTPUT_SIZE / cw))
    if new_h > OUTPUT_SIZE:
        raise ValueError(f'Content too tall to fit: crop {cw}x{ch} -> {new_w}x{new_h}')
    scaled = cropped.resize((new_w, new_h), Image.LANCZOS)
    canvas = Image.new('RGBA', (OUTPUT_SIZE, OUTPUT_SIZE), (0, 0, 0, 0))
    canvas.paste(scaled, (0, OUTPUT_SIZE - new_h), scaled)
    return canvas


def main():
    files = sorted(f for f in os.listdir(SRC_DIR) if f.lower().endswith('.png'))
    print(f'Found {len(files)} source images')

    processed = overwritten = 0
    for fn in files:
        src = os.path.join(SRC_DIR, fn)
        dst = os.path.join(DST_DIR, fn)

        if os.path.exists(dst):
            os.remove(dst)
            overwritten += 1

        img = Image.open(src).convert('RGBA')
        cropped = tight_crop(img)
        final = fill_width_bottom_flush(cropped)
        final.save(dst, 'PNG')
        print(f'  [OK]  {fn}  ({cropped.size[0]}x{cropped.size[1]} -> {OUTPUT_SIZE}x{OUTPUT_SIZE})')
        processed += 1

    print(f'\nDone. processed={processed}  overwritten={overwritten}')


if __name__ == '__main__':
    main()
