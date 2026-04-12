---
name: 그라운드 맵 시스템
description: 그라운드 맵 이미지 변경 또는 맵 크기 조정 방법 — 섹션 기반 스프라이트 렌더링 시스템
type: reference
---

# 그라운드 맵 시스템

지면 비주얼은 하나의 사전 렌더링된 이미지를 4x4=16개 섹션으로 분할하여 사용하며, 타일 기반 렌더링을 대체합니다.

## 아키텍처

- **비주얼 레이어**: `IslandSectionRenderer.cs` — `Resources/Art/Sections/`에서 16개 섹션 스프라이트 로드
- **데이터 레이어**: `IslandTilemapBuilder.cs` — 사전 파싱된 패서빌리티 JSON 로드
- **토글**: `IslandTilemapBuilder.useSectionRendering` — `true` = 섹션 스프라이트, `false` = 기존 타일 방식 폴백
- **패서빌리티**: `PassabilityManager.cs` — JSON 데이터 기반으로 Water/DeepWater/Cliff 타일 차단

## 그라운드 맵 이미지 변경 방법

### 1단계: 이미지 준비
- 맵 이미지 생성 또는 편집 (해상도 자유, 큰 것이 품질에 유리)
- 스타일: 핸드페인트 일러스트, 픽셀아트 아님
- 내용: 지형만 (초원, 모래, 물) — 나무, 건물, 오브젝트 없음
- 필요시 Upscayl 등으로 업스케일

### 2단계: 16개 섹션으로 분할
Python 스크립트로 4x4 분할 (Y축 반전 처리 포함)

### 3단계: 패서빌리티 JSON 생성
새 맵 이미지에서 패서빌리티 데이터를 파싱. 빌드에 큰 이미지 포함 불필요.
```bash
/c/Python314/python tools/python/generate_passability.py \
    reference/260409/NEW_MAP.png \
    192 192 \
    FS1/Assets/Resources/Data/passability.json
```

### 4단계: 섹션 텍스처 임포트 설정
Sprite 타입, Bilinear 필터, 비압축, MaxSize=2048

### 5단계: 리프레시 및 테스트

## 맵 크기 변경 방법

islandWidth/islandHeight 값 변경. 이미지는 그대로, 타일 그리드 수만 변경.

- **큰 맵** (128→192): 섬이 크게 보임, 타일당 px 감소 (흐릿할 수 있음)
- **작은 맵** (128→96): 섬이 작게 보임, 타일당 px 증가 (선명)
- PPU 자동 계산, **패서빌리티 JSON 재생성 필수** (새 그리드 크기로)
- 카메라 배경색: RGB(17, 55, 88)

## 현재 값 (2026-04-12 기준)

| 항목 | 값 |
|------|-----|
| 그라운드 맵 소스 | `reference/260409/map_v4_v2.png` (8192×8192, Upscayl 처리) |
| 패서빌리티 데이터 | `Resources/Data/passability.json` (192×192 그리드, ~200KB) |
| 맵 크기 | 192×192 타일 |
| 섹션 그리드 | 4×4 = 16개 |
| 섹션 해상도 | 2048×2048 px |
| 카메라 배경색 | RGB(17, 55, 88) |
| 오브젝트 스포너 | 비활성화 |

## 시행착오 (Implementation Gotchas)

### 패서빌리티 JSON Y축 반전
- 타일 y=0은 맵 **하단**(남쪽)이지만, 이미지 y=0은 **상단**
- 이미지 픽셀 샘플링 시 **반드시 Y 반전**: `sy = (target_h - 1 - y) * scale`
- 반전 없으면 패서빌리티가 상하 뒤집혀서 육지에서 막히고 바다로 들어가짐

### 페인팅 맵 색상 분류
- 팔레트 기반 최근접 색상 매칭은 페인팅 스타일 맵의 그라데이션 경계에서 실패
- **HSV 기반 분류 사용**: 녹색 색상 → 초원, 청록 색상 → 물, 따뜻한 색상 → 모래, 어두운 → 깊은 바다
- `generate_passability.py`는 HSV 분류 사용 (ZoneMapParser 팔레트 아님)

### 패서빌리티 vs 비주얼 불일치
- 패서빌리티 그리드는 원본 맵 이미지(map_v4, 2048×2048)에서 파싱
- 비주얼 섹션은 업스케일 버전(map_v4_v2, 8192×8192)에서 분할
- 맵 이미지 변경 시 **passability.json 재생성 필수**

## 백업

| 폴더 | 내용 |
|------|------|
| `backup/tile-based-ground-tiles/` | 이전 64x64 타일 이미지 |
| `backup/old-zone-maps/` | map_v1.png, map_v4.png, zone-map.png (이전 존맵 텍스처) |
