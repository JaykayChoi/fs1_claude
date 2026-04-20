---
name: AI Image Post-Processing
description: AI 생성 게임 에셋 이미지(단색 배경)를 푸트프린트/pivot 규약에 맞춘 게임 레디 투명 PNG 스프라이트로 변환하는 기술과 도구.
type: reference
---

# AI 이미지 후처리 (게임 에셋용)

AI 이미지 생성기 (ChatGPT / Gemini / Midjourney / DALL-E / Stable Diffusion) 는 알파 채널이 있는 PNG 를 생성할 수 없습니다. 모든 생성 이미지는 단색 또는 채색 배경 위에 불투명 RGB 로 도착합니다. 이 문서는 이들을 우리 푸트프린트/pivot 규약에 맞는 게임 레디 스프라이트로 변환하는 파이프라인을 정리합니다.

## 파이프라인 개요

```
 AI 이미지 (불투명 RGB)
         │
         ▼
┌──────────────────────┐
│  1. 배경 스트립      │  단색 flood fill 또는 HSV-value 마스크
└──────────────────────┘
         │
         ▼
┌──────────────────────┐
│  2. 마스크 정리      │  largest component, 내부 구멍 메우기
└──────────────────────┘
         │
         ▼
┌──────────────────────┐
│  3. 타이트 크롭      │  불투명 픽셀의 바운딩 박스로 축소
└──────────────────────┘
         │
         ▼
┌──────────────────────┐
│  4. 캔버스 맞춤(fit) │  비율 보존, 하단 중앙 정렬
└──────────────────────┘
         │
         ▼
┌──────────────────────┐
│  5. 푸트프린트 추정  │  (선택) CMS 데이터용 벽 베이스 행 감지
└──────────────────────┘
         │
         ▼
  RGBA PNG + 푸트프린트 메타데이터
```

## 이 저장소의 도구

- **`tools/python/strip_and_fit_facility.py`** — 1~4단계를 한 명령으로 실행. `--bg-mode solid-color` 와 `--bg-mode dark-vignette` 지원.
- **`tools/python/process_facility_sprite.py`** — (선택적 레거시 헬퍼; 추후 `strip_and_fit_facility.py` 에 통합 가능).

## 1단계 — 배경 스트립

### 프롬프트에서 어떻게 요청했는지에 따라 모드 선택

**`--bg-mode solid-color`** — 신규 생성에 권장.
- AI 프롬프트에 `Solid pure WHITE (#FFFFFF) background, completely uniform` 포함.
- 스크립트가 4개 모서리 픽셀을 샘플링해 평균 → 감지된 배경색. 이후 모서리에서 RGB 거리 허용치(`--bg-tolerance`, 기본 30) 내로 flood-fill.
- **모서리에서만 flood-fill** (전역 threshold 아님) 하므로 건물 **내부**의 순백 패치(창문, 간판, 셔터, 굴뚝 상단)는 보호 — 가장자리와 연결되지 않으므로.
- 어떤 균일 배경색에도 동작 (흰색, 연회색, 크로마 키 그린 등) — 실행 시 매번 모서리 샘플링.

**`--bg-mode dark-vignette`** — 레거시 / 구(舊) 채색 배경 폴백.
- HSV Value + Saturation 임계치 (`--v-min`, `--s-min`) 로 밝은 건물과 어두운 채색 배경 구분.
- 덜 신뢰성 — 건물의 어두운 그림자를 잘라내거나 배경의 밝은 부분을 놓칠 수 있음.
- 소스가 그라데이션/채색 배경이고 재생성 불가능한 경우에만 사용.

### 프롬프트 측 가이드

AI 에 신규 시설 에셋 요청 시:
- **항상** `Solid pure WHITE (#FFFFFF) background, completely uniform` 요청.
- 명시: `DO NOT attempt transparent / alpha — produce solid white instead`.
- 네거티브 프롬프트: `gradient background, vignette, painted scene, shadows on ground, grass, path, environment`.
- 완전한 검증된 프롬프트는 `facility_sprite_prompt_template.md` 참조.

## 2단계 — 마스크 정리

초기 전경 마스크 뒤에 적용하는 2가지 표준 연산:

### 가장 큰 연결 컴포넌트만 유지
반복 4-이웃 flood fill 로 모든 연결 컴포넌트 탐색, 가장 큰 것만 보존. 떠돌이 섬 제거 (AI 가 간혹 주 subject 에서 떨어진 곳에 작은 장식 반짝임, 떠돌이 풀잎, 서명 글리프 등을 추가).

### 내부 구멍 메우기
모든 배경 픽셀을 가장자리에서 flood-fill → 도달 못한 곳은 내부 구멍 → 전경으로 설정. rembg / flood-fill 이 합법적 밝은 패치(창유리, 밝은 지붕 타일) 내부로 과도하게 침투한 경우 복구.

## 3단계 — 타이트 크롭

```
alpha = output[:, :, 3]
ys, xs = where(alpha > threshold)
bbox = (ys.min(), ys.max(), xs.min(), xs.max())
cropped = output[bbox]
```

Threshold: 기본 `alpha > 10`. 희미한 anti-aliased 픽셀 헤일로 무시하려면 `> 128` 로 상향.

## 4단계 — 타겟 캔버스 맞춤

Pivot 정렬에 결정적. 규약 (`facility_anchor_convention.md` 참조):
- Pivot `(0.5, 0)` = 스프라이트의 bottom-center.
- Unity 가 `worldPos` 에 스프라이트 배치 시, 스프라이트 바닥 가장자리가 `worldPos.y` 와 정렬.
- 따라서 건물의 **전면 벽 베이스가 PNG 캔버스 바닥에 있어야** (또는 매우 근접).

### 알고리즘

```python
scale = min(target_w / content_w, target_h / content_h)   # 비율 보존, bounds 초과 업스케일 금지
new_w = round(content_w * scale)
new_h = round(content_h * scale)
canvas = new RGBA(target_w, target_h, alpha=0)
x = (target_w - new_w) // 2   # 수평 중앙
y = target_h - new_h           # 바닥 정렬 (pivot 위해 결정적)
canvas.paste(resized_content, (x, y))
```

### 알려진 실패 모드

- **바닥 패딩 침투**: 크롭된 내용의 바닥 근처에 떠돌이 희미 픽셀(그림자 흔적, 희미한 잔디)이 있으면 bbox 가 과도하게 확장되어 바닥 정렬 후 건물이 스프라이트 바닥 위로 뜸. 출력의 바닥 8행 `row fill%` 확인 — 40% 미만이면 알파 크롭 임계치 상향 (또는 더 엄격한 bg-mode).
- **비율 불일치**: AI 이미지 내용이 3:3.3 인데 타겟이 3:4 면, 리사이즈 후 상단에 빈 행 생김 (괜찮음 — 지붕 피크 부재 또는 빈 하늘 표현. 푸트프린트는 실제 내용 기준으로 추정).
- **프롬프트 무시하고 AI 가 환경 추가**: 생성 시 잔디/길이 하단에 번졌으면 건물 바닥 가장자리의 흰 배경이 여전히 보이면 flood-fill 로 제거됨 — 하지만 잔디가 건물 바닥 가장자리에 붙어 있으면 남음. 후처리보다 재생성이 안전.

## 5단계 — 푸트프린트 추정 (선택, 권장)

스프라이트의 픽셀 치수는 보통 실제 건물 푸트프린트를 초과:
- 지붕 피크가 푸트프린트 **위로** 확장 (상단 행이 sparse/투명).
- 전면 장식이 벽 베이스 **아래로** 확장 가능 (소규모 처마, 계단, 그림자).
- 수직 범위의 **중앙** 만 실제 벽 본체 = 푸트프린트의 지면 투영.

### 벽 베이스 감지 휴리스틱

행당 불투명 픽셀 수 계산 (`row_fill = count(alpha > 128, axis=1)`). **바닥에서 위로** 스캔:
1. `row_fill >= 0.80 * max(row_fill)` 인 첫 행 찾기 — 이것이 주 건물 본체의 바닥.
2. **상단에서** 같은 임계치로 첫 행 찾기 — 주 본체의 상단 (지붕은 이 행 위에서 시작).
3. 푸트프린트 높이(셀 단위) ≈ `(bottom_row - top_row) / 64` 를 가장 가까운 정수로.

너비는 열 방향 버전으로.

### FS1 실용 규칙

| 건물 가시 크기 (fit 후) | 권장 CMS Width × Height |
|--------------------------|--------------------------|
| 벽 본체 ≈ 스프라이트 전체 (95%+) | `Width × Height = sprite_tiles_W × sprite_tiles_H` |
| 벽 본체 ≈ 스프라이트의 70–85% (경사 지붕 건물의 통상) | **Height** 1타일 차감 (빠진 타일 = 푸트프린트 위의 지붕 피크). 예: 192×256 스프라이트 + 지붕 피크 → CMS `Width=3, Height=3`. |
| 벽 본체 < 스프라이트의 70% | **재생성** (푸트프린트 불일치가 보정 불가) |

**CMS 스키마 (`FS1/Assets/CmsRawData/Facility.csv`):** 배치 관련 컬럼은 `Width`, `Height`, `Sprite`, `IsPassable` 뿐. `Width × Height` 가 푸트프린트이자 충돌 영역 — 별도 "스프라이트 크기" 컬럼 없음. 스프라이트 PNG 픽셀 치수는 에셋 파일 자체에서 파생되며, 지붕 피크가 푸트프린트 위로 확장되는 건물에서 `Width*64 × Height*64` 초과 가능.

CSV 기록 예:
```
OID,No,ItemNo,FacilityType,Image,MaterialItemNos,MaterialItemQtys,Width,Height,Sprite,IsPassable
1,1,1000,House,,"(1)","",3,3,Facility_House_1,FALSE
```
`Facility_House_1.png` 가 디스크에 `192 × 256 px` 이지만 `Width=3, Height=3` 이 맞음 — 충돌은 하단 3×3 타일에만 적용되고, 스프라이트 상단 64 px 의 지붕 피크는 시각 전용 확장.

## 검증 체크리스트

시설 스프라이트 완료 표시 전:

- [ ] 출력이 정확히 `targetW × targetH` RGBA PNG
- [ ] 상단 좌/우 모서리 픽셀이 `alpha == 0`
- [ ] 바닥 행(들)이 높은 `row_fill%` (벽 베이스가 스프라이트 바닥과 일치) — pivot 정렬 위해 필수
- [ ] 떠돌이 섬 없음 (largest-component 단계 실행됨)
- [ ] 내부 구멍 없음 (fill-interior 단계 실행됨)
- [ ] 푸트프린트 셀 추정 완료 AND 스프라이트 치수와 분리하여 CMS 데이터에 기록됨
- [ ] Unity 가 파일 인식: `unity-cli refresh_unity --compile request` → 에러 0건
- [ ] Editor 내 배치 테스트에서 캐릭터가 건물 뒤로 이동 가능 (Y-sort) 하고 푸트프린트 셀에서 차단됨 (PassabilityManager)

## 문제 해결

| 증상 | 원인 | 해결 |
|------|------|------|
| 출력 전체가 99% 불투명 (모서리 포함) | 단색 flood fill 이 일치하는 모서리 색을 못 찾음 | 소스 모서리 픽셀 확인 — 흰색 아닐 가능성. 수동 샘플링 + `--bg-tolerance` 상향 또는 `dark-vignette` 모드 |
| 건물이 가장자리에서 잘림 | 소스 내용이 이미지 경계까지 번짐 | AI 프롬프트에 `building fills 80% of canvas, centered` 필요 — 재생성 |
| fit 후 스프라이트 바닥에 빈 행 | 소스 바닥의 떠돌이 희미 픽셀 | `--alpha-crop-threshold` 상향 (스크립트에 노출된 경우) OR fit 전에 바닥 N행 수동 클립 |
| 창유리 / 밝은 벽이 제거됨 | flood-fill 허용치 과도 또는 largest-component 가 내부 내용 제거 | `--bg-tolerance` 하향 OR `--keep-largest` 비활성화 + fill-interior-holes 에 의존 |
| "Editor 에선 되는데 게임에서 충돌 이상" | CSV 의 푸트프린트 정의가 실제 벽 영역과 불일치 | 푸트프린트 추정 재실행, CMS 데이터 갱신 |

## 관련 문서

- `tools/python/strip_and_fit_facility.py` — 후처리 스크립트
- `.claude/memory/facility_sprite_prompt_template.md` — 이 파이프라인에 투입되는 AI 프롬프트
- `.claude/memory/facility_anchor_convention.md` — pivot/푸트프린트/월드 배치 규약
- `.claude/memory/art.md` — 전반적 아트 규칙
- `.claude/memory/tile_grid_system.md` — 타일/그리드 스펙
