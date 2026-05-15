---
paths:
  - "FS1/Assets/Scripts/Game/Ocean/**/*.cs"
---

# Ocean System (FS1/Assets/Scripts/Game/Ocean/)

World map naval scene, originally ported from `reference/github_uncharted-waters-2`. Grid-based top-down view with a screen-space per-pixel tile shader, click-to-navigate pathfinding, zoom-scaling port markers, and port-entry arrival events.

## Grid & Byte Semantics

- World grid: `WorldTilemapData.Columns = 2160`, `WorldTilemapData.Rows = 1080`
- Tile pixel size: `OceanCoordConverter.TileSize = 64`
- X axis **wraps around** at the seam (cylinder world); Y is clamped
- Tile bytes: `< WorldTilemapData.LandByteThreshold (50)` = ocean, `>= 50` = land
  - Threshold consumed by `OceanCollision`, `OceanReachability`, `WorldTilemapData.IsLand`, and `ShaderRenderer.BuildBinaryLandMask`

## Data Loading Pipeline (`OceanSceneManager.LoadAndInit`)

1. Async-load raw tilemap bytes + wind/current bytes + tileset + ship sprite
2. `OceanReachability.MarkInlandWaterAsLand(bytes)` — single-tile sea connectivity flood fill (4-direction, X-axis wrap-aware). Water cells outside the single largest connected ocean component become land, removing inland lakes/ponds the ship can never sail to. One-time ~300 ms at scene load.
3. `new WorldTilemapData(cleanedBytes)`
4. `OceanCollision(tilemap)` for ship physics
5. `cmsProvider.GetAllPortRows()` — snapshot the CMS port table into a `List<CmsPortRow>`; empty result logs a warning
6. Ship, camera, renderer, port markers wired; `portMarkerManager.PortClicked` + `shipController.PathCompleted` subscriptions registered; `SeedFleet` then drives the first `ApplyFleetMovement` to position the ship from the FleetStore snapshot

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
- `ZoomScale` range driven by `GameConfig.minZoom` / `maxZoom` (defaults `0.05` / `4`, inspector ranges `[0.05..1]` / `[1..16]`), scroll-wheel controlled
- `panOffset` moves the camera independent of the ship while user drags
- Click (press + release with <5 px displacement, pointer NOT over UI) fires `OnWorldTileClicked`. Pointer-over-UI is respected via `EventSystem.IsPointerOverGameObject()` — port marker clicks fall through to their own handler (see below) instead of world clicks.
- `ScreenToWorld` / `WorldToScreen` are inverses — `CameraWorldPos` already encodes sub-pixel scrolling; do NOT also pass `SubPixelOffset` to `WorldToScreen`.

## Ship (`ShipController` + `ShipRenderer`)

- Movement: 8-direction deltas (`XDeltas`, `YDeltas`); free continuous advance (`position += direction * speed * dt`). The pathfinder is the authority on the traversable corridor between waypoints, so no per-frame coast sliding is performed.
- `VisualHeadingDeg` is derived from the commanded 8-direction delta (`Atan2(xD, -yD)`) so heading updates are independent of per-frame movement size; `ShipRenderer` rotates the top-down sprite to match
- Waypoints reached in the same frame are advanced without a 1-frame stall
- `PathCompleted` event — fires **exactly once** when the final waypoint is consumed. Backed by a private `hadWaypoints` flag. `SetPath(null or empty)` resets the flag without firing (cancellation, not completion).
- `ShipRenderer`: single top-down `worldShips.png` (128×128), rotated by `-VisualHeadingDeg` (Unity Z is CCW), with subtle sine-wave bob

## Pathfinding (`OceanPathfinder`)

- `FindPath(start, goal, tilemap, maxExpansions = 200000, snapRadius = 20)`
- A* with a binary min-heap, Euclidean heuristic, lenient corner-cut for diagonals (reject only when both adjacent cardinal neighbours are land — sea ≥ one side allows the diagonal cleanly for a 1-tile ship)
- `IsNavigable` = single-tile sea check (`!IsLand`). Matches `OceanCollision.IsBlocked` so A*'s graph is physically traversable by the ship's 1-tile logical footprint.
- **Goal snapping**: if the goal tile fails `IsNavigable`, `FindNearestNavigable` snaps to the nearest navigable sea tile. The snap uses a **priority queue ordered by squared Euclidean distance from the seed** — ties at the same Chebyshev BFS distance break by true proximity (a directly-west tile beats a diagonal-SW tile).
- `snapRadius` caps the search budget (`budget = radius² × 4`). Default 20 handles almost every port; larger values exist for ports buried deep inland.
- `TrySnapToNavigable(pos, tilemap, out snapped, snapRadius)` exposes the same snap for callers that want to defensively pull a stale land position onto sea before pathing (used by `OceanSceneManager.HandleWorldClick`/`HandlePortClicked` for ship-position snap and by `FleetMovementCalculator.Calculate` for start/stationary fallback).
- X-axis wrap is handled in both the A* expansion and the Euclidean heuristic
- Returns `List<Vector2>` of raw 1-tile-step waypoints (no line-of-sight smoothing — would diverge from ShipController's 8-direction stair-step traversal) or `null` on failure
- Uses static reusable buffers (`reusableOpen`, `reusableGScore`, etc.) to avoid GC allocations per call. Main thread only.

## Port Markers (`PortMarkerManager` + `PortMarkerClickHandler`)

- Port list source: `ICmsProvider.GetAllPortRows()` — `CmsPortRow` exposes `No` (PortNo primary key), `NameSource` (English), `PosX`, `PosY`, `SnapRadius`, `RegionNo`.
- `PortMarkerManager.Init(OceanCamera, IReadOnlyList<CmsPortRow>)` caches the list and calls `BuildMarkers`.
- `BuildMarkers` instantiates one prefab per row under `markerContainer`, fixes `anchorMin/Max = pivot = (0, 0)`, attaches `PortMarkerClickHandler`, and binds it with the `CmsPortRow` + `p => PortClicked?.Invoke(p)`.
- `PortMarkerClickHandler` implements `IPointerClickHandler`. On left-click it invokes the bound callback with its `CmsPortRow`. The port marker's `m_RaycastTarget = 1` is preserved — the UGUI event system intercepts the click and dispatches it here; `OceanCamera.HandleInput` treats the same pointer press as "over UI" and suppresses its world-click.
- `LateUpdate` repositions active markers via `OceanCoordConverter.WorldToScreen(entry.PosX, entry.PosY, ...)`, hides off-screen ones.
- Marker `sizeDelta` is recomputed each frame as `max(BaseMarkerSizeTiles * TileSize * zoom, MinMarkerSizePx)` so icons scale proportionally with zoom and remain clickable/legible on extreme zoom-out.

## Click-to-Navigate Flow (`OceanSceneManager`)

Production gameplay clicks do not directly mutate the path — the client sends `ReqFleetTarget` to the server with `(cur, goal)`, and the L2C.FleetTarget response drives `FleetStore.FleetTargetUpdated` → `ApplyFleetMovement` → `FleetMovementCalculator.Calculate` → `OceanPathfinder.FindPath` → `ShipController.SetPath`. The two click entry points only build the `(cur, goal)` payload.

### World click — `HandleWorldClick`

1. Gated by `IsManualMoveUnlocked` (the `unlockmove` dev console toggle). In production this returns immediately.
2. If `config.OceanOnlyCanMoveToPort`, snap `goal` to the nearest port via `FindNearestPortPosition`.
3. If `goal` tile is land, snap to nearest navigable via `FindNearestSeaPosition`.
4. Snap `cur = shipController.Position` defensively via `OceanPathfinder.TrySnapToNavigable` so a stale land position never reaches the server.
5. Clear `pendingPort` (world clicks cancel any pending port-entry context).
6. `lobby.ReqFleetTarget(cur, goal)` — server stores the new target and replies with the updated Fleet row.

### Port click — `HandlePortClicked(CmsPortRow)`

1. Gated by `IsManualMoveUnlocked`.
2. `pendingPort = port` so `HandleShipArrived` can fire port-entry logic on arrival.
3. Same `TrySnapToNavigable` defensive snap on the ship's current position.
4. `lobby.ReqFleetTarget(cur, port.PosX, port.PosY)`. Goal-side snapping is handled inside `FindPath` once the FleetTarget response runs through the calculator.

In both flows: the server response drives all subsequent visual state; the click handler itself never calls `FindPath` or `SetPath`.

## Port Data Source (CMS `CmsPortTable`)

Port records live in the CMS pipeline. `CmsPortRow` fields used by Ocean:

| Field | Purpose |
|-------|---------|
| `No` (PortNo) | Primary key |
| `NameSource` | English name (display + logs) |
| `PosX`, `PosY` | World tile coordinates |
| `SnapRadius` | Per-port pathfinder snap budget; `≤ 0` falls back to `DefaultPortSnapRadius = 20` |
| `RegionNo` (FK) | Region affiliation; not consumed by Ocean today |

Default `snapRadius = 20` works for every port in the current table because `OceanReachability` collapses the world into a single navigable component. Per-port `SnapRadius` is reserved for future inland ports that need a larger budget; the current code path does not yet read it.

## Asset Paths

OceanSceneManager loads runtime data via `IAssetLoader` (Addressables group `OceanMap`); short alias = filename without extension.

- `Content/Ocean/Data/worldTilemap.bytes` (addr `worldTilemap`) — raw 2160×1080 tile bytes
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
- `_TodOffset` shader uniform is wired but `ShaderRenderer` currently sets it to 0 (daytime only). See `.claude/memory/TODO.md` for the activation plan.
