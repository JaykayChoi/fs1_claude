---
name: 아트 규칙
description: FS1 아트 스타일, 스프라이트 사양, 에셋 파이프라인, 참조
type: reference
---

# 아트 규칙

## 아트 스타일

- **뷰**: 2D 탑다운 + pseudo-3D (3/4 뷰) — 건물은 지붕 + 정면벽이 약간의 틸트로 함께 보임; 지면은 평면 사각 그리드
- **레퍼런스 게임**: Stardew Valley, Hay Day — 아늑한 탑다운 농장 시뮬
- **톤**: 귀여운, 핸드페인팅, 부드러운 파스텔 색상
- **아카이브 쿼터뷰**: 이전 isometric 다이아몬드 그리드 스타일은 `*QV.cs` 접미사 + `MainSceneQV.unity` 전용으로만 보존. 신규 에셋을 QV 스타일로 작업 금지. 전환 이력은 `.omc/plans/topdown-restoration-plan.md` 참조.

## 타일 사양

- 타일: 64x64 px, PPU=64 (1타일 = 1 Unity 유닛)
- 그리드: **아이소메트릭 다이아몬드 그리드** (cellSize 1 × 0.5, 2:1 비율)
- 전체 사양: `tile_grid_system.kr.md` (프로젝트 루트)

## 캐릭터 사양

- 스프라이트 시트: 캐릭터당 1장
- 프레임 크기: 150x162 px, PPU=200
- Mari 시트: 750x648 (5열 x 4행, 19프레임)
- 애니메이션 순서: idle(3) → walk(6) → walk_back(6) → touch(4)

## 시설물/오브젝트 사양

- 모든 시설물: **NxM 타일** 단위, 스프라이트 픽셀 크기 = `widthTiles × 64` × `depthTiles × 64`
- **TopDown (현행):** 스프라이트가 푸트프린트를 정확히 채움 — 푸트프린트 위쪽 높이 확장 없음. 3/4 틸트는 아트워크 자체에 녹여 표현 (스프라이트 바닥 가장자리에 정면벽 노출).
- **앵커**: pivot `(0.5, 0)` (bottom-center), 푸트프린트 바닥 행 중앙에 정렬. 전체 규약: [facility_anchor_convention.md](facility_anchor_convention.md).
- **Y-sort**: pivot y 가 큰 건물(화면 위쪽) 뒤로 캐릭터가 지나감.
- **QV 아카이브**: `facility_anchor_convention.md` 의 레거시 isometric 규칙(다이아몬드 그리드 + 높이 확장 스프라이트) 참조. 신규 아트에는 사용 금지.
- **신규 시설 스프라이트용 AI 프롬프트 템플릿**: [facility_sprite_prompt_template.md](facility_sprite_prompt_template.md)

## 섬 아트 파이프라인 (AI 생성)

2단계 AI 보조 파이프라인:

1. **레퍼런스 아트맵**: AI가 쿼터뷰(isometric) 구도로 구성된 디테일한 섬 일러스트 생성 (인게임 직접 사용 아님)
   - 지형 다양성, 나무/바위 배치, 고도, 길, NPC 정착지 표현
   - `reference/stardew_valley/`는 **레거시 탑다운 참조** — 뷰 스타일이 아닌 기능 기법(투명 가려짐 등) 참조용으로만 유지
2. **Claude 분석 → 특성 맵**: Claude가 아트를 분석하여 영역 유형, 오브젝트 밀도, 고도 추출
3. **프로시저럴 생성**: 코드가 특성 맵 기반으로 타일 변형 + 오브젝트 스폰

### 지면 타일
자연스러운 다양성을 위해 지형 유형별 여러 변형 (15+ 지형 유형). 전체 사양: `tile_grid_system.kr.md`

### 제거 가능 오브젝트 (시설 시스템)
나무, 돌, 덤불, 잡초는 지면 타일 위에 **시설(Facility)**로 배치 (별도 GameObject가 아님).
- 기존 시설 시스템 활용: 바닥점유/스프라이트 분리, HP, 도구 상호작용
- 도구(도끼, 곡괭이, 낫)로 제거 → 평지 → 건물 건설 가능
- 스폰 밀도는 영역별 차이 (숲 40-60%, 초원 10-20%)
- 비어있는 타일에서 시간이 지나면 재생 가능

### 나무 스프라이트 크기

| 나무 종류 | 가로 | 세로 | 비고 |
|---|---|---|---|
| 야자수 | 192 px | 가변 | 타이트 크롭, 높이는 디자인에 따라 다름 |
| 활엽수 | 192 px | 가변 | 타이트 크롭, 높이는 디자인에 따라 다름 |
| 침엽수 | 128 px | 가변 | 좁은 실루엣, 타이트 크롭 |

- 가로는 종류별 고정, 세로는 제한 없음 (내용에 맞게 타이트 크롭)
- 모든 오브젝트 스프라이트는 투명 처리 완료 (흰 배경 제거)

### 고도
4단계 (0=해변, 1=해안, 2=밀림/초원, 3=암석). 경계에 경사 타일 자동 배치. 캐릭터 점프 불가.

## 에셋 폴더 구조

```
FS1/Assets/Resources/Art/
├── UI/
│   ├── Icons/          # HUD 버튼 아이콘 (unfold, event, mail, inven, extra-menu, construct)
│   └── Backgrounds/    # UI 배경 이미지
├── Items/              # 재화/아이템 아이콘 (gold, diamond, pop)
├── Facility/           # 시설물 & 월드 오브젝트 스프라이트
├── Objects/            # 기타 오브젝트 스프라이트
├── Map/                # 맵 관련 에셋
├── Sections/           # 섹션/지역 에셋
├── Tiles/              # 지면 타일 스프라이트
└── Characters/         # 캐릭터 스프라이트 시트
```

- **UI/Icons/**: HUD 우상단·우하단 버튼용 이미지 에셋
- **Items/**: HUD 좌상단 재화 행에 사용하는 재화 아이콘
- **Facility/**: 시설 스프라이트 (NxM 타일 푸트프린트, AI 생성, `ai_image_processing.md` 기준 처리)

## 에셋 출처

- **원본 에셋**: `reference/nami/art_from_unity/` (이전 프로젝트의 아이소메트릭 쿼터뷰 스프라이트)
- **현재 뷰 정책(쿼터뷰 isometric)과 이미 일치** — 변환 불필요, 그대로 사용 가능
