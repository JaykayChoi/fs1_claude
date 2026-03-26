---
name: Go 서버 컨벤션
description: go/ 폴더의 서버 코딩 컨벤션, 아키텍처 패턴, DB 규칙
type: project
---

# Go 서버 컨벤션

> 상세: `go/CODE.md`, `go/README.md`

## 폴더 구조 (go/)

| 폴더/파일 | 설명 |
|-----------|------|
| `lobbyd/` | 메인 게임 서버 |
| `cms/` | CMS 서버 |
| `cmstool/` | CMS 툴 |
| `codegen/` | 코드 자동 생성 툴 |
| `common/` | 공통 라이브러리 |
| `proto/` | 프로토콜 정의 |
| `runner/` | 서버 런처 |
| `botm/`, `botv/` | 봇 |
| `excel/` | 엑셀 처리 |
| `schema/` | DB 스키마 |

> **주의:** 일부 파일은 구 프로젝트 잔재로 컴파일 불가. 차후 정리 예정.

## 코딩 스타일

### 네이밍
- 파일명: `snake_case`
- interface: `i/I + CamelCase`
- enum: `e/E + CamelCase`
- 타입: `f/F + CamelCase`
- 전역 변수: `g/G + CamelCase` (패키지로 묶으면 G 접두사 생략)
- 전역 함수/상수: `CamelCase`
- 지역 변수/함수: `camelCase`
- 멤버 함수 내 self: `this`

### 에러
- 에러 문자열은 소문자 시작
- 기존 에러 래핑: `fmt.Errorf("cannot make X: %w", err)`

### 로깅
- zapper 사용, JSON 형식
- 로그 메시지: 대문자 시작
- 키: `CamelCase`
- 예: `zapper.Info("Cleanup app", "Name", gCtx.Name)`

## API 코딩 플로우

1. **패킷 읽기 + 검증**
2. **세션 읽기 + 상태 검증** (`session.Default(c)`)
3. **DB 저장** (이 단계에서 세션 건드리지 말 것)
4. **세션 저장** (변경사항 적용)
5. **패킷 전송**

## Store & Cache 패턴

- `session.FSession` → `genv.FStore` (플레이어 전체 게임 데이터 캐시)
- Store의 신규 필드는 반드시 **포인터** 타입으로 선언
- `status` API: 포인터 nil이면 DB에서 읽어 채움; 아니면 캐시 반환
- status 외 API: 포인터 nil이면 `CodeInvalidState` 반환 (클라이언트가 status 먼저 호출해야 함)

## DB 규칙

### 테이블 네이밍
- 복수형 + snake_case (예: `accounts`, `heroes`)
- user_/player_ 접두사 금지

### 컬럼 접미사
- `_id`: ID
- `_no`: CMS 타입
- `_dt`: datetime
- `_sec`: 시간 간격 (초)
- `_ms`: 시간 간격 (밀리초)

### DB 함수
- `ModifySingle`: 정확히 1행 수정 시
- `ModifyN`: N행 수정 시 (INSERT ON DUPLICATE KEY 등)
- `Modify`: affected rows 무관할 때

### 시간 처리
- 서버/DB 모두 로컬 타임존 사용 (`loc=Local`)
- 현재 서비스 국가: 한국 (`Asia/Seoul`)
- 클라이언트 통신: Unix epoch (초: `_us`, 밀리초: `_um`)
- `time.Now()` 대신 `dbe.UnixSecNow()` 사용 (반올림 이슈 방지)

### 트랜잭션 테이블 잠금 순서
`gDbe.NewBatch()` 로 검색 가능. accounts → guests → users → vaults → items → mails → shops → heroes → mates → equips → jobs → quests 순 (전체 순서는 go/CODE.md 참조)
