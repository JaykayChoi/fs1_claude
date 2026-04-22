<!-- 이 파일은 한글 번역본입니다. Claude는 이 파일을 읽지 않습니다. -->

```yaml
---
paths:
  - "**/*.go"
---
```

# Go 서버 코딩 가이드

> **유지 관리**: Go 서버 작업에서 이 가이드의 패턴이나 컨벤션이 변경되면(새로운 DB 패턴, 에러 처리, API 흐름, 락 순서, 시간 처리 등), 이 파일을 실제 서버 코드베이스에 맞게 업데이트하세요.

## 파일 명명 스타일

Go 소스 파일: `snake_case` (소문자 + _ + 소문자)

## 코딩 스타일

> CamelCase 또는 camelCase를 기본으로 합니다.

### 명명 규칙

| 요소 | 컨벤션 | 예시 |
|---------|-----------|---------|
| 인터페이스 (Interface) | `i` 또는 `I` + CamelCase | `iFoo`, `IFoo` |
| 열거형 (Enum, 상수 집합) | `e` 또는 `E` + CamelCase | `eState` |
| 기타 모든 타입 | `f` 또는 `F` + CamelCase | `fPlayer` |
| 전역 변수 (Global variable) | `g` 또는 `G` + CamelCase | `gEnv` (패키지별로 묶인 경우 G 생략 가능) |
| 전역 함수/상수 | CamelCase | `GetPlayer` |
| 지역 변수/함수 | camelCase | `playerCount` |
| 멤버 함수 내 구조체 자기 참조 | `this` | |

### 소스 파일 레이아웃

```go
package ...

import (
    ...
)

// 타입 선언 (type declarations)
type ...

// 상수 선언 (const declarations)
const ...

// 전역 변수 선언 (global variable declarations)
var ...

// 메인 및 export(전역) 함수
func main() { ... }

// 타입 멤버 함수

// 지역 함수
```

### 에러 (Error)

- 에러 문자열은 소문자로 시작합니다.
- `%w`를 사용하여 에러를 래핑(wrap)합니다: `fmt.Errorf("cannot make directory: %w", err)`

### 로깅 (Logging)

- zapper(JSON)를 사용합니다.
- 메시지는 대문자로 시작합니다.
- 키(Keys): `CamelCase`
- 예시: `zapper.Info("Cleanup app", "Name", gCtx.Name, "Runtime", elapsed)`

## 데이터베이스 명명 스타일

### 테이블 (Tables)

- 복수형 + snake_case: `accounts`, `heroes`, `found_monsters`
- 접두사로 `user_` 또는 `player_`를 **사용하지 마세요**.

### 컬럼 (Columns)

- snake_case 및 다음 접미사 규칙 적용:
  - `_id` — 코드 내에서 ID로 사용됨
  - `_no` — CMS 타입
  - `_dt` — 날짜/시간 (datetime)
  - `_sec` — 초 단위 시간 간격 (duration)
  - `_ms` — 밀리초 단위 시간 간격 (duration)

## API 코딩 흐름 — 중요(CRITICAL)

**쓰기(Write) API는 반드시 이 순서를 따라야 합니다:**

1. 패킷 읽기 + 검증 (Read packet + validate)
2. 세션 읽기 + 상태 검증 (`session.Default(c)`)
3. **변경 사항 생성 (Build changes)** (인메모리 상태를 사용하여 차이(diff) 계산, 예: `witem.IncItemGroupToDiff`)
4. **DB에 저장 (Save to DB)** (`wdb.SaveInventory` 등)
5. **메모리에 저장 (Save to memory)** (생성된 변경 사항을 바탕으로 `s.Store()` 필드 업데이트)
6. **패킷 전송 (Send packet)** (응답)

**메모리 저장이 필수인 이유:**

`build changes`는 인메모리(메모리 상주) Store 상태를 읽어서 작동합니다. 만약 DB에는 저장했지만 메모리 업데이트를 잊었다면, 같은 세션 내의 다음 API 호출은 오래된(stale) 메모리를 기준으로 변경 사항을 계산하게 되어 **경고 없이 발생하는 데이터 손실 버그(silent data-loss bugs)**를 초래합니다.

고전적인 버그 패턴: "플레이어가 아이템 구매 — DB는 `gold -= 100`, `items += 1 potion`으로 업데이트됨. 그러나 메모리에는 여전히 이전 골드량이 남아있음. 다음 API 호출 시 오래된 메모리를 참조하여 '구매 가능'으로 계산 → 공짜로 추가 구매 허용."

읽기(Read) API (`status` 엔드포인트)만이 유일한 예외입니다: 단순하게 `로드 → 메모리에 캐시 → 응답` 과정을 거칩니다.

## Store 및 캐시 패턴 (Store & Cache Pattern)

- `session.FSession` → `genv.FStore` (플레이어의 전체 게임 데이터 캐시)
- 새로운 Store 필드는 반드시 **포인터** 타입이어야 합니다 (또는 슬라이스/맵 — nil 검사 가능하도록).
- `status` API: 값이 nil이면 → DB에서 로드하여 캐시한 뒤 반환합니다. 이미 캐시되어 있으면 → 캐시값을 반환합니다.
- 상태(status)가 아닌 API: Store 필드가 nil이면 `CodeInvalidState`를 반환합니다 (클라이언트는 먼저 `status`를 호출해야 합니다).
- **모든 쓰기 API는 응답하기 전에 변경된 DB 내용을 `s.Store()`에 반드시 반영(mirror)해야 합니다.**

## RDB 락 순서 — 중요(CRITICAL - 데드락 방지)

**여러 테이블에 접근하는 모든 트랜잭션 코드(`gDbe.NewBatch`)를 작성하기 전에, 아래에 명시된 접근 순서를 검증하십시오.**

현재 순서:
1. **accounts**
2. **guests**
3. **apple_accounts**
4. **google_accounts**
5. **users**
6. nicknames
7. **vaults**
8. **items**
9. **facilities**

새로운 테이블을 추가할 때: 가장 먼저 이 파일의 순서 목록에 테이블을 추가한 다음, 트랜잭션 코드를 작성하세요.

### 세션 수준 락 (Session-level lock)

`/secure` 경로의 API를 위한 `session.go`의 핸들러는 API가 실행되는 전체 시간 동안 `session.FSession`에 락(lock)을 겁니다.

## DB 함수 (영향받은 행, affected rows)

서버에서 사용하는 MySQL 설정: `clientFoundRows=true`가 설정되어 있으므로, 업데이트 쿼리는 '일치하는(matched)' 행 수를 보고합니다.

- `ModifySingle` — 정확히 1개의 행이 업데이트되기를 기대함
- `ModifyN(n)` — 정확히 n개의 행이 업데이트되기를 기대함 (items의 길이를 전달)
- `Modify` — 영향받은 행 수에 신경 쓰지 않음 (테스트 / 정리(cleanup)용으로 사용)

원시(raw) 쿼리보다는 `ModifySingle`과 `Modify`를 선호하세요. 이는 의도치 않은 대량 업데이트 대참사를 방지합니다.

**`INSERT INTO ... ON DUPLICATE KEY`**: `ModifyN`을 사용하세요 (1 = 삽입됨, 2 = 업데이트됨, 0 = 변경 없음 — 단, `CLIENT_FOUND_ROWS` 설정으로 인해 0은 1이 됩니다).

## 시간 (Time)

데이터베이스(DSN의 `loc=Local`)를 포함하여 저장되고 다뤄지는 모든 시간 값은 **서버의 로컬 시간대(local time zone)** 기준입니다. 현재는 `Asia/Seoul`입니다.

### 3계층 명명 컨벤션 — 절대 혼용하지 마세요

| 계층 (Layer) | 접미사 | 예시 | 비고 |
|-------|--------|---------|-------|
| DB 컬럼 | `_dt` | `end_dt`, `created_dt` | DATETIME, 서버/DB 로컬 시간대 |
| Go 구조체 필드 | `XxxTime` (`time.Time`) | `EndTime`, `CreatedTime` | 인메모리 런타임 타입 |
| Proto / 클라이언트 전달용 | `_us` 또는 `_um` | `end_us`, `reset_um` | Unix epoch(유닉스 시간) 초(seconds) 또는 밀리초(millis) |

- **proto yaml에 절대 `_dt`를 사용하지 마세요** — 클라이언트 통신은 항상 Unix epoch 기준입니다.
- **DB DATETIME NULL** → `sql.NullTime`으로 스캔한 후 `dbe.ToTime(&nt)`를 통해 변환합니다. NULL인 경우 → `time.Time{}` (Zero value, 빈 값)
- **별도의 `HasXxx bool` 플래그를 추가하지 마세요** — NULL이거나 설정되지 않은 상태를 감지하려면 `t.IsZero()`를 사용하세요.
- **빈 시간(zero time)을 NULL로 저장하기**: `interface{}`를 사용하세요; `!t.IsZero()`이면 해당 시간을 전달하고, 그렇지 않으면 `nil`을 전달합니다.
- DATETIME(0)에 현재 시간을 삽입할 때 `time.Now()` 대신 **`dbe.UnixSecNow()`를 사용하세요** — Go 언어의 반올림 방식과 데이터베이스의 잘림(truncation) 방식 차이로 인해 1초가 어긋나는 문제를 방지합니다.

### 간격(Duration)/인터벌(interval) 접미사

- 패킷: `_sec` (초) 또는 `_ms` (밀리초)
- Go: `time.Duration`

### 예시 패턴

```go
// 인메모리 (genv)
type FFacilityItem struct {
    EndTime time.Time // zero == DB NULL
}

// DB 로드 — 컬럼은 `end_dt`
var endDt sql.NullTime
rows.Scan(..., &endDt, ...)
item.EndTime = dbe.ToTime(&endDt)

// DB 저장 — 컬럼은 `end_dt`
var endDt any
if !f.EndTime.IsZero() { endDt = f.EndTime } else { endDt = nil }
builder.AddValues(..., endDt, ...)

// Proto 매핑 — 필드는 `end_us` (절대 `end_dt`가 아님)
endUs := cms.FI64Id(0)
if !f.EndTime.IsZero() { endUs = cms.FI64Id(f.EndTime.Unix()) }
return co.FFacility{ ..., EndUs: endUs }
```