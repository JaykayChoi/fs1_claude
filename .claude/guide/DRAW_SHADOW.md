# DRAW_SHADOW — Baking Directional Cast Shadows into Sprite PNGs

How to draw the in-game shadow for an object sprite (the homestead ships are the
reference case). The shadow is **baked into the PNG** — there is no runtime shadow
system. Follow this exactly and the result matches the look already shipped on
`Facility_Ship.png` / `Facility_Ship_2.png`.

## Light Convention (project-wide, do not deviate)

- Light source: **screen upper-left**. Shadows fall to the **lower-right (SE)**.
- On the isometric diamond grid, the cast direction is the **tile's lower-right edge
  direction = screen 2:1** (2 px right per 1 px down). All objects use the same direction.
- Shadow color is NOT pure black: neutral dark `(28, 32, 33)` at alpha ~100 (~39%),
  i.e. a darkened-background tone in the conventional 20–40% opacity range.
- Shadow length stays within ~0.3–0.7 tile (19–45 px at PPU 64).

## What the Shadow Is (shape model)

One clean soft mass — NOT a geometric projection of the full silhouette. A true
projection of a detailed object (masts, poles, railings) throws thin detached streaks
that read as artifacts. Instead:

1. **Base band**: the object's bottom silhouette curve, extruded downward and sheared
   2:1 to the SE → a parallelogram mass hugging the contact line.
2. **Asymmetry**: shallow and tight at the light-side end (e.g. the bow), deepest at the
   far end (the stern), and the band **runs past the far end** with a decaying tail.
3. **Height hint**: for tall objects, one faint elongated lobe along the SE axis past the
   far end stands in for the mast/upper-structure shadow (a real projection would run off
   the canvas).
4. **Softness**: 4 passes of 3×3 box blur over the finished alpha; a border fade
   guarantees nothing ever hard-clips at the canvas edge.

## Reference Implementation (run this, don't re-derive)

| File | Role |
|---|---|
| [`tools/python/ship_import_clean.py`](../../tools/python/ship_import_clean.py) | **Authoritative pipeline** for the ships: normalize clean source art → `paint_cast_shadow()` → composite → write Assets PNGs + animation-frame placeholders. All shadow constants live here. |
| [`tools/python/ship_shadow_rework.py`](../../tools/python/ship_shadow_rework.py) | Imported helpers: `ship_support()` (silhouette mask), `support_bottom()` (per-column bottom line), `hull_arc()` (smoothed bottom curve). Its own `main()` is a legacy-art tool — do not run it; only import from it. |
| [`tools/python/pennant_frames.py`](../../tools/python/pennant_frames.py) | Ship-specific: regenerates the 8 waving-pennant animation frames AFTER the bases are rebuilt. |

Run from the repo root (`C:\work\fs1_claude`):

```bash
PYTHONPATH=tools/python python tools/python/ship_import_clean.py            # preview only
PYTHONPATH=tools/python python tools/python/ship_import_clean.py --apply    # write Assets PNGs
# Ships only — restore the waving flag frames the --apply step overwrote:
python tools/python/pennant_frames.py
cp .omc/state/pennant-work/Anim_Facility_Ship_{1,2,3,4}.png \
   .omc/state/pennant-work/Anim_Facility_Ship2_{1,2,3,4}.png \
   FS1/Assets/Content/Homestead/Art/Facility/
```

Previews land in `.omc/state/ship-shadow-work/` (`<name>_new.png` = final sprite,
`<name>_preview2x.png` = 2x over the sea color).

## Input Requirements

- Source art: transparent background, **no baked shadow, no water, no reflection**,
  the object fully painted down to its ground/water contact.
- The pipeline normalizes onto the target canvas (ships: 384×384, hull placed at
  opaque bbox x 28..341, bottom y 358). For a NEW object, pick the placement first;
  the shadow needs ~25 px of free canvas below the contact line and ~40 px to the right.
- If a docked/moving (or any swappable) pair exists, generate both from co-registered
  sources and crop both with the UNION content bbox so they stay pixel-aligned.

## Algorithm (exact, for re-implementing on a new object type)

All code below refers to `paint_cast_shadow()` and its constants in
`ship_import_clean.py`.

### 1. Bottom silhouette curve

```
support  = ship_support(px)         # silhouette mask (see notes below)
bottom_y = support_bottom(support)  # per-column lowest support y, max-filtered ±2 cols
xs, ys   = hull_arc(bottom_y)       # contiguous bottom run around the deepest column,
                                    # double moving-average (±3, twice) smoothed
```

`ship_support` details (robust against AI-generated art quirks):
- `core = (alpha == 255) | ((alpha >= 253) & ((sat >= 12) | (lum >= 80)))`
  — generated art is often alpha-bimodal at exactly 255/253 with large slightly-
  transparent regions; dark-neutral 253 pixels need the color gate.
- Support additionally requires a run of ≥3 consecutive core pixels (vertical OR
  horizontal) so isolated specks can't distort the silhouette.
- `hull_arc` walks outward from the deepest column and stops when the bottom rises
  >75 px above the deepest point or jumps >6 px between adjacent columns (where the
  smooth contact curve ends and rigging/overhangs begin).

### 2. Rasterize the band (per curve column `i`, `x = xs[i]`, `y0 = ys[i]`)

```
SHADOW_RGB        = (28, 32, 33)
SHADOW_ALPHA      = 100      # plateau opacity (~39%)
SHADOW_DROP       = 17.0     # band depth below the curve at the far (deep) end
SHADOW_SKEW       = 2.0      # px right per px down  (iso 2:1 — do not change)
SHADOW_BOW_TAPER  = 30       # columns of smoothstep rounding at the LIGHT-side end
SHADOW_BOW_DEPTH  = 0.55     # depth scale at the light-side end (ramps to 1.0 at far end)
SHADOW_STERN_EXT  = 44       # px the band continues past the far end
```

- Light-side cap: `taper = smoothstep(min(1, i / SHADOW_BOW_TAPER))`.
- Depth ramp: `depth_ramp = 0.55 + 0.45 * (i / (n-1))`;
  `drop = SHADOW_DROP * depth_ramp * (0.25 + 0.75 * taper)`.
- Column alpha fades in over the first 6 columns (`min(1, i/6)`).
- Past the far end (`ext` columns, flat `y0 = ys[-1]`):
  `t = (i-n+1)/ext; decay = (1-t)**1.3; drop *= decay; a_col *= decay`.
- Per row `y` from `y0 - 2` (a 2 px tuck under the object's AA edge — closes the light
  seam at the contact line) down to `y0 + drop`:
  `sx = round(x + SHADOW_SKEW * max(0, y - y0))`, write `a_col` at `sx` AND `sx+1`
  (the double-write plugs pinholes from the 2:1 integer stepping).

### 3. Height-hint lobe (tall objects only)

```
MAST_LOBE_ALPHA       = 52
MAST_LOBE_OFFSET      = 22.0   # center distance past the far end, along the SE axis
MAST_LOBE_SIGMA_ALONG = 26.0
MAST_LOBE_SIGMA_PERP  = 7.5
```

SE axis unit on screen: `(0.894, 0.447)` (image y points down). Center
`(cx, cy) = (xs[-1], ys[-1]) + OFFSET * axis`. Elongated gaussian in (along, perp)
coordinates, combined with the band via `max`. Skip this for short objects.

### 4. Finish

- Border fade: `alpha *= clip(min(x, w-1-x, y, h-1-y) / 6, 0, 1)` — no hard clip at
  canvas edges ever.
- Blur: 4 passes of 3×3 mean over the alpha plane.
- Build the RGBA layer (`SHADOW_RGB` + alpha), then composite the OBJECT OVER the
  shadow: `out = shadow_layer; out.alpha_composite(object)`. The object occludes the
  tuck rows; only the water/ground rim shows.

### Tuning effects

| Knob | Raise it → |
|---|---|
| `SHADOW_ALPHA` | darker, heavier shadow |
| `SHADOW_DROP` | thicker band (watch the canvas bottom: deepest_y + drop + blur < canvas) |
| `SHADOW_STERN_EXT` | longer far-side tail (stronger directional read) |
| `SHADOW_BOW_DEPTH` ↓ | tighter light-side hug (stronger asymmetry) |
| `MAST_LOBE_*` | bigger/denser height hint |
| blur passes | softer, more watery edges |

## Rendering Fidelity (required, or colors will look wrong in-game)

The shadow was tuned against faithful in-game color. Two project settings make
rendering bit-exact to the PNG (verified at 1:1 pixel scale):

1. **`FS1/Assets/Prefabs/World/Facility.prefab` → SpriteRenderer `m_Color` must be
   white `(1,1,1,1)`.** Any vertex tint multiplies every facility sprite and visibly
   shifts bright/smooth areas.
2. **TextureImporter `textureCompression = Uncompressed`** on the sprite (and its
   animation frames). Block compression (default Compressed) visibly bands smooth
   gradients on clean art. Set via:
   ```csharp
   var imp = (UnityEditor.TextureImporter)UnityEditor.AssetImporter.GetAtPath(path);
   imp.textureCompression = UnityEditor.TextureImporterCompression.Uncompressed;
   imp.SaveAndReimport();
   ```
3. Project color space is Linear — opaque pixels round-trip exactly; nothing to do,
   just don't add tints/materials.

## Verification

1. Preview composite over the sea color `(174, 215, 214)` at 1x and 2x — check: one
   clean mass, no detached streaks, no hard edge at the canvas border, light-side tight /
   far-side long.
2. Place next to `Facility_Dock.png` (the in-scene neighbor) — both must read as the
   same light direction and weight.
3. In-game (unity-cli): refresh, play, screenshot the object at close zoom. The asset
   pixel colors must match the PNG exactly where unoccluded.

## Gotchas (each of these cost real debugging time)

- **Never run the shadow pipeline on an already-shadowed PNG.** Removal/feathering
  compounds and erodes edges. Always regenerate from the clean sources
  (`reference/ai_img/ship/homestead1.png`, `homestead2.png` for the ships).
- `ship_import_clean.py --apply` overwrites the 8 `Anim_*` frames with static copies —
  for the ships, always re-run `pennant_frames.py` and copy its frames afterward.
- Don't use `PIL alpha_composite` over the full canvas when you need a changed-pixel
  mask afterward: it rewrites the hidden RGB of fully transparent pixels and rounds
  semi-alpha RGB everywhere. Composite manually on masked pixels if a diff matters.
- Console prints from the tools must be ASCII (Windows cp949 console chokes on em-dash
  etc.); the MINGW numpy `RuntimeWarning` spam on stderr is harmless — filter it.
- A geometric silhouette projection (shearing every solid pixel by its height) was
  tried and REJECTED: aftercastle walls/poles produce floating hook-shaped slivers.
  Keep the artist-style single mass described above.
- A procedural water wake in the frames was tried and REJECTED for quality
  (`tools/python/ship_wake.py` remains unused) — do not re-add without new art direction.
