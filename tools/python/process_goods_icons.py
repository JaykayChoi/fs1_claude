import csv
import math
import os
import numpy as np
from PIL import Image

BASE = 'C:/work/fs1_claude'
CSV_PATH = f'{BASE}/FS1/Assets/Editor/CmsRawData/Item.csv'
SRC_DIR  = f'{BASE}/reference/ai_img/icon/new'
DST_DIR  = f'{BASE}/FS1/Assets/Content/Shared/Art/Items'

# Matches Item_Bread.png: 97x97 content on 100x100 canvas → ~1.5% per side
PADDING_RATIO = 1.5 / 100.0
OUTPUT_SIZE   = 100


def tight_crop(img_rgba):
    arr   = np.array(img_rgba)
    alpha = arr[:, :, 3]
    ys, xs = np.where(alpha > 10)
    if len(ys) == 0:
        return img_rgba
    return Image.fromarray(arr[int(ys.min()):int(ys.max()) + 1,
                               int(xs.min()):int(xs.max()) + 1])


def pad_and_resize(cropped):
    cw, ch = cropped.size
    longer = max(cw, ch)
    # Canvas size so longer side has PADDING_RATIO padding on each edge
    canvas = math.ceil(longer / (1 - 2 * PADDING_RATIO))
    result = Image.new('RGBA', (canvas, canvas), (0, 0, 0, 0))
    x_off  = (canvas - cw) // 2
    y_off  = (canvas - ch) // 2
    result.paste(cropped, (x_off, y_off), cropped)
    return result.resize((OUTPUT_SIZE, OUTPUT_SIZE), Image.LANCZOS)


def find_missing():
    existing = {f.lower() for f in os.listdir(DST_DIR)}
    missing = []
    with open(CSV_PATH, encoding='utf-8-sig') as f:
        for row in csv.DictReader(f):
            if row.get('ItemType', '').strip() != 'Goods':
                continue
            image = row.get('Image', '').strip()
            if not image:
                continue
            if (image.lower() + '.png') not in existing:
                missing.append(image)
    return missing


def main():
    missing = find_missing()
    print(f'Found {len(missing)} missing Goods item icons')

    processed = skipped = not_found = 0
    for image_name in missing:
        src = os.path.join(SRC_DIR, image_name + '.png')
        dst = os.path.join(DST_DIR, image_name + '.png')

        if not os.path.exists(src):
            print(f'  [MISSING SOURCE] {image_name}.png')
            not_found += 1
            continue

        if os.path.exists(dst):
            print(f'  [SKIP EXISTS]    {image_name}.png')
            skipped += 1
            continue

        img = Image.open(src).convert('RGBA')
        cropped = tight_crop(img)
        final = pad_and_resize(cropped)
        final.save(dst, 'PNG')
        print(f'  [OK]             {image_name}.png  ({cropped.size[0]}x{cropped.size[1]} -> {OUTPUT_SIZE}x{OUTPUT_SIZE})')
        processed += 1

    print(f'\nDone. processed={processed}  skipped={skipped}  not_found={not_found}')


if __name__ == '__main__':
    main()
