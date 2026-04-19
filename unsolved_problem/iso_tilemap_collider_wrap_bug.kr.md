# Iso 타일맵 Collider Wrap-Around 버그 — 포렌식 문서

**상태:** 미해결 (근본 원인 불명, 경험적 workaround만 확보)
**관측일:** 2026-04-19
**영향 받는 서브시스템:** Unity 클라이언트 — passability / collision (`PassabilityManager`, `IslandTilemapBuilder`, `IslandSectionRenderer`)
**데이터 소스:** `tools/python/generate_passability.py` → `FS1/Assets/Resources/Data/passability.json`

---

## 1. 요약

passability(충돌) iso 타일맵이 맵 크기에 따른 특정 임계값을 넘기면, Unity의 `TilemapCollider2D` (그리고 `CompositeCollider2D`를 완전히 제거한 상태에서도 재현됨) 에서 wrap-around 현상이 발생합니다. iso 다이아몬드 **우상단** 셀이 **좌하단**에 나타나는, 원점 기준 거울상처럼 뒤집힌 위치로 배치되는 현상입니다. 파이썬 passability 생성 파이프라인은 검증 완료(정상) — 버그는 Unity 타일맵/콜라이더 내부에 있습니다.

**경험적 안전 규칙:** `grid_dim ≤ 2 × islandWidth` (대략).

| islandWidth | 경험적 안전 max grid | 비율 |
|------------:|--------------------:|------:|
| 60 | 120 | 2.00× |
| 64 | 148 | 2.31× |

정확한 메커니즘 — 왜 두 맵 크기 간 임계값이 다른지 — 는 아직 모릅니다. 가능한 요인:
- iso 레이아웃(`cellSize (1, 0.5)`)에서 Unity Tilemap 내부 청크 주소 처리
- 특정 월드 좌표 범위에서 wrap되는 좌표 패킹
- 셀→월드 iso 변환과 청크 경계 간 상호작용

---

## 2. 환경

- **엔진:** Unity 6 LTS (C#)
- **OS:** Windows 11
- **프로젝트:** FS1 클라이언트, `C:\work\fs1_claude`
- **물리:** 2D Box2D, TilemapCollider2D + (선택) CompositeCollider2D
- **타일맵 레이아웃:** `GridLayout.CellLayout.Isometric`, `cellSize = (1, 0.5, 0)`
- **섹션 렌더러 grid:** 4×4 (섹션 각 2048×2048)
- **섹션 이미지:** `FS1/Assets/Resources/Art/Sections/section_r{row}_c{col}.png` (16개)
- **참조 마스터 이미지(섹션과 픽셀 불일치):** `reference/260409/map_v4_v2.png` (8192×8192)
- **파이썬:** 3.14 (MinGW numpy 경고는 무해)

---

## 3. 증상

### 3.1 주 증상 (wrap 버그)

임계 grid 크기를 넘기면, iso 다이아몬드의 우상단(grid x 양수, y 양수)에 배치돼야 할 타일들이 Unity 월드에서 엉뚱한 좌하단에 나타납니다. 섬 해안선을 둘러싸야 할 물 타일들이 섬에서 먼 곳에 위치하게 되고, 섬 근처 바다는 차단되지 않은 채 화면 좌하단 저 구석에만 빨간 polygon이 몰리는 형태.

스크린샷 패턴:
- 섹션 이미지는 정상 위치에 렌더링됨
- 디버그용 빨간 collision 시각화가 화면 좌하단에 뭉쳐 있음
- 정상적으로 바다가 차단돼야 할 우상단에는 collision 없음

### 3.2 부 증상 (섹션 렌더러 오프셋)

`islandWidth`가 `gridCols`(= 4)로 나누어떨어지지 않으면, 섹션 렌더러 이미지가 **오프셋**돼서 그려집니다(음의 x/y 쪽으로 중심이 이동). wrap 버그와는 **별개**지만 디버깅 중 얽힌 이슈.

예시 — `mapWidth = 62`:
```
tilesPerCol = 62 / 4 = 15 (15.5의 정수 truncation)
halfW       = 62 / 2 = 31
섹션 렌더링 worldX: -31, -16, -1, +14  (4개 섹션이 -31 ~ 29, 단 60 unit만 커버!)
```

passability grid는 원점 `(0, 0)` 중심인데 렌더링 이미지는 `(-1, -1)` 중심이 돼서, 상대적으로 **collision이 오른쪽으로 밀린 듯 보입니다**.

---

## 4. 재현 절차

1. `IslandTilemapBuilder.islandWidth = islandHeight = 64` 설정 (4의 배수).
2. `tools/python/generate_passability.py` 에서 `FLAT_WORLD_W = FLAT_WORLD_H = 64` 확인.
3. 실행:
   ```bash
   python tools/python/generate_passability.py reference/260409/map_v4_v2.png 149 149 FS1/Assets/Resources/Data/passability.json
   ```
4. Unity에서 `Ctrl+R` (Assets → Refresh) → `passability.json` 재임포트. 플레이 모드 진입.
5. wrap 관찰: 우상단 차단 타일이 좌하단에 출현.

테스트 확인: `149` → `148`로 바꾸면 정상 렌더링.

---

## 5. 조사 여정(시간순)

### 5.1 초기 문제 (collision 영역 부족)

`islandWidth`를 48 → 64로 변경. 기존 `passability.json`은 `FLAT_WORLD_W = 48`, grid 144×144로 생성된 상태. 사용자 보고: collision 영역 부족, 맵을 덮지 못함.

초기 시도: `FLAT_WORLD_W`를 64로 업데이트 후 재생성.

### 5.2 첫 grid-size 실험

`FLAT_WORLD_W = 64` 상태에서:

| Grid | 결과 | 비고 |
|-----:|------|------|
| 64×64 | collision이 맵의 약 50%만 커버 | iso N×N은 월드 y로 ±N/4만 커버, 64 → ±16 < mapHalf 32 |
| 128×128 | "2배 부족" | 사용자 피드백 |
| 192×192 | 깨짐 (wrap/오프셋 비슷한 증상) | Ctrl+R 후 정상처럼 보였으나 나중에 정정 |
| 194×194 | 192와 동일 | off-by-one 보정해도 소용 없음 |
| 256×256 | 초기에 "됐다" → 나중에 철회: 섬과 거리 먼 영역만 충돌 |

### 5.3 공식 파생 시도

여러 iso-coverage 공식을 유도했음:

**유도 A** (평면 rect y 커버, 정사각 그리드):
```
world_y_max = (N + N) / 8 = N / 4
N/4 ≥ mapHalf  →  N ≥ 4 × mapHalf = 2 × mapWidth 필요
```

**유도 B** (평면 사각형 네 코너):
```
평면 코너 (wx = mapHalf, wy = mapHalf):
  cell_x = wx + 2·wy = mapHalf + 2·mapHalf = 3·mapHalf
  cell_y = −wx + 2·wy = −mapHalf + 2·mapHalf = mapHalf
|cell_x| ≤ N/2  →  N ≥ 6·mapHalf = 3·mapWidth 필요
```

**유도 C** (이산 정수 grid, 셀 중심이 half-offset):
```
N-wide grid의 최대 cell index = N/2 − 0.5
N/2 − 0.5 > 3·mapHalf → N > mapWidth + 2·mapHeight (정수 마진 소량 추가)
```

**사용자가 제시한 힌트(다른 문서):**
> "iso cellSize가 (1, 0.5)라 다이아몬드가 평면 rect 전체를 담으려면 `halfW + halfH ≥ 3 × mapHalf` 필요. 정사각 iso 그리드면 iso dim ≥ 3 × map dim."

**유도 B**와 일치: 전체 코너 커버에 grid ≥ 3× map 필요.

### 5.4 JSON 데이터 검증

**git에 커밋된 working `passability.json` (144×144, `FLAT_WORLD_W=48`로 생성)** 과 새 256×256 버전을 구조 비교:

```
Working (144×144):   Land x=32-126, y=23-106, grid 센터 대비 오프셋: (+7, −8)
Broken  (256×256):   Land x=88-182, y=79-162, grid 센터 대비 오프셋: (+7, −8)
둘 다 3041 land 타일.
```

**grid 공간 오프셋이 동일** (+7, −8). 의미:
- 파이썬 출력은 두 크기 모두 수학적으로 정확.
- 섬이 소스 이미지 내에서 중앙에 있지 않음 — (+7, −8) 오프셋은 *이미지 자체*에 있음.
- 두 버전 모두 Unity iso 월드 `(7.5, −0.25)`에 섬 배치.

→ 데이터로는 wrap도, 오프셋 밀림 현상도 설명 불가.

### 5.5 TileType enum 일치 검증

양쪽 같은 숫자 인코딩:

파이썬 (`generate_passability.py`):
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

전부 대응. 분류 mismatch 아님.

### 5.6 소스 이미지 픽셀 정렬 테스트

`map_v4_v2.png`는 실제 `IslandSectionRenderer`가 렌더링하는 이미지가 아니고 참조용. 렌더러는 `Art/Sections/section_r{r}_c{c}.png`를 씁니다. 이 둘은 픽셀 단위로 다를 수 있습니다.

16개 섹션 PNG를 8192×8192 캔버스에 합성 (PIL, PIL 원점 top-left; 섹션 렌더러 row=0는 월드 bottom이므로 `py = (3 − row) × 2048`):

```python
from PIL import Image
sec_dir = 'FS1/Assets/Resources/Art/Sections/'
out = Image.new('RGB', (8192, 8192))
for r in range(4):
    for c in range(4):
        img = Image.open(f'{sec_dir}section_r{r}_c{c}.png').convert('RGB')
        out.paste(img, (c * 2048, (3 - r) * 2048))
out.save('reference/260409/map_stitched.png')
```

합성 이미지로 passability 재생성. **wrap 증상 여전** → 소스 이미지 불일치는 wrap 원인 아님(다만 엣지 타일 분류 오차는 있을 수 있음).

### 5.7 CompositeCollider2D 제거 테스트

`composite.geometryType`을 `Polygons` → `Outlines` 변경: 변화 없음.

`CompositeCollider2D`와 필수 `Rigidbody2D`를 모두 제거하고 `TilemapCollider2D` 단독 (`usedByComposite = false`):
```csharp
var tilemapCollider = tilemapGo.AddComponent<TilemapCollider2D>();
tilemapCollider.usedByComposite = false;
```

**wrap 여전** → `CompositeCollider2D` 내부가 아님. `TilemapCollider2D` 또는 그 하위(원천 `Tilemap` 저장/bounds/청크 층)의 문제.

### 5.8 경계값 특정

map=64에서 이진 탐색:
- 144 OK, 160 OK, 148 OK, 149 FAIL.
- 최종: **`islandWidth = 64`에서 안전 max grid는 148.**

사용자가 수직 커버리지 확보를 위해 `islandWidth = 62` 시도, `FLAT_WORLD_W = 62`로 조정 후 144/148 생성. collision이 오른쪽으로 밀림 — 이는 **섹션 렌더러 정수 나눗셈 버그** (§3.2), wrap 버그와 무관.

`islandWidth = 60`, `FLAT_WORLD_W = 60`: **안전 max grid 120; 121부터 wrap.**

### 5.9 패턴 시도

| islandWidth | 안전 max | wrap 시작 | 비율(max/width) |
|:-:|:-:|:-:|:-:|
| 60 | 120 | 121 | 2.000 |
| 64 | 148 | 149 | 2.3125 |

2× 법칙도 3× 법칙도 두 데이터 포인트를 동시에 설명 못 함. 검토한 가설(모두 결정적이지 않음):

- **청크 크기 상호작용** — Unity Tilemap 기본 청크 16×16으로 추정. `148/16=9.25`, `120/16=7.5`, `149/16=9.31`, `121/16=7.56`. 정렬 증거 없음.
- **월드 좌표 상한** — `N×N` grid의 최대 iso 월드 y = `(N−2)/4`. `mapHeight/2`와 비교:
  - map=60, N=120: ceiling = 29.5, mapHalf = 30. 바로 아래. ✓
  - map=60, N=121: 29.75. 아직 아래 — 근데 wrap. ✗
  - map=64, N=148: 36.5. mapHalf 32를 **4.5 초과** — 근데 동작. ✗
  불일치.
- **셀 인덱스 임계값** — 최대 cell index `N/2 − 0.5`:
  - map=60, N=120: 59.5. N=121: 60.0 (wrap). 정수 도달!
  - map=64, N=148: 73.5. N=149: 74.0 (wrap). 정수 도달!
  둘 다 **최대 cell index가 정수에 도달할 때 wrap 시작**. 패턴은 맞지만 *왜 그 특정 정수*(60 = mapWidth 하지만 74 ≠ mapWidth = 64)인지는 설명 불가.
- **부동소수점** — iso 월드 y = `(cx + cy) × 0.25`. 0.25는 IEEE 754 정확 표현. 누적 오차 ×. ✗

---

## 6. 관련 코드 (현재 상태)

### 6.1 `tools/python/generate_passability.py`

```python
"""
Parse a map image into a passability JSON file for runtime use.
Uses HSV-based classification (more robust than palette matching for painted/illustrated maps).

Usage:
    python generate_passability.py <map_image> <width> <height> <output_json>

Example:
    python generate_passability.py reference/260409/map_v4_v2.png 60 60 FS1/Assets/Resources/Data/passability.json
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


# 문서 작성 시점 값: 62 (실험 중).
FLAT_WORLD_W = 62
FLAT_WORLD_H = 62


def sample_tile(pixels, src_w, src_h, x, y, target_w, target_h):
    """iso 셀 (x, y) → 이미지 픽셀. Unity CellToWorld(cellSize 1, 0.5) +
       섹션 렌더러 flat 배치 공식 사용."""
    iso_half_w = target_w * 0.5
    iso_half_h = target_h * 0.5

    cell_x = x - iso_half_w + 0.5
    cell_y = y - iso_half_h + 0.5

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
    if water_votes * 5 >= 25:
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

    # column-major flatten, matches C# LoadPassabilityJson (index = x*h + y)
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

### 6.2 `FS1/Assets/Scripts/Game/World/PassabilityManager.cs` (진단용 상태 — composite 제거됨)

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

            // 진단: iso-grid wrap 버그 원인이 composite인지 확인하려고 제거함.
            // 여전히 재현됨 → composite 병합 계층이 원인 아님.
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
            // sprite는 iso 셀 월드 footprint(1×0.5)를 PPU=64로 → 64×32 px.
            // 64×64이면 인접 셀로 번짐.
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

### 6.3 `FS1/Assets/Scripts/Game/World/IslandTilemapBuilder.cs` (핵심 발췌)

```csharp
private void BuildIsland()
{
    groundTilemap.ClearAllTiles();
    waterColliderTilemap.ClearAllTiles();

    TileType[,] tileData;
    int width, height;

    if (passabilityJson != null)
    {
        // passability JSON은 자기 dimensions를 들고 있음. islandWidth/Height와 다를 수 있음
        // (예: 섬 전체를 덮는 더 큰 iso grid).
        var passData = JsonUtility.FromJson<PassabilityData>(passabilityJson.text);
        width = passData.width;
        height = passData.height;
        tileData = LoadPassabilityJson(passabilityJson, width, height);
        zoneData = null;
    }
    else { /* ... 다른 데이터 소스들 ... */ }

    int halfW = width / 2;  // 정수 나눗셈
    int halfH = height / 2;

    if (useSectionRendering && sectionRenderer != null)
    {
        // 섹션은 항상 islandWidth/Height 월드 스케일로 렌더링되며,
        // passability grid 해상도와 독립.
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

### 6.4 `FS1/Assets/Scripts/Game/World/IslandSectionRenderer.cs` (정수 나눗셈 버그)

```csharp
public void BuildSections(int mapWidth, int mapHeight)
{
    ClearSections();

    // *** 버그: 정수 나눗셈. mapWidth가 gridCols로 나누어떨어지지 않으면  ***
    // *** 섹션들이 (gridCols × (mapWidth/gridCols)) < mapWidth 만 커버하고 ***
    // *** halfW = mapWidth/2이라 배치가 어긋남.                            ***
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

### 6.6 섹션 합성 헬퍼 (인라인)

```python
from PIL import Image
sec_dir = 'FS1/Assets/Resources/Art/Sections/'
# 4x4 grid, 각 2048x2048. PIL 원점 top-left; 섹션 렌더러 row=0는 월드 bottom.
out = Image.new('RGB', (8192, 8192))
for r in range(4):
    for c in range(4):
        img = Image.open(f'{sec_dir}section_r{r}_c{c}.png').convert('RGB')
        px = c * 2048
        py = (3 - r) * 2048   # PIL용 Y-flip
        out.paste(img, (px, py))
out.save('reference/260409/map_stitched.png')
```

---

## 7. 주요 발견

1. **파이썬 데이터는 정확.** 144×144와 256×256 양쪽 모두 섬 중심 오프셋 `(+7, −8)` 동일, land 타일 수 동일(3041). C# enum과 값 매칭됨.

2. **소스 이미지 불일치는 작지만 실재.** `map_v4_v2.png`는 섹션 렌더러가 쓰는 `section_r{r}_c{c}.png` 타일들과 픽셀 단위로 일치하지 않음. 16개 섹션을 8192×8192 이미지로 합쳐서 passability 생성 소스로 쓰는 쪽이 정렬상 올바름. 다만 wrap 버그는 소스와 무관하게 발생.

3. **섹션 렌더러에 별개의 두 번째 버그 존재.** `mapWidth / gridCols` 정수 나눗셈. `mapWidth`가 4의 배수가 아닐 때 이미지가 밀림. 수정 전까지 `mapWidth ∈ {60, 64, 68, …}` 사용 권장.

4. **wrap은 `CompositeCollider2D` 아래에 있음.** `geometryType = Outlines` 변경, 그리고 `CompositeCollider2D` 완전 제거 모두 wrap 해결 못 함. `TilemapCollider2D` 또는 `Tilemap` 코어 내부 이슈.

5. **경험적 임계는 맵별로 다름, 보편 상수 아님.** `islandWidth = 60`에선 max 120 (2.0×). `islandWidth = 64`에선 148 (2.31×). 2×, 3× 어느 공식도 두 점 맞추지 못함. 이진 탐색으로 임계 확인했으나 중간 값들이 모두 테스트되진 않음 — 이론상 경계가 불연속적이거나 다른 청크 정렬 요인에 의존할 수도 있음.

6. **수치적으로 찾은 유일한 패턴.** wrap은 **max cell index가 특정 정수에 처음 도달할 때** 시작:
   - map=60: cell-index 60이 wrap 트리거 (N=121 → max cell = 60).
   - map=64: cell-index 74가 wrap 트리거 (N=149 → max cell = 74).
   정수 `60`은 `mapWidth`와 일치, `74`는 불일치. `mapWidth=64`에서 `74`가 나온 이유 불명.

---

## 8. 가설 검증 결과

| # | 가설 | 결과 |
|--:|------|------|
| H1 | collision 작음 — grid 키우면 됨 | 부분 진실(작았던 건 사실), 그러나 특정 임계를 넘으면 wrap |
| H2 | `FLAT_WORLD_W`가 `islandWidth`와 일치해야 함 | 분류 정확성에는 true, wrap과 무관 |
| H3 | 전체 코너 커버에 grid ≥ `3 × mapWidth` 필요 | 수학적으로 맞음, wrap과는 독립 |
| H4 | `CompositeCollider2D` Polygons 병합이 버그 | 기각 (Outlines 동일, 제거 동일) |
| H5 | `map_v4_v2.png`와 섹션 이미지 차이 — 오프셋 원인 | 작은 진실, wrap 원인 아님 |
| H6 | `IslandSectionRenderer` 정수 나눗셈이 이미지 밀림 | true, `mapWidth % 4 ≠ 0`일 때 "오른쪽 밀림" 증상 설명; wrap 원인 아님 |
| H7 | Unity 타일 수 한계(~65k) | 기각 — Tilemap 타일은 GameObject 아니고 셀, 비용 적음 |
| H8 | iso world-y가 `mapHalf` 넘으면 wrap | 기각 — map=64/148은 mapHalf 4.5 초과에도 동작 |
| H9 | max cell index가 특정 정수에 도달하면 wrap | 데이터와 일부 일치; 정확한 메커니즘 불명 |
| H10 | 섹션 pivot 배치가 스프라이트 misalign | 합성 이미지로도 wrap 재현 |

---

## 9. 실전 Workaround

1. `islandWidth = islandHeight`를 4의 배수로 설정 (60, 64 등).
2. `generate_passability.py`의 `FLAT_WORLD_W = FLAT_WORLD_H`를 같은 값으로.
3. passability grid 크기를 경험적 안전 max 이하로 선택 (테스트된 값: map=60 → 120, map=64 → 148).
4. `passability.json` 재생성 → `Ctrl+R`로 재임포트 → 플레이.
5. 보이는 맵을 collision이 완전히 덮지 못하면:
   - `mapWidth = 64` 사용 (허용 비율 더 높음, ~2.31×).
   - 또는 §10의 근본 대안으로 전환.

---

## 10. 미해결 문항 / 향후 작업

### 10.1 왜 60과 64의 임계 비율이 다른가?
Unity 소스 코드 수준 조사 필요. 후보:
- iso 레이아웃 전용 비공개 청크 크기/패킹
- iso 월드 좌표의 고정 bucket 반올림
- `TilemapCollider2D` 메시 생성 내부 버퍼 크기

최소 재현 프로젝트를 Unity Issue Tracker에 올려보면 기지 defect 여부가 드러날 가능성.

### 10.2 임계가 단조증가인가?
데이터 포인트 적음. `mapWidth=64`에서 129~147 사이도 wrap일 수 있고, 148만 우연히 "안전 sub-cycle"에 떨어진 것일 가능성. 128→200 전수 스윕으로 정확 특성화 가능.

### 10.3 아키텍처 대안

- **TilemapCollider2D 폐기.** `PassabilityManager.IsBlocked(x, y)`를 유일한 진실 소스로. 캐릭터 이동(`MovementController`/패스파인더)이 이 API 직접 쿼리, Box2D 충돌 반응 의존 안 함. 버그 완전 제거. 비용: `Rigidbody2D` 기반 충돌 반응 의존 코드 리라이팅.

- **여러 개로 쪼갠 타일맵.** iso grid를 4분면으로 분할, 각각 자체 `TilemapCollider2D`. wrap이 tilemap 당 발생하는 거라면 작은 타일맵들로 회피 가능. 오버헤드: 오브젝트 4배, 여전히 미미.

- **타일별 BoxCollider2D.** 차단 타일당 `GameObject` + `BoxCollider2D` 1개. 정확하지만 대규모(6만+) 시 비용 큼.

### 10.4 `IslandSectionRenderer` 정수 나눗셈 수정

```csharp
// 제안 수정:
float tilesPerCol = (float)mapWidth / gridCols;
float tilesPerRow = (float)mapHeight / gridRows;
float halfW = mapWidth * 0.5f;
float halfH = mapHeight * 0.5f;
// ... 전체 float 처리
float ppu = texture.width / tilesPerCol;
float worldX = col * tilesPerCol - halfW;
float worldY = row * tilesPerRow - halfH;
```

임의 `mapWidth`에 대해 우측 밀림 artifact 제거. wrap 버그와는 별개.

---

## 11. 세션 로그 (시간순 요약)

1. 사용자가 `MainScene.unity`에서 `islandWidth = 64` 설정, passability 재생성 요청.
2. 스크립트가 `FLAT_WORLD_W = 48` (구 기본값), grid 64×64로 실행 → 너무 작음.
3. `FLAT_WORLD_W = 64`로 갱신, `64×64` 재실행 → 여전히 부족 (iso 다이아몬드 y가 맵 절반만 커버).
4. 코너 커버 공식 `N ≥ 3 × mapWidth` 유도, `128×128`, `192×192`, `256×256` 시도.
5. 사용자가 `256×256` "동작함"으로 보고 → 나중에 철회: 섬과 거리 먼 영역만 충돌.
6. CLI를 `<map> <output> <flat_w> [flat_h]`로 단순화 (자동 grid = 4·flat_w).
7. 자동 grid 공식 여러 번 교정 (`3·flat`, `flat+2·flat+2`, `4·flat`).
8. 사용자가 기존 144×144 `passability.json`을 git checkout으로 복원 (`islandWidth = 48`이던 시절 생성) — 현재 `islandWidth = 64`임에도 **시각적으로 정상 중앙 배치**.
9. 두 JSON 구조 비교에서 `(+7, −8)` grid 센터 오프셋 동일 발견 — 파이썬은 정확.
10. 버그가 Unity 쪽이라는 결론. 사용자가 `passability.json`을 Git LFS 추적으로 전환.
11. 이진 탐색: 144 OK, 160 OK, 148 OK, 149 FAIL (`islandWidth = 64` 기준).
12. `CompositeCollider2D` 제거 테스트(Outlines → 완전 제거) — 버그 지속.
13. `islandWidth = 62` 시도 시 `IslandSectionRenderer` 정수 나눗셈 버그 발견.
14. 섹션 이미지를 한 이미지로 합성 → passability 소스로 사용. wrap 여전.
15. `islandWidth = 60`: 안전 max 120. `islandWidth = 64`: 안전 max 148. 통일된 공식 없음.
16. §9 workaround 문서화와 근본 원인 미해결 상태로 세션 종료.

---

## 12. 참조 파일 (repo 내)

- `tools/python/generate_passability.py`
- `FS1/Assets/Scripts/Game/World/PassabilityManager.cs`
- `FS1/Assets/Scripts/Game/World/IslandTilemapBuilder.cs`
- `FS1/Assets/Scripts/Game/World/IslandSectionRenderer.cs`
- `FS1/Assets/Scripts/Game/World/TileType.cs`
- `FS1/Assets/Resources/Data/passability.json` (Git LFS로 추적)
- `FS1/Assets/Resources/Art/Sections/section_r{0..3}_c{0..3}.png`
- `reference/260409/map_v4_v2.png` (폐기된 소스, 참조용 보존)
- `reference/260409/map_stitched.png` (섹션 합성; 새 정규 소스)
- `.claude/CLAUDE.md` — 프로젝트 규칙 (이 세션 중 STOP CHECK 엔트리 추가됨)
