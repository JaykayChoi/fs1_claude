# LocalBackend ↔ go 서버 — 대응물 없는 파일 카탈로그

go 서버(`go/lobbyd/`)와 localbackend(`FS1/Assets/Scripts/Backend/Local/`) 사이의 **비대칭 카탈로그**다.
SERVER-PARITY(같이 수정해야 하는 대응) 관계에서 어긋나는 두 종류를 모은다: (1) **한쪽에만 존재**하고
반대쪽에 대응 파일/클래스가 없는 것(§1, §2) — 상대가 없어 인라인 `// SERVER-PARITY:` 앵커를 못 단다,
(2) 양쪽에 다 있지만 **다르게 구현**된 의도적 분기(§의도적 분기 — 저장·클럭 등). 양쪽에 트윈이 있고
**동일하게 미러된** 파일은 여기 적지 않는다 — 각 파일 헤더의 인라인 앵커로 관리한다.

**여기 적지 말 것.** 미러된 기능/메커니즘, 기능의 전체 설명·동작은 적지 않는다(코드 주석(원천)이 source
of truth). 한 기능을 통째로 옮기지 말고 **차이(분기/무대응)만** 기록한다. 추가 전 자문: *go와
localbackend가 어긋나는 지점인가?* 아니면 이 파일이 아니다.

> 1차 작성본 — 전체 마스터 대응표 감사(Batch B Phase 1)에서 교차 검증 예정. 새 도메인/파일이
> 추가되면 여기에 같이 갱신할 것.

---

## 1. localbackend 전용 (go 트윈 없음)

localbackend이 "암호화된 단일 플레이어 SQLite + 클라 구동 스윕"이라는 구조 때문에 생긴, go에 대응이
없는 파일들.

| localbackend 파일 | 역할 | go에 없는 이유 |
|---|---|---|
| `LocalBackend.cs` | SQLCipher/SQLite 암호화 연결, 3-lane open(물리무결성→마이그레이션→스키마검증), 활성 세이브 컨텍스트, 롤링 `.bak` | go는 MySQL을 `wdb/*` + `mig`로 접근. 단일 대응 파일이 없는 서버 인프라 |
| `SaveKeyDerivation.cs` | PBKDF2 키 유도(SteamID + 앱 salt) | 서버는 DB 접근에 클라이언트측 키 유도가 필요 없음 |
| `Migrations/*` (15) | C# 임베디드 `ISaveMigration` 체인 + 러너 | go `mig`(sql-migrate)와 **개념은 동일**하나 메커니즘/언어/실행 시점이 다름(런타임·forward-only·플레이어 머신). 개념적 대응이지 파일 트윈 아님 |
| `LocalReject.cs` | localbackend 에러 핸들 브릿지: Close/Login→Toast clamp + `NetworkEventBus` publish | 온라인은 `NetworkClientBase.HandleError`가 처리. localbackend은 그 경로를 안 타서 별도 브릿지 필요 |
| `LocalStoreCompletion.cs` | 로그인 status 스윕 완료 latch(프롤로그 게이트용) | go `rtutil.ValidateStoreComplete`/`store.IsComplete`의 **localbackend 집계 미러**. go는 genv `FStore.IsComplete` bool 필드라 단독 파일 없음 |
| `LocalAssignmentRebuilder.cs` | 크루 배치(assigned_id)에서 시설/함선 파생 뷰 메모리 재구성 | go는 `wfacility.DeriveAssignedCrew`/`wfleet.DeriveShipRosters`로 **분산**. 단일 트윈 아님 |
| `LocalPostLoginGameStateLoader.cs` / `ILocalStatusLoader.cs` | status 로더 오케스트레이터 + 도메인 로더 포트 | go는 **클라이언트가 status API를 직렬 호출**해 스윕을 구동. 서버측 오케스트레이터가 없음 |
| `*BackendResolverForDev.cs` | `BuildMode` 기반 Remote/Local 런타임 분기 리졸버 | dev/localbackend 빌드 전용. 서버엔 분기 대상이 없음 |
| `CrewRowMapper.cs` / `FacilityRowMapper.cs` / `FleetRowMapper.cs` / `MailRowMapper.cs` | sqlite-net POCO row ↔ Secure* 모델 매퍼 | go는 `wdb` 스캔에 매핑이 내장되어 별도 매퍼 파일이 없음 |

부분 대응(주의): `LocalSaveBackend.cs`/`LocalSaveDatabase.cs`(세이브 슬롯 CRUD + New-Game 시드
컴포지트 tx)는 go `route/auth/defaults.go`(giveDefaults) + 계정/유저 생성에 **부분 대응**한다 —
완전한 무대응은 아니므로 이 표가 아니라 인라인 앵커(부분 매핑 명시)로 관리한다.

---

## 2. go 전용 (localbackend 트윈 없음)

서버·멀티플레이어·외부연동 전용이라 localbackend(스팀 단일 플레이어)에 의도적으로 구현하지 않은 것들.
대부분 `STEAM_BUILD_MODE.md`의 제외 기능 정책과 일치한다.

| go 영역 | 역할 | localbackend에 없는 이유 |
|---|---|---|
| `gatewayd/` (서비스 전체) | 엔드포인트 디스커버리 | 스팀 제외 기능(서버 없음) |
| `pushd/` (서비스 전체) | 채팅/푸시 전달 | 스팀 제외 기능 |
| `realmd/` | 렘 유지보수 데몬(eviction/정리) | 서버 운영 인프라 |
| `lobbyd/session/*` (`kick_subscriber` 등) | 세션 관리, 중복 로그인 kick | localbackend은 서버 세션이 없음(`NetworkSession.IsValid=false`) |
| `lobbyd/social/*` (friend/server/ranking) | 친구·랭킹·서버 나이 | 단일 플레이어라 소셜 없음 |
| `lobbyd/subsys/*` (notifier/selfjwt/apple/google/admob/onestore/galaxystore) | 외부 인증·알림·결제 연동 | localbackend에 외부 연동 없음 |
| chat / `route/user/registerChat` | 채팅 | 스팀 제외 기능 |
| `route/auth/*` 서버 인증(디바이스/계정/세션 발급) | 계정 로그인 | localbackend은 `LocalAuthBackend`가 로컬 synth(부분 대응이라 인라인 앵커로 관리; 서버 전용 인증 부분만 무대응) |
| `cheat/setBoolVar` | 일시적 genv dev 플래그 | 영속 localbackend 아날로그 없음 |
| `cheat/pendingMail` | 서버 메일 전달 큐(`mailPendingPops`) | localbackend은 전달 큐가 없음(메일 직접 지급) |
| `genv` 세션 인프라 일부 | 세션 캐시/노드 라우팅 | 서버 멀티 세션 관리용 |

---

## 의도적 분기(다르게 구현)와의 구분

이 카탈로그는 **대응이 아예 없는 것**만 담는다. 양쪽에 대응은 있으나 유저 결정으로 **다르게 구현한**
것(예: 항해 길찾기는 localbackend이 클라 `OceanPathfinder` 재사용, 교역 경제는 `ILocalBackendTradeEconomy`
플레이스홀더, 닉네임 중복/금칙어 검사 드롭, 메일 만료 wall-clock, `OwnedAmount` 행 합산, **교역 시세
저장(아래)** 등)은 각 코드 위치에 `// SERVER-PARITY (INTENTIONAL DIVERGENCE): <이유>` 인라인 주석으로
표시한다 — 여기 적지 않는다. (단 구조가 큰 분기는 잊지 않도록 아래에 한 줄 기록한다.)

### 교역 시세(price) + 세금 저장 — 의도적 분기

교역 시세(market price %)와 항구별 총독 세금(천분율)은 런타임별로 **저장 구조가 다르다**(승인된 분기 —
go·localbackend 가 저장 경로를 미러링하지 않는 유일 도메인):

- **go** = **persistent Redis**(AOF/RDB). lobbyd 가 **요청당 직접 read** — 서버측 Redis 라 클라가 못
  건드려 그대로 권위(인메모리 모델 없음). 시세 = hash `tradePricePercents:{serverId}:{portNo}` field=goodsNo;
  세금 = hash `tradeTaxPermille:{serverId}` field=portNo.
- **localbackend** = 런타임 권위가 **인메모리 `Secure*` 모델**: `LocalTradePricePercentModel`(항구·교역품별 %) +
  `LocalTradeTaxModel`(항구별 세금 천분율). 영속은 SQLite **`redis(key, value)` 테이블**(value=JSON, go
  Redis 키 문자열과 1:1, 단 go 해시의 FIELD 들을 한 JSON VALUE 행으로 합침) — **게임 로드 시 모델로 적재,
  값 변경 시 write-through, 인게임 중 재로드 없음.**
- 이유: localbackend 은 클라측 단일플레이어라 시세·세금(= buy/sell 가격)에 해킹 방어용 인메모리 `Secure*`
  권위가 필요. go 는 서버 권위라 Redis 요청당 read 로 충분. *값*은 어차피 양쪽이 안 맞음(독립 월드; 단일
  플레이어엔 총독이 없어 세금은 사실상 항상 0) → *로직*(가격공식+seam)만 미러, 저장은 미러 안 함.
- 각 코드 위치에 `// SERVER-PARITY (INTENTIONAL DIVERGENCE)` 주석 + `STEAM_BUILD_MODE.md` 에 기재.
  가격/세금 공식: `genv.TradeStore`/`LocalBackendTradeEconomy` 헤더 주석.
- 시세 mean-reversion ADVANCEMENT (same `TradePricePercentMeanReversion` formula, different clock): the go server advances 시세
  from a realmd cron every 10 minutes; the localbackend has no cron, so `LocalTradePricePercentCatchup` advances it by
  wall-clock catch-up at login + lazily before each trade call (the go `realmd` cron handler + the
  `LocalTradePricePercentCatchup`/`LocalTradePricePercentCatchupLoader` have no file twin on the other side). The shared
  mean-reversion formula (`FS1.Backend.TradePricePercentMeanReversion` ↔ `realmd/schedule/price_percent_mean_reversion.go`) is mirrored; only the SHAPE is parity-tested.
