---
name: Go 서버
description: go/ 서버 개요 — 참조 문서, old_go, 폴더 상태
type: project
---

# Go 서버 (go/)

## 참조 문서

- `go/ADAPTED_FOLDERS.md` — 적응된 5개 폴더 구조 문서
- `go/mysql_schema.md` — 최종 MySQL 스키마 (마이그레이션 결과). DB 작업 시 참조
- `.claude/memory/codegen.md` — Codegen 파이프라인 상세 (스키마, 템플릿, 생성 방식)
- `.claude/memory/go_legacy_reference.md` — **필수**: japchae(구 프로젝트)와 FS1 차이점. old_go 작업 또는 레거시 주석 코드 복원 전 반드시 읽기
- `.claude/memory/go_legacy_restoration.md` — 레거시 주석 코드 복원 권장 방식 (diff 최소화, 호출부 보존, 내부 주석)

## old_go/ — 이전 프로젝트 레퍼런스

**위치**: `C:/work/fs1_claude/old_go/` (git-ignored, 참조 전용)

이전 프로젝트(japchae) Go 소스 — `go/`와 동일한 구조이나 모듈명이 `japchae`.
주석 처리된 코드 복원 시 필요한 헬퍼 함수나 패턴 참조용.

주요 참조 파일:
- `old_go/cms/support_item.go` — `IsUniqueType`, `IsVaultType`, `IsSimpleUniqueItemOpt`, `GetTimeContractDurationSec`, `GetItemMaxAmount`, `CanIncItemAmount`, `CanDecItemAmount`, equip slot helpers
- `old_go/cms/support.go` — 일반 CMS 헬퍼
- `old_go/cms/support_adv.go`, `support_hunt.go`, `support_track.go` 등 — 도메인별 헬퍼

**복사 시 주의**: 모듈 임포트 `japchae/` → `fs1/` 변경, 임포트에 `.go` 확장자 있으면 제거.

## 폴더 상태

구 프로젝트(japchae)에서 이전된 파일 포함. go.mod 모듈명 `japchae`→`fs1` 변경 완료.

**적응 완료:**
- `cms/`, `cmstool/`, `codegen/`, `proto/`, `runner/`

**lobbyd 컴파일: 성공 (2026-03-27)**
- 구 프로젝트 CMS/Proto 참조가 있는 ~200개 파일은 `/* */`로 블록 주석 처리
- 대상: genv/, wdb/, route/, world/, social/, session/, wredis/, aid/, prom/, gm/, hack/ 등
- `// FS1:` 마커로 검색 가능. 새 기능 구현 시 복원/재작성 참조

**정리 필요:**
- `botm/`, `botv/`, `common/`, `config/`, `etcd/`, `excel/`, `jcvm/`, `log/`, `metrics/`, `mig/`, `pushd/`, `rif/`, `serr/`

## 폴더 구조

| 폴더 | 설명 |
|------|------|
| `lobbyd/` | 메인 게임 서버 |
| `cms/` | CMS (기획 데이터) |
| `cmstool/` | CMS Excel→CSV 툴 |
| `codegen/` | 코드 자동 생성 |
| `common/` | 공통 라이브러리 |
| `proto/` | 프로토콜 정의 |
| `runner/` | 서버 런처 |
| `botm/`, `botv/` | 봇 |
| `excel/` | Excel 처리 |
