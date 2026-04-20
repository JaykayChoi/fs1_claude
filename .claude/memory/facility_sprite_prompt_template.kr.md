---
name: Facility Sprite Prompt Template
description: TopDown 시설 스프라이트용 AI 이미지 생성 프롬프트 템플릿. 유저가 신규 건물/구조물 스프라이트 요청 시 사용.
type: reference
---

# 시설 스프라이트 프롬프트 템플릿 (TopDown)

FS1 TopDown 게임 스타일에 맞는 시설 스프라이트를 생성하는 검증된 프롬프트 템플릿입니다. 먼저 시도한 "strict 90° 지붕만" 변형이 천장만 나오는 실패를 겪은 뒤 2026-04-19에 유저가 확정한 프롬프트입니다.

## 사용 시점
- 유저가 신규 시설/건물 스프라이트 생성 요청 시 (오두막, 집, 코티지, 공장, 상점 등).
- 항상 확인: (1) 건물 종류/테마, (2) 타일 단위 푸트프린트(가로×세로), (3) 지붕/벽 색상 힌트, (4) 특수 요소(굴뚝, 차양, 간판).
- 이미지 해상도는 푸트프린트에서 도출: `이미지너비 = 가로타일수 × 64`, `이미지높이 = 세로타일수 × 64` (PPU=64).
- `--ar 3:4` 힌트는 실제 푸트프린트 비율이 3:4 일 때만 적용, 아니면 실 비율로 조정.

## 검증된 프롬프트 (슬롯은 `{BRACES}` 표기)

```
A cozy small wooden {BUILDING_TYPE} for a top-down 2D farming simulation game.

View:
Top-down 3/4 view (Stardew Valley style), slightly angled so the front wall and door are visible.
NOT a strict 90-degree top-down view.

Image size: exactly {WIDTH_PX}x{HEIGHT_PX} pixels ({ASPECT_HINT}).
The {BUILDING_TYPE} fills about 90% of the canvas, centered.

Design:
- Small rectangular {BUILDING_TYPE} (about {WIDTH_TILES} tiles wide × {DEPTH_TILES} tiles tall)
- Pitched roof with a visible ridge line
- Wooden shingles in {ROOF_PALETTE}
- Small chimney on the roof
- FRONT WALL is partially visible at the bottom
- A simple wooden door at the front center
- 1–2 small windows with shutters
- Optional small awning above the door
{EXTRA_FEATURES}

Style:
- Hand-painted 2D game asset
- Stardew Valley inspired cozy aesthetic
- Soft pastel colors
- Clean readable shapes, slightly stylized proportions
- NOT pixel art, NOT realistic

Lighting:
- Soft directional light from top-left
- Gentle shadow under the roof eaves

Background:
- Solid pure WHITE (#FFFFFF) background, completely uniform
- Absolutely no environment, no ground, no grass, no path, no shadow on the ground
- DO NOT attempt transparent / alpha — produce solid white instead (alpha will be added in post-processing)

CRITICAL:
- Must show both roof AND front wall
- Slight perspective tilt only (no extreme angle)
- No full top-down roof-only view
- No isometric grid
```

## 슬롯 채움 가이드

| 슬롯 | 채우는 법 | 예시 |
|------|-----------|------|
| `{BUILDING_TYPE}` | hut, cabin, cottage, farmhouse, barn, shed, shop, workshop, windmill | "hut" |
| `{WIDTH_PX}` | `widthTiles * 64` | `192` (3타일) |
| `{HEIGHT_PX}` | `depthTiles * 64` | `256` (4타일) |
| `{ASPECT_HINT}` | 비율 텍스트 힌트 | "portrait 3:4", "landscape 5:3", "square 2:2" |
| `{WIDTH_TILES}` | 푸트프린트 가로 | `3` |
| `{DEPTH_TILES}` | 푸트프린트 세로 | `4` |
| `{ROOF_PALETTE}` | 용도별 톤 | "warm honey-brown or soft terracotta" (기본), "mossy green" (산림), "slate gray" (석조 공방), "cream and blue" (해안) |
| `{EXTRA_FEATURES}` | 필요 시 한 줄 불릿 | "- Small sign by the door", "- Water barrel beside the wall", "- Smoke rising from chimney" |

## 검증된 예시

| 날짜 | 대상 | 슬롯 값 | 결과 |
|------|------|---------|------|
| 2026-04-19 | 소형 오두막 3×4 | hut / 192×256 / portrait 3:4 / 3 / 4 / warm honey-brown | `reference/260419/Facility_House_1_need_crop.png` → `FS1/Assets/Resources/Art/Facility/Facility_Hut_1.png` 로 크롭 |

## 실패 변형 (사용 금지)

- **순수 90° 오버헤드 "지붕만"** — 문/창문 없는 완전 항공뷰 지붕, 건물이 아니라 맵 타일처럼 보임. 2026-04-19 유저 거부.
- **"3/4 view" 키워드 단독** ("slightly angled so the front wall and door are visible" 수식어 없이) → AI가 완전 isometric quarter-view 로 표류.
- **"farm-sim" 단독 언급** ("top-down 2D" 수식어 없이) → AI가 빈번히 Stardew isometric 건물 룩으로 기본 표류. 두 수식어는 반드시 함께 유지.

## 생성 후 후처리

전체 기술 카탈로그(알파 스트리핑, 타이트 크롭, fit-and-place, 푸트프린트 추정)는 `.claude/memory/ai_image_postprocessing.md` 참조. 요약 체크리스트:

1. 프로비넌스용으로 `reference/<YYMMDD>/` 폴더에 **다운로드**.
2. **배경 제거** — AI 는 알파를 생성 못함, 이미지는 흰색(또는 채색 비네트) 배경으로 도착. 단색 흰색에는 `tools/python/strip_and_fit_facility.py --bg-mode solid-color`, 채색 배경에는 `--bg-mode dark-vignette` 사용.
3. 같은 스크립트로 타겟 픽셀 크기에 **맞춤(fit)**: `--width WIDTH_PX --height HEIGHT_PX`. 타이트 크롭 + 비율 보존 + 바닥 중앙 정렬(pivot 규약) 자동 처리.
4. `FS1/Assets/Resources/Art/Facility/Facility_{Name}_1.png` 에 **배치**, 기존 `Facility_<Name>_<Variant>.png` 네이밍 규칙 준수.
5. **앵커**: `.claude/memory/facility_anchor_convention.md` 참조 — pivot `(0.5, 0)` (bottom-center), **푸트프린트(충돌)는 통상 스프라이트 bounds 보다 작음** (지붕 피크가 푸트프린트 위로 확장, 전면 장식은 아래로 확장 가능). 실제 벽 베이스를 확인해 푸트프린트 셀 결정.
6. `FS1/Assets/CmsRawData/Facility.csv` 에 **등록**, `Width × Height` = 푸트프린트 셀 (= 충돌). CMS 에 별도 스프라이트 크기 컬럼 없음; 스프라이트 PNG 치수는 에셋 파일에서 파생되며, 지붕 피크가 푸트프린트 위로 확장되면 `Width*64 × Height*64` 초과 가능.

## 관련 문서
- `.claude/memory/ai_image_postprocessing.md` — 알파 스트리핑, 크롭/fit, 푸트프린트 추정 기술
- `.claude/memory/facility_anchor_convention.md` — TopDown 사각 그리드 pivot / CellToWorld 배치 규칙 (스프라이트 vs 푸트프린트 분리 포함)
- `.claude/memory/tile_grid_system.md` — 전체 타일/그리드 스펙
- `.claude/memory/art.md` — 전반적 아트 방향과 파이프라인
