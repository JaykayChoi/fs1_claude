# FS1 Project Memory Index

> 이 프로젝트는 내부 메모리를 사용합니다: `.claude/memory/`

## 작업별 필수 읽기

클라이언트(FS1/) 작업 시 반드시 읽을 것:
- [unity_client.md](unity_client.md)

서버(go/) 작업 시 반드시 읽을 것:
- [go_server.md](go_server.md)

## Project

- [project_rules.md](project_rules.md) — 핵심 규칙은 CLAUDE.md에 통합됨, 상세 배경만 보관
- [game_concept.md](game_concept.md) — 게임 컨셉 요약 (장르, 핵심 시스템, 세계관)

## Server (go/)

- [go_server.md](go_server.md) — Go 서버 코딩 컨벤션 및 아키텍처 규칙
- [go_folder_status.md](go_folder_status.md) — go/ 하위 폴더별 작업 상태 (수정 완료 vs 정리 필요)
- `go/ADAPTED_FOLDERS.md` — 수정 완료 5개 폴더(cms,cmstool,codegen,proto,runner) 구조 문서

## Feedback

- [gen_files_rule.md](gen_files_rule.md) — *_gen.go 자동 생성 파일 직접 수정 금지 규칙
- [feedback_no_mod_tidy.md](feedback_no_mod_tidy.md) — go mod tidy 등 의존성 변경 명령 무단 실행 금지
- [feedback_memory_linkage.md](feedback_memory_linkage.md) — 새 파일 생성 시 MEMORY.md 연결점 필수

## Client (FS1/)

- [unity_client.md](unity_client.md) — MVVM 아키텍처, VContainer, UI Toolkit, 구현 파이프라인
