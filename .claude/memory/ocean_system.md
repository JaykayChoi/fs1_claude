---
name: Ocean System
description: Ocean scene architecture — world map rendering, ship movement, pathfinding, port markers
type: project
---

# Ocean System (FS1/Assets/Scripts/Game/Ocean/)

World map naval scene ported from the TypeScript reference `reference/github_uncharted-waters-2`. Grid-based top-down view with tile rendering, click-to-navigate pathfinding, and port markers.

## Grid & Byte Semantics

- World grid: `WorldTilemapData.Columns = 2160`, `WorldTilemapData.Rows = 1080`
- Tile pixel size: `OceanCoordConverter.TileSize = 64`
- X axis **wraps around** at the seam (world is a cylinder); Y is clamped
- Tile bytes: `< WorldTilemapData.LandByteThreshold (50)` = ocean, `>= 50` = land
  - The threshold is used by `OceanCollision`, `OceanTileRemap`, `OceanReachability`, and `WorldTilemapData.IsLand`

## Data Loading Pipeline (OceanSceneManager.LoadAndInit)

1. `Resources.LoadAsync<TextAsset>("OceanMap/worldTilemap")` → raw 2,332,800-byte map
2. `OceanReachability.MarkInlandWaterAsLand(bytes)` — flood fill. Disconnected water components become land. Runs once, ~300 ms.
3. `new WorldTilemapData(cleanedBytes)` — wrapped tilemap accessor
4. `OceanCollision(tilemap)` — 4-corner blocked check for ship physics
5. Ship + camera + renderer + port markers wired

## Rendering

Two interchangeable renderers implement `IWorldRenderer` (`Render(camTilePos, subPixelOffset, viewW, viewH, zoom)`):

- **ShaderRenderer** (default, `GameConfig.oceanRendererMode = Shader`)
  - Writes a viewW × viewH `indexTex` (R = tile remap byte, linear=true, Bilinear)
  - `Graphics.Blit` with `OceanTilemap.shader`
  - Shader: `landness = tex2D(indexTex).r * 255`, `landMask = smoothstep(0.48, 0.52, landness)`, then `lerp(ocean, land, landMask)` — produces **anti-aliased marching-squares coastline** (crisp interior, pixel-width edge)
  - Single Blit call per frame

- **CopyTextureRenderer** (fallback)
  - `Graphics.CopyTexture` per visible tile, ~2k calls/frame
  - No coastline smoothing (point-filter)

Both use `OceanTileRemap.ToVisual(byte)` for 2-tile lookup (0 = ocean, 1 = land).

`WorldTilemapRendererDriver` drives the active renderer in `LateUpdate`, passing `viewW = ceil(ViewW) + 2` and `viewH = ceil(ViewH) + 2` to cover sub-pixel scrolling.

## Camera (OceanCamera)

- `CameraWorldPos` = fractional top-left tile of the viewport
- `SubPixelOffset` = fractional part × TileSize (used by renderers for RawImage anchoredPosition)
- `ZoomScale` range [0.5, 4], scroll-wheel controlled
- `panOffset` moves the camera independent of the ship when user drags
- Click (press + release with <5 px displacement) fires `OnWorldTileClicked`
- `ScreenToWorld` / `OceanCoordConverter.WorldToScreen` are inverses — **CameraWorldPos already encodes sub-pixel scrolling**, do NOT also pass SubPixelOffset to WorldToScreen

## Ship (ShipController + ShipRenderer)

- Movement-wise: 8-direction deltas (`XDeltas`, `YDeltas`), `CalculateDestination` does reference-parity collision sliding
- Visual-wise: **continuous heading degrees** (`VisualHeadingDeg`) computed from each frame's move delta via `Atan2` — the renderer uses this for smooth rotation, so the ship does not pop between 8 discrete sprites
- Waypoint loop: reached waypoints are advanced **within the same frame** (no 1-frame stalls)
- `ShipRenderer`: single top-down `worldShips.png` (128×128 at TileSize 64), rotated by `-VisualHeadingDeg` (Unity Z is CCW), with subtle sine-wave bob

## Pathfinding (OceanPathfinder)

- Static `FindPath(start, goal, tilemap, maxExpansions = 200000)`
- A\* with binary min-heap, Euclidean heuristic
- **X-axis wrap** handled in both expansion and heuristic (`dx = min(dx, Cols-dx)`)
- Returns `List<Vector2>` of tile-center waypoints, or `null` on failure
- Called from `OceanSceneManager.HandleWorldClick` when the user clicks

## Port Markers (PortMarkerManager + PortDatabase)

- `PortDatabase` is a `ScriptableObject` at `Resources/OceanMap/PortDatabase.asset`
- Each port has `worldX`, `worldY`, `name`
- Each marker is an `Image` + `TMP_Text` prefab instance parented under `PortMarkers` container
- `LateUpdate` repositions active markers via `OceanCoordConverter.WorldToScreen`, hides off-screen ones

## Click-to-Navigate Rules (OceanSceneManager.HandleWorldClick)

1. If `config.OceanOnlyCanMoveToPort`, snap target to the nearest port
2. If target is on land, snap to nearest sea within 15-tile radius
3. Run A\*; on success `shipController.SetPath(path); oceanCamera.ResetPan();`

## Asset Paths

- `Resources/OceanMap/worldTilemap.bytes` — raw 2160×1080 tile bytes
- `Resources/OceanMap/windsCurrent.bytes` — wind/current field (optional; used by `WindCurrentSystem`)
- `Resources/OceanMap/worldTileset.png` — 128×64 (2 tiles × 64²), seamless ocean + land
- `Resources/OceanMap/worldShips.png` — 128×128 single top-down ship sprite, bow up
- `Resources/OceanMap/PortDatabase.asset`
- `Resources/Art/UI/Icons/port-marker.png` — 128×128 port marker sprite
- `Resources/Config/GameConfig.asset` — implements `IOceanConfig`

## Known Design Notes

- `ShipController.Width = 2, Height = 1` — Width used for camera centering + sprite footprint; Height of 1 matches the sprite but the collision logic in `CalculateDestination` still probes `pos.y + 1` as the reference game did. Leave as-is.
- `CalculateDestination` is a ~155-line port of `worldUtils.ts` — do NOT refactor; faithful parity is what makes coast sliding feel right.
- Shader supports `_TodOffset` (time-of-day row in tileset) but `ShaderRenderer` currently sets it to 0 (daytime only).
