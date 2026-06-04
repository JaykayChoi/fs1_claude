# Homestead Ship Pennant Animation

Waving-pennant animation on the mast top of both homestead ships:

- **Docked ship** — `Facility_Ship` (CMS Facility No 20, 6x6, spawned as DefaultFacility No 3 at cell 97,38; GameObject name `Facility_Facility_Ship_cms_3`).
- **Moving ship** — `Facility_Ship_2`, the temporary ship GameObject created by `ShipApproachAnimator` during the dock arrival/departure cinematics (it is NOT a placed facility).

The method is **full-canvas sprite-swap** (Method B): each ship has 4 full 384x384 frames that differ only in the pennant pose. Everything else (hull, sails, rigging) is byte-identical across frames, guaranteed by the generation script. Playback speed is randomized with smooth Perlin "gust" noise so the flap rate wanders like real wind.

## Asset Inventory

All under `FS1/Assets/Content/Homestead/Art/Facility/`:

| Asset | Role |
|-------|------|
| `Facility_Ship.png`, `Facility_Ship_2.png` | Base sprites, UNTOUCHED (static pennant still painted in). Safety fallback: deleting the controllers reverts both ships to these static sprites with zero code change. |
| `Anim_Facility_Ship_1..4.png` | Docked-ship frames (generated) |
| `Anim_Facility_Ship2_1..4.png` | Moving-ship frames (generated). Prefix is `Ship2`, NOT `Ship_2_` — a frame named `Facility_Ship_2.png` would collide with the base sprite address. |
| `Facility_Ship.anim` + `Facility_Ship.controller` | Docked-ship clip/controller. The controller MUST be named exactly `Facility_Ship` (= the CMS `Sprite` key) for FacilitySpawner's controllerCache pickup. |
| `Facility_Ship_2_Pennant.anim` + `Facility_Ship_2_Pennant.controller` | Moving-ship clip/controller. MUST NOT be named `Facility_Ship_2`: `AddressablesAssetLoader`'s cached-handle table is keyed by address alone, so a controller sharing the sprite's address would poison the binder's `TryLoadCachedAsync<Sprite>("Facility_Ship_2")`. |

Frame PNGs and controllers auto-register into the `Art_Facility` Addressables group on import (address = filename without extension). `.anim` files need no address — controllers reference them by GUID.

Clip format (both clips): 4 `m_Sprite` ObjectReferenceKeyframes at t = 0, 1/6, 2/6, 3/6 s; `sampleRate 6` (6 fps); `loopTime = 1`; `stopTime = 4/6` so the 4th frame gets its full 1/6 s before the loop wraps.

## Runtime Architecture

**Docked ship — zero code.** `FacilitySpawner.LoadFacilityArtAsync` tries `TryLoadCachedAsync<RuntimeAnimatorController>(spriteKey)` FIRST and short-circuits (never loads the sprite) on success; `SpawnFacility` then attaches an Animator playing the controller instead of assigning a static sprite. Dropping `Facility_Ship.controller` into the folder is the entire integration. The dual address (`Facility_Ship` = both .png and .controller) is safe because of that controller-first short-circuit and because nothing else loads `<Sprite>("Facility_Ship")`. Dock hide/show (`SetDockVisible` toggling `SpriteRenderer.enabled`) and `flipX` keep working — the Animator drives the same single SpriteRenderer.

**Moving ship — one optional hook.** `ShipApproachAnimator.SetMovingController(RuntimeAnimatorController)` stores the controller; `EnsureMovingShip`/`AttachMovingAnimatorIfReady` adds the Animator to the temp GameObject whenever both exist (robust to either load order). Loaded (address `Facility_Ship_2_Pennant`) and passed in by BOTH callers, each right before `SetMovingSprite`:
- `HomesteadShipArrivalBinder.InitAsync` (live fleet arrival/departure)
- `ShipAnimationFeature.RunAsync` (dev `shipani` console cheat)

A missing/unregistered controller degrades to a static (non-waving) moving ship — never an error. Cloud-occlusion sorting (`CloudOverlay/-10` at sea vs `GameplayYSort/+1` at dock) is untouched: still a single SpriteRenderer.

**Wind gusts.** `FS1/Assets/Scripts/Game/World/Homestead/PennantWindBehaviour.cs` is a `StateMachineBehaviour` attached to the single state of BOTH controllers. Per frame it sets `animator.speed = Lerp(minSpeed, maxSpeed, PerlinNoise(Time.time * gustFrequency, seed))`. Defaults: minSpeed 0.4 (lull ~2.5 fps), maxSpeed 1.8 (gust ~11 fps), gustFrequency 0.3 (gust/lull evolves over ~3 s). `seed` is randomized per Animator instance in `OnStateEnter`, so the two ships never gust in lockstep. Because it lives on the controller assets, any future user of these controllers inherits it with no integration work. Tunables are serialized fields on the state's behaviour (Inspector: select the controller asset > state > behaviour).

## Frame Generation — `tools/python/pennant_frames.py`

Run with plain `python` (needs PIL + numpy). Reads the two base PNGs, writes 8 frames + per-ship preview GIFs to `.omc/state/pennant-work/`.

How it works:
1. The flag-cloth region is a fixed rectangle right of the mast pole. Constants (source-pixel coords, both ships share them): `RX0,RX1 = 206,290`, `RY0,RY1 = 8,60`, `HOIST_X = 206` (amplitude 0 — cloth stays attached to the pole), `FLY_X = 281` (amplitude max — free fly end).
2. Each frame k (k = 0..3, phase = k * 90 deg) vertically displaces every column of the region by a traveling sine: `offset = A_MAX * ramp(d)^1.2 * sin(2*pi*d/WAVELEN - phase)` where `d` = distance from the hoist. `A_MAX = 3.5` px, `WAVELEN = 55` px.
3. Sampling is bilinear on PREMULTIPLIED RGBA (prevents dark edge fringes on transparency), then un-premultiplied.
4. An assert verifies every pixel outside the cloth region is byte-identical to the base — if it fires, the region constants are too small for the chosen amplitude.

Mast/pole/finial (x 199..205) and everything below stay static; only the cloth (x >= 206, y 8..60) animates.

## Rebuild Procedure When Ship Art Changes

### Case A — same canvas, pennant in the same place
1. `python tools/python/pennant_frames.py`
2. Copy ONLY the 8 frame PNGs from `.omc/state/pennant-work/` over the existing files in `FS1/Assets/Content/Homestead/Art/Facility/` (same filenames -> same GUIDs -> the .anim keyframe references stay valid; no Unity asset work needed).
3. `unity-cli editor refresh --ignore-version-mismatch`, then play-mode spot check (below).

### Case B — pennant moved or resized
1. Re-measure the cloth region. Scan alpha bands near the top of the canvas:
   ```python
   import numpy as np; from PIL import Image
   a = np.array(Image.open(PATH).convert("RGBA"))[:, :, 3]
   for y0 in range(0, 120, 10):
       cols = np.where(a[y0:y0+10].max(axis=0) > 10)[0]
       print(y0, cols.min() if len(cols) else "-", cols.max() if len(cols) else "-")
   ```
   The narrow column (~7 px wide) is the mast pole; the wide span to its right is the cloth. Also save a 4x nearest-neighbor crop and look at it to confirm where pole ends and cloth begins.
2. Update `RX0/RX1/RY0/RY1/HOIST_X/FLY_X` in `tools/python/pennant_frames.py` (leave headroom rows above/below the cloth >= A_MAX so the warp never clips; the assert catches mistakes).
3. Continue as Case A.

### Case C — sprite renamed or a new ship added
1. Generate frames (new names following the `Anim_<SpriteKey>_1..4` pattern; never let a frame filename equal another asset's address).
2. Copy into the facility art folder, refresh, then set import settings on each frame via unity-cli exec (must match the base sprite so frames overlay exactly):
   ```csharp
   var imp = UnityEditor.AssetImporter.GetAtPath(path) as UnityEditor.TextureImporter;
   imp.textureType = UnityEditor.TextureImporterType.Sprite;
   imp.spriteImportMode = UnityEditor.SpriteImportMode.Single;
   imp.spritePixelsPerUnit = 64f;
   var ts = new UnityEditor.TextureImporterSettings();
   imp.ReadTextureSettings(ts);
   ts.spriteAlignment = 7;                       // bottom-center
   ts.spritePivot = new UnityEngine.Vector2(0.5f, 0f);
   imp.SetTextureSettings(ts);
   imp.SaveAndReimport();
   ```
3. Create clip + controller via unity-cli exec (NEVER hand-author the YAML):
   ```csharp
   var clip = new UnityEngine.AnimationClip();
   clip.frameRate = 6f;
   var binding = new UnityEditor.EditorCurveBinding();
   binding.type = typeof(UnityEngine.SpriteRenderer);
   binding.path = "";
   binding.propertyName = "m_Sprite";
   var keys = new UnityEditor.ObjectReferenceKeyframe[4];
   for (int k = 0; k < 4; k++)
   {
       keys[k] = new UnityEditor.ObjectReferenceKeyframe();
       keys[k].time = k / 6f;
       keys[k].value = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.Sprite>(framePath(k));
   }
   UnityEditor.AnimationUtility.SetObjectReferenceCurve(clip, binding, keys);
   var st = UnityEditor.AnimationUtility.GetAnimationClipSettings(clip);
   st.loopTime = true;
   st.stopTime = 4f / 6f;                        // last frame gets its full 1/6 s
   UnityEditor.AnimationUtility.SetAnimationClipSettings(clip, st);
   UnityEditor.AssetDatabase.CreateAsset(clip, clipPath);
   UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPathWithClip(ctrlPath, clip);
   UnityEditor.AssetDatabase.SaveAssets();
   ```
   Controller naming rules: a facility played by FacilitySpawner needs the controller named exactly like the CMS `Sprite` key; any controller loaded explicitly by code needs a name that is NOT an existing sprite address (address-only handle cache).
4. Attach the wind behaviour to the new controller's state:
   ```csharp
   var ctrl = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(ctrlPath);
   var state = ctrl.layers[0].stateMachine.states[0].state;
   state.AddStateMachineBehaviour<FS1.Game.World.Homestead.PennantWindBehaviour>();
   UnityEditor.EditorUtility.SetDirty(ctrl);
   UnityEditor.AssetDatabase.SaveAssets();
   ```
5. If a renamed MOVING-ship controller is involved, update `MovingShipControllerAddress` in `HomesteadShipArrivalBinder.cs` and `ShipAnimationFeature.cs`.

## Verification Checklist (play mode)

- Docked ship: `GameObject.Find("Facility_Facility_Ship_cms_3").GetComponent<Animator>()` exists with controller `Facility_Ship`; its SpriteRenderer's sprite name cycles through `Anim_Facility_Ship_1..4`.
- Wind: sample `animator.speed` a few times seconds apart — values must wander inside [minSpeed, maxSpeed], not sit constant.
- Moving ship: start an arrival via the `shipani` console command (or resolve `IShipAnimationFeature` from `ProjectLifetimeScope` and call `PlayAsync(seconds, null)`); mid-slide the GameObject `ShipApproachMovingShip` must have Animator `Facility_Ship_2_Pennant`, sprite `Anim_Facility_Ship2_*`, and sorting layer `CloudOverlay` order -10 while at sea. After completion the docked ship is restored.
- Frame-exact captures (for GIFs): `anim.speed = 0; anim.Play(0, 0, t); anim.Update(0f);` with t = 0 / 0.25 / 0.5 / 0.75, screenshot each, then restore `anim.speed = 1`. Note the wind behaviour overwrites `speed` every frame while the state runs — disable the Animator component instead if a hard freeze is needed.
- `unity-cli console --type error,warning` clean throughout.

## Tunables

| Knob | Where | Effect |
|------|-------|--------|
| `A_MAX`, `WAVELEN` | `tools/python/pennant_frames.py` | Wave amplitude (px at fly end) / wavelength. Regenerate frames (Case A) to apply. |
| `FRAMES` | same | Frames per loop (clip keyframes must match if changed). |
| `clip.frameRate` + key times + `stopTime` | both .anim assets (recreate via the exec recipe) | Base flap rate (6 fps). |
| `minSpeed` / `maxSpeed` / `gustFrequency` | `PennantWindBehaviour` fields on each controller state | Wind lull/gust range and how fast wind strength wanders. |
