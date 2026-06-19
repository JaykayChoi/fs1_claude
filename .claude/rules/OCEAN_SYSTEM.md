---
paths:
  - "FS1/Assets/Scripts/Game/Ocean/**/*.cs"
  - "FS1/Assets/Scripts/Core/Ocean/**/*.cs"
---

# Ocean System

World map naval scene, originally ported from `reference/github_uncharted-waters-2`. Grid-based top-down view with a screen-space per-pixel tile shader, click-to-navigate pathfinding, zoom-scaling port markers, and port-entry arrival events.

The system spans two folders:
- **`Core/Ocean/` (`FS1.Core.Ocean`)** — the pure deterministic ocean math: `OceanPathfinder`, `FleetMovementCalculator`, `WorldTilemapData`, `OceanReachability`, `OceanCoordConverter`, `OceanConstants`, plus the shared `IWorldTilemapProvider` / `WorldTilemapProvider`. No scene or render dependency — this subset is reused by the offline Fleet backend (`LocalFleetBackend`, `LOCALBACKEND.md`) for server-free pathfinding.
- **`Game/Ocean/` (`FS1.Game.Ocean`)** — the scene/render layer: `OceanSceneManager`, `ShipController`, `ShipRenderer`, the renderers, `OceanCamera`, `OceanCollision`, `PortMarker*`, `WindCurrent*`, etc.

## Grid & Byte Semantics

- World grid: `WorldTilemapData.Columns = 2160`, `WorldTilemapData.Rows = 1080`
- Tile pixel size: `OceanCoordConverter.TileSize = 64`
- X axis **wraps around** at the seam (cylinder world); Y is clamped
- Tile bytes: `< WorldTilemapData.LandByteThreshold (50)` = ocean, `>= 50` = land
  - Threshold consumed by `OceanCollision`, `OceanReachability`, `WorldTilemapData.IsLand`, and `ShaderRenderer.BuildBinaryLandMask`

## Data Loading Pipeline (`OceanSceneManager.LoadAndInit`)

The tilemap load + cleaning is owned by `IWorldTilemapProvider` (`FS1.Core.Ocean`, an un-gated DI singleton), so the same cleaned `WorldTilemapData` is shared by the Ocean scene and the offline Fleet backend. `OceanSceneManager` injects the provider and `await GetAsync()` rather than loading or cleaning the tilemap itself.

1. Async-load wind/current bytes + tileset + ship sprite (scene-only assets)
2. `await worldTilemapProvider.GetAsync()` — the provider lazily loads the raw `worldTilemap` bytes via `IAssetLoader`, runs `OceanReachability.MarkInlandWaterAsLand` (single-tile sea connectivity flood fill, 4-direction, X-axis wrap-aware — water cells outside the single largest connected ocean component become land, removing inland lakes/ponds the ship can never sail to; one-time ~300 ms), builds the cleaned `WorldTilemapData`, and caches it. Subsequent callers (including `LocalFleetBackend`) get the cached instance.
3. `new OceanCollision(tilemapData)` for ship physics (still built by `OceanSceneManager`)
4. `cmsProvider.GetAllPortRows()` — snapshot the CMS port table into a `List<CmsPortRow>`; empty result logs a warning
5. Ship, camera, renderer, port markers wired; `portMarkerManager.PortClicked` + `shipController.PathCompleted` subscriptions registered; `SeedFleet` then drives the first `ApplyFleetMovement` to position the ship from the FleetStore snapshot

## Rendering (`ShaderRenderer` + `Shaders/OceanTilemap.shader`)

**Screen-space per-pixel shader, no RenderTexture.**

- `landMaskTex`: a single `2160×1080 R8` texture built once at `Init` — `255` for land, `0` for ocean, Y-flipped on upload so Frame Debugger reads right-side-up. `wrapModeU = Repeat` (longitude wrap), `wrapModeV = Clamp` (poles), `Bilinear` filter.
- `display.material = tilemapMaterial`, `display.texture = tileset` (placeholder; UGUI auto-binds texture to the shader's dummy `_MainTex`, which the fragment program ignores). RawImage stretches to fill its canvas parent (anchors `(0,0)-(1,1)`, `sizeDelta = Vector2.zero`).
- Each frame `Render` updates just two uniforms: `_CameraWorldPos` (fractional top-left world tile) and `_ViewTilesSize = (Screen.width/(TileSize*zoom), Screen.height/(TileSize*zoom))`. `_LandMaskTex`, `_TilesetTex`, `_WorldSize`, `_TilesetSizeInTiles`, `_TodOffset` are set once at `Init`.
- Fragment shader: reverses each output pixel's UV back to a world-tile coordinate, samples `_LandMaskTex` bilinearly → `smoothstep(0.48, 0.52, landness)` anti-aliased marching-squares coastline → `lerp(ocean, land, landAmount)` using the 2-column tileset. Final color multiplied by vertex color to honor `RawImage.color` tint/alpha.
- Sub-pixel scrolling is inherent in the fractional camera position (no RawImage translation needed).
- Draw-call impact: zero CPU per-frame work, zero RT allocation, single UGUI draw call.

`CopyTextureRenderer` (legacy fallback under `Rendering/`) still implements `IWorldRenderer` but is **not wired by the current scene** — only `ShaderRenderer` is initialized by `OceanSceneManager`.

`WorldTilemapRendererDriver.LateUpdate` calls `worldRenderer.Render(camPos, subPixelOffset, viewW, viewH, zoom)` every frame. `subPixelOffset` / `viewW` / `viewH` remain on `IWorldRenderer.Render` for backward compatibility but are ignored by `ShaderRenderer`.

## Camera (`OceanCamera`)

- `CameraWorldPos` = fractional top-left tile of the viewport (consumed by the shader and by `OceanCoordConverter.WorldToScreen`)
- `SubPixelOffset` = legacy; the screen-space shader ignores it. Still populated for `ShipRenderer` backward compat.
- `ZoomScale` range driven by `GameConfig.minZoom` / `maxZoom` (defaults `0.05` / `4`, inspector ranges `[0.05..1]` / `[1..16]`). Zoom input comes from the shared `FS1.Game.Camera.CameraZoomInput` helper (also used by `CameraFollow`): mouse scroll wheel (sign-based discrete step) plus two-finger pinch (continuous step `zoomScale *= 1 + delta * OceanPinchFactor`). The pinch path reads `Touchscreen.current`, so it works on a real phone where `Mouse.current` is null.
- Drag/pan + world-click run off a UNIFIED primary pointer (`HandlePointerDrag`): a single-finger touch on device, or the mouse in the editor (a real phone has no `Mouse.current`, so the camera must read `Touchscreen.current` directly). Two or more active fingers are pinch-only and suppress drag. Press edges are tracked manually (`pointerWasDown`) so the release/world-click fires reliably even on the frame a finger lifts.
- `panOffset` moves the camera independent of the ship while user drags
- Click (press + release with <5 px displacement, NOT over a port marker) fires `OnWorldTileClicked`. World-drag and world-click are suppressed only when the press is over an actual `PortMarker` — `OceanCamera.IsPointerOverPortMarker` does an `EventSystem.RaycastAll` filtered to `PortMarkerClickHandler` (a pooled `PointerEventData` + results list, no per-press GC). It does NOT use the blanket `EventSystem.IsPointerOverGameObject()`, which returns true across the whole Canvas (the OceanScene Canvas has a `GraphicRaycaster` for markers) and would block all camera input.
- `ScreenToWorld` / `WorldToScreen` are inverses — `CameraWorldPos` already encodes sub-pixel scrolling; do NOT also pass `SubPixelOffset` to `WorldToScreen`.

## Ship (`ShipController` + `ShipRenderer`)

- Movement: 8-direction deltas (`XDeltas`, `YDeltas`); free continuous advance (`position += direction * speed * dt`). The pathfinder is the authority on the traversable corridor between waypoints, so no per-frame coast sliding is performed.
- `VisualHeadingDeg` is derived from the commanded 8-direction delta (`Atan2(xD, -yD)`) so heading updates are independent of per-frame movement size; `ShipRenderer` rotates the top-down sprite to match
- Waypoints reached in the same frame are advanced without a 1-frame stall
- `PathCompleted` event — fires **exactly once** when the final waypoint is consumed. Backed by a private `hadWaypoints` flag. `SetPath(null or empty)` resets the flag without firing (cancellation, not completion).
- `ShipRenderer`: single top-down `worldShips.png` (128×128), rotated by `-VisualHeadingDeg` (Unity Z is CCW), with subtle sine-wave bob

## Pathfinding (`OceanPathfinder`, `FS1.Core.Ocean`)

- `FindPath(startPos, goalPos, tilemap, snapRadius = 20)` — no caller-supplied expansion cap; the A* expansion budget is an internal progressive cascade (`ExpansionBudgets = { 2M, 4M, 8M }`). See the class-header + `ExpansionBudgets` comments in `Core/Ocean/OceanPathfinder.cs`.
- A* with a binary min-heap, Euclidean heuristic, lenient corner-cut for diagonals (reject only when both adjacent cardinal neighbours are land — sea ≥ one side allows the diagonal cleanly for a 1-tile ship)
- `IsNavigable` = single-tile sea check (`!IsLand`). Matches `OceanCollision.IsBlocked` so A*'s graph is physically traversable by the ship's 1-tile logical footprint.
- **Goal snapping**: if the goal tile fails `IsNavigable`, `FindNearestNavigable` snaps to the nearest navigable sea tile. The snap uses a **priority queue ordered by squared Euclidean distance from the seed** — ties at the same Chebyshev BFS distance break by true proximity (a directly-west tile beats a diagonal-SW tile).
- `snapRadius` caps the search budget (`budget = radius² × 4`). Default 20 handles almost every port; larger values exist for ports buried deep inland.
- `TrySnapToNavigable(pos, tilemap, out snapped, snapRadius)` exposes the same snap for callers that want to defensively pull a stale land position onto sea before pathing (used by `OceanSceneManager.HandleWorldClick`/`HandlePortClicked` for ship-position snap and by `FleetMovementCalculator.Calculate` for start/stationary fallback).
- X-axis wrap is handled in both the A* expansion and the Euclidean heuristic
- Returns `List<Vector2>` of raw 1-tile-step waypoints (no line-of-sight smoothing — would diverge from ShipController's 8-direction stair-step traversal) or `null` on failure
- Uses static reusable buffers (`reusableOpen`, `reusableGScore`, etc.) to avoid GC allocations per call. Main thread only.

## Port Markers (`PortMarkerManager` + `PortMarkerClickHandler`)

- Port list source: `ICmsProvider.GetAllPortRows()` — `CmsPortRow` exposes `No` (PortNo primary key), `NameSource` (English), `PosX`, `PosY`, `RegionNo`.
- `PortMarkerManager.Init(OceanCamera, IReadOnlyList<CmsPortRow>)` caches the list and calls `BuildMarkers`.
- `BuildMarkers` instantiates one prefab per row under `markerContainer`, fixes `anchorMin/Max = pivot = (0, 0)`, attaches `PortMarkerClickHandler`, and binds it with the `CmsPortRow` + `p => PortClicked?.Invoke(p)`.
- `PortMarkerClickHandler` implements `IPointerClickHandler`. On left-click it invokes the bound callback with its `CmsPortRow`. The port marker's `m_RaycastTarget = 1` is preserved — the UGUI event system intercepts the click and dispatches it here; `OceanCamera.IsPointerOverPortMarker` independently `RaycastAll`s for a `PortMarkerClickHandler` under the press (walking up parents, since the raycast graphic may be a child label/icon) and suppresses its own world-drag/click for that press only.
- `LateUpdate` repositions active markers via `OceanCoordConverter.WorldToScreen(entry.PosX, entry.PosY, ...)`, hides off-screen ones.
- Marker `sizeDelta` is recomputed each frame as `max(BaseMarkerSizeTiles * TileSize * zoom, MinMarkerSizePx)` so icons scale proportionally with zoom and remain clickable/legible on extreme zoom-out.

## Click-to-Navigate Flow (`OceanSceneManager`)

Server is authoritative for both the leg's start (derived from the previous leg's `expected_pos`) and goal. The client sends `ReqFleetTarget(goalX, goalY)` only — no `cur` payload. The L2C.FleetTarget response drives `FleetStore.FleetTargetUpdated` → `ApplyFleetMovement` → `FleetMovementCalculator.Calculate` → `OceanPathfinder.FindPath` → `ShipController.SetPosition(r.CurrentPos)` + `SetPath(r.RemainingWaypoints)`.

### World click — `HandleWorldClick`

1. Gated by `IsManualMoveUnlocked` (the `unlockmove` dev console toggle). In production this returns immediately.
2. If `config.OceanOnlyCanMoveToPort`, snap `goal` to the nearest port via `FindNearestPortPosition`.
3. If `goal` tile is land or out of range, snap to nearest navigable via `FindNearestSeaPosition`.
4. Clear `pendingPort` (world clicks cancel any pending port-entry context).
5. `lobby.ReqFleetTarget(goalX, goalY)`. Server-side reachability/land validation closes the gap.

### Port click — `HandlePortClicked(CmsPortRow, bool fromTray)`

1. Gated by `IsManualMoveUnlocked`.
2. Resolve the dock tile via `FindPortDockTile(port, shipController.Position)`. Port markers can sit on a tile the server would treat as the marker itself (Santiago's `port.PosX/Y` is sea by byte threshold but is the port tile — sending it leaves `TargetPos == PosX/Y` and the server creates no waypoints; Seville sits on land outright). The helper does a lexicographic search: minimize squared distance from the **port** (so straight-2 beats diagonal-2 at the same Chebyshev ring), break ties by squared distance from the **fleet** (so the picked tile is on the ship's side). Port tile itself is excluded. Wrap-aware on X.
3. The Enter/Move decision compares `shipController.Position` against the resolved dock tile (not `port.PosX/Y`), so a fleet parked at the dock always shows `입장`. Threshold is 2.0 tiles wrap-aware Euclidean.
4. `pendingPort = port` so `HandleShipArrived` can fire port-entry logic on arrival.
5. Open `PortPopupView` via `PortPopupFactory.Open(port, eta, mode, navX, navY)`. The popup chain (`PortPopupFactory` → `PortPopupView.OpenPopup` → `PortPopupViewModelFactory.Create` → `PortPopupViewModel.Initialize`) threads `navX/navY` through and stores them on the ViewModel as `NavigableTargetX/Y`.
6. On the user's Move button press, `PortPopupViewModel.MoveCommand` sends `lobby.ReqFleetTarget(NavigableTargetX, NavigableTargetY)` — never `Port.PosX/Y`.

In both flows: the server response drives all subsequent visual state; the click handler itself never calls `FindPath` or `SetPath`.

## Server-Authoritative Position Sync (`ApplyFleetMovement`)

`fleet.PosX/Y` on the wire is the **leg-start** — the fixed origin of the current movement leg — paired with `MoveStartUs` (the leg's start time). The server emits the stored leg-start, **not** an interpolated "current" position (see `go/lobbyd/route/fleet/fleet.go` `toProtoFleet`), so the snapshot is self-consistent and stays valid no matter how late it is consumed: the live position is always recoverable as leg-start advanced by the elapsed time since `MoveStartUs`. The offline `LocalFleetBackend` emits the same leg-start — and the rest of the wire snapshot is `toProtoFleet`-identical too (`LocalFleetModel.ToWireDto`): a moving fleet carries `EtaArrivalUs = move_start + ceil(pathLen/speed)` and `WaypointCount = len(path)` from a per-leg cached A* (the `genv.FFleetItem.GetOrComputePath` mirror), a stationary fleet the all-zero short-circuit (`MoveStartUs`/`EtaArrivalUs`/`WaypointCount` all 0, no A*), and an unreachable leg `eta=0/wc=0`. `EtaArrivalUs == 0` therefore means "no eta to report" in BOTH modes — never "offline". (Sending the interpolated current position while still pairing it with the leg-start `MoveStartUs` would make the client apply the elapsed offset twice and double-count the distance on any snapshot consumed after a relogin / scene re-entry — the bug this contract avoids.)

`ApplyFleetMovement` drives both `SetPosition` and `SetPath` from the same `FleetMovementResult`, whose `CurrentPos` is `leg-start advanced by (gameClock.now − MoveStartUs) × speed` along the A* path (`gameClock` is server-aligned). That mirrors the server-side `ExpectedPosition` math exactly, so a fresh `/fleet/target` sync produces sub-pixel corrections while resume / cold-boot / mid-voyage scene re-entry no longer rubber-band or double-count. Calling `SetPosition(fleet.PosX/Y)` directly would instead pin the ship at the leg origin (behind its true position).

## Divergence Fallback (`/fleet/path` Overlay)

`CheckEtaDiffAndMaybeFallback` runs after every `ApplyFleetMovement`. The check compares the predicted absolute arrival time using the **same formula and inputs as the server**: client computes `localEta = MoveStartUs + ceil(PathLength/speed)`, server reports `EtaArrivalUs = MoveStart + ceil(fullLeg/speed)`. `r.PathLength` is the FULL leg length (leg-origin → goal — see `FleetMovementResult.PathLength`), and both sides anchor to the same server-issued `MoveStartUs`, so `etaDiff = localEta − serverEta` is a **pure comparison of the two A* full-path lengths** — it is 0 whenever client and server agree on the corridor, independent of how long the leg has been in flight or whether the client clock is aligned with the server. Do NOT anchor `localEta` to a `now` timestamp: `now + PathLength/speed` only equals the server eta if `PathLength` were the *remaining* distance, but the calculator produces the *full* leg, so a `now`-based formula yields `etaDiff = now − MoveStart = elapsed-since-leg-start` and false-fires `/fleet/path` on every mid-voyage Ocean re-entry. If `|etaDiff| > 5s`, the client logs at **`Debug.LogError`** severity (`[Ocean] /fleet/path fallback triggered (server↔client A* diverged): …`) and calls `lobby.ReqFleetPath(fleet.No)` to request the server's canonical waypoint list. `Debug.LogError` (not Warning) because deterministic A* should never diverge in steady state — the log is a regression signal for QA / operational dashboards.

Waypoint-count is **not** compared in the decision. The server's `Fleet.WaypointCount` is frozen at `len(path)` for `leg-origin → goal`, while the client's `FullPathWaypointCount` is computed from `current expected_pos → goal`. Those quantities are inherently asymmetric mid-leg, so a comparison would systematically false-fire proportional to elapsed leg time. The count values are still emitted in the divergence log for diagnostic context.

`HandleFleetPathReceived` receives the server's full leg path (from the leg's original start to its goal) and overlays it on the ShipController. Because the ship is mid-leg at `r.CurrentPos` and the wire path's first waypoint is the leg-start tile, the handler **trims** the path to the segment ahead of the ship: it finds the path index closest to `shipController.Position` and submits waypoints from `(nearest + 1) .. end` via `SetPath`. Without this trim, the ship would teleport-walk back to the leg-start waypoint and re-walk the entire leg — visible as "ship spawns at leg-end and walks back toward leg-start" on cold-boot / focus-resume.

`ShouldFallback` is a pure static helper (Editor tests call it directly with hand-built fleet snapshots). Stationary fleets (`PosXY == TargetXY` or `EtaArrivalUs == 0`) and zero-PathLength locals short-circuit to false to avoid useless round-trips.

## Port Data Source (CMS `CmsPortTable`)

Port records live in the CMS pipeline. `CmsPortRow` fields used by Ocean:

| Field | Purpose |
|-------|---------|
| `No` (PortNo) | Primary key |
| `NameSource` | English name (display + logs) |
| `PosX`, `PosY` | World tile coordinates |
| `RegionNo` (FK) | Region affiliation; not consumed by Ocean today |

The A* goal-snap radius (`OceanPathfinder.FindPath`'s `snapRadius = 20`) handles every port in the current table because `OceanReachability` collapses the world into a single navigable component.

## "Docked at homestead" judgment (3 shared helpers — cross-surface)

The 정박(docking)-at-homestead-port-No.1 gate decides whether a facility material consume may
draw its shortfall from the FirstFleet's 선창 (cargo). It lives in THREE per-surface helpers, each
documented in its own header comment — read the header before editing one, and keep the other two
in sync:

- **Server (authority, ROUGH):** `wfleet.IsFirstFleetDockedAtHomestead` — `go/lobbyd/world/wfleet/first_fleet.go`.
  `RoughPortDistance` over the fleet's leg-start `PosX/PosY` (`FLEET_PORT_ENTER_MAX_TILES = 4.0`) + a stationary check.
- **Client (display, PRECISE):** `FleetDockStatus.IsDockedAtPort` — `FS1/Assets/Scripts/Models/FleetDockStatus.cs`
  (stationary + `OceanPortProximity.IsWithinDockRadius`, dock radius `Cms.DockRadius`). Combined-availability
  wrapper for the red-coloring + storage popup: `HomesteadCargoAvailability` (`FS1/Assets/Scripts/Models/`).
- **Steam offline (PRECISE, mirrors client):** `LocalFacilityBackend.IsFirstFleetDockedAtHomestead` —
  `FS1/Assets/Scripts/Backend/Local/LocalFacilityBackend.cs`, against the `Secure*` `FleetModelEntry` TargetPos.

Server uses TargetPos's frozen leg-start `PosX/PosY` and is intentionally LOOSER than the client/offline
TargetPos formula — just after a fleet arrives home the client may show 선창 while the server briefly
rejects the consume. That divergence is by design (the server is the looser authority).

## Asset Paths

Ocean runtime data loads via `IAssetLoader` (Addressables group `OceanMap`); short alias = filename without extension. The `worldTilemap` bytes are loaded by `WorldTilemapProvider` (`FS1.Core.Ocean`); the rest are loaded by `OceanSceneManager`.

- `Content/Ocean/Data/worldTilemap.bytes` (addr `worldTilemap`) — raw 2160×1080 tile bytes (loaded + cleaned by `WorldTilemapProvider`)
- `Content/Ocean/Data/windsCurrent.bytes` (addr `windsCurrent`) — wind/current field (consumed by `WindCurrentSystem` when `config.OceanSpeedMode == WindCurrent`)
- `Content/Ocean/Art/worldTileset.png` (addr `worldTileset`) — 2-column tileset (ocean + land); supports optional TOD rows
- `Content/Ocean/Art/worldShips.png` (addr `worldShips`) — 128×128 single top-down ship sprite, bow up
- `Content/Shared/Config/GameConfig.asset` (addr `GameConfig`, group `Config`) — implements `IOceanConfig`
- `Content/Ocean/Art/OceanTilemap.mat` — material using `Shaders/OceanTilemap.shader`, Inspector-wired into `ShaderRenderer`
- `Assets/Shaders/OceanTilemap.shader` — screen-space per-pixel tile shader
- `Assets/Prefabs/Ocean/PortMarker.prefab` — port marker UGUI prefab

## Known Design Notes

- Ship logical footprint is 1 tile. The sprite (128×128 px ≈ 2 tile) is visual only — `OceanCollision.IsBlocked` and `OceanPathfinder.IsNavigable` both check a single tile (`!IsLand`). Sprite-on-coast 1-tile overlap reads as a normal top-down convention; gameplay only cares about the 1-tile authoritative position.
- ShipController advances `position += direction * speed * dt` along the active waypoint without coast sliding or per-frame collision rejection. Pathfinder is the authority on the corridor; movement follows it directly.
- `_TodOffset` shader uniform is wired but `ShaderRenderer` currently sets it to 0 (daytime only).
