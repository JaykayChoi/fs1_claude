"""
Remove Gemini watermark (sparkle icon) from bottom-right corner of images.
Replaces the watermark area with surrounding pixels using mirror/patch fill.

Usage:
    python remove_watermark.py <input_dir> <output_dir>
    python remove_watermark.py <single_file> <output_file>

Example:
    python remove_watermark.py reference/260408/watermark/ reference/260408/
"""

import sys
import os
from PIL import Image


# Watermark region size (pixels from bottom-right corner)
WM_WIDTH = 180
WM_HEIGHT = 180


def remove_watermark(img):
    """Remove watermark by patching bottom-right corner with nearby pixels."""
    w, h = img.size

    # Source: take a same-sized patch from directly above the watermark area
    # This avoids edge artifacts from using the left side
    src_y_start = h - WM_HEIGHT * 2
    src_y_end = h - WM_HEIGHT
    src_x_start = w - WM_WIDTH
    src_x_end = w

    src_patch = img.crop((src_x_start, src_y_start, src_x_end, src_y_end))
    img.paste(src_patch, (w - WM_WIDTH, h - WM_HEIGHT))

    return img


def process_file(input_path, output_path):
    """Process a single image file."""
    img = Image.open(input_path)
    img = remove_watermark(img)
    img.save(output_path)
    print(f"  {os.path.basename(input_path)}: {img.size[0]}x{img.size[1]} -> watermark removed")


def main():
    if len(sys.argv) < 3:
        print("Usage: python remove_watermark.py <input_dir_or_file> <output_dir_or_file>")
        sys.exit(1)

    src = sys.argv[1]
    dst = sys.argv[2]

    if os.path.isfile(src):
        process_file(src, dst)
    elif os.path.isdir(src):
        os.makedirs(dst, exist_ok=True)
        count = 0
        for f in sorted(os.listdir(src)):
            if f.lower().endswith(".png"):
                process_file(os.path.join(src, f), os.path.join(dst, f))
                count += 1
        print(f"Done! {count} files processed.")
    else:
        print(f"Error: {src} not found")
        sys.exit(1)


if __name__ == "__main__":
    main()
