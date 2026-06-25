# Facility Idle / Production-Idle Animation System

How facility visuals switch between **idle** (not producing) and **production
idle** (producing), and the full recipe for adding a per-facility unique
production animation (sprite editing → animator assets → wiring → QA). A fresh
session given "add a production animation to facility X" should be able to
deliver the CharcoalKiln-quality result in one pass from this file alone.

Companion doc: `.claude/guide/facility_smoke_animation.md` — chimney smoke
mechanics (anchors, prefab, smoke asset builder). Smoke is the COMMON
production-idle marker for every chimney facility; this doc covers the state
system and per-facility unique animations on top of it.

---

## 1. Locked requirements (the owner's spec — do not re-ask)

- A facility is **producing** when ALL of:
  1. `State >= EFacilityState.Placed`
  2. `AssignedCrewNo != 0` AND `ProductionNo != 0` (0 = protocol "unset")
  3. The producing clock is set (`ProducingStartUnixSec != 0`) — a cycle is live.
  - This mirrors the server's own producing state (`production_no` set + clock
    running) and the crop-grow overlay's gate. Materials are deliberately NOT
    checked: the server keeps a facility producing as long as each ELAPSED cycle
    was affordable and only stops it (`production_no` → 0) when a cycle cannot be
    paid — it never requires the inventory to afford the NEXT cycle. A
    material-inclusive predicate therefore turned the visual OFF for the entire
    final cycle of a low-stock facility while the server still considered it
    producing (the chimney-smoke "producing but no smoke" divergence).
- Otherwise (but still Placed) the facility is **not producing** → idle.
- Re-check on: `facility/status`, `facility/assignCrew`, `changeProduction`, and
  `addProducedCount` responses — all carried by `FacilityStore.Loaded` /
  `FacilityUpdated` (see §2). No `ItemDiffEvent` re-check: producing is clock-keyed,
  so an inventory delta alone never flips it.
- **Chimney smoke = production-idle marker, common to all chimney facilities**
  (CMS `ConstructCategory` SecondarySite/TertiarySite). No smoke while idle.
- CMS default-placed scenery (non-owned) has no production state → always
  idle, never smokes.
- Each facility will additionally get a **unique** production-idle animation,
  requested case by case by the owner (e.g. Cropland: plants growing;
  CharcoalKiln: fire glow breathing — see §5). The idle look is the "off"
  state of that unique element.
- Pulse/flicker amplitude must be GENTLE — "breathing", not "turning off and
  on". The owner rejected a stronger first pass (see exact numbers in §5).
- Must work identically in Steam (localbackend) mode — free, because the system is
  driven by the same L2C events `LocalFacilityBackend` publishes.
- Client-side only; never write Store/server state from visuals.

## 2. Runtime architecture

```
Facility DTO: AssignedCrewNo + ProductionNo + ProducingStartUnixSec (the producing clock)
            ▲
FacilityStore.IsProducing(Facility)              ← THE predicate (IFacilityStore), clock-keyed
            ▲
FacilitySpawner ── attaches to owned spawns ──► FacilityProductionVisual
   │                                                │ SetProducing(bool)
   │ subscribes (after initial spawn):              ├─ smoke child SetActive
   │   facilityStore.Loaded          (facility/status batch settle re-arrival)
   │   facilityStore.FacilityUpdated (assignCrew/changeProduction/addProducedCount/buy/move/keep/storage)
   │      → RefreshProductionVisuals()              └─ Animator.Play("idle" /
   └─ SpawnOwnedFacility applies the initial state        "production_idle")
```

| File | Role |
|------|------|
| `Models/FacilityStore.cs` | `IsProducing(Facility)` — clock-keyed (crew + recipe + `ProducingStartUnixSec != 0`), no item dependency |
| `Game/World/Homestead/FacilityProductionVisual.cs` | The visual sink. Holds smoke child + root Animator; state-name constants `IdleStateName`/`ProductionIdleStateName`; dev-only static `DevSetForceProducingAll` override (the `producingani` hook) |
| `Game/World/Homestead/FacilitySpawner.cs` | Smoke attach (owned only, born INACTIVE), visual attach, initial apply in `SpawnOwnedFacility`, `RefreshProductionVisuals` + subscriptions in `SpawnAllOnce`, unsubscribe in `OnDestroy` |
| `Editor/Menus/FacilityProductionIdleAssetBuilder.cs` | **Generator** — `FS1 > Build Facility Production Idle Assets`; per-facility `Targets` table; builds clips + 2-state controller + Addressables resync |
| `tools/python/charcoalkiln_fire_frames.py` | Frame-generation template (sprite editing knowhow lives in its comments + §4) |
| `Game/DebugTools/Console/Commands/ProducingAniCommand.cs` + `Features/ProducingAniFeature.cs` | `producingani` console toggle: force ALL visuals to production idle / restore (client-side only, resets on scene change) |
| `Game/DebugTools/Console/Commands/SmokeQaCommand.cs` | `smokeqa` grid spawns call `ForceProducingLook` (fake-id spawns have no store state, so the harness forces the producing look through the real component) |

Key behavioral details:

- `FacilityProductionVisual` separates the pushed DATA state (`lastProducing`)
  from the APPLIED state (`appliedProducing`, folds in the dev override). The
  applied-state early-out prevents `Animator.Play` restarts on every
  `RefreshProductionVisuals` pass. The dev override is a static flag so spawns that
  happen while it is on come up forced too.
- Animator participation requires BOTH convention states on layer 0
  (`HasState` checks) — legacy single-state controllers (deco trees) keep
  playing untouched.
- The animator switch is a hard `Play(hash, 0, 0f)` — no transitions, no
  parameters in the controller.
- Smoke gating lives at spawn: `AttachSmokeIfNeeded` only runs for owned
  spawns (`facilityId.IsValid`) and the child starts `SetActive(false)`.
  Storage level respawns re-apply state via `SpawnOwnedFacility`.
- `FacilityEditController`'s smoke dim uses `GetComponentInChildren
  <FacilitySmoke>()` (active-only) — an inactive (idle) smoke is simply
  skipped, which is correct.

## 3. Asset naming / Addressables rules (the #1 trap)

Addresses are filename stems and the `AddressablesAssetLoader` cache is keyed
by ADDRESS ONLY — **one stem = one asset**, across types.

For an animated facility whose CMS `Facility.Sprite` = `{Stem}`:

| Asset | Name | Why |
|---|---|---|
| Controller | `{Stem}.controller` | Takes over the `{Stem}` address — `FacilitySpawner.LoadFacilityArtAsync` probes controller FIRST, then Sprite. CMS needs no change. |
| Frames | `{Stem}_1.png` … `{Stem}_N.png` | `_1` = the IDLE/default look; it is also the BottomTray icon fallback (the tray probes `{address}_1` for animator-driven facilities). |
| Clips | `{Stem}_IdleClip.anim`, `{Stem}_ProductionIdleClip.anim` | Distinct stems; clips are referenced by GUID inside the controller (not addressable — `.anim` isn't in the Art_Facility rule, and doesn't need to be). |
| Base PNG | **MUST BE DELETED** | A `{Stem}.png` would collide with the controller's address. Check GUID refs before deleting (`grep <guid>` over `FS1/Assets`) — normally only the Addressables group references it, and the resync cleans that. |

Reference precedent: `Facility_Deco_AdvancedChristmasTree` (controller + `_1`,
`_2` frames, no base PNG).

Frame `.meta` import settings (FACILITY_ANCHOR convention, 2x art):
`spriteMode: 1`, `alignment: 7`, `spritePivot: {x: 0.5, y: 0}`,
`spritePixelsToUnits: 128` (384×384 canvas / 3-tile footprint). The python
template writes these metas itself, minting a GUID only when the meta does not
already exist — **GUID stability on re-run** is what makes frame regeneration
a plain texture reimport (no clip/controller rebuild, no Addressables churn).

## 4. Recipe: add a unique production animation to facility {Stem}

1. **Clarify the request** — which visual element animates while producing,
   and what the idle ("off") look is. Ask only if genuinely ambiguous; the
   producing/idle semantics in §1 are locked.
2. **Inspect the art** — `Read` the PNG, then generate zoomed crops of the
   target region with PIL (`crop(...).resize(... , Image.NEAREST)`) and `Read`
   them. Measure the element's pixel region precisely before writing any
   transform.
3. **Write a frame-generation script** under `tools/python/` (copy
   `charcoalkiln_fire_frames.py`). Output `{Stem}_1..N.png` + metas straight
   into `FS1/Assets/Content/Homestead/Art/Facility/`. Hard-won mask lessons:
   - Pure hue/saturation masks catch look-alike materials (wood, beige
     bricks); tighten with channel ratios (e.g. `r > g*1.35`) and a window box.
   - The art paints light SPILL beyond the emitting element — classify
     spill separately and give it its own "off" treatment (neutral stone, not
     coal-black), or the off frame looks like missing geometry.
   - Flood fills leak through the art's dark stone-outline crevices; per-row
     min/max spans swallow boundary features. **Hand-measured piecewise
     geometry wins** — classify pixel rows/columns (fire/bright/mid/dark) to
     measure, encode as interpolated edge keys, verify with a green/magenta
     overlay (`Read` it) before generating.
   - "Off" remap that keeps texture readable: luminance-keyed dark remap
     (`lum*0.18+14, lum*0.13+10, lum*0.11+9`); spill → neutral stone
     (`lum*0.98+8, lum*0.94+6, lum*0.86+5`).
   - Sweep the boundary band after the main pass for sub-threshold warm
     leftovers (they read as noise dots on the off frame).
   - **Verify every iteration visually**: build an N-frame zoomed comparison
     strip and `Read` it. Expect 2–4 iterations on the mask; budget for it.
4. **Pulse amplitude** (owner-approved feel — start here, don't go stronger):
   small frame `f = 0.95 * (1 - 0.11*d)` radial from the glow centroid with
   `g*0.97` red-shift; large frame `r*1.06+4, g*1.04+3, b*1.01` plus a
   gaussian-blurred warm spill composited at `k = alpha * 0.16`. Frame order
   `2-3-4-3` (small-mid-large-mid) at 4 fps so the loop breathes.
5. **Register in the builder** — add a `Targets` entry in
   `FacilityProductionIdleAssetBuilder.cs`:
   `("{Stem}", offFrame, new[] { pulse order... })`, then
   `unity-cli editor refresh --compile` (editor must NOT be in play mode) and
   `unity-cli menu "FS1/Build Facility Production Idle Assets"`. The builder
   creates both clips + the 2-state controller (state names come from
   `FacilityProductionVisual` constants — never hand-type them) and runs the
   full Addressables resync. Confirm in
   `AddressableAssetsData/AssetGroups/Art_Facility.asset` that the `{Stem}`
   address maps to the **controller's** GUID.
6. **Runtime wiring: nothing to do.** `FacilityProductionVisual` detects the
   two states via `HasState` and switches automatically. Smoke (if the
   facility is a chimney category) is also automatic — but a NEW facility
   needs a chimney anchor entry (`ChimneyAnchors` in
   `FacilityChimneySmokeAssetBuilder.cs` + rebuild; see the smoke guide).
7. **Re-tuning later**: edit the python numbers → run script (GUIDs stable) →
   `unity-cli editor stop` → `unity-cli editor refresh` (plain, no compile
   needed). Done.

## 5. Worked example — CharcoalKiln (the reference implementation)

Request: *"The default look must be fire-OFF. For production idle, make the
central fire glow shrink and grow slightly — a flickering fire — and add it to
production idle. Smoke also moves to production idle."* Follow-up: *"The
flicker is too strong — the fire turns off and on too much; soften it."*

Delivered:
- `Facility_CharcoalKiln_1.png` fire off (dark chamber, ring preserved, spill
  neutralized) — the new default look and tray icon.
- `_2/_3/_4` = dim/original/bright; `_3` is the byte-identical original and is
  the script's regeneration SOURCE (the base PNG is gone).
- Fire mask: sat ≥ 0.45 ∧ r > g·1.35 ∧ r ≥ 100 inside window (128,195)-(178,280).
  Chamber = hand-measured slanted arch (`ARCH_EDGE_KEYS`, the iso-perspective
  arch slants right going down — no centered ellipse fits). Chamber minus
  fire-mask bright pixels (lum ≥ 175) protects grazed ring bricks. Sill sweep
  y 258-276 catches sub-threshold warm floor pixels.
- Controller `Facility_CharcoalKiln.controller`: `idle` (default, 1-frame) +
  `production_idle` (2-3-4-3 loop, 4 fps).

## 6. Verification workflow (proven one-shot path)

1. `unity-cli status` → must be `ready` (never compile during play).
2. `unity-cli editor refresh --compile` → `unity-cli console --type error`.
3. Affected edit-mode diagnostics (`unity-cli menu "FS1/Test/..."`): `Run
   Store Lifecycle Tests`, `Run ShipCrewStore Tests`, `Run ItemStore Business
   Tests`, `Run LocalStorage Tests`, `Run LocalFacility Tests`. **Run the
   heavy `Run Local* Tests` ONE AT A TIME** — firing two concurrently crashes
   the editor in native SQLite (rule recorded in `.claude/rules/UNITY_CLI.md`).
   Poll the console for the `=== ... N passed, M failed ===` line between runs.
4. Play-mode visual QA (lobbyd must be running on :9001):
   - `unity-cli editor play --wait` → poll `status` for `playing`.
   - `unity-cli menu "FS1/Test/Smoke QA Dev Login"` → poll active scene for
     `Homestead` via exec (or watch console logs).
   - Fresh dev accounts run the prologue + MQ1 arrival cinematic on first
     login. **Do not hijack the camera mid-cinematic** — the reveal never
     completes and the screen stays covered; if that happens, stop play and
     re-login (quest state is server-persisted, second login skips both).
   - `unity-cli menu "FS1/Test/Smoke QA Spawn"` (QA grid spawns force the
     producing look), `"FS1/Test/Smoke QA Lock Camera Grid"`, then
     **`unity-cli screenshot --view game`** — the DEFAULT is the SCENE view,
     which yields a useless flat-navy image.
   - Toggle check: backtick console `producingani` (or resolve
     `IProducingAniFeature` from `ProjectLifetimeScope.Container` via exec and
     `Toggle`) — ON forces every visual, OFF restores store-driven state.
   - Close-ups: disable `CameraFollow`, move `Camera.main`, drop
     `orthographicSize` to ~2.2, screenshot, `Read` the PNG.
5. `unity-cli exec` caveats: fully-qualify type names, no top-level await, and
   it occasionally stalls for minutes — run it with a timeout, retry once;
   prefer precompiled `[MenuItem]`s for anything repeated.

## 7. Trouble ledger (what actually bit, so it never bites again)

- **Editor crash**: two `Run Local*` diagnostics fired back-to-back →
  native crash in `gilzoide-sqlite-net!sqlite3_prepare` (concurrent DB access
  from thread-pool migrations). Sequential-only.
- **Flat navy screenshots**: forgot `--view game`.
- **Blue-covered screen after login**: camera lock during the MQ1 cinematic
  broke the reveal; re-login fixed it.
- **Address collision**: would occur if the base `{Stem}.png` survives next to
  `{Stem}.controller` — delete the PNG, run the Addressables resync.
- **Mask iteration count**: 4 visual iterations were needed for the kiln off
  frame (hue-only → spill coal-black; row spans → ring swallowed; flood →
  leaked through outlines; hand-measured arch → correct). Start at
  hand-measured geometry for anything non-trivial.
- `IItemStore`/`IFacilityStore` interface changes ripple into test stubs
  (`RunLocalStorageTests`, `RunMq1GuidedBuildDiagnostics`) and every
  `new FacilityStore(...)` in `Editor/Diagnostics` — update them in the same
  pass or the compile breaks.
