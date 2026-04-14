---
name: Go 서버
description: go/ 서버 전체 정보 — 컨벤션, 아키텍처, DB 규칙, 작업 규칙, 폴더 상태
type: project
---

# Go 서버 (go/)

> 상세: `go/CODE.md`, `go/README.md`

## 작업 규칙

- `*_gen.go` 파일 직접 수정 금지 (codegen이 덮어씌움). 에러 시 참조하는 쪽을 수정하거나 codegen 스키마 수정 후 재실행
- `go mod tidy`, `go get` 등 go.mod/go.sum 변경 명령은 사전 허락 없이 실행 금지. 컴파일은 `go build`만 사용
- "디비 스키마 정리해줘" 요청 시 `go/mig/migrations/` 파일을 파일명 오름차순으로 읽고 Up만 적용하여 `go/mysql_schema.md` 업데이트. 마지막 마이그레이션 파일명 기록

## 참고 문서

- `go/ADAPTED_FOLDERS.md` — 수정 완료 5개 폴더(cms,cmstool,codegen,proto,runner) 구조 문서
- `go/mysql_schema.md` — MySQL 최종 스키마 (마이그레이션 결과). DB 작업 시 참조
- `.claude/memory/codegen.md` — Codegen 파이프라인 상세 (스키마, 템플릿, 생성 방법)
- `.claude/memory/go_legacy_reference.md` — **필독**: 이전 프로젝트(japchae)와 FS1 차이점. old_go/레거시 코드 복원 시 반드시 참조

## 폴더 상태

이전 프로젝트(japchae)에서 파일을 가져온 것들이 섞여 있음. go.mod 모듈명 `japchae`→`fs1` 변경 완료.

**수정 완료:**
- `cms/`, `cmstool/`, `codegen/`, `proto/`, `runner/`

**lobbyd 컴파일: 성공 (2026-03-27)**
- 이전 프로젝트 CMS/Proto 참조 코드 ~200개 파일을 `/* */` 블록 주석 처리
- 대상: genv/, wdb/, route/, world/, social/, session/, wredis/, aid/, prom/, gm/, hack/ 등
- `// FS1:` 마커로 검색 가능. 새 기능 구현 시 참고하여 복원/재작성

**정리 필요:**
- `botm/`, `botv/`, `common/`, `config/`, `etcd/`, `excel/`, `jcvm/`, `log/`, `metrics/`, `mig/`, `pushd/`, `rif/`, `serr/`

## 폴더 구조

| 폴더 | 설명 |
|------|------|
| `lobbyd/` | 메인 게임 서버 |
| `cms/` | CMS (기획 데이터) |
| `cmstool/` | CMS 엑셀→CSV 도구 |
| `codegen/` | 코드 자동 생성 |
| `common/` | 공통 라이브러리 |
| `proto/` | 프로토콜 정의 |
| `runner/` | 서버 런처 |
| `botm/`, `botv/` | 봇 |
| `excel/` | 엑셀 처리 |

## 코딩 스타일

### 네이밍
- 파일명: `snake_case`
- interface: `i/I + CamelCase`, enum: `e/E + CamelCase`, 타입: `f/F + CamelCase`
- 전역 변수: `g/G + CamelCase` (패키지로 묶으면 G 생략)
- 전역 함수/상수: `CamelCase`, 지역 변수/함수: `camelCase`
- 멤버 함수 내 self: `this`

### 에러
- 소문자 시작, 래핑: `fmt.Errorf("cannot make X: %w", err)`

### 로깅
- zapper (JSON), 메시지 대문자 시작, 키 `CamelCase`

## API 코딩 플로우

1. 패킷 읽기 + 검증
2. 세션 읽기 + 상태 검증 (`session.Default(c)`)
3. DB 저장 (세션 건드리지 말 것)
4. 세션 저장
5. 패킷 전송

## Store & Cache 패턴

- `session.FSession` → `genv.FStore` (플레이어 전체 게임 데이터 캐시)
- Store 신규 필드는 반드시 **포인터** 타입
- `status` API: nil이면 DB에서 로드, 아니면 캐시 반환
- status 외 API: nil이면 `CodeInvalidState` (클라이언트가 status 먼저 호출해야 함)

## DB 규칙

- 테이블: 복수형 + snake_case (예: `accounts`, `heroes`). user_/player_ 접두사 금지
- 컬럼 접미사: `_id`(ID), `_no`(CMS 타입), `_dt`(datetime), `_sec`(초), `_ms`(밀리초)
- DB 함수: `ModifySingle`(1행), `ModifyN`(N행), `Modify`(무관)
- 시간: 서버/DB 로컬 타임존(`loc=Local`), 한국(`Asia/Seoul`). 클라이언트 통신은 Unix epoch(`_us`, `_um`). `dbe.UnixSecNow()` 사용
- 트랜잭션 잠금 순서: accounts → guests → users → vaults → items → mails → shops → heroes → mates → equips → jobs → quests (전체는 go/CODE.md 참조)
