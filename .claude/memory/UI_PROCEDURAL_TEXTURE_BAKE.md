---
name: UI Procedural Texture Bake Guide
description: How to bake gradient / radial / ray-burst PNGs procedurally via unity-cli exec for UI Toolkit backgrounds (which lack radial/conic gradients)
type: reference
---

# UI Procedural Texture Bake Guide

> **Scope:** Generating background/decoration textures *procedurally in-engine* (per-pixel
> C# → PNG), for effects UI Toolkit cannot draw natively. This is NOT about AI-generated
> raster art — for cropping/background-removal of AI images see [ai_image_processing.md](ai_image_processing.md).

## When to bake

UI Toolkit USS has **no radial gradient, no conic gradient, no ray-burst** (CLIENT_RULE §12 /
UI_TOOLKIT.md). When a design calls for one (e.g. a reward-popup glow stage), bake the effect
once into a PNG and apply it with `background-image: url("...")`. `UssGradient` only covers
linear gradients; anything radial/angular is a baked PNG.

The PNG lives under `Resources/Art/UI/` — the one sanctioned `Resources/` use case, because USS
`url(...)` resolves against `Resources/` (CLIENT_RULE §2 asset policy). Path form in USS is
relative to the `.uss` file, e.g. `url("../../../Resources/Art/UI/reward-popup-bg.png")`.

## The method — unity-cli exec, per-pixel, EncodeToPNG

Claude bakes these directly (no AI image-gen, no user round-trip): the texture is math, not art.
Run a per-pixel C# loop through `unity-cli exec`, write the PNG to the `Resources/Art/UI/` path,
and force-import it. The editor must be in **edit mode** (not Play), and exec snippets must
**fully-qualify every type** (no `using` directives) — see UNITY_CLI.md.

Reusable template (adjust the knobs in the marked block):

```csharp
var w = 960; var h = 540;                 // 16:9 — matches PanelSettings ref, no crop under scale-and-crop
var tex = new UnityEngine.Texture2D(w, h, UnityEngine.TextureFormat.RGBA32, false);
var px = new UnityEngine.Color32[w * h];
float cx = (w - 1) * 0.5f, cy = (h - 1) * 0.5f;
float maxR = UnityEngine.Mathf.Sqrt(cx * cx + cy * cy);   // centre→corner, so nd hits 1.0 at corners

// ---- knobs ----
float inR = 30, inG = 58, inB = 82;       // radial stop: centre
float midR = 20, midG = 40, midB = 56;    // radial stop: mid
float outR = 10, outG = 22, outB = 32;    // radial stop: edge
float kR = 120, kG = 212, kB = 255;       // cyan core glow colour
int wedges = 40;                          // ray-burst: 40 = 9 degrees each
float PI = 3.14159265f;
// ----------------

for (int y = 0; y < h; y++) {
  for (int x = 0; x < w; x++) {
    float dx = x - cx, dy = y - cy;
    float d = UnityEngine.Mathf.Sqrt(dx * dx + dy * dy);
    float nd = UnityEngine.Mathf.Clamp01(d / maxR);       // 0 centre → 1 corner

    // 1) Radial base: two-segment lerp through the three stops.
    float rr, gg, bb;
    if (nd < 0.5f) { float t = nd / 0.5f;
      rr = UnityEngine.Mathf.Lerp(inR, midR, t); gg = UnityEngine.Mathf.Lerp(inG, midG, t); bb = UnityEngine.Mathf.Lerp(inB, midB, t); }
    else { float t = (nd - 0.5f) / 0.5f;
      rr = UnityEngine.Mathf.Lerp(midR, outR, t); gg = UnityEngine.Mathf.Lerp(midG, outG, t); bb = UnityEngine.Mathf.Lerp(midB, outB, t); }

    // 2) Ray-burst: alternate wedges by angle; fade in from centre, out toward edge.
    float ang = UnityEngine.Mathf.Atan2(dy, dx);
    float a01 = (ang + PI) / (2f * PI);                   // 0..1 around the circle
    int wi = (int)(a01 * wedges) % wedges;
    if ((wi & 1) == 0) {
      float rf = UnityEngine.Mathf.Clamp01(d / (maxR * 0.18f));         // no rays at the very centre
      float rf2 = UnityEngine.Mathf.Clamp01((maxR - d) / (maxR * 0.55f)); // fade rays before the edge
      float ray = 0.075f * rf * rf2;                                     // 0.075 = subtle
      rr = UnityEngine.Mathf.Lerp(rr, 255f, ray); gg = UnityEngine.Mathf.Lerp(gg, 255f, ray); bb = UnityEngine.Mathf.Lerp(bb, 255f, ray);
    }

    // 3) Core glow: cyan bloom near the centre.
    float ct = UnityEngine.Mathf.Clamp01((maxR * 0.42f - d) / (maxR * 0.42f));
    float core = UnityEngine.Mathf.Pow(ct, 1.4f) * 0.36f;
    rr = UnityEngine.Mathf.Lerp(rr, kR, core); gg = UnityEngine.Mathf.Lerp(gg, kG, core); bb = UnityEngine.Mathf.Lerp(bb, kB, core);

    // 4) Alpha — see "Alpha shaping" below. Here: mostly opaque, slight see-through to edge.
    float alpha = UnityEngine.Mathf.Lerp(245f, 185f, nd);

    px[y * w + x] = new UnityEngine.Color32(
      (byte)UnityEngine.Mathf.Clamp(rr, 0, 255),
      (byte)UnityEngine.Mathf.Clamp(gg, 0, 255),
      (byte)UnityEngine.Mathf.Clamp(bb, 0, 255),
      (byte)UnityEngine.Mathf.Clamp(alpha, 0, 255));
  }
}
tex.SetPixels32(px);
tex.Apply();
var bytes = UnityEngine.ImageConversion.EncodeToPNG(tex);
System.IO.File.WriteAllBytes(@"C:\work\fs1_claude\FS1\Assets\Resources\Art\UI\reward-popup-bg.png", bytes);
UnityEngine.Object.DestroyImmediate(tex);
UnityEditor.AssetDatabase.ImportAsset("Assets/Resources/Art/UI/reward-popup-bg.png", UnityEditor.ImportAssetOptions.ForceUpdate);
return "baked bytes=" + bytes.Length;
```

Pipe it via stdin to avoid quoting hell (the `@"C:\..."` verbatim path keeps backslashes literal
under a quoted heredoc):

```bash
cat <<'EOF' | unity-cli exec --ignore-version-mismatch
...snippet...
EOF
```

`exec sent (connection closed before response)` is **benign** — the snippet still runs (the
connector drops the reply, not the work). Confirm by re-sampling the PNG, never by trusting the
return string.

## Alpha shaping — how the texture composites

The element's `background-color` shows through wherever the image alpha is `< 255`. So the alpha
channel is the compositing control, paired with the backdrop colour in USS:

| Goal | Image alpha | Backdrop `background-color` | Result |
|---|---|---|---|
| Solid full-screen stage | 255 everywhere | any (hidden) | Opaque rectangle, no see-through |
| Glow ellipse on flat dark | 255 inside ellipse → 0 outside | opaque dark (e.g. `rgb(11,21,30)`) | Radial floats on a flat dark field |
| Glow over live game | 255 inside ellipse → 0 outside | `rgba(0,0,0,0)` transparent | Game fully visible outside the radial |
| Radial over *dimmed* game, faint peek | ~245 centre → ~185 edge (never 0) | semi dim (e.g. `rgba(8,14,20,0.5)`) | Full-screen radial; dimmed game peeks through faintly |

Alpha shapes:
- **Radial vignette:** `alpha = Lerp(centreA, edgeA, nd)` — circular falloff (pixel-distance, so it
  reads as a circle on a 1:1 mapped screen).
- **Elliptical mask:** `e = sqrt((dx/a)^2 + (dy/b)^2)`; `alpha = 255` for `e <= inner`, lerp `255→0`
  across `[inner, 1.0]`, `0` beyond. `a`/`b` are the semi-axes in px (e.g. `a=410, b=226` on
  960×540 ≈ 85%×84% of frame). Soft-fade the boundary so the edge feathers.

`-unity-background-scale-mode: scale-and-crop` fills the screen without distorting the radial.
Authoring at the panel reference 960×540 (16:9) means no crop on a 16:9 device, so the shape maps
1:1; on other ratios the edges crop but the centre stays put.

## Verify by sampling pixels (PowerShell System.Drawing)

`unity-cli screenshot` cannot capture UI Toolkit, so verify the *texture* directly — sample
corners (mask/edge) and centre (core). Use `'single-quoted'` PowerShell to avoid bash `$` escaping,
and split coordinate strings rather than doing `$w-1` math inside array literals (that misparses):

```bash
powershell.exe -NoProfile -Command '
Add-Type -AssemblyName System.Drawing
$img = [System.Drawing.Bitmap]::FromFile("C:\work\fs1_claude\FS1\Assets\Resources\Art\UI\reward-popup-bg.png")
foreach ($s in "0,0","959,539","480,270","480,40") {
  $xy = $s.Split(",")
  $px = $img.GetPixel([int]$xy[0], [int]$xy[1])
  Write-Output ("{0} -> A={1} R={2} G={3} B={4}" -f $s,$px.A,$px.R,$px.G,$px.B)
}
$img.Dispose()
'
```

Confirm the alpha pattern (e.g. corners `A=0` for a mask, `A=255` centre) and that the core RGB is
the expected bloom colour. Then `unity-cli editor refresh` and check `console --type error` is clean.
Final visual sign-off is the user's (UI Toolkit is not CLI-screenshot-able).

## Gotchas

- **Edit mode only.** Exit Play before exec (recompile-in-Play can wedge the editor — UNITY_CLI.md).
- **No `using` in exec** — fully-qualify `UnityEngine.*`, `UnityEditor.*`, `System.IO.*`.
- **PNG import for USS backgrounds:** the default texture importer honours straight alpha; no
  special settings needed for a `Resources/Art/UI/` background image.
- **Re-bake, don't hand-edit.** The PNG is generated output — to change the look, adjust the knobs
  and re-run, the same way generated code is regenerated from its source.
