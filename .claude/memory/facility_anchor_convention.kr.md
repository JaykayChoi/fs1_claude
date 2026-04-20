---
name: Facility Anchor Convention
description: TopDown 사각 그리드의 시설/오브젝트 스프라이트 pivot 과 월드 배치 규칙. 레거시 QV (isometric) 규약도 아카이브 참조용으로 기록.
type: reference
---

# 시설 앵커 규약

## 배경

FS1 이 QuarterView isometric 그리드를 쓸 때는 멀티타일 시설이 **전면 다이아몬드 셀의 바닥 꼭지점(bottom vertex)** 에 앵커링되었고, 스프라이트 pivot 도 그 꼭지점에 맞춰져 있었습니다.

TopDown (Rectangle 그리드, `cellSize = (1, 1, 0)`) 로 전환 후에는 앵커 규약이 달라집니다:
- Unity `Tilemap.CellToWorld(cell)` 이 Rectangle 레이아웃에선 **셀의 bottom-left 모서리** 를 반환 (iso 처럼 꼭지점 반환 아님).
- 푸트프린트 셀이 다이아몬드가 아닌 축 정렬 정사각형이라 "bottom vertex" 가 의미 없음.
- 스프라이트의 isometric 높이 확장이 없음 — 픽셀 치수가 푸트프린트와 정확히 일치 (`widthTiles × 64 × depthTiles × 64`).

이 문서는 시설 스프라이트 앵커와 `FacilitySpawner` 월드 배치 방법의 단일 근거입니다.

## TopDown (Rectangle) 규약 — 현행

### 푸트프린트 데이터
- `(originCell, widthTiles, depthTiles)` 로 저장. **`originCell` 은 푸트프린트의 bottom-left 타일**.
- 푸트프린트는 `(originCell.x .. originCell.x + widthTiles - 1, originCell.y .. originCell.y + depthTiles - 1)` 셀들을 차지. x 는 우측 성장, y 는 상향 성장 (탑다운 3/4 뷰에선 "뒤쪽"을 향함).

### 스프라이트 pivot
- Pivot = `(0.5, 0)` — **스프라이트 텍스처의 bottom-center** (Unity 픽셀 공간: `(spriteWidth * 0.5, 0)`).
- 이유: 발 위치 pivot 이 Y-sort 를 정확하게 유지 (건물 남쪽에 선 캐릭터가 앞에 렌더링, 북쪽 캐릭터가 뒤에 렌더링). 캐릭터 자체의 `(0, -0.6)` 발 오프셋 패턴과 일치.

### 월드 배치
`originCell = (cx, cy)`, `widthTiles = w`, `depthTiles = d`, Unity `grid.cellSize = (sx, sy, 0) = (1, 1, 0)` 일 때:

```
worldPos.x = grid.CellToWorld(originCell).x + w * sx * 0.5   // 푸트프린트 x 중앙
worldPos.y = grid.CellToWorld(originCell).y                   // 푸트프린트 바닥 가장자리
worldPos.z = 0
```

스프라이트의 `(0.5, 0)` pivot 이 `worldPos` 에 오므로, 스프라이트 바닥 가장자리가 푸트프린트 바닥 행 셀의 바닥 가장자리와 일치, 수평 중앙이 푸트프린트 수평 중앙과 일치.

TopDown 복원 (Step 4) 후 `FS1/Assets/Scripts/Game/World/FacilitySpawner.cs` 단순화 코드와 동일.

### CMS 데이터 모델 (정본)

Facility CMS (`FS1/Assets/CmsRawData/Facility.csv`) 의 배치 관련 필드:

| 컬럼 | 의미 |
|------|------|
| `Width` | 푸트프린트 너비(타일) — **충돌 너비와 동일** |
| `Height` | 푸트프린트 깊이(타일) — **충돌 깊이와 동일** |
| `Sprite` | `FS1/Assets/Resources/Art/Facility/` 하위 스프라이트 에셋 이름 (확장자 제외) |
| `IsPassable` | 푸트프린트 셀 위 걷기 가능 여부 |

**"스프라이트 크기" 컬럼은 없음.** `Width × Height` = 푸트프린트 = 충돌; 배치 계산의 단일 근거. 스프라이트 PNG 치수는 독립이며, **`Width*64 × Height*64` 를 초과할 수 있음** — 푸트프린트 위 여분 픽셀은 충돌 영역을 넘어 시각적으로만 확장되는 지붕.

### 스프라이트 픽셀 치수 (스프라이트 PNG 가 푸트프린트보다 클 수 있음)
CMS `Width × Height` 타일 시설의 경우:
```
footprintWidthPx  = Width  * 64     (PPU = 64, 1타일 = 64 px)
footprintHeightPx = Height * 64
```
스프라이트 PNG **너비는 보통** `Width * 64` (대부분 건물은 측면 오버행 불필요). 스프라이트 PNG **높이는** 건물의 경사 지붕 피크가 벽 베이스 위로 솟을 때 `Height * 64` 를 **초과 가능** — 여분 픽셀은 푸트프린트 위에 렌더링되며 충돌엔 영향 없음.

예: `Facility_House_1` 행은 `Width=3, Height=3, Sprite=Facility_House_1`. PNG 파일은 `192 × 256 px` (3 × 4 타일 시각) 이지만 하단 `192 × 192 px` (3 × 3 타일) 만 충돌 셀과 대응. 상단 `64 px` 는 지붕 피크로, 집 북쪽 타일 공간으로 시각적으로 확장되며 그 위 캐릭터는 Y-sort 로 뒤에 렌더링됨.

### 엔진 배치 흐름
1. `FacilitySpawner` 가 CMS `Width × Height` 를 읽어 시설 원점 셀(푸트프린트 bottom-left) 부터 그만큼 셀 점유.
2. pivot `(0.5, 0)` 의 스프라이트 GameObject 를 `worldPos = CellToWorld(origin) + (Width * 0.5, 0, 0)` 에 스폰.
3. 스프라이트의 바닥 가장자리가 푸트프린트 바닥 가장자리와 일치. PNG 의 상단 여분 픽셀(`Height*64 - 1` 행 위)은 자동으로 푸트프린트 위에 렌더링 — Unity SpriteRenderer + Y-sort 가 처리.
4. `PassabilityManager` 가 정확히 `Width × Height` 셀을 차단 (`IsPassable=TRUE` 아닌 경우).

QV 아카이브의 "푸트프린트 ≠ 스프라이트 PNG bounds" 패턴과 동일 — 건물별 픽셀 높이 확장량만 다름. `.claude/memory/art.md` 시설/오브젝트 사양과 `.claude/memory/ai_image_postprocessing.md` 참조 (생성된 스프라이트에서 `Width × Height` 도출 방법).

### 점유 셀 열거 (passability / 배치 체크용)
```
for ix in [0 .. w-1]:
  for iy in [0 .. d-1]:
    occupiedCell = (cx + ix, cy + iy)
```
시설 스폰 시 모든 점유 셀이 `PassabilityManager` 에서 불통 표시, 철거 시 해제.

### Y-sort
`sortingOrder = -(int)(transform.position.y * 100)`, 여기서 `transform.position.y` 가 시설 pivot y (푸트프린트 바닥) 와 같음. 맵 북쪽 배치 → y 증가 → sortingOrder 감소 → 낮은 y 오브젝트들 뒤에 렌더링. 캐릭터 Y-sort 공식과 동일 (`tile_grid_system.md` 참조).

### 시각 다이어그램 (푸트프린트 3×4, bottom-left 셀 `A` 앵커)

```
월드 y (위)
 ^
 |    +----+----+----+
 |    | .  | .  | .  |  cy+3 (top/back 행)
 |    +----+----+----+
 |    | .  | .  | .  |  cy+2
 |    +----+----+----+
 |    | .  | .  | .  |  cy+1
 |    +----+----+----+
 |    | A  | .  | .  |  cy   (bottom/front 행 — cx 에 origin 셀 A 포함)
 |    +----+----+----+
 |     cx  cx+1 cx+2
 +------------------------> 월드 x (우)

Pivot (0.5, 0) 은 푸트프린트 bottom-center 에 위치:
  pivotWorldX = CellToWorld((cx, cy)).x + 1.5 * 1.0 = (cx + 1.5) 월드 유닛
  pivotWorldY = CellToWorld((cx, cy)).y            = cy          월드 유닛
```

## 레거시 QuarterView (Isometric) 규약 — 아카이브 전용

`*QV.cs` 파일과 `MainSceneQV.unity` 의 코드 경로에만 적용. 신규 TopDown 작업에는 사용 금지.

- `grid.cellSize = (1, 0.5, 0)` — isometric 다이아몬드, 2:1 비율.
- `grid.CellToWorld(cell)` 이 다이아몬드 셀의 **bottom vertex** 반환.
- 시설의 앵커 셀은 **푸트프린트의 전면 다이아몬드** (카메라에 가장 가까운 것).
- 스프라이트 pivot = 스프라이트 텍스처의 bottom-center, 그 bottom vertex 에 정렬.
- 스프라이트는 3D 지붕/벽 연출을 위해 푸트프린트 위쪽으로 **높이 확장** (예: 2×2 푸트프린트에 2×3 스프라이트).
- 월드 배치 (복원 전 `FacilitySpawner.cs:161` 기준): `CellToWorld(anchor)` 직접 사용, 수평 shift 없음 — 앵커 다이아몬드의 bottom vertex 가 이미 푸트프린트 다이아몬드의 수평 중앙이므로.

이 규약이 필요하다고 느낀다면 당신은 QV-아카이브 코드를 편집 중. 멈추고 TopDown 카운터파트가 올바른 대상인지 재확인할 것.

## 빠른 참조 표

| 항목 | TopDown (Rectangle) — 현행 | QV (Isometric) — 아카이브 |
|------|------------------------------|----------------------------|
| `cellSize` | `(1, 1, 0)` | `(1, 0.5, 0)` |
| `CellToWorld(cell)` 반환 | 정사각 셀의 bottom-LEFT 모서리 | 다이아몬드 셀의 bottom VERTEX |
| 푸트프린트 앵커 셀 | bottom-left 타일 | 전면 다이아몬드 |
| 스프라이트 pivot (Unity) | `(0.5, 0)` — bottom-center | `(0.5, 0)` — bottom-center |
| 스프라이트 픽셀 너비 | `widthTiles × 64` | `widthTiles × 64` |
| 스프라이트 픽셀 높이 | `depthTiles × 64` (확장 없음) | `depthTiles × 64` **+** 지붕 선택적 높이 확장 |
| 스폰 시 월드 X shift | `+ width × cellSize.x × 0.5` | shift 없음 (꼭지점이 이미 중앙) |
| 스폰 시 월드 Y shift | `0` (pivot 이 바닥) | `0` |

## 코드에서의 시행 위치

- `FS1/Assets/Scripts/Game/World/FacilitySpawner.cs` — TopDown: 직접 CellToWorld + width 기반 x 중앙 shift.
- `FS1/Assets/Scripts/Game/World/FacilitySpawnerQV.cs` — QV 아카이브: iso 다이아몬드 vertex 앵커.
- `FS1/Assets/Scripts/Game/World/IslandObjectSpawner.cs` — 스폰 오브젝트 (나무, 돌, 덤불) 에 동일 TopDown 패턴.
- `FS1/Assets/Scripts/Game/World/PassabilityManager.cs` — 위 규약에 따른 점유 셀 세트 소비.

## 관련 문서
- `.claude/memory/facility_sprite_prompt_template.md` — 시설 스프라이트 AI 프롬프트 템플릿
- `.claude/memory/ai_image_postprocessing.md` — 알파 스트리핑, 크롭/fit, 푸트프린트 추정 기술
- `.claude/memory/tile_grid_system.md` — 전체 타일/그리드 스펙
- `.omc/plans/topdown-restoration-plan.md` — 아키텍처 결정 컨텍스트
