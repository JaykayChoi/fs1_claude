# FS1 Project Memory Index

> 이 프로젝트는 내부 메모리를 사용합니다: `.claude/memory/`

## 메모리 관리 규칙

1. **MEMORY.md는 최상위 허브만 등록** — `go.md`, `client.md`, `game_concept.md` 같은 카테고리 문서만 여기에 링크
2. **하위 주제는 허브 문서에 링크** — `codegen.md`, `mysql_schema.md` 등은 MEMORY.md가 아닌 `go.md` 또는 `client.md`의 참고 문서 섹션에 링크
3. **프로젝트 내 참고 문서도 동일** — `go/mysql_schema.md` 같은 프로젝트 문서도 `go.md`/`client.md`에 연결
4. **새 메모리 파일 생성 시** — 해당 카테고리 허브 문서(go.md/client.md)를 먼저 읽고, 참고 문서 섹션에 링크 추가. MEMORY.md에는 새 최상위 카테고리일 때만 추가
5. **기록 위치 판단 시** — `.claude/memory/` 안의 메모리 파일뿐 아니라, 허브에서 링크된 프로젝트 문서(go/CODE.md, go/ADAPTED_FOLDERS.md, FS1/CLIENT_ARCHITECTURE.md 등)도 읽어서 중복 여부와 적절한 위치를 판단할 것

## 작업별 필수 읽기

- 클라이언트(FS1/) 작업 → [client.md](client.md)
- 서버(go/) 작업 → [go.md](go.md)

## Project

- [game_concept.md](game_concept.md) — 게임 컨셉 요약 (장르, 핵심 시스템, 세계관)
