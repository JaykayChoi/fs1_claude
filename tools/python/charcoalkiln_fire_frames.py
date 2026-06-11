"""CharcoalKiln fire animation frames.

Splits Facility_CharcoalKiln.png (384x384, PPU 128) into the idle/production-idle
frame set consumed by FacilityProductionIdleAssetBuilder (Unity editor menu):

  Facility_CharcoalKiln_1.png  fire OFF  (default look / "idle" animator state;
                               also the BottomTray icon fallback, which probes
                               the "_1" suffix for animator-driven facilities)
  Facility_CharcoalKiln_2.png  fire small (dim, glow pulled toward the core)
  Facility_CharcoalKiln_3.png  fire mid   (the original art, unchanged)
  Facility_CharcoalKiln_4.png  fire large (brighter + soft glow spill)

The production_idle clip loops 2-3-4-3, so the glow breathes small->large->small.

Fire mask: inside the door-arch window, pixels that are strongly orange
(saturation >= 0.45, red dominating green) — this keeps the beige arch-ring
bricks and the wooden door out of the mask while catching the lit interior.

Writes the PNGs + Unity .meta files (single sprite, pivot bottom-center,
PPU 128 — FACILITY_ANCHOR.md import convention, 2x art like Facility_Brewery)
straight into the facility art folder. The original Facility_CharcoalKiln.png
(+ .meta) must be deleted afterwards: its address must belong to the .controller
(one address = one asset; the AddressablesAssetLoader cache is keyed by address
only, same reason the smoke builder uses distinct stems).
"""

import colorsys
import math
import os
import uuid

from PIL import Image, ImageFilter

# Source = the UNMODIFIED original art. On the first run that was the (since
# deleted) base Facility_CharcoalKiln.png; frame _3 is written as an untouched
# copy of it, so re-runs regenerate every frame from _3 losslessly.
SRC = "FS1/Assets/Content/Homestead/Art/Facility/Facility_CharcoalKiln_3.png"
DST_DIR = "FS1/Assets/Content/Homestead/Art/Facility"

# Door-arch interior window (x0, y0, x1, y1) — the only region the fire mask
# may select from. Measured on the 384px art.
WIN = (128, 195, 178, 280)


def make_meta(guid_hex: str) -> str:
    # FACILITY_ANCHOR.md sprite import convention: Single sprite, pivot
    # bottom-center (alignment 7), PPU 128 (384px canvas / 3-tile footprint axis).
    return "\n".join([
        "fileFormatVersion: 2",
        f"guid: {guid_hex}",
        "TextureImporter:",
        "  internalIDToNameTable: []",
        "  externalObjects: {}",
        "  serializedVersion: 13",
        "  mipmaps:",
        "    mipMapMode: 0",
        "    enableMipMap: 0",
        "    sRGBTexture: 1",
        "    linearTexture: 0",
        "    fadeOut: 0",
        "    borderMipMap: 0",
        "    mipMapsPreserveCoverage: 0",
        "    alphaTestReferenceValue: 0.5",
        "    mipMapFadeDistanceStart: 1",
        "    mipMapFadeDistanceEnd: 3",
        "  bumpmap:",
        "    convertToNormalMap: 0",
        "    externalNormalMap: 0",
        "    heightScale: 0.25",
        "    normalMapFilter: 0",
        "    flipGreenChannel: 0",
        "  isReadable: 0",
        "  streamingMipmaps: 0",
        "  streamingMipmapsPriority: 0",
        "  vTOnly: 0",
        "  ignoreMipmapLimit: 0",
        "  grayScaleToAlpha: 0",
        "  generateCubemap: 6",
        "  cubemapConvolution: 0",
        "  seamlessCubemap: 0",
        "  textureFormat: 1",
        "  maxTextureSize: 2048",
        "  textureSettings:",
        "    serializedVersion: 2",
        "    filterMode: 1",
        "    aniso: 1",
        "    mipBias: 0",
        "    wrapU: 1",
        "    wrapV: 1",
        "    wrapW: 1",
        "  nPOTScale: 0",
        "  lightmap: 0",
        "  compressionQuality: 50",
        "  spriteMode: 1",
        "  spriteExtrude: 1",
        "  spriteMeshType: 1",
        "  alignment: 7",
        "  spritePivot: {x: 0.5, y: 0}",
        "  spritePixelsToUnits: 128",
        "  spriteBorder: {x: 0, y: 0, z: 0, w: 0}",
        "  spriteGenerateFallbackPhysicsShape: 1",
        "  alphaUsage: 1",
        "  alphaIsTransparency: 1",
        "  spriteTessellationDetail: -1",
        "  textureType: 8",
        "  textureShape: 1",
        "  singleChannelComponent: 0",
        "  flipbookRows: 1",
        "  flipbookColumns: 1",
        "  maxTextureSizeSet: 0",
        "  compressionQualitySet: 0",
        "  textureFormatSet: 0",
        "  ignorePngGamma: 0",
        "  applyGammaDecoding: 0",
        "  swizzle: 50462976",
        "  cookieLightType: 0",
        "  platformSettings:",
        "  - serializedVersion: 4",
        "    buildTarget: DefaultTexturePlatform",
        "    maxTextureSize: 2048",
        "    resizeAlgorithm: 0",
        "    textureFormat: -1",
        "    textureCompression: 1",
        "    compressionQuality: 50",
        "    crunchedCompression: 0",
        "    allowsAlphaSplitting: 0",
        "    overridden: 0",
        "    ignorePlatformSupport: 0",
        "    androidETC2FallbackOverride: 0",
        "    forceMaximumCompressionQuality_BC6H_BC7: 0",
        "  spriteSheet:",
        "    serializedVersion: 2",
        "    sprites: []",
        "    outline: []",
        "    customData: ",
        "    physicsShape: []",
        "    bones: []",
        "    spriteID: 5e97eb03825dee720800000000000000",
        "    internalID: 0",
        "    vertices: []",
        "    indices: ",
        "    edges: []",
        "    weights: []",
        "    secondaryTextures: []",
        "    nameFileIdTable: {}",
        "  mipmapLimitGroupName: ",
        "  pSDRemoveMatte: 0",
        "  userData: ",
        "  assetBundleName: ",
        "  assetBundleVariant: ",
        "",
    ])


def build_fire_mask(src: Image.Image):
    """Set of (x, y) fire-lit pixels + brightness-weighted glow centroid."""
    px = src.load()
    mask = set()
    cx = cy = wsum = 0.0
    for y in range(WIN[1], WIN[3]):
        for x in range(WIN[0], WIN[2]):
            r, g, b, a = px[x, y]
            if a < 200:
                continue
            mx, mn = max(r, g, b), min(r, g, b)
            sat = 0.0 if mx == 0 else (mx - mn) / mx
            if sat >= 0.45 and r > g * 1.35 and r >= 100:
                mask.add((x, y))
                lum = 0.3 * r + 0.59 * g + 0.11 * b
                w = lum * lum  # bias the centroid hard toward the bright core
                cx += x * w
                cy += y * w
                wsum += w
    return mask, (cx / wsum, cy / wsum)


# Hand-measured interior edges of the arch OPENING, as piecewise-linear
# (y, x_left, x_right) keys — the arch is drawn in iso perspective, so its
# right edge slants outward going down and no centered ellipse fits it.
# Measured by classifying pixel rows/columns (fire/bright/mid/dark) on the
# original art and verified against the chamber overlay visualization (green
# = chamber, magenta = spill); re-measure if the art is repainted. Hue/flood
# detection was tried and rejected: dark stone-outline crevices connect the
# interior to the whole facade, and the ring's shadowed inner edge leaks
# row-walks, while shape-only fills swallowed the ring's shaded mortar.
ARCH_EDGE_KEYS = (
    (213, 140, 146),
    (218, 138, 153),
    (225, 137, 159),
    (235, 137, 163),
    (245, 136, 165),
    (268, 136, 166),
)


def arch_edges(y):
    """Interior [x_left, x_right] (inclusive) at row y, or None outside."""
    for i in range(len(ARCH_EDGE_KEYS) - 1):
        y0, l0, r0 = ARCH_EDGE_KEYS[i]
        y1, l1, r1 = ARCH_EDGE_KEYS[i + 1]
        if y0 <= y <= y1:
            t = (y - y0) / (y1 - y0)
            return round(l0 + (l1 - l0) * t), round(r0 + (r1 - r0) * t)
    return None


def build_chamber(src, mask):
    """Pixels visible through the arch OPENING: the measured arch shape, minus
    bright beige pixels (lum >= 175) that are not fire-masked — those are ring
    bricks grazed by the shape's edge and must keep their daylight color.
    Everything else inside (lit wall, dark shadow streaks, and the
    low-saturation speckle the hue mask misses) is chamber, so the
    extinguished interior is solid instead of freckled. Mask pixels outside
    the chamber are the glow SPILL the art paints on the door edge and the
    bricks around the opening — frame_off turns those into neutral stone,
    never coal."""
    px = src.load()
    chamber = set()
    for y in range(ARCH_EDGE_KEYS[0][0], ARCH_EDGE_KEYS[-1][0]):
        xl, xr = arch_edges(y)
        for x in range(xl, xr + 1):
            r, g, b, a = px[x, y]
            if a < 200:
                continue
            lum = 0.3 * r + 0.59 * g + 0.11 * b
            if (x, y) in mask or lum < 175:
                chamber.add((x, y))
    return chamber


def frame_off(src, mask, chamber):
    """Fire extinguished: the chamber becomes a dark unlit interior
    (luminance-keyed so the wall texture stays readable), and the glow spill
    on the surrounding bricks/door edge collapses to neutral unlit stone
    (luminance preserved, warm cast removed)."""
    img = src.copy()
    px = img.load()
    for (x, y) in chamber:
        r, g, b, a = px[x, y]
        lum = 0.3 * r + 0.59 * g + 0.11 * b
        px[x, y] = (
            int(lum * 0.18 + 14),
            int(lum * 0.13 + 10),
            int(lum * 0.11 + 9),
            a,
        )
    for (x, y) in mask - chamber:
        r, g, b, a = px[x, y]
        lum = 0.3 * r + 0.59 * g + 0.11 * b
        px[x, y] = (
            min(255, int(lum * 0.98 + 8)),
            min(255, int(lum * 0.94 + 6)),
            min(255, int(lum * 0.86 + 5)),
            a,
        )
    # Sill sweep: the opening's floor bricks (just below the chamber cutoff)
    # are fire-lit in the original but fall under the mask's saturation bar —
    # left alone they survive as stray orange dots on the dark chamber's
    # bottom edge. Neutralize any still-warm pixel in the sill band to the
    # same unlit stone as the spill.
    for y in range(258, 277):
        for x in range(134, 171):
            if (x, y) in chamber or (x, y) in mask:
                continue
            r, g, b, a = px[x, y]
            if a < 200:
                continue
            mx, mn = max(r, g, b), min(r, g, b)
            sat = 0.0 if mx == 0 else (mx - mn) / mx
            if sat >= 0.32 and r > g * 1.2:
                lum = 0.3 * r + 0.59 * g + 0.11 * b
                px[x, y] = (
                    min(255, int(lum * 0.98 + 8)),
                    min(255, int(lum * 0.94 + 6)),
                    min(255, int(lum * 0.86 + 5)),
                    a,
                )
    return img


def frame_small(src, mask, center):
    """Dimmer fire pulled toward the core: outer glow darkens more than the
    center, reading as the flame shrinking rather than a uniform fade.
    Deliberately gentle (core ~0.95, outer edge ~0.85) — a stronger dip reads
    as the fire half-extinguishing every pulse instead of breathing."""
    img = src.copy()
    px = img.load()
    maxd = max(math.dist((x, y), center) for (x, y) in mask)
    for (x, y) in mask:
        r, g, b, a = px[x, y]
        d = math.dist((x, y), center) / maxd
        f = 0.95 * (1.0 - 0.11 * d)
        # g slightly extra-damped: dimmer fire shifts red-ward (less yellow).
        px[x, y] = (
            min(255, int(r * f)),
            min(255, int(g * f * 0.97)),
            min(255, int(b * f)),
            a,
        )
    return img


def frame_large(src, mask, center):
    """Brighter fire + soft warm spill past the mask so the glow visibly grows.

    The spill layer is a blurred copy of the bright core composited at low
    alpha over the arch surroundings — bricks just outside the opening catch
    the light, which is what sells "the fire got bigger"."""
    img = src.copy()
    px = img.load()
    # Gentle lift (matches frame_small's gentle dip) so the loop breathes
    # rather than strobes.
    for (x, y) in mask:
        r, g, b, a = px[x, y]
        px[x, y] = (
            min(255, int(r * 1.06 + 4)),
            min(255, int(g * 1.04 + 3)),
            min(255, int(b * 1.01)),
            a,
        )

    # Spill: bright-core mask -> gaussian blur -> warm additive at low alpha,
    # clipped to opaque pixels so the silhouette never changes.
    glow = Image.new("RGBA", img.size, (0, 0, 0, 0))
    gpx = glow.load()
    for (x, y) in mask:
        r, g, b, _ = px[x, y]
        if 0.3 * r + 0.59 * g + 0.11 * b > 170:
            gpx[x, y] = (255, 150, 60, 255)
    glow = glow.filter(ImageFilter.GaussianBlur(5))
    gpx = glow.load()
    for y in range(WIN[1] - 14, WIN[3] + 14):
        for x in range(WIN[0] - 14, WIN[2] + 14):
            gr, gg, gb, ga = gpx[x, y]
            if ga == 0:
                continue
            r, g, b, a = px[x, y]
            if a < 200:
                continue
            k = (ga / 255.0) * 0.16
            px[x, y] = (
                min(255, int(r + gr * k)),
                min(255, int(g + gg * k)),
                min(255, int(b + gb * k)),
                a,
            )
    return img


def main():
    src = Image.open(SRC).convert("RGBA")
    assert src.size == (384, 384), src.size
    mask, center = build_fire_mask(src)
    chamber = build_chamber(src, mask)
    print(f"fire mask: {len(mask)} px, chamber: {len(chamber)} px, "
          f"centroid {center[0]:.1f},{center[1]:.1f}")

    frames = {
        1: frame_off(src, mask, chamber),
        2: frame_small(src, mask, center),
        3: src.copy(),
        4: frame_large(src, mask, center),
    }
    for idx, img in frames.items():
        out = os.path.join(DST_DIR, f"Facility_CharcoalKiln_{idx}.png")
        img.save(out)
        meta = out + ".meta"
        # Keep an existing GUID stable on re-run (Addressables entries and any
        # references survive frame regeneration); mint one only the first time.
        if not os.path.exists(meta):
            with open(meta, "w", newline="\n") as f:
                f.write(make_meta(uuid.uuid4().hex))
        print("wrote", out)


if __name__ == "__main__":
    main()
