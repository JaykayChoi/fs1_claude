# Facility Chimney Smoke Animation

Chimney smoke animation for every facility whose CMS `ConstructCategory` is
`SecondarySite` or `TertiarySite` (18 facilities, all 3×3, sprites 384×384 @
PPU 128). Smoke is the **production-idle marker**: it attaches only to
user-owned spawns, is born INACTIVE, and `FacilityProductionVisual` activates
it while the facility is producing (CMS default scenery never smokes). The
producing/idle state system and per-facility unique production animations are
covered in `.claude/guide/FACILITY_IDLE_ANIMATION.md`; this guide covers the
smoke mechanics themselves (prefab, anchors, builder).

## Architecture

```
FacilityChimneyConfig.asset (18 anchors, world units)   Facility_Smoke.prefab
            │                              (root: Animator + FacilitySmoke, no SR;
            │                               4 child SRs Anim1..4 = steam frames)
            ▼                                                       │
FacilitySpawner.SpawnFacility ── owned+category+config gate ──► instantiate as child "Smoke"
            │                                                       │ (born INACTIVE)
            ├── adds SortingGroup (root, GameplayYSort, order 0)    │
            ├── FacilitySmoke.Initialize(offset, scale, direction)──┤
            └── FacilityProductionVisual ── SetActive while producing ──┘
                                                                    │
FacilityEditController ── SetFacilityAlpha (dim 0.8/1.0) ───────────┤
                       └─ ApplyDirectionFlip (mirror X) ────────────┘
```

- Smoke = a child GameObject (prefab instance, named `"Smoke"`) whose ROOT holds
  an `Animator` + `FacilitySmoke` component and **no SpriteRenderer**; under it
  sit FOUR stacked child `SpriteRenderer`s `Anim1..Anim4` (white, order 1), each
  showing one steam frame (`Anim_Facility_Steam_1..4`) at the same anchor.
- The clip is an **alpha cross-fade** (mirrors nami): it animates `m_Color.a` on
  the four puffs — each fades in, holds one step, then snaps out, staggered — so
  one puff dissolves as the next rises (a soft rising plume, not a hard
  frame-swap). 6 fps, 0.833 s loop, constant tangents.
- Because the clip now drives ALPHA, edit-mode dimming and the Animator would
  collide. `FacilitySmoke.SetAlpha` resolves it by **pausing the Animator**
  (`enabled = false`) while dimmed and writing the dim alpha onto all four puffs;
  on restore it re-enables the Animator and the resumed cross-fade repaints alpha.
- All animation assets are **generated** by an editor menu, never hand-written
  YAML.

## Files

| File | Role |
|------|------|
| `FS1/Assets/Scripts/Game/World/Homestead/FacilityChimneyConfig.cs` | SO: `spriteKey → Vector2 offset` + global `smokeScale`; `TryGetOffset` lookup; editor-only `EditorSetEntries` |
| `FS1/Assets/Scripts/Game/World/Homestead/FacilitySmoke.cs` | Child component on the smoke ROOT: sign-aware `ApplyDirection(direction)` mirror; `SetAlpha` dims by PAUSING the Animator and writing the alpha to all four `Anim1..Anim4` puff renderers (restore re-enables the Animator) |
| `FS1/Assets/Scripts/Game/World/Homestead/FacilitySpawner.cs` | `LoadSmokeAssetsAsync` (inside the pre-spawn `UniTask.WhenAll` window), `AttachSmokeIfNeeded` (owned-only gate, warn-once, SortingGroup, returns the `FacilitySmoke`, child starts inactive) |
| `FS1/Assets/Scripts/Game/World/Homestead/FacilityProductionVisual.cs` | Activates/deactivates the smoke child per the producing state (and switches idle/production_idle animator states) — see `.claude/guide/FACILITY_IDLE_ANIMATION.md` |
| `FS1/Assets/Scripts/Game/World/Homestead/FacilityEditController.cs` | `SetFacilityAlpha` dims the smoke child too (via `GetComponentInChildren<FacilitySmoke>`); `ApplyDirectionFlip` re-anchors it |
| `FS1/Assets/Scripts/Editor/Menus/FacilityChimneySmokeAssetBuilder.cs` | **The generator** — `FS1 > Build Chimney Smoke Assets` menu; holds the authoritative `ChimneyAnchors` table |
| `FS1/Assets/Scripts/Editor/Menus/SmokeQaMenu.cs` | `FS1/Test/Smoke QA *` play-mode QA drivers |
| `FS1/Assets/Scripts/Game/DebugTools/Console/Commands/SmokeQaCommand.cs` | `smokeqa [x] [y]` dev console command (spawn grid + flip variants + occlusion pair); forces every spawn into the producing look via `FacilityProductionVisual` since smoke is production-gated |
| `FS1/Assets/Scripts/Core/Config/HomesteadConfig.cs` | `facilitySmokeFrameRate` (private SerializeField, Inspector-tunable; asset at `Content/Shared/Config/HomesteadConfig.asset`) |

Generated assets (under `FS1/Assets/Content/Homestead/Art/Facility/`):
`Anim_Facility_Steam_1..4.png` (puff frames, Single sprite / pivot bottom-center /
PPU 64), `Facility_SmokeClip.anim` (four `m_Color.a` cross-fade curves on
`Anim1..Anim4`), `Facility_SmokeAnimator.controller`, `Facility_Smoke.prefab`
(5 GameObjects: root with `FacilitySmoke`+`Animator`+no SR, plus four
`Anim1..Anim4` child SRs holding steam frames 1..4, born alpha `{1,0,0,0}`); plus
`FS1/Assets/Content/Shared/Config/FacilityChimneyConfig.asset`.
Steam frame source art:
`reference/nami/art_from_unity/Facility/anim/Facility_Producing/sprite/Anim_Facility_Steam/`.

## The one rebuild command

**`FS1 > Build Chimney Smoke Assets`** (editor menu, also works via
`unity-cli menu "FS1/Build Chimney Smoke Assets" --ignore-version-mismatch`).
Idempotent; regenerates clip + controller + prefab + config asset and runs the
full Addressables resync. Run it after ANY of: frame-rate change, anchor table
edit, steam frame replacement, prefab tweak in the builder.

## Changing animation speed

`HomesteadConfig.asset` Inspector → **Facility Smoke Frame Rate** (frames/sec;
default **6** to match nami). The cross-fade keyframe TIMES are absolute seconds
transcribed from nami and do not scale with this value — the field only sets the
clip's `m_SampleRate` metadata (the editor grid / sampling rate), so changing it
does not actually re-time the plume. Re-run `FS1 > Build Chimney Smoke Assets`
after editing. The builder reads the private field via `SerializedObject`
(config editor-tooling convention); fallback 6 if the asset/field is missing.
To genuinely change the plume speed, edit the `CrossfadeKeys` keyframe times in
`FacilityChimneySmokeAssetBuilder.cs` and rebuild.

## Chimney anchors (offsets)

Authoritative table: `ChimneyAnchors` array in
`FacilityChimneySmokeAssetBuilder.cs`. Units are WORLD units relative to the
facility root pivot (bottom-center / footprint south vertex), measured on the
UN-FLIPPED art. The generated `FacilityChimneyConfig.asset` mirrors this table.

Pixel → offset formula (all 18 sprites are 384×384 @ PPU 128):

```
offsetX = (px - 192) / 128       # px from left edge of the sprite
offsetY = (384 - py) / 128       # py from TOP edge of the sprite
```

Measuring procedure (when art changes or a facility is added):
1. Render the sprite with a coordinate grid, e.g. PIL: composite the PNG onto
   white, draw lines every 32 px with labels, upscale 2× nearest.
2. Visually pick the CENTER of the chimney's dark mouth opening → `(px, py)`.
3. Convert with the formula, add/update the `ChimneyAnchors` entry.
4. Re-run the build menu.
5. Verify without play mode: composite a steam frame (scaled ×2 — steam is
   PPU 64, facility art PPU 128) bottom-anchored at `(px, py)` onto the
   facility sprite and eyeball it.

Sign matters: `Facility_CharcoalKiln` has a negative X (chimney left of
center). `FacilitySmoke.ApplyDirection` negates the stored X for direction 1 —
never pre-mirror values in the table, and never use `Mathf.Abs` in mirror code.

## Adding a facility

When CMS gains a new `SecondarySite`/`TertiarySite` row, the runtime gate
(category enum check in `AttachSmokeIfNeeded`) picks it up automatically, but
without a `ChimneyAnchors` entry it spawns smokeless and logs
`[FacilitySpawner] No FacilityChimneyConfig entry for '<Sprite>'` once per
key. Fix = measure + add the entry + rebuild (procedure above). The anchor
table must cover every Secondary/Tertiary `CmsFacilityRow.Sprite`.

## Rendering / sorting model

- Facility root gets a `SortingGroup` (GameplayYSort, order 0) **only when
  smoke is attached** — other facilities keep the bare-renderer path.
- The group Y-sorts against the world by the root position (identical to the
  previous `SpriteSortPoint.Pivot` behavior); inside the group, smoke
  (order 1) draws above the facility sprite (order 0), while a facility to the
  SOUTH still occludes both — verified: a southern building's roof covers the
  northern building's smoke base and the puff emerges above the roofline.
- The four puff child SRs are white `(1,1,1,a)` on purpose: the facility prefab
  root SR carries a blue-grey tint `(0.85,0.85,0.95)` that must not bleed onto
  smoke, and only the alpha channel is animated (cross-fade) or written (dim).
- `Animator.cullingMode = CullCompletely` (set in the builder): offscreen
  smoke pays zero per-frame Animator cost; a looping puff resuming mid-phase
  is imperceptible.

## Edit-mode behavior

- An ACTIVE (producing) smoke dims with the building during an edit session
  (alpha 0.8 enter / 1.0 exit) through the existing `SetFacilityAlpha` funnel
  call sites in `EnterEditMode`/`ExitEditMode`. Because the cross-fade also drives
  alpha, `FacilitySmoke.SetAlpha` pauses the Animator for the duration of the dim
  (and writes the alpha to all four puffs), then re-enables it on exit — otherwise
  the per-frame cross-fade would clobber the dim. Every exit path (OK-success,
  Back, Keep) flows through `ExitEditMode`, so the Animator is always re-enabled
  (no stuck-paused / restore-leak class). An idle facility's smoke child is
  inactive — `GetComponentInChildren<FacilitySmoke>()` skips it, which is correct
  (invisible needs no dim).
- The rotation button visibly moves the dimmed smoke live
  (`ApplyDirectionFlip` → `FacilitySmoke.ApplyDirection`).

## QA tooling

Play-mode driving uses precompiled `[MenuItem]`s fired with `unity-cli menu`
(**`unity-cli exec` stalls this project's connector — do not use it for
play-mode steps**):

| Menu (`FS1/Test/...`) | Does |
|---|---|
| `Smoke QA Dev Login` | `LoginView.DevLoginForCliTest("testdev","testpw")` — needs lobbyd on :9001 (`cd go/lobbyd && go run .` — no `-config` flag) |
| `Smoke QA Spawn` | Spawns all 18 in a grid at (90,52) via `SpawnInventoryFacility` (no backend/store), every 3rd flipped, + N-S occlusion pair (Weaving north / Mill south); each spawn is forced into the producing look (smoke on) since smoke is production-gated |
| `Smoke QA Spawn Verify Set` | 3 hand-picked singles + occlusion pair on free owned-area cells |
| `Smoke QA Lock Camera *` | Disables CameraFollow, pins camera — makes 1920×1080 screenshots map world→pixel deterministically: `px/unit = 1080 / (2 × orthoSize)`, in-game ortho is 6 |
| `Smoke QA Report` | One console line per smoke: parent, local offset, world pos, SortingGroup presence, alpha, parent flipX |
| `Smoke QA Edit Enter/Rotate/Back/OK` | Drives the real edit flow (service Enter + reflection on the controller's private handlers) for dim/mirror/restore assertions |

Console command equivalent: `smokeqa [x] [y]` (backtick console, dev builds).
Spawned QA objects are visual-only fakes (ids 990000+); scene reload clears
them. Edit-mode QA needs a store-backed facility (the `testdev` dev account
has placed ones).

## Gotchas

- **Never `refresh --compile` while the editor is in play mode** — check
  `unity-cli status` says `ready` first. Compiling mid-play wedges the session
  (frozen frame + per-frame NRE storm).
- Addressables addresses are filename stems and the
  `AddressablesAssetLoader` cache is keyed by ADDRESS ONLY — assets of
  different types must never share a stem (hence `Facility_SmokeAnimator`
  controller vs `Facility_Smoke` prefab).
- Clouded (unowned) cells hide GameplayYSort facilities completely — QA spawns
  must land on unclouded (owned-area) cells.
- Steam PNGs imported as Single / bottom-center pivot / PPU 64; if Unity
  re-imports them as Multiple (its auto-detect), patch the `.meta`
  (`spriteMode: 1`, `alignment: 7`, `spritePivot: {x: 0.5, y: 0}`,
  `spritePixelsToUnits: 64`) and refresh — `unity-cli exec` TextureImporter
  scripting is unreliable here.
- `SetDefaultFacilityInitiallyHidden` applies only to CMS default facilities,
  which never get smoke (owned-only gate) — the defensive smoke-deactivation
  block in `SpawnAllOnce`'s initially-hidden path is a harmless leftover guard.

## Decoration chimney smoke — ALWAYS-ON, a SEPARATE path (read before adding deco smoke)

The system above is **production-gated**: the smoke child is born inactive and
`FacilityProductionVisual` only activates it while the facility is *producing*. A
**Decoration never produces**, so this system will NEVER show smoke on a deco. Do
NOT try to give a deco smoke by adding a `FacilityChimneyConfig`/`ChimneyAnchors`
entry — it cannot fire.

Decorations that should always steam (snack houses, snowy cabins, etc.) instead bake
the smoke into a self-contained always-looping **`{Sprite}_Anim` prefab** —
the same prefab path `FacilitySpawner` probes richest-art-first for SheepFence (see
its `animPrefabCache` / `{address}_Anim` probe). The prefab = a static body root
(`SpriteRenderer` + `Animator`) + four stacked child `SpriteRenderer`s `Anim1..Anim4`
running the SAME nami alpha cross-fade clip (4 `m_Color.a` curves, 6 fps, 0.833 s).
No CMS change; the static `{Sprite}.png` stays the placement image.

Builders (each holds its own puff-anchor table — that is the source of truth for the
positions, do not duplicate values here):

| Facility | CMS | Builder / menu |
|---|---|---|
| FreshCreamSnackHouse | 595 | `FacilityFreshCreamSnackHouseAssetBuilder` · `FS1/Build Facility FreshCreamSnackHouse Assets` |
| ChocolateSnackHouse | 605 | `FacilityDecoSteamAssetBuilder` · `FS1/Build Facility Deco Steam Assets` |
| SnowyMountainCabin | 609 | `FacilityDecoSteamAssetBuilder` (same menu) |
| ChristmasMountainCabin | 606 | `FacilityDecoSteamAssetBuilder` (same menu) — **two Animator layers**: layer 0 = body twinkle (root `m_Sprite` swap), layer 1 = steam (`m_Color.a`); disjoint properties so they compose |

Shared-sprite rule: the four `Anim_Facility_Steam_1..4` puffs are bottom-pivot
(0.5, 0) PPU 64 and are referenced by GUID from BOTH the production smoke prefab and
these deco prefabs. **Never re-import / re-pivot them in a deco builder** — it shifts
the puffs in the production prefab too. Compensate the bottom pivot in the position
math (`localPosition.y -= sprite.rect.height / 64 * 0.5`) so the puff CENTER lands on
the anchor, exactly like the existing builders.

### Positioning the puffs over the chimney — the tuning gotchas (this is where time is lost)

Each deco's chimney is at a different height/offset, so the four puff anchors are
hand-tuned per facility (in the builder's table). Pitfalls, and the method that
actually works:

- The anchor you set is the puff **CENTER** (the builder subtracts half the puff
  height for the bottom pivot). 
- The steam puff sprite's visible cloud sits in its **UPPER** portion, so "center on
  the chimney mouth" reads as the smoke floating slightly ABOVE the chimney. Tune by
  EYE against the art, not by a formula.
- Body sprites are imported Multiple with one sub-sprite `_0`, `alignment: 7`
  (BottomCenter). For a TRIMMED sub-rect (e.g. SnowyMountainCabin rect `(0,6,158,179)`)
  the pivot is the SUB-RECT's bottom-center, NOT the full-image bottom-center — so
  measuring chimney pixels against the full image gives a wrong offset. Don't.
- **The reliable verification (no play mode, no live game needed):** instantiate the
  `{Sprite}_Anim` prefab in the editor via `PrefabUtility.InstantiatePrefab`, disable
  its `Animator`, tint the LOWEST puff `Anim1` solid RED and the rest white α=1, render
  with an orthographic camera framed on the body bounds, and check the red blob sits on
  the chimney mouth. Overlay a world-y grid (`worldY = camTopWorld − py·worldPerPx`,
  from the camera's `orthographicSize`/center) to read exact world heights. This beats
  every shortcut that was tried and abandoned:
  - PIL-compositing puffs on the flat PNG — the pivot assumption diverges from Unity's
    actual sub-sprite rendering, so it disagrees with the game.
  - `Camera.WorldToScreenPoint` markers on a live screenshot — the marker lands on the
    puff TRANSFORM (its bottom), but the visible cloud is half a puff higher, so it
    reads as "on the chimney" while the smoke looks above it.
  - Eyeballing the full faded smoke column — the upper puffs mask where the bottom puff
    actually starts.
- Iterate by overriding the live instance's `Anim1.localPosition` and re-rendering
  (no rebuild) until the red puff sits right, THEN bake the value into the builder table
  and rebuild once.

### Seeing a changed anchor in-game

`FacilitySpawner` caches the loaded `{Sprite}_Anim` prefab (the address-keyed
`AddressablesAssetLoader` cache) for the play session, so re-entering the same scene can
keep the OLD prefab after a rebuild. To see a new anchor: **remove + re-place the deco**,
or fully **Stop → Play**. (A live instance already in the scene also won't move — its
children were positioned at spawn.) When verifying a fix, read the LIVE spawned
instance's `AnimN.localPosition` to confirm the running game actually has the new values
before concluding it is or isn't fixed.
