---
name: Go 서버
description: go/ 서버 개요 — 컨벤션, 아키텍처, DB 규칙, 작업 규칙, 폴더 상태
type: project
---

# Go 서버 (go/)

> 상세: `go/CODE.md`, `go/README.md`

## 작업 규칙

- "디비 스키마 정리해줘" 요청 시: `go/mig/migrations/` 파일들을 파일명 오름차순으로 읽고, Up만 적용해서 `go/mysql_schema.md`를 갱신. 마지막 마이그레이션 파일명 기록

## 참조 문서

- `go/ADAPTED_FOLDERS.md` — 적응된 5개 폴더 구조 문서
- `go/mysql_schema.md` — 최종 MySQL 스키마 (마이그레이션 결과)
- `.claude/memory/codegen.md` — Codegen 파이프라인 상세
- `.claude/memory/go_legacy_reference.md` — **필수**: japchae(구 프로젝트)와 FS1 차이점
- `.claude/memory/go_legacy_restoration.md` — 레거시 주석 코드 복원 권장 방식

## 폴더 상태

**lobbyd 컴파일: 성공 (2026-03-27)**
- 구 프로젝트 CMS/Proto 참조가 있는 ~200개 파일은 `/* */` 로 블록 주석 처리
- `// FS1:` 마커로 검색 가능

## 코딩 스타일

### 네이밍
- 파일명: `snake_case`
- 인터페이스: `i/I + CamelCase`, 열거형: `e/E + CamelCase`, 타입: `f/F + CamelCase`
- 전역 변수: `g/G + CamelCase`
- 전역 함수/상수: `CamelCase`, 지역 변수/함수: `camelCase`
- 멤버 함수 자기 참조: `this`

### 에러
- 소문자로 시작, 래핑: `fmt.Errorf("cannot make X: %w", err)`

### 로깅
- zapper (JSON), 메시지는 대문자로 시작, 키는 `CamelCase`

## API 코딩 흐름 — 매우 중요

**쓰기 API는 반드시 이 순서를 정확히 따라야 함:**

1. 패킷 읽고 검증
2. 세션 읽고 상태 검증 (`session.Default(c)`)
3. **변경사항 빌드** (메모리 상태를 이용해 diff 계산)
4. **DB에 저장** (`wdb.XXX` 호출)
5. **메모리에 저장** (빌드한 변경을 `s.Store()` 에 반영)
6. **응답 패킷 전송**

**메모리 저장을 빼먹으면 왜 안 되는가:**

`변경사항 빌드` 단계는 메모리 Store 상태를 기반으로 계산함. DB에만 저장하고 메모리 업데이트를 빼먹으면, 같은 세션의 다음 API 호출이 stale 메모리로 계산 → 조용한 데이터 손실 버그.

대표 예: 아이템 구매 시 DB는 `gold -= 100`, `items += 물약 1`인데 메모리는 old gold. 다음 호출이 stale 메모리로 '구매 가능?' 판정 → 또 공짜 지급.

읽기 API(`status` 엔드포인트)만 예외: `DB 로드 → 메모리 캐시 → 응답`.

## Store & 캐시 패턴

- `session.FSession` → `genv.FStore` (플레이어 전체 캐시)
- 새 Store 필드는 **포인터** 또는 nil 체크 가능한 슬라이스
- `status` API: nil이면 DB 로드 후 캐시, 있으면 그대로
- non-status API: Store 필드가 nil이면 `CodeInvalidState` 반환
- **모든 쓰기 API는 응답 전에 DB 변경을 `s.Store()` 에 반영**

## RDB 접근 순서 — 매우 중요 (데드락 방지)

**단일 트랜잭션(`gDbe.NewBatch`) 안에서 여러 테이블 작업을 수행하는 코드를 작성하기 전에 반드시 `go/CODE.md` 의 접근 순서를 확인해야 함.** 확인 없이 작성한 것은 운 좋게 맞았더라도 결함으로 간주.

**현재 순서 (출처: `go/CODE.md`):**
accounts → guests → apple_accounts → google_accounts → users → nicknames → vaults → items → facilities → ...

**새 테이블 추가 시:** 먼저 `go/CODE.md` 에 추가한 뒤 트랜잭션 코드를 작성.

## DB 규칙

- 테이블: 복수형 + snake_case (예: `accounts`). user_/player_ 접두사 금지
- 컬럼 접미사: `_id`, `_no`, `_dt`, `_sec`, `_ms`
- DB 함수: `ModifySingle`, `ModifyN`, `Modify`
- 시간: 서버/DB 로컬 타임존 (`loc=Local`, `Asia/Seoul`). 클라 통신은 Unix epoch (`_us`, `_um`). `dbe.UnixSecNow()` 사용

## 시간 필드 컨벤션

세 계층이 다른 네이밍을 씀 — 절대 섞어 쓰면 안 됨:

| 계층 | 접미사 | 예시 | 비고 |
|------|--------|------|------|
| DB 컬럼 | `_dt` | `end_dt`, `created_dt` | DATETIME, 서버/DB 로컬 타임존 |
| Go 구조체 필드 | `XxxTime` (`time.Time`) | `EndTime`, `CreatedTime` | 메모리 런타임 타입 |
| **Proto / 클라 노출** (`co.yml`, `l2c.yml`, `c2l.yml`) | **`_us` 또는 `_um`** | `end_us` (`cms.i64_id`), `reset_um` | **Unix epoch 초/밀리초** |

- **DB DATETIME NULL** → `sql.NullTime` 으로 스캔, `dbe.ToTime(&nt)` 로 변환. NULL → `time.Time{}` (zero value)
- **별도 `HasXxx bool` 플래그 추가 금지** — NULL/미설정은 `t.IsZero()` 로 판별
- **Zero 시간을 NULL 로 저장**: `interface{}` 사용; `!t.IsZero()` 이면 time 전달, 아니면 `nil`. mysql 드라이버가 NULL 처리
- **Proto yaml 에 절대 `_dt` 쓰지 말 것.** 클라 통신은 항상 Unix epoch. `wdb.FFacility.EndTime` (`time.Time`) → `co.FFacility.EndUs` (`cms.FI64Id`) 매핑 시 `t.Unix()` 사용.

예시 패턴:
```go
// 메모리 (genv)
type FFacilityItem struct {
    EndTime time.Time // zero == DB NULL
}

// DB 로드 (wdb/facility.go) — DB 컬럼은 `end_dt`
var endDt sql.NullTime
rows.Scan(..., &endDt, ...)  // select "... end_dt ..."
item.EndTime = dbe.ToTime(&endDt)

// DB 저장 (wdb/facility.go) — 컬럼 리스트도 `end_dt`
var endDt any
if !f.EndTime.IsZero() { endDt = f.EndTime } else { endDt = nil }
builder.AddValues(..., endDt, ...)

// Proto 매핑 (route/facility/facility.go) — proto 필드는 `end_us`
endUs := cms.FI64Id(0)
if !f.EndTime.IsZero() { endUs = cms.FI64Id(f.EndTime.Unix()) }
return co.FFacility{ ..., EndUs: endUs }

// co.yml 선언 (proto 에는 절대 _dt 금지)
// - name: end_us
//   type: cms.i64_id
```
