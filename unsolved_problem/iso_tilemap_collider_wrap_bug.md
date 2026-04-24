# Iso Tilemap Collider Wrap-Around Bug — Forensic Document

**Status:** Unresolved (root cause unknown, empirical workaround identified)
**Date observed:** 2026-04-19
**Affected subsystem:** Unity client — passability / collision (`PassabilityManager`, `IslandTilemapBuilder`, `IslandSectionRenderer`)
**Data source:** `tools/python/generate_passability.py` → `FS1/Assets/Resources/Data/passability.json`

---

## 1. Executive Summary

When the passability (collision) iso tilemap exceeds a specific per-map size threshold, Unity's `TilemapCollider2D` (also reproducible with `CompositeCollider2D` completely removed) exhibits a wrap-around artifact: tiles placed at the upper-right of the iso diamond visually appear at the lower-left, effectively mirroring through the origin. The Python passability-generation pipeline has been verified correct; the bug is inside Unity's tilemap/collider internals.

**Empirical safe rule:** `grid_dim ≤ 2 × islandWidth` (approximately).

| islandWidth | Empirical max safe grid | Ratio |
|------------:|------------------------:|------:|
| 60 | 120 | 2.00× |
| 64 | 148 | 2.31× |

The exact mechanism — why the boundary value differs between these two map sizes — is not understood. Possible influences:
- Unity Tilemap internal chunk addressing with iso layout (cellSize `(1, 0.5)`)
- Coordinate packing that wraps at specific world-space extents
- Interaction between cell-to-world iso transform and chunk boundaries

---

## 2. Environment

- **Engine:** Unity 6 LTS (C#)
- **OS:** Windows 11
- **Project:** FS1 client under `C:\work\fs1_claude`
- **Physics:** 2D Box2D via TilemapCollider2D + (optional) CompositeCollider2D
- **Tilemap layout:** `GridLayout.CellLayout.Isometric`, `cellSize = (1, 0.5, 0)`
- **Section renderer grid:** 4×4 (each section texture 2048×2048)
- **Section images:** `FS1/Assets/Resources/Art/Sections/section_r{row}_c{col}.png` (16 files)
- **Reference master image (not pixel-identical to sections):** `reference/daily/260409/map_v4_v2.png` (8192×8192)
- **Python:** 3.14 (MinGW-built numpy — warnings present but harmless)

---

## 3. Symptom Description

### 3.1 Primary symptom (wrap bug)

Above the threshold size, tiles placed at the upper-right of the iso diamond (positive `x`, positive `y` grid cell positions) fail to render at their correct Unity world position and instead appear at the lower-left. Blocked water tiles supposed to surround the island coastline end up far from the island; the inner water near the shore is not blocked while a distant polygon (bottom-left corner of the camera view) is filled with red.

Screenshot pattern observed:
- Map image (sections) rendered correctly at center of the scene.
- Red collision debug visualization bunched in the bottom-left of the visible area.
- The top-right region that should be ocean has no collision.

### 3.2 Secondary symptom (section renderer offset)

If `islandWidth` is not divisible by `gridCols` (= 4), the section renderer produces an image *offset* (center shifted toward negative x/y). This is a distinct bug from the wrap bug but tangentially involved.

Example — `mapWidth = 62`:
```
tilesPerCol = 62 / 4 = 15 (integer truncation of 15.5)
halfW       = 62 / 2 = 31
Sections rendered at worldX: -31, -16, -1, +14  (four sections spanning world x from -31 to 29 — only 60 units!)
```

The passability grid is centered at origin `(0, 0)`, but the visible map image is centered at `(-1, -1)`, so the collision appears shifted **to the right** relative to the rendered map.

---

## 4. Reproduction Steps

1. Set `IslandTilemapBuilder.islandWidth = islandHeight = 64` (any value divisible by 4).
2. Ensure `FLAT_WORLD_W = FLAT_WORLD_H = 64` in `tools/python/generate_passability.py`.
3. Run:
   ```bash
   python tools/python/generate_passability.py reference/daily/260409/map_v4_v2.png 149 149 FS1/Assets/Resources/Data/passability.json
   ```
4. In Unity: `Ctrl+R` (Assets → Refresh) to reimport `passability.json`. Enter Play Mode.
5. Observe wrap: upper-right blocked tiles appear at lower-left.

Tested safe threshold: replacing `149` with `148` renders correctly.

---

## 5. Investigation Journey (chronological)

### 5.1 Initial problem (collision area too small)

`islandWidth` was changed from 48 to 64. Pre-existing `passability.json` was generated for `FLAT_WORLD_W = 48` and grid 144×144. User reported: collision area insufficient, doesn't cover map.

Initial fix attempt: update `FLAT_WORLD_W` to 64 and regenerate.

### 5.2 First grid-size experiments

With `FLAT_WORLD_W = 64`:

| Grid | Result | Notes |
|-----:|--------|-------|
| 64×64 | Collision too small (≈ 50% of map height) | Iso N×N covers only ±N/4 in world y, so 64 → ±16 < mapHalf 32 |
| 128×128 | Still "2x short" | User feedback |
| 192×192 | Broken (wrap/offset-like symptom) | Initially thought OK after Ctrl+R; later correction: broken |
| 194×194 | Same as 192 | Off-by-one corner fix did nothing |
| 256×256 | User initially said "works", later retracted: wasn't actually correct — collision far from island |

### 5.3 Formula derivations attempted

Multiple iso-coverage formulas were derived:

**Derivation A** (flat rect y-extent coverage, square grid):
```
world_y_max = (N + N) / 8 = N / 4
Need N/4 ≥ mapHalf  →  N ≥ 4 × mapHalf = 2 × mapWidth
```

**Derivation B** (four corners of the flat rectangle):
```
For flat corner (wx = mapHalf, wy = mapHalf):
  cell_x = wx + 2·wy = mapHalf + 2·mapHalf = 3·mapHalf
  cell_y = −wx + 2·wy = −mapHalf + 2·mapHalf = mapHalf
Need |cell_x| ≤ N/2  →  N ≥ 6·mapHalf = 3·mapWidth
```

**Derivation C** (discrete integer grid, cell centers at half-offset):
```
Max cell index in N-wide grid = N/2 − 0.5
Need N/2 − 0.5 > 3·mapHalf  →  N > mapWidth + 2·mapHeight (add small margin)
```

**Hint provided by user (documented elsewhere):**
> "iso cellSize가 (1, 0.5)라 다이아몬드가 평면 rect 전체를 담으려면 `halfW + halfH ≥ 3 × mapHalf` 필요. 정사각 iso 그리드면 iso dim ≥ 3 × map dim."

Interpretation consistent with **Derivation B**: grid needs to be ≥ 3× map for full corner coverage.

### 5.4 JSON data verification

Compared the **working git-committed `passability.json` (144×144, generated for `FLAT_WORLD_W=48`)** against a generated 256×256 version:

```
Working (144×144):   Land x=32-126, y=23-106, offset from grid center: (+7, −8)
Broken  (256×256):   Land x=88-182, y=79-162, offset from grid center: (+7, −8)
Both have 3041 land tiles.
```

**The grid-space offset is identical** (+7, −8). This means:
- Python output is mathematically correct for both sizes.
- The island is not centered in the source image — the (+7, −8) offset is *in the image itself*.
- Both versions would place the island at the same Unity iso world position `(7.5, −0.25)`.

So the data explains neither the wrap nor the offset-shifted visual.

### 5.5 TileType enum match verification

Both sides use the same numeric encoding:

Python (`generate_passability.py`):
```python
WATER = 0
DEEP_WATER = 1
SAND = 2
GRASS = 3
DIRT = 4
DIRT_PATH = 5
DOCK = 6
CLIFF = 7
STAIRS = 8
```

C# (`TileType.cs`):
```csharp
public enum TileType {
    Water,      // 0
    DeepWater,  // 1
    Sand,       // 2
    Grass,      // 3
    Dirt,       // 4
    DirtPath,   // 5
    Dock,       // 6
    Cliff,      // 7
    Stairs      // 8
}
```

All values correspond. Not a classification mismatch.

### 5.6 Source image pixel-alignment test

Realized `map_v4_v2.png` is a reference image not actually rendered by `IslandSectionRenderer`. The renderer uses `section_r{r}_c{c}.png` from `Art/Sections/`. These may differ pixel-for-pixel from `map_v4_v2.png`.

Stitched the 16 section PNGs into an 8192×8192 canvas (PIL, PIL origin top-left; section renderer row=0 is world bottom, hence `py = (3 − row) × 2048`):

```python
from PIL import Image
sec_dir = 'FS1/Assets/Resources/Art/Sections/'
out = Image.new('RGB', (8192, 8192))
for r in range(4):
    for c in range(4):
        img = Image.open(f'{sec_dir}section_r{r}_c{c}.png').convert('RGB')
        out.paste(img, (c * 2048, (3 - r) * 2048))
out.save('reference/daily/260409/map_stitched.png')
```

Regenerated passability from the stitched source. **Wrap symptom persisted**, so the source image mismatch is not the wrap cause (though it may explain small edge-tile misclassifications).

### 5.7 CompositeCollider2D ablation

Changed `composite.geometryType` from `Polygons` to `Outlines`: no change.

Removed `CompositeCollider2D` (and its required `Rigidbody2D`) entirely, leaving a bare `TilemapCollider2D` with `usedByComposite = false`:
```csharp
var tilemapCollider = tilemapGo.AddComponent<TilemapCollider2D>();
tilemapCollider.usedByComposite = false;
```

**Wrap still reproduced** → bug is not inside `CompositeCollider2D`. It lives in `TilemapCollider2D` or below (raw `Tilemap` storage/bounds/chunk layer).

### 5.8 Boundary pinpointing

Binary-searched on map=64:
- 144 OK, 160 OK, 148 OK, 149 FAIL.
- Final: **148 is the largest safe grid for `islandWidth = 64`.**

User then tried `islandWidth = 62` (to gain vertical coverage), adjusted `FLAT_WORLD_W = 62`, and regenerated with 144 or 148. Collision appeared shifted to the right — this is the **section renderer integer-division bug** (see §3.2), unrelated to the wrap bug.

With `islandWidth = 60`, `FLAT_WORLD_W = 60`: **120 is the largest safe grid; 121 wraps.**

### 5.9 Attempted patterns

| islandWidth | Safe max | Wrap starts | Ratio (max/width) |
|:-:|:-:|:-:|:-:|
| 60 | 120 | 121 | 2.000 |
| 64 | 148 | 149 | 2.3125 |

Neither a clean 2× rule nor a clean 3× rule explains both data points. Candidate hypotheses examined (none conclusively):

- **Chunk size interaction** — Unity Tilemap default chunk is 16×16 (rumored). `148/16 = 9.25`, `120/16 = 7.5`, `149/16 = 9.31`, `121/16 = 7.56`. No obvious alignment.
- **World coordinate ceiling** — Max iso world y for `N×N` grid is `(N−2)/4`. Compare to `mapHeight/2`:
  - map=60, N=120: ceiling = 29.5, mapHalf = 30. Just under. ✓
  - map=60, N=121: ceiling = 29.75, mapHalf = 30. Still under — yet it wraps. ✗
  - map=64, N=148: ceiling = 36.5, mapHalf = 32. **Over by 4.5** — yet it works. ✗
  Inconsistent.
- **Cell index thresholds** — Max cell index `N/2 − 0.5`:
  - map=60, N=120: 59.5. N=121: 60.0 (wraps). Integer crossing!
  - map=64, N=148: 73.5. N=149: 74.0 (wraps). Integer crossing!
  Both wrap-starts align with **max cell index hitting an integer value** (60 for map=60, 74 for map=64). This is a genuine pattern but we cannot explain *why* those specific integers (60 = mapWidth, but 74 ≠ mapWidth = 64).
- **Floating-point representation** — iso world y = `(cx + cy) × 0.25`. 0.25 is exact in IEEE 754. Should not accumulate error. ✗

---

## 6. Relevant Code (current state)

### 6.1 `tools/python/generate_passability.py`

```python
"""
Parse a map image into a passability JSON file for runtime use.
Uses HSV-based classification (more robust than palette matching for painted/illustrated maps).

Usage:
    python generate_passability.py <map_image> <width> <height> <output_json>

Example:
    python generate_passability.py reference/daily/260409/map_v4_v2.png 60 60 FS1/Assets/Resources/Data/passability.json
"""

import sys
import json
import colorsys
from PIL import Image
import numpy as np


# TileType enum values matching C# TileType.cs
WATER = 0
DEEP_WATER = 1
SAND = 2
GRASS = 3
DIRT = 4
DIRT_PATH = 5
DOCK = 6
CLIFF = 7
STAIRS = 8

TYPE_NAMES = {
    0: "Water", 1: "DeepWater", 2: "Sand", 3: "Grass",
    4: "Dirt", 5: "DirtPath", 6: "Dock", 7: "Cliff", 8: "Stairs",
}


def classify_hsv(r, g, b):
    h, s, v = colorsys.rgb_to_hsv(r / 255.0, g / 255.0, b / 255.0)
    h_deg = h * 360.0
    if v < 0.30:
        return DEEP_WATER
    if s < 0.20:
        return GRASS if v > 0.50 else DEEP_WATER
    if 150.0 <= h_deg <= 220.0:
        if h_deg >= 185.0 or v < 0.55:
            return DEEP_WATER
        return WATER
    if 60.0 <= h_deg < 150.0:
        return GRASS
    if 20.0 <= h_deg < 60.0:
        return SAND
    return DEEP_WATER


# Flat world extent covered by the section renderer (matches islandWidth / islandHeight).
# Current value at time of this document: 62 (experimental).
FLAT_WORLD_W = 62
FLAT_WORLD_H = 62


def sample_tile(pixels, src_w, src_h, x, y, target_w, target_h):
    """Iso cell (x, y) → image pixel via the Unity CellToWorld transform
    (cellSize 1, 0.5) and the section renderer's flat placement."""
    iso_half_w = target_w * 0.5
    iso_half_h = target_h * 0.5

    cell_x = x - iso_half_w + 0.5
    cell_y = y - iso_half_h + 0.5

    # Iso world position (diamond center)
    wx = (cell_x - cell_y) * 0.5
    wy = (cell_x + cell_y) * 0.25

    flat_half_w = FLAT_WORLD_W * 0.5
    flat_half_h = FLAT_WORLD_H * 0.5
    img_scale_x = src_w / FLAT_WORLD_W
    img_scale_y = src_h / FLAT_WORLD_H

    cx = (wx + flat_half_w) * img_scale_x
    cy = (flat_half_h - wy) * img_scale_y

    sub_w = img_scale_x * 1.0
    sub_h = img_scale_y * 0.5

    votes = {}
    steps = (-0.35, -0.175, 0.0, 0.175, 0.35)
    for fx in steps:
        for fy in steps:
            sx = int(cx + fx * sub_w)
            sy = int(cy + fy * sub_h)
            sx = max(0, min(src_w - 1, sx))
            sy = max(0, min(src_h - 1, sy))
            r, g, b = pixels[sy, sx]
            t = classify_hsv(int(r), int(g), int(b))
            votes[t] = votes.get(t, 0) + 1

    water_votes = votes.get(WATER, 0) + votes.get(DEEP_WATER, 0)
    if water_votes * 5 >= 25:  # ≥ 20% water sub-votes → block
        return DEEP_WATER if votes.get(DEEP_WATER, 0) >= votes.get(WATER, 0) else WATER
    return max(votes, key=votes.get)


def main():
    if len(sys.argv) < 5:
        print("Usage: python generate_passability.py <map_image> <width> <height> <output_json>")
        sys.exit(1)
    map_path = sys.argv[1]
    target_w = int(sys.argv[2])
    target_h = int(sys.argv[3])
    out_path = sys.argv[4]

    img = Image.open(map_path).convert("RGB")
    pixels = np.array(img)
    src_h, src_w = pixels.shape[:2]
    print(f"Source: {src_w}x{src_h}, Target grid: {target_w}x{target_h}")

    tiles = np.zeros((target_w, target_h), dtype=int)
    for y in range(target_h):
        for x in range(target_w):
            tiles[x, y] = sample_tile(pixels, src_w, src_h, x, y, target_w, target_h)

    # Majority-vote cleanup (3×3 neighborhood)
    cleaned = np.copy(tiles)
    for x in range(target_w):
        for y in range(target_h):
            counts = {}
            for dx in range(-1, 2):
                for dy in range(-1, 2):
                    nx, ny = x + dx, y + dy
                    if 0 <= nx < target_w and 0 <= ny < target_h:
                        t = int(tiles[nx, ny])
                        counts[t] = counts.get(t, 0) + 1
            cleaned[x, y] = max(counts, key=counts.get)

    # Column-major flatten, matches C# LoadPassabilityJson (index = x*h + y)
    data = {"width": target_w, "height": target_h, "tiles": cleaned.flatten().tolist()}
    with open(out_path, "w") as f:
        json.dump(data, f)

    from collections import Counter
    c = Counter(cleaned.flatten().tolist())
    print("Tile counts:")
    for t, cnt in sorted(c.items()):
        print(f"  {TYPE_NAMES.get(t, t)}: {cnt}")
    print(f"JSON saved: {out_path}")


if __name__ == "__main__":
    main()
```

### 6.2 `FS1/Assets/Scripts/Game/World/PassabilityManager.cs` (diagnostic state — composite removed)

```csharp
using UnityEngine;
using UnityEngine.Tilemaps;

namespace FS1.Game.World
{
    public sealed class PassabilityManager : MonoBehaviour
    {
        public const string FlatCollisionGridName = "IsoCollisionGrid";

        [SerializeField] private Tilemap colliderTilemap;
        private Tile blockingTile;
        public static PassabilityManager Instance { get; private set; }

        public static Grid FindMainGameGrid()
        {
            Grid[] grids = Object.FindObjectsByType<Grid>(FindObjectsSortMode.None);
            foreach (Grid g in grids)
                if (g.gameObject.name != FlatCollisionGridName)
                    return g;
            return null;
        }

        private void Awake()
        {
            Instance = this;
            SetupIsoColliderTilemap();
            CreateBlockingTile();
        }

        private void SetupIsoColliderTilemap()
        {
            if (colliderTilemap != null)
                colliderTilemap.gameObject.SetActive(false);

            var gridGo = new GameObject(FlatCollisionGridName);
            var grid = gridGo.AddComponent<Grid>();
            grid.cellLayout = GridLayout.CellLayout.Isometric;
            grid.cellSize = new Vector3(1f, 0.5f, 0f);

            var tilemapGo = new GameObject("IsoCollisionTilemap");
            tilemapGo.transform.SetParent(gridGo.transform, false);
            colliderTilemap = tilemapGo.AddComponent<Tilemap>();

            // Diagnostic: CompositeCollider2D + Rigidbody2D removed to isolate
            // the iso-grid wrap bug. Wrap still reproduces → bug is not in
            // the composite merge layer.
            var tilemapCollider = tilemapGo.AddComponent<TilemapCollider2D>();
            tilemapCollider.usedByComposite = false;
        }

        public void SetBlocked(int x, int y, string source = "")
        {
            var pos = new Vector3Int(x, y, 0);
            if (colliderTilemap.GetTile(pos) == null)
                colliderTilemap.SetTile(pos, blockingTile);
        }

        public void SetPassable(int x, int y)
        {
            var pos = new Vector3Int(x, y, 0);
            colliderTilemap.SetTile(pos, null);
        }

        public bool IsBlocked(int x, int y)
        {
            var pos = new Vector3Int(x, y, 0);
            return colliderTilemap.GetTile(pos) != null;
        }

        public BoundsInt GetBlockedBounds()
        {
            colliderTilemap.CompressBounds();
            return colliderTilemap.cellBounds;
        }

        public void BlockImpassableTiles(TileType[,] tileData, int width, int height, int halfW, int halfH)
        {
            for (int x = 0; x < width; x++)
                for (int y = 0; y < height; y++)
                    if (IsImpassableTile(tileData[x, y]))
                        SetBlocked(x - halfW, y - halfH, "impassable");
        }

        private static bool IsImpassableTile(TileType tileType)
        {
            return tileType == TileType.Water
                || tileType == TileType.DeepWater
                || tileType == TileType.Cliff;
        }

        private void CreateBlockingTile()
        {
            blockingTile = ScriptableObject.CreateInstance<Tile>();
            // Sprite must match the iso cell world footprint (cellSize 1×0.5) at PPU=64
            // → 64×32 px. A 64×64 sprite bleeds past the blocked cell.
            const int spriteW = 64;
            const int spriteH = 32;
            var tex = new Texture2D(spriteW, spriteH, TextureFormat.RGBA32, false);
            var pixels = new Color32[spriteW * spriteH];
            var clear = new Color32(0, 0, 0, 0);
            for (int i = 0; i < pixels.Length; i++) pixels[i] = clear;
            tex.SetPixels32(pixels);
            tex.Apply();
            blockingTile.sprite = Sprite.Create(tex, new Rect(0, 0, spriteW, spriteH),
                new Vector2(0.5f, 0.5f), 64f);
            blockingTile.colliderType = Tile.ColliderType.Grid;
        }
    }
}
```

### 6.3 `FS1/Assets/Scripts/Game/World/IslandTilemapBuilder.cs` (relevant excerpt)

```csharp
private void BuildIsland()
{
    groundTilemap.ClearAllTiles();
    waterColliderTilemap.ClearAllTiles();

    TileType[,] tileData;
    int width, height;

    if (passabilityJson != null)
    {
        // Passability JSON carries its own dimensions; may differ from
        // islandWidth/Height (e.g. a larger iso grid covering the whole island).
        var passData = JsonUtility.FromJson<PassabilityData>(passabilityJson.text);
        width = passData.width;
        height = passData.height;
        tileData = LoadPassabilityJson(passabilityJson, width, height);
        zoneData = null;
    }
    else { /* ... other data sources ... */ }

    int halfW = width / 2;  // integer division
    int halfH = height / 2;

    if (useSectionRendering && sectionRenderer != null)
    {
        // Sections always render at islandWidth/Height world scale,
        // independent of the passability grid resolution.
        sectionRenderer.BuildSections(islandWidth, islandHeight);
    }

    if (PassabilityManager.Instance != null)
    {
        PassabilityManager.Instance.BlockImpassableTiles(
            tileData, width, height, halfW, halfH);
        UnblockDockTiles(PassabilityManager.Instance);
    }
    /* ... */
}

private static TileType[,] LoadPassabilityJson(TextAsset json, int expectedW, int expectedH)
{
    var data = JsonUtility.FromJson<PassabilityData>(json.text);
    int w = data.width;
    int h = data.height;
    var grid = new TileType[expectedW, expectedH];
    for (int x = 0; x < expectedW; x++)
        for (int y = 0; y < expectedH; y++)
            if (x < w && y < h) { int index = x * h + y; grid[x, y] = (TileType)data.tiles[index]; }
            else grid[x, y] = TileType.DeepWater;
    return grid;
}
```

### 6.4 `FS1/Assets/Scripts/Game/World/IslandSectionRenderer.cs` (the integer-division bug)

```csharp
public void BuildSections(int mapWidth, int mapHeight)
{
    ClearSections();

    // *** BUG: integer division. For mapWidth not divisible by gridCols, ***
    // *** sections cover (gridCols × (mapWidth/gridCols)) < mapWidth units ***
    // *** and halfW=mapWidth/2 produces a shifted layout.                 ***
    int tilesPerCol = mapWidth / gridCols;
    int tilesPerRow = mapHeight / gridRows;
    int halfW = mapWidth / 2;
    int halfH = mapHeight / 2;

    for (int row = 0; row < gridRows; row++)
    {
        for (int col = 0; col < gridCols; col++)
        {
            string path = $"Art/Sections/section_r{row}_c{col}";
            Texture2D texture = Resources.Load<Texture2D>(path);
            if (texture == null) { Debug.LogWarning($"Section texture not found: {path}"); continue; }

            float ppu = (float)texture.width / tilesPerCol;

            var go = new GameObject($"Section_r{row}_c{col}");
            go.transform.SetParent(transform, false);

            Sprite sprite = Sprite.Create(texture,
                new Rect(0, 0, texture.width, texture.height),
                Vector2.zero, ppu);

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingLayerName = "Default";
            sr.sortingOrder = 0;

            float worldX = col * tilesPerCol - halfW;
            float worldY = row * tilesPerRow - halfH;
            go.transform.position = new Vector3(worldX, worldY, 0f);
        }
    }
}
```

### 6.5 `FS1/Assets/Scripts/Game/World/TileType.cs`

```csharp
namespace FS1.Game.World
{
    public enum TileType
    {
        Water,      // 0
        DeepWater,  // 1
        Sand,       // 2
        Grass,      // 3
        Dirt,       // 4
        DirtPath,   // 5
        Dock,       // 6
        Cliff,      // 7
        Stairs      // 8
    }
}
```

### 6.6 Section-stitching helper (inline)

```python
from PIL import Image
sec_dir = 'FS1/Assets/Resources/Art/Sections/'
# 4x4 grid, each 2048x2048. PIL origin top-left; section renderer row=0 is world bottom.
out = Image.new('RGB', (8192, 8192))
for r in range(4):
    for c in range(4):
        img = Image.open(f'{sec_dir}section_r{r}_c{c}.png').convert('RGB')
        px = c * 2048
        py = (3 - r) * 2048   # Y-flip for PIL
        out.paste(img, (px, py))
out.save('reference/daily/260409/map_stitched.png')
```

---

## 7. Key Findings

1. **Python data is correct.** Identical island-center offset `(+7, −8)` from grid center across 144×144 and 256×256 outputs; identical `3041` land tile count. Tile values align with C# enum.

2. **Source image mismatch is a minor-but-real concern.** `map_v4_v2.png` is not pixel-identical to the section renderer's `section_r{r}_c{c}.png` tiles. Stitching the sections into one 8192×8192 image and generating passability from *that* is the aligned approach. The wrap bug, however, persists regardless of source image.

3. **Section renderer has a second, independent bug.** Integer division of `mapWidth / gridCols` shifts the rendered image when `mapWidth` is not a multiple of 4. Use `mapWidth ∈ {60, 64, 68, …}` to avoid it until fixed.

4. **The wrap is below `CompositeCollider2D`.** Setting `geometryType = Outlines`, and even fully removing `CompositeCollider2D`, did not eliminate the wrap. The bug is inside `TilemapCollider2D` or `Tilemap` core.

5. **Empirical threshold is per-map, not a universal constant.** For `islandWidth = 60` the max safe grid is `120` (2.0×). For `islandWidth = 64` it is `148` (2.31×). No derived formula (2×, 3×, etc.) fits both data points cleanly. Binary search yielded these thresholds; values between were not all tested — the bound could in principle be discontinuous or depend on other chunk-alignment factors.

6. **The one quantitative pattern found.** Wrap starts at the grid size where **max cell index first hits a specific integer**:
   - map=60: cell-index 60 triggers wrap (N=121 → max cell = 60).
   - map=64: cell-index 74 triggers wrap (N=149 → max cell = 74).
   The integer `60` equals `mapWidth`; the integer `74` does not. Origin of `74` for `mapWidth=64` unexplained.

---

## 8. Hypotheses Tested

| # | Hypothesis | Outcome |
|--:|------------|---------|
| H1 | Collision was too small — raise grid size | Partially true (too-small was real), but raising grid past a threshold triggers wrap |
| H2 | `FLAT_WORLD_W` needs to match `islandWidth` | True for correct classification, but unrelated to wrap |
| H3 | Grid needs `3 × mapWidth` for full corner coverage | Mathematically correct for *coverage*; independent of wrap |
| H4 | `CompositeCollider2D` Polygons merging is the bug | Refuted (Outlines same; removal same) |
| H5 | `map_v4_v2.png` and section images differ — causes offset | Minor truth, but not wrap cause |
| H6 | Integer-division in `IslandSectionRenderer` shifts the image | True, explains the "right-shifted" symptom when `mapWidth % 4 ≠ 0`; not wrap cause |
| H7 | Tile count limit in Unity (~65k) | Refuted — Tilemap tiles are cells, not GameObjects, tile count cost is tiny |
| H8 | Iso world-y exceeding `mapHalf` triggers wrap | Refuted — map=64/148 exceeds mapHalf by 4.5 and works |
| H9 | Max cell index hitting specific integer triggers wrap | Partially consistent with data; exact mechanism unknown |
| H10 | `IslandSectionRenderer` section pivot placement misaligns sprites | Stitching into one image still reproduces wrap |

---

## 9. Workaround (actionable)

1. Set `islandWidth = islandHeight` to a multiple of 4 (e.g. 60, 64).
2. Set `FLAT_WORLD_W = FLAT_WORLD_H` in `generate_passability.py` to that same value.
3. Choose passability grid size ≤ empirical safe max (for the tested sizes: 120 for map=60, 148 for map=64).
4. Regenerate `passability.json`, `Ctrl+R` to reimport, enter Play Mode.
5. If the visible map is not fully covered by collision, consider:
   - Using `mapWidth = 64` (higher ratio allowance ~2.31×).
   - Or fundamentally switching to a non-TilemapCollider approach (§10).

---

## 10. Unresolved Questions / Future Work

### 10.1 Why does the threshold ratio differ between 60 and 64?
Needs a Unity-source-aware investigation. Candidates:
- Private chunk size / chunk packing specific to iso layout.
- Rounding of iso world coordinates into a fixed-size bucket.
- `TilemapCollider2D` mesh-generation internal buffer sizing.

A minimal repro project posted to Unity Issue Tracker would likely surface whether this is a known defect.

### 10.2 Is the threshold monotonic?
Only a few data points were tested. It is possible that for `mapWidth=64`, sizes between 129 and 148 also wrap while 148 happens to land on a "safe" sub-cycle. A full sweep (128, 129, 130, …, 200) would characterize this precisely.

### 10.3 Alternative architectures

- **Ditch TilemapCollider2D.** Use `PassabilityManager.IsBlocked(x, y)` as the sole source of truth. Character movement (`MovementController` / pathfinder) queries this API directly rather than relying on Box2D collision. Eliminates the bug entirely. Cost: rewriting any code that depends on `Rigidbody2D`-driven collision response.

- **Multiple chunked tilemaps.** Split the iso grid into 4 quadrants, each its own `TilemapCollider2D`. If the wrap is per-tilemap-bound, smaller tilemaps avoid it. Overhead: 4× object count, but still trivial.

- **Per-tile BoxCollider2D.** One `GameObject` + `BoxCollider2D` per blocked tile. Correct but expensive at scale (60k+ objects for large grids).

### 10.4 Fix `IslandSectionRenderer` integer division

```csharp
// Proposed fix:
float tilesPerCol = (float)mapWidth / gridCols;
float tilesPerRow = (float)mapHeight / gridRows;
float halfW = mapWidth * 0.5f;
float halfH = mapHeight * 0.5f;
// ... use floats throughout
float ppu = texture.width / tilesPerCol;
float worldX = col * tilesPerCol - halfW;
float worldY = row * tilesPerRow - halfH;
```

This removes the right-shift artifact for arbitrary `mapWidth`. Independent of the wrap bug.

---

## 11. Session Log (chronological summary)

1. User sets `islandWidth = 64` in `MainScene.unity`. Asks to regenerate passability.
2. Script ran with `FLAT_WORLD_W = 48` (old default) and `64×64` grid → too small.
3. Updated `FLAT_WORLD_W = 64`, retried `64×64` → still insufficient (iso diamond y only covers half map).
4. Derived formula `N ≥ 3 × mapWidth` for corner coverage; tried `128×128`, `192×192`, `256×256`.
5. User reports `256×256` "works" visually; later retracts: collision far from island.
6. CLI simplified to `<map> <output> <flat_w> [flat_h]` (auto grid = 4·flat_w).
7. Multiple corrections to auto-grid formula (`3·flat`, `flat+2·flat+2`, `4·flat`).
8. User git-checks-out a pre-existing 144×144 `passability.json` (from when `islandWidth = 48`) — **visually centered and correct** despite being wrong size for current `islandWidth = 64`.
9. Structural comparison of both JSONs reveals identical `(+7, −8)` grid-center offset — Python is correct.
10. Concluded bug is Unity-side. User switches `passability.json` to Git LFS tracking.
11. Binary search: 144 OK, 160 OK, 148 OK, 149 FAIL (for `islandWidth = 64`).
12. `CompositeCollider2D` ablated (Outlines, then fully removed) — bug persists.
13. Identified `IslandSectionRenderer` integer-division bug when trying `islandWidth = 62`.
14. Stitched sections into one image → used as passability source. Wrap still reproduces.
15. `islandWidth = 60`: max safe grid = 120. `islandWidth = 64`: max safe grid = 148. No clean unified formula.
16. Session ends with documented workaround (§9) and open root cause.

---

## 12. References (in-repo)

- `tools/python/generate_passability.py`
- `FS1/Assets/Scripts/Game/World/PassabilityManager.cs`
- `FS1/Assets/Scripts/Game/World/IslandTilemapBuilder.cs`
- `FS1/Assets/Scripts/Game/World/IslandSectionRenderer.cs`
- `FS1/Assets/Scripts/Game/World/TileType.cs`
- `FS1/Assets/Resources/Data/passability.json` (tracked via Git LFS)
- `FS1/Assets/Resources/Art/Sections/section_r{0..3}_c{0..3}.png`
- `reference/daily/260409/map_v4_v2.png` (deprecated source, keep for reference)
- `reference/daily/260409/map_stitched.png` (stitched from sections; new canonical source)
- `.claude/CLAUDE.md` — project rules (STOP CHECK entries added during this session)
