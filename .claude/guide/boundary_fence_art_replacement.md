---
name: BoundaryFence Art Replacement
description: How to replace HomesteadScene boundary fence sprites (BoundaryFence_1/3/5) with new AI art while preserving in-game placement — log-bbox-aligned cropping, not naive tight crop
type: reference
---

# BoundaryFence Art Replacement

How to swap the territory boundary fence sprites with new AI-generated art without
breaking in-game placement. Read this instead of re-deriving the crop analysis.

## Asset facts

| Sprite | Canvas | Log bbox (x0,y0)→(x1,y1) exclusive | Role |
|---|---|---|---|
| `BoundaryFence_1` | 64×47 | (19,0)→(48,37) | side + top runs (repeats per cell; top uses flipX) |
| `BoundaryFence_3` | 64×36 | (13,0)→(50,29) | right (NE) corner |
| `BoundaryFence_5` | 64×41 | (27,0)→(48,34) | left (NW) corner |

- Path: `FS1/Assets/Content/Homestead/Art/BoundaryFence/`
- Meta (must stay): `spriteMode: 1`, pivot bottom-center (`alignment: 7`, `spritePivot {0.5, 0}`), PPU 64, `filterMode: 0` (Point)
- Addressables: group `Art_Fences`, auto-registered by folder rule (`AddressablesAutoRegistrar.cs`) — never hand-edit the group YAML
- Consumer: `HomesteadFenceBinder.cs` spawns by sprite name (`sideFenceSpriteName` etc., serialized in `HomesteadScene.unity`); pivot (canvas bottom-center) lands on the cell's south vertex via `grid.CellToWorld`

## Why naive tight-crop fails

The logs are NOT centered on the canvas — each sprite has the logs at a specific
offset (see bbox table) so adjacent fence pieces connect along the iso boundary
line. A tight-cropped new image pasted centered (or bottom-aligned) shifts the
logs off the fence line. The new art must be placed exactly into the original
log bbox on the original canvas size.

## Replacement pipeline

Source drop folder for new AI art: `reference/ai_img/facility/new/{1,3,5}.png`
(high-res, logs only, white background).

Per sprite:
1. **Target rect** = log bbox of the CURRENT sprite: opaque pixels (`alpha > 50`)
   that are not green-dominant (`g > r+10 and g > b+10` = grass). If the current
   sprite has no grass (already replaced), the same mask still works — the bbox is
   simply the opaque content bbox.
2. **Clean the new image**: background = bright (`r,g,b > 215`) AND low channel
   spread (`max-min < 22`) → alpha 0. The spread guard keeps light-orange log
   tops. Also kill `alpha < 20`. Tight-crop with `alpha > 50`.
3. **Resize** the crop to the target rect size (non-uniform LANCZOS; the ~5-9%
   aspect distortion is invisible at 64px), then binarize alpha at 128 for crisp
   pixel-art edges (asset uses Point filtering).
4. **Compose**: transparent canvas of the original size, paste at the bbox
   origin, save over the existing PNG. Never touch the `.meta` — GUID, pivot,
   and PPU must survive so scene references and placement stay intact.

Reference implementation (ephemeral, recreate if gone):
`.omc/state/replace_boundary_fence.py` — also writes a 6x debug strip
(old | old-logs-only | new) to `.omc/state/boundary_fence_preview.png`.

## Verification

1. `unity-cli editor refresh --ignore-version-mismatch`; console must stay clean.
2. In-game (Steam localbackend lane, per `.claude/rules/EDITOR_TESTING.md`): play from Bootstrap,
   fire `SteamContinueForCliTest()` on `LoginView`, wait for `HomesteadScene`,
   then `unity-cli screenshot --params '{"view":"game",...}'` and zoom-check:
   - side runs: posts sit directly on the ground tilemap, even spacing
   - all three corners connect cleanly with the side runs
3. `unity-cli editor stop` when done.

Note: the game-view screenshot captures the world camera only (UI Toolkit login
screen renders black) — a black capture before Homestead loads is normal.
