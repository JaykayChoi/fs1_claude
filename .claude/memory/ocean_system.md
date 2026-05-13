---
name: Ocean System
description: Ocean scene architecture — screen-space tilemap rendering, ship movement, reachable-aware pathfinding, clickable port markers, and port-entry arrival logging
type: project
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
2. `OceanReachability.MarkInlandWaterAsLand(bytes)` — flood fill, water components disconnected from the largest ocean become land. One-time ~300 ms.
3. `new WorldTilemapData(cleanedBytes)`
4. `OceanCollision(tilemap)` for ship physics
5. Resolve ship spawn point via `FindNearestSeaPosition`
6. `OceanPathfinder.ComputeReachableNavigableMask(startPos, tilemap)` — flood-fill the ship's 2x2 connectivity component **once**. Reused by every per-port snap to reject unreachable river pockets.
7. `LoadPortOverrides()` — parse `OceanMap/Ports.csv` (Addressables address `Ports`) into `name → snapRadius` dictionary
8. Ship, camera, renderer, port markers wired; `portMarkerManager.PortClicked` + `shipController.PathCompleted` subscriptions registered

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

- Movement: 8-direction deltas (`XDeltas`, `YDeltas`); `CalculateDestination` does reference-parity collision sliding
- `VisualHeadingDeg` is a continuous heading derived from each frame's actual move delta via `Atan2`; `ShipRenderer` rotates the top-down sprite smoothly (no 8-way sprite pop)
- Waypoints reached in the same frame are advanced without a 1-frame stall
- `PathCompleted` event — fires **exactly once** when the final waypoint is consumed. Backed by a private `hadWaypoints` flag. `SetPath(null or empty)` resets the flag without firing (cancellation, not completion).
- `ShipRenderer`: single top-down `worldShips.png` (128×128), rotated by `-VisualHeadingDeg` (Unity Z is CCW), with subtle sine-wave bob

## Pathfinding (`OceanPathfinder`)

- `FindPath(start, goal, tilemap, maxExpansions = 200000, snapRadius = 20, reachableMask = null)`
- A* with a binary min-heap, Euclidean heuristic, no diagonal corner-cutting
- `IsNavigable` = 4-corner clearance check (2x2 footprint). Stricter than the ship's `Width=2, Height=1`; matches `OceanCollision.IsBlocked` so A*'s graph is physically traversable.
- **Goal snapping**: if the goal is on land, fails `IsNavigable`, or isn't in `reachableMask`, `FindNearestNavigable` snaps to the nearest candidate. The snap uses a **priority queue ordered by squared Euclidean distance from the seed** — ties at the same Chebyshev BFS distance break by true proximity (a directly-west tile beats a diagonal-SW tile).
- `snapRadius` caps the search budget (`budget = radius² × 4`). Default 20 handles almost every port; larger values exist for ports buried deep inland.
- `reachableMask` (non-null) restricts snap targets to the ship's 2x2 connectivity component. Populated once at scene init via `ComputeReachableNavigableMask(seedPos, tilemap)`. Prevents snapping into unreachable pockets (e.g. Seville inside the Guadalquivir where some 2x2 tiles exist but A* cannot reach them).
- X-axis wrap is handled in both the A* expansion and the Euclidean heuristic
- Returns `List<Vector2>` of tile-center waypoints, smoothed via string-pulling, or `null` on failure

## Port Markers (`PortMarkerManager` + `PortMarkerClickHandler` + `PortDatabase`)

- `PortDatabase` is a `ScriptableObject` at `OceanMap/PortDatabase.asset` (Addressables address `PortDatabase`); each `PortEntry` has `name`, `worldX`, `worldY`
- `BuildMarkers` instantiates one prefab per port under `markerContainer`, fixes `anchorMin/Max = pivot = (0, 0)`, attaches `PortMarkerClickHandler`, and binds it with the `PortEntry` + `p => PortClicked?.Invoke(p)`
- `PortMarkerClickHandler` implements `IPointerClickHandler`. On left-click it invokes the bound callback with its `PortEntry`. The port marker's `m_RaycastTarget = 1` is preserved — the UGUI event system intercepts the click and dispatches it here; `OceanCamera.HandleInput` treats the same pointer press as "over UI" and suppresses its world-click.
- `LateUpdate` repositions active markers via `OceanCoordConverter.WorldToScreen`, hides off-screen ones
- Marker `sizeDelta` is recomputed each frame as `max(BaseMarkerSizeTiles * TileSize * zoom, MinMarkerSizePx)` so icons scale proportionally with zoom and remain clickable/legible on extreme zoom-out

## Click-to-Navigate Flow (`OceanSceneManager`)

Two entry points, both converging on `OceanPathfinder.FindPath` with the shared `reachableMask`:

### World click — `HandleWorldClick` (general sea/coast click)

1. If `config.OceanOnlyCanMoveToPort`, snap target to the nearest port via `FindNearestPortPosition`
2. If target tile is on land, snap to nearest non-land via `FindNearestSeaPosition`
3. `OceanPathfinder.FindPath(ship.Position, goal, tilemap, reachableMask: ...)` — default `snapRadius = 20`
4. On success: `pendingPort = null` (world clicks cancel any pending port-entry context), `shipController.SetPath(path)`, `oceanCamera.ResetPan()`
5. No arrival log

### Port click — `HandlePortClicked(PortEntry)` (from `PortMarkerManager.PortClicked`)

1. Look up `portSnapRadiusByName[port.name]` (falls back to `DefaultPortSnapRadius = 20` when absent or blank in the CSV)
2. Pass the port's raw tile straight to `FindPath(..., snapRadius, reachableMask)`; the pathfinder snaps to the nearest reachable 2x2-navigable tile, guaranteed A*-reachable thanks to the mask
3. On success: `pendingPort = port`, `shipController.SetPath(path)`, `oceanCamera.ResetPan()`, log `Heading to port '...' snapRadius=N`
4. On path completion (`ShipController.PathCompleted`) → `HandleShipArrived()` sees `pendingPort != null`, logs `Attempting port entry: '...'`, clears `pendingPort`
5. If no path exists (truly landlocked port after all snap attempts), warning log only; no movement

## Port Metadata (`OceanMap/Ports.csv`, Addressables address `Ports`)

Flat CSV parsed once at scene init by `LoadPortOverrides`:

```
name,worldX,worldY,snapRadius
Lisbon,840,358,
Seville,862,372,
Istanbul,1072,344,
...
```

- Only `name` and `snapRadius` are consumed. `worldX/worldY` columns are **reference only** — actual port positions still come from `PortDatabase.asset`.
- Empty `snapRadius` → default 20
- After `reachableMask` was introduced, default 20 works for every port in the current list (Seville included). `snapRadius` overrides remain as a safety margin for future inland ports and a placeholder for additional per-port metadata (approach direction, cargo, etc.)
- Temporary location; long-term direction is to merge into the CMS pipeline

## Asset Paths

OceanSceneManager loads runtime data via `IAssetLoader` (Addressables group `OceanMap`); short alias = filename without extension.

- `Content/Ocean/Data/worldTilemap.bytes` (addr `worldTilemap`) — raw 2160×1080 tile bytes
- `Content/Ocean/Data/windsCurrent.bytes` (addr `windsCurrent`) — wind/current field (consumed by `WindCurrentSystem` when `config.OceanSpeedMode == WindCurrent`)
- `Content/Ocean/Art/worldTileset.png` (addr `worldTileset`) — 2-column tileset (ocean + land); supports optional TOD rows
- `Content/Ocean/Art/worldShips.png` (addr `worldShips`) — 128×128 single top-down ship sprite, bow up
- `Content/Ocean/Data/PortDatabase.asset` (addr `PortDatabase`) — port list ScriptableObject
- `Content/Ocean/Data/Ports.csv` (addr `Ports`) — per-port `snapRadius` overrides (+ reference `name/worldX/worldY` columns)
- `Content/Shared/Config/GameConfig.asset` (addr `GameConfig`, group `Config`) — implements `IOceanConfig`
- `Resources/OceanMap/OceanTilemap.mat` — material using `Shaders/OceanTilemap.shader`; stays under `Resources/` because it is Inspector-wired into the renderer (not code-loaded)
- `Assets/Shaders/OceanTilemap.shader` — screen-space per-pixel tile shader
- `Assets/Prefabs/Ocean/PortMarker.prefab` — port marker UGUI prefab

## Known Design Notes

- `ShipController.Width = 2`, `Height = 1`, but `OceanPathfinder.IsNavigable` checks a 2x2 (4-corner) clearance to match `OceanCollision.IsBlocked`. The consequence: a ship can't snap right up against a port whose immediate neighbor is coastline — the 2x2 footprint would clip land. Geometric limit, not a bug.
- `CalculateDestination` is a ~155-line port of `worldUtils.ts`; faithful reference parity is what makes coast sliding feel right. Do not refactor.
- `_TodOffset` shader uniform is wired but `ShaderRenderer` currently sets it to 0 (daytime only). See `TODO.md` for the activation plan.
