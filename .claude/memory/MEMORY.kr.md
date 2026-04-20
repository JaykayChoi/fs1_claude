# FS1 프로젝트 메모리 인덱스

> 이 프로젝트는 내부 메모리 사용: `.claude/memory/`

## 메모리 관리 규칙

1. **MEMORY.md 는 최상위 허브만 등록** — `go.md`, `client.md`, `game_concept.md` 같은 카테고리 문서만 링크
2. **서브 토픽은 허브 문서에 링크** — `codegen.md`, `mysql_schema.md` 등은 `go.md` 나 `client.md` 의 참조 섹션에, 여기 아님
3. **프로젝트 내 참조 문서도 같은 규칙** — `go/mysql_schema.md` 같은 프로젝트 문서는 `go.md`/`client.md` 에서 링크
4. **새 메모리 파일 생성 시** — 관련 카테고리 허브(go.md/client.md)를 먼저 읽고, 허브의 참조 섹션에 링크 추가. 최상위 카테고리일 때만 MEMORY.md 에 추가
5. **기록 위치 결정 시** — `.claude/memory/` 만이 아니라 허브에서 링크된 프로젝트 문서(go/CODE.md, go/ADAPTED_FOLDERS.md, FS1/CLIENT_ARCHITECTURE.md 등)도 함께 확인하여 중복 방지 및 적절한 위치 선택
6. **언어 규칙 (모든 편집에 적용, 신규 파일에만 아님)** — 모든 `.md` 메모리 파일은 영어로 작성. 항상 대응 `.kr.md` 번역본을 함께 생성/갱신. 기존 파일의 인라인 편집에도 동일하게 적용. **예외:** `.omc/specs/`, `.omc/plans/`, `.omc/drafts/`, `.omc/logs/`, `.omc/research/`, `.omc/tmp/`, 그리고 `fs1_design_docs/**` 하위 파일은 `.kr.md` 쌍이 필요하지 않음 (단기 워크플로우 아티팩트 또는 외부 관리 서브모듈). `fs1_design_docs/**` 파일은 **한국어**로 작성하는 기획 문서 — 영어 번역 금지, `.kr.md` 불필요.

## 작업별 필수 읽기

- 클라이언트 (FS1/) 작업 → [client.md](client.md)
- 서버 (go/) 작업 → [go.md](go.md)

## 프로젝트

- [game_concept.md](game_concept.md) — 게임 컨셉 요약 (장르, 핵심 시스템, 세계관)
- [art.md](art.md) — 아트 파이프라인 규칙, 스프라이트 변환 방법, 에셋 참조
- [tile_grid_system.md](tile_grid_system.md) — 타일/그리드 스펙, 섬 디자인, 통행성, Y-sort, 오브젝트
- [TODO.md](TODO.md) — 활성 TODO 리스트. 완료 항목은 체크하지 않고 삭제.
- [graphify_update_rule.md](graphify_update_rule.md) — 그래프 재빌드/업데이트 방법. 사용자가 그래프 업데이트를 명시적으로 요청할 때만 읽기.
