# HUD Icon SVG Pipeline Guide

How the FS1 HUD icons (top-right buttons, bottom-right medal buttons) are
authored, rasterized, and imported. Follow this guide to add or modify icons
without re-discovering the pitfalls listed throughout.

## Architecture at a Glance

```
design/icon_candidates/final_icons.mjs   <- SOURCE OF TRUTH (glyph vector defs + FIT + renderer)
        | node final_icons.mjs
        v
design/icon_candidates/raster.html       <- generated 256px grid page (+ _raster_manifest.json)
        | headless Edge screenshot (transparent bg)
        v
design/icon_candidates/_raster.png       <- temp capture (delete after cropping)
        | System.Drawing per-cell crop (256x256, Format32bppArgb)
        v
FS1/Assets/Resources/Art/UI/Icons/icon-*.png   <- shipped textures (11)
        | unity-cli editor refresh
        v
main-view.uss background-image url(...)  <- per-button ID selectors
```

- **Never hand-edit the shipped PNGs.** Edit `final_icons.mjs` and re-run the
  pipeline. The PNGs are 100% derived artifacts.
- Icon set (11): `unfold`(더보기), `event`(이벤트, gift box), `mail`(우편),
  `inven`(창고, chest), `extra-menu`(메뉴, helm), `harvest-all`(모두 획득,
  basket), `construct`(건설, crossed hammer+pickaxe), `ocean`(항해, anchor),
  `port-list`(항구 목록, folded treasure map), `homestead`(내 영지, house),
  `cur-pos`(현재 위치, map pin).
- NOT part of the set (leave alone): `icon-red-dot.png`, `Item_Pop.png`
  (used by top-bar.uss), `quest-reward-chest.png`.
- Archives (gitignored, local only): `reference/icon_candidates/` (style
  exploration: 8 style sets, preview/variants/refine/hq html),
  `reference/unity_assset_backup/Art/UI/Icons/` (pre-sticker original PNGs).

## Visual Style: "Sticker"

Cream die-cut halo + dark outline + warm flat fills, on transparent
background. No disc/backing — the bottom medal buttons deliberately have no
brass plate (see USS section).

Palette:

| Role | Hex |
|---|---|
| Outline (dark brown) | `#5b3a1e` |
| Halo (cream) | `#fff3da` |
| Accent outline (red) | `#b6452c` |
| Paper / cream fills | `#f6ecd2`, `#f2e3bb`, `#efe0bd`, `#f8f0dc` |
| Wood | `#c98f4e`, `#c08344`, `#a9692f`, `#9c6b3a`, `#8a5a33` |
| Red | `#c0392b` (+shade `#9c2b20`, highlight `#d95c4a`) |
| Gold | `#e9c46a` (+shade `#c79f45`, highlight `#f5dc96`), `#e3a73c` |
| Orange | `#d9763a` (+shade `#b55a28`, highlight `#f0a366`) |
| Green | `#7ea35a`, `#8fb06a` |
| Steel | `#9aa3ad` (+highlight `#b8c0c9`) |

HQ detailing recipe (applied to helm and basket; available for any glyph):
two-tone shading (a darker `inner` fill strip along bottom/right), light
highlight strip along top/left, and small physical details (rim nails, weave
grid, fruit highlight dots). Keep details >= ~2 units thick or they vanish at
40px.

## Glyph Authoring

- ViewBox is `0 0 96 96`. Author glyph content roughly inside (22..74); the
  FIT normalization (below) handles final sizing, so shape clarity matters
  more than authored size.
- Stroke widths: base `5`, detail `3.5`. Round caps + round joins everywhere
  (set once on the group).
- Shape descriptor format (consumed by `renderSticker`):

```js
{ t: 'path'|'rect'|'circle'|'ellipse'|'polygon',  // any SVG tag works
  a: { d: '...' } | { x, y, width, height, rx } | { cx, cy, r } | { points },
  sw: 5,            // stroke width (default SW.base)
  dash: '4 5',      // stroke-dasharray
  fillC: '#c98f4e', // fill color (omit => fill:none)
  accent: true,     // outline in accent red instead of dark brown
  inner: true,      // interior detail: stroke defaults to NONE
  strokeC: '#...',  // stroke color override (use with inner for shade lines)
  dot: true,        // solid red dot, no stroke
  tr: 'rotate(-35 48 48)', // per-shape transform (rotated tools, tilt)
}
```

- Draw order matters: later shapes paint over earlier ones (fills cover
  earlier strokes along shared edges). Put base forms first, `inner`
  shade/highlight shapes after their base form, small details last.
- `inner` shapes must sit fully inside the silhouette: they do not exist as
  far as the halo is concerned (halo derives from final composed alpha, which
  they are part of, but their job is interior detail, not silhouette).

## Halo: Die-Cut via SVG Filter (NOT per-shape strokes)

The halo is generated per icon by a filter on the composed glyph group:

```xml
<filter id="halo-UID" x="-30%" y="-30%" width="160%" height="160%">
  <feMorphology in="SourceAlpha" operator="dilate" radius="4.2" result="d"/>
  <feGaussianBlur in="d" stdDeviation="0.7" result="db"/>
  <feComponentTransfer in="db" result="dt">
    <feFuncA type="linear" slope="14" intercept="-6"/>
  </feComponentTransfer>
  <feFlood flood-color="#fff3da"/>
  <feComposite in2="dt" operator="in" result="h"/>
  <feMerge><feMergeNode in="h"/><feMergeNode in="SourceGraphic"/></feMerge>
</filter>
```

- **Do NOT build the halo by re-drawing every shape with a fat cream
  stroke underneath.** On multi-shape glyphs (crossed tools, folded map, map
  pin) the per-shape stroke union produces lumpy, notched outlines that read
  as broken art in game.
- The blur + componentTransfer threshold rounds the square corners that raw
  box dilation produces.
- Filter/mask/gradient ids must be **unique per icon** (`halo-${uid}`):
  multiple inline SVGs in one HTML document share an id namespace and all
  resolve to the first occurrence.
- The filter is applied OUTSIDE the FIT transform, so halo thickness is
  constant (~4.2 units + ~0.5 rounding) regardless of glyph scale.

## FIT Normalization (size/center consistency)

Per-icon `{ s, dx, dy }` in `final_icons.mjs`, applied as
`translate(48+dx 48+dy) scale(s) translate(-48 -48)`.

- Purpose: equal perceived size and a common center (48,48) across the row.
  Without it, button heights look ragged and the unfold chevron sits
  off-center horizontally.
- The halo adds **~9.4 units to each measured dimension and does not
  scale**. All math must use glyph-only size: `measured = s * glyph + 9.4`.
- Current targets: content (halo included) fills ~82-90 of the 96 box
  (~85-94%). Filling only ~60% makes icons look small inside their buttons
  and visually far from their labels.
- Perceived-size compensation: sparse/narrow glyphs (chevrons, pin, helm)
  get taller targets (82-85); wide glyphs (envelope, house) are capped by
  width (max ~90, i.e. >=3 units edge margin) and end up shorter — width
  compensates perceptually. `port-list` is deliberately one step smaller
  (blocky silhouette reads bigger than it is).
- Centering: `dx = -s * (cx_glyph - 48)`, `dy = -s * (cy_glyph - 48)`.
- **Never eyeball this.** Measure rendered alpha bounding boxes (script
  below), derive s/dx/dy, re-render, re-measure to confirm centers (48,48)
  and the height band.

## Pipeline Commands (PowerShell)

Generate + capture + crop + measure. Run from `design/icon_candidates/`:

```powershell
node final_icons.mjs
& "C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe" --headless --disable-gpu `
  --hide-scrollbars --default-background-color=00000000 `
  --screenshot="...\_raster.png" --window-size=1536,512 "file:///...raster.html"
Start-Sleep -Seconds 4
# crop each 256x256 cell per _raster_manifest.json with System.Drawing Clone
#   (PixelFormat Format32bppArgb to keep alpha), save as icon-<name>.png
# delete _raster.png afterwards
unity-cli editor refresh --ignore-version-mismatch
unity-cli console --type error --ignore-version-mismatch
```

Alpha-bbox measurement (for FIT work): load the capture with
`Bitmap.LockBits` + `Marshal.Copy`, scan alpha>16 per cell, report
w/h/cx/cy multiplied by `96/256`. GetPixel loops are too slow; LockBits is
fine.

### Headless Edge pitfalls

- **`--hide-scrollbars` is mandatory.** Without it scrollbars are baked into
  the capture and end up as gray strips inside the right-column and
  bottom-row cells — they ship inside the PNGs unnoticed.
- `--default-background-color=00000000` gives the transparent background;
  the capture must be loaded/cloned as `Format32bppArgb` or alpha is lost.
- Screenshot height is capped (~5000px device pixels). Asking for a taller
  window silently produces a scaled-down or clipped image. For long preview
  pages use `--force-device-scale-factor=0.55..0.7` so the whole page fits
  under the cap, and verify the output bitmap dimensions.
- Launching two Edge headless captures back-to-back in one command can make
  the first one silently produce no file (singleton handoff). Run captures
  one per command and verify the file exists before using it.
- Always `Start-Sleep -Seconds 4` after launching; the process returns
  before the file is fully written.

### PowerShell 5.1 pitfalls

- `Set-Location` does NOT change `[Environment]::CurrentDirectory`;
  System.Drawing `Save()`/`FromFile()` with relative paths resolve against
  the process CWD and land in the wrong folder. **Always pass absolute
  paths to .NET APIs.**
- A protection hook blocks compound commands that contain `Remove-Item`
  together with a quoted `"C:\Program Files..."` path (misparse). Keep
  `Remove-Item` in its own command.
- Write text files via
  `[System.IO.File]::WriteAllText($p, $c, (New-Object System.Text.UTF8Encoding $false))`
  (UTF-8 no BOM). Avoid non-ASCII characters (em-dashes) inside `.ps1`
  source itself — PS 5.1 may read the script as ANSI and mojibake the
  literals it writes.

## Unity Import Settings (critical)

Each `icon-*.png.meta` must have:

| Field | Value | Why |
|---|---|---|
| `textureType` | 8 (Sprite) | project default |
| `spriteMode` | **1 (Single)** | see below |
| `spriteMeshType` | **0 (FullRect)** | see below |
| `enableMipMap` | 0 | downscale blur |
| `alphaIsTransparency` | 1 | edge fringes |
| `textureCompression` | 0 (uncompressed) | BC adds noise on flat cartoon edges |

- **Sprite (Multiple) + Tight mesh is the #1 trap.** Slice rects and tight
  meshes are generated from the image content at FIRST import and are **not
  regenerated when the PNG file is overwritten**. The stale rect/mesh then
  clips the new art to the old glyph's bounds — symptoms: icon edges cut
  flat, halo cropped into odd shapes, "the PNG looks fine but the game shows
  it clipped". Single + FullRect renders the full texture and survives any
  future PNG replacement.
- Apply settings by editing the `.meta` YAML directly (regex replace) +
  `unity-cli editor refresh`. This is play-mode-safe.
- **Do not run `unity-cli exec` that calls `SaveAndReimport()` while the
  editor is in Play mode** — the call queues until play mode exits and looks
  hung. Check `unity-cli status` first; prefer direct meta edits.
- `unity-cli editor refresh` returning "connection closed before response"
  is benign; verify with a follow-up `status`/`console` call.

## USS / UI Toolkit Pitfalls

- **`border-radius` clips background images.** A circular radius on a button
  cuts the diagonal corners of blocky glyphs (the folded map's top-right /
  bottom-left panels). The medal buttons (`.main-hud__medal-btn--sm/--lg`)
  intentionally have no border-radius for this reason — do not re-add one
  while a square-ish icon is in use.
- `-unity-background-scale-mode: scale-to-fit` letterboxes and never crops;
  if an icon looks cut in game, the cause is import settings or radius
  clipping, never scale-to-fit.
- Buttons: top-right circle buttons 81px (`--md`) / 87px (menu, `--lg`);
  medal buttons 108px (`--sm`) / 135px (`--lg`). Top-right column gap:
  `.main-hud__fbtn-col { margin-left: 20px; }` — full-bleed sticker icons
  need this much air.
- The bottom medal buttons are fully transparent (no brass disc/border);
  the sticker icons carry their own visual weight.
- Later USS rules of equal specificity win — temporary overrides can be
  appended at the end of `main-view.uss` and removed cleanly (useful for
  A/B-ing candidate sets without touching the base rules).
- `unity-cli screenshot` does NOT capture UI Toolkit. Visual in-game
  verification needs a human looking at the Game view (or `exec` +
  `resolvedStyle` queries in play mode).

## Verifying Quality Before Shipping

1. After cropping, `Read` 2-3 PNGs (especially multi-shape glyphs) and check:
   halo smoothness, no scrollbar strips at right/bottom edges, no clipping,
   details legible.
2. Re-run the bbox measurement and confirm: centers (48,48) +-0.5, heights
   inside the intended band, max extents <= ~90 (>=3 units edge margin).
3. `unity-cli editor refresh` + `console --type error` must be clean. The
   pre-existing `gap`/`picking-mode` USS warnings are unrelated noise.
4. Ask the user to check the Game view (UITK invisible to screenshots).

## Design Exploration Workflow (when restyling, not just editing)

- Build self-contained comparison HTML: inline all SVGs (no file refs) and
  base64-embed any screenshot backdrop, so the single file can be sent to
  the user and opened anywhere.
- Overlay candidates on a real gameplay screenshot at the actual button
  positions/sizes — style judgments change dramatically in context. Erase
  the old baked-in icons from the backdrop first (flat fill for sky areas;
  scanline interpolation + downscale-upscale blur over complex art), or
  translucent candidates will show the old art through them.
- Keep glyph GEOMETRY shared across styles and vary only presentation
  (disc, stroke colors, fills, halo) — this lets the user mix-and-match and
  keeps any chosen subset consistent.
- Include a small-size row (36-44px) in every comparison page; details that
  look great at 96px routinely collapse at 40px (thin spokes merge, inner
  emboss vanishes, 3+ parallel gold straps blur together).
- Verify renders by capturing the HTML headlessly and Reading the crop —
  never ship coordinates that were only checked mentally. Glyphs that needed
  iteration here: compass needle (reads as an eye when vertical — tilt 45°),
  fruit basket (reads as cupcake when fruits hug the rim — widen basket),
  solid helm (spokes merge — needs per-shape thinner `monoSw`-style widths).
