---
name: Ground Map System (DEPRECATED)
description: TopDown-era 4x4 section-based ground rendering. Not used in the current QuarterView setup. DO NOT READ for active work.
type: reference
---

> **DEPRECATED — DO NOT READ.** This document describes the TopDown-era section-based ground rendering system used by `IslandScene.unity` (now archived). The active QuarterView setup uses static editor-painted Tilemaps in `HomesteadScene.unity`; see `tile_grid_system.md` instead. Kept only for revival reference.

# Ground Map System

The ground visual uses a single pre-rendered image split into 4x4=16 sections, replacing tile-based rendering.

## Architecture

- **Visual layer**: `IslandSectionRenderer.cs` — loads 16 section sprites from `Resources/Art/Sections/`
- **Data layer**: `IslandTilemapBuilder.cs` — loads pre-parsed passability JSON for tile blocking
- **Toggle**: `IslandTilemapBuilder.useSectionRendering` — `true` = section sprites, `false` = old tile-based fallback
- **Passability**: `PassabilityManager.cs` — blocks Water/DeepWater/Cliff tiles based on passability JSON data

## How to Change the Ground Map Image

### Step 1: Prepare the image
- Create or edit the map image (any resolution, ideally large for quality)
- Style: hand-painted illustration, NOT pixel art
- Content: terrain only (grass, sand, water) — no trees, buildings, objects
- Upscale with Upscayl or similar if needed for quality

### Step 2: Split into 16 sections
```bash
/c/Python314/python -c "
from PIL import Image
import os

src = 'reference/daily/260409/NEW_MAP.png'  # your new map
dst = 'FS1/Assets/Resources/Art/Sections/'

img = Image.open(src)
w, h = img.size
cols, rows = 4, 4
sw, sh = w // cols, h // rows

# Clear old sections
for f in os.listdir(dst):
    if f.endswith('.png'):
        os.remove(os.path.join(dst, f))

for row in range(rows):
    for col in range(cols):
        img_row = rows - 1 - row  # flip Y: row 0 = bottom
        x0 = col * sw
        y0 = img_row * sh
        crop = img.crop((x0, y0, x0 + sw, y0 + sh))
        crop.save(os.path.join(dst, f'section_r{row}_c{col}.png'))

print(f'Done! {rows*cols} sections at {sw}x{sh}')
"
```

### Step 3: Generate passability JSON
Parse the new map image to create passability data. This replaces the old zone map texture approach — no large image in the build.

```bash
/c/Python314/python tools/python/generate_passability.py \
    reference/daily/260409/NEW_MAP.png \
    192 192 \
    FS1/Assets/Resources/Data/passability.json
```

**Arguments:** `<map_image> <grid_width> <grid_height> <output_json>`

The script mimics ZoneMapParser's palette matching + majority vote cleanup. The palette in the script must stay in sync with `ZoneMapParser.cs`.

### Step 4: Set section texture import settings
```
unity-cli exec "
for (int r = 0; r < 4; r++) {
    for (int c = 0; c < 4; c++) {
        var path = string.Format(\"Assets/Resources/Art/Sections/section_r{0}_c{1}.png\", r, c);
        var imp = (UnityEditor.TextureImporter)UnityEditor.AssetImporter.GetAtPath(path);
        if (imp != null) {
            imp.textureType = UnityEditor.TextureImporterType.Sprite;
            imp.spriteImportMode = UnityEditor.SpriteImportMode.Single;
            imp.filterMode = UnityEngine.FilterMode.Bilinear;
            imp.textureCompression = UnityEditor.TextureImporterCompression.Uncompressed;
            imp.maxTextureSize = 2048;
            imp.SaveAndReimport();
        }
    }
}
return \"done\";
"
```

### Step 5: Refresh and test
```
unity-cli refresh_unity --compile request
```

## How to Change Map Size

Map size = how many tiles the map covers. Does NOT change the image — changes how the image is mapped to the game world.

### Change via unity-cli:
```
unity-cli exec --usings "FS1.Game.World" "
var builder = UnityEngine.Object.FindFirstObjectByType<IslandTilemapBuilder>();
var wField = builder.GetType().GetField(\"islandWidth\", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
var hField = builder.GetType().GetField(\"islandHeight\", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
wField.SetValue(builder, NEW_WIDTH);   // e.g. 192
hField.SetValue(builder, NEW_HEIGHT);  // e.g. 192
UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(builder.gameObject.scene);
UnityEditor.SceneManagement.EditorSceneManager.SaveOpenScenes();
return \"done\";
"
```

### Effects of size change:
- **Larger map** (e.g. 128→192): island appears bigger, more tiles, lower px/tile (may look blurrier)
- **Smaller map** (e.g. 128→96): island appears smaller, fewer tiles, higher px/tile (sharper)
- PPU is auto-calculated: `sectionTextureWidth / (mapWidth / gridCols)`
- Camera background color should match deep ocean: `(17, 55, 88)`
- After changing size, **also update `FLAT_WORLD_W/H` in `tools/python/generate_passability.py`** to match the new islandWidth/islandHeight.
- Then run the passability script. **Pass 3× the map size** as the iso grid resolution so the iso diamond covers the full flat rect:

```bash
# e.g. map size 48 → iso grid 144 (= 3 * 48)
/c/Python314/python tools/python/generate_passability.py \
    reference/daily/260409/map_v4_v2.png \
    144 144 \
    FS1/Assets/Resources/Data/passability.json
```

Why 3×? Iso cellSize is (1, 0.5) so the diamond fits the full rect only when `halfW + halfH ≥ 3 × mapHalf`. For a square iso grid (halfW = halfH), that means iso grid dim ≥ 3× map dim.

## Collision Architecture

- **Collision tilemap**: Runtime-created `IsoCollisionGrid` (Isometric layout, cellSize 1×0.5) with `CompositeCollider2D` on `Rigidbody2D (Static)`. Created in `PassabilityManager.SetupIsoColliderTilemap()`.
- **Passability data**: iso cell grid, sampled from the source image via `generate_passability.py`. Cell (x, y) in JSON maps to iso grid cell (x - halfW, y - halfH).
- **Facility collision**: Each footprint cell blocks one iso cell via `SetBlocked(posX+dx, posY+dy)` (CMS Width/Height define footprint).
- **Character collider**: `CircleCollider2D`, radius 0.05, offset (0, -0.3). Small radius keeps the circle well inside one iso diamond (inradius 0.224) so the character does not bleed into adjacent blocked cells via CompositeCollider2D polygon edges.
- **Blocking tile sprite**: 64×32 px (matches iso cell 1×0.5 world) so per-tile collider does not extend past the cell.

## Debug Console (IslandScene)

- `grid` — toggle iso grid overlay
- `collision` — toggle red diamond overlay for all blocked iso cells
- `colvis` — toggle red circle showing the player's CircleCollider2D
- `radius <value>` — set player collider radius at runtime
- `coloffset <y>` — set player collider Y offset at runtime
- `noclip` — toggle player collision off/on
- `poslog` — toggle position log (foot position, 5×5 blocked cell grid, Physics2D hits)
- `infotile` — show foot's iso cell and 4-neighbour blocked state

## Current Values (as of 2026-04-19)

| Item | Value |
|------|-------|
| Ground map source | `reference/daily/260409/map_v4_v2.png` (8192×8192, upscaled with Upscayl) |
| Passability data | `Resources/Data/passability.json` (144×144 iso grid) |
| Map size | 48×48 tiles (flat world) |
| Section grid | 4×4 = 16 sections |
| Section resolution | 2048×2048 px each |
| PPU per section | 2048 / (48/4) ≈ 170.67 |
| Camera background | RGB(17, 55, 88) |
| Object spawner | Disabled |
| Player collider | CircleCollider2D radius 0.05, offset (0, -0.3) |

## Key Files

| File | Role |
|------|------|
| `Scripts/Game/World/IslandSectionRenderer.cs` | Loads and positions section sprites |
| `Scripts/Game/World/IslandTilemapBuilder.cs` | Toggle + passability JSON loading + dock unblocking |
| `Scripts/Game/World/PassabilityManager.cs` | Blocks impassable tiles (Water, DeepWater, Cliff) |
| `Resources/Art/Sections/section_r*_c*.png` | 16 visual section images |
| `Resources/Data/passability.json` | Pre-parsed passability grid (replaces zone map texture) |
| `tools/python/generate_passability.py` | Generates passability JSON from map image |
| `tools/python/remove_watermark.py` | Gemini watermark removal utility |

## Facility Placement

Facilities on the map come from two sources:
- **DefaultFacility** (CMS) — initial placement defined in CSV (trees, default structures)
- **Server data** — player-placed or quest-unlocked facilities synced from server (planned)

### DefaultFacility
- `DefaultFacility.csv` — position + facility type (PosX/PosY = world coords, -96 to 95)
- `Facility.csv` — facility definitions (Sprite, Width, Height, FacilityType, IsPassable)
- `DefaultFacilitySpawner.cs` — loads CMS data at runtime, creates GameObjects with sprites
- Sprites in `Resources/Art/Facility/{Sprite}.png`

### Passability Rules
- `Facility.IsPassable = FALSE` → footprint tiles are blocked (trees, buildings)
- `Facility.IsPassable = TRUE` → player can walk through (decorations, etc.)
- Dock is always passable — handled separately by `IslandTilemapBuilder.UnblockDockTiles()` (not a DefaultFacility, it's a scene object)

### Tree Position Generation (one-time setup)
For initial tree placement, AI generated a position reference image (red dots on map), then `tools/python/parse_tree_positions.py` extracted positions into DefaultFacility.csv. This is NOT the general pipeline — it was a one-time aid for tree placement.

### CMS Initialization
- Normal flow: BootstrapScene → LoginScene → IslandScene
- Fallback: If IslandScene starts directly (dev testing), `DefaultFacilitySpawner` calls `CmsManager.Initialize()` itself

### Codegen: NonSerialized + ResolveForeignKeys
- FK reference fields in CMS Row classes use `[System.NonSerialized]` to prevent circular serialization (Item → ItemBox → Item cycle)
- `CmsManager.Initialize()` calls `ResolveForeignKeys()` after loading all tables to link FK references at runtime
- Template: `go/codegen/cmspro/cms_gen_cs.tmpl`

## Implementation Gotchas

### Passability JSON Y-Flip
- Tile y=0 is the **bottom** (south) of the map, but image y=0 is the **top**.
- When sampling image pixels for the passability grid, **must flip Y**: `sy = (target_h - 1 - y) * scale`
- Without this flip, passability is vertically inverted — water tiles block land and vice versa.
- The `generate_passability.py` script handles this correctly.

### Painted Map Color Classification
- Palette-based nearest-color matching fails on painted/illustrated maps because of gradient transitions at coastlines.
- **Use HSV-based classification instead**: green hue → grass, blue/teal hue → water, warm hue → sand, dark → deep water.
- The current `generate_passability.py` uses HSV classification, NOT the palette from `ZoneMapParser.cs`.

### Passability vs Visual Mismatch
- The passability grid is parsed from the original map image (e.g. map_v4, 2048×2048), but the visual sections come from the upscaled version (e.g. map_v4_v2, 8192×8192).
- Both must represent the same island. If the map image changes, **regenerate passability.json**.

## Backup

| Backup folder | Contents |
|---------------|----------|
| `backup/tile-based-ground-tiles/` | Old 64x64 tile images (grass, dirt, sand, water, etc.) |
| `backup/old-zone-maps/` | map_v1.png, map_v4.png, zone-map.png (old zone map textures) |
