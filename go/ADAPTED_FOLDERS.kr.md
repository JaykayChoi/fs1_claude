# Go 수정 완료 폴더 구조

> FS1 프로젝트에 맞게 수정 작업이 완료된 5개 폴더

## 폴더 간 의존 관계

```
codegen/ ──generates──> cms/*_gen.go, proto/*_gen.go
    │
    └── schema/  (YAML 스키마 정의)
         ├── CMS 스키마 → cms/ 코드 생성
         └── Proto 스키마 → proto/ 코드 생성

cmstool/ ──uses──> codegen/schema, codegen/option
    │
    └── Excel → CSV 변환 및 검증

runner/ ──uses──> common/*, AWS SDK, Fyne UI
```

---

## 1. cms/ — 기획 데이터 런타임 패키지

CSV 파일에서 기획 데이터를 로드하여 메모리에 Map/Slice로 제공하는 런타임 데이터 레이어.

| 파일 | 역할 |
|------|------|
| `cms.go` | `Init(csvPath, locale)` 진입점, CSV 로딩 (reflection 기반) |
| `csvdec/csvdec.go` | CSV 행 이터레이터, struct 태그(`field:"Name"`)로 필드 매핑 |
| `csvdec/decode.go` | 타입별 디코더 (primitive types) |
| `vector.go` | 벡터 유틸리티 |
| `*_gen.go` (5개) | codegen이 생성한 파일: cms_gen, cmstype_gen, const_gen, enum_gen, id_gen |

**핵심 인터페이스:** `ICmsTable` — CSV 행 ↔ 구조체 매핑

---

## 2. cmstool/ — CMS 엑셀→CSV 내보내기 도구

엑셀 워크북에서 CMS 데이터를 읽어 스키마 검증 후 서버/클라이언트용 CSV로 내보내는 CLI 도구.

| 파일 | 역할 |
|------|------|
| `cmstool.go` | CLI 진입점 (flag: env, filter, file, output) |
| `internal/exporter.go` | 내보내기 오케스트레이션 (시트별 처리, UTF-8 BOM) |
| `internal/validator.go` | 시트↔스키마 검증 |
| `internal/helper.go` | 유틸리티 함수 |

**설정 경로:** `cms.sourcePath`, `cms.serverPath`, `cms.clientPath`, `cms.unityDestPath` 등

---

## 3. codegen/ — 코드 생성기

YAML 스키마를 읽어 Go/C# 코드를 생성하는 핵심 도구. CMS와 Protocol 두 파이프라인을 처리.

```
codegen/
├── codegen.go              # CLI (flag: env, output, target, scriptableobject)
├── option/                 # 출력/타겟 선택 (all/golang/unity, all/cms/proto)
├── cmspro/                 # CMS 코드 생성
│   ├── pro.go, golang.go, unity.go, unity_asset.go
│   └── *.tmpl (13개)       # Go/C# 템플릿
├── protopro/               # Protocol 코드 생성
│   ├── pro.go, golang.go, unity.go
│   └── template/*.tmpl (4개)
└── schema/
    ├── schema.go (856행)   # CMS 스키마: Enum, Field, Struct, Id, Ref 정의
    ├── decode.go           # YAML 파싱
    ├── util/util.go        # 타입 체크/매핑
    └── proto/proto.go (518행) # Protocol 스키마: Struct, Field, Type 정의
```

**CMS 필드 타입:** Normal, Id, Ref (Foreign Key / Field Reference / Back Reference)
**Protocol 필드 타입:** Primitive, Array, Set, Table, Enum, Cms, Error
**타입 매핑:** `int32`→`int`, `time.Time`→`DateTime`, `FVector`→`Vector3`

---

## 4. proto/ — 프로토콜 정의 (자동 생성)

codegen이 YAML 스키마에서 생성한 네트워크 프로토콜 메시지 정의.

| 디렉토리 | 방향 | 설명 |
|-----------|------|------|
| `co/` | — | 공통 구조체 |
| `c2l/` | Client → Lobby | 클라이언트→로비 메시지 |
| `l2c/` | Lobby → Client | 로비→클라이언트 메시지 |
| `c2p/`, `c2pf/` | Client → Push | 클라이언트→푸시 |
| `p2c/`, `pf2c/` | Push → Client | 푸시→클라이언트 |
| `l2g/` | Lobby → Game | 로비→게임 |
| `g2l/` | Game → Lobby | 게임→로비 |
| `c2e/`, `e2c/` | Client ↔ Etcd | 클라이언트↔Etcd |
| `e2g/`, `g2e/` | Etcd ↔ Game | Etcd↔게임 |
| `l2p/`, `p2l/` | Lobby ↔ Push | 로비↔푸시 |
| `gm/` | — | 게임 내부 메시지 |
| `botco/`, `botm2v/`, `botv2m/` | — | 봇 관련 |

**네이밍:** `F` 접두사 구조체 (예: `FClient`, `FServer`, `FPacket`)

---

## 5. runner/ — 실행/운영 데스크톱 도구

프로세스 관리, Git 작업, AWS EC2 운영을 지원하는 GUI(Fyne) + CLI 애플리케이션.

```
runner/
├── runner.go           # CLI (flag: aws, cmd, profile, region, ec2, type...)
├── ui/                 # Fyne GUI (탭: Run, Zenga, Unlock)
│   ├── main.go         # 메인 윈도우 (탭 인터페이스)
│   ├── run.go          # 커맨드/스크립트 실행
│   ├── zenga.go        # 게임 서비스 운영
│   ├── unlock.go       # Git LFS 파일 언락
│   ├── theme.go        # 커스텀 테마
│   └── *_dialog.go     # 대화상자 (3개)
├── aws/aws.go (357행)  # EC2 List/Start/Stop/Modify, Route53 UPSERT
├── process/process.go  # 프로세스 스폰 및 관리
├── gconf/gconf.go      # 설정 관리
├── gitop/gitop.go      # Git 명령 실행
├── resource/           # 임베디드 리소스 (아이콘)
└── yml/yml.go          # YAML 핸들링
```

**외부 의존성:** Fyne (UI), AWS SDK v2 (EC2/Route53)

---

## 외부 공통 의존성

| 패키지 | 용도 | 사용처 |
|--------|------|--------|
| `common/app` | 앱 초기화/정리 | cmstool, codegen, runner |
| `common/zapper` | 로깅 | 전체 |
| `common/config` | 설정 관리 (Viper) | cmstool, codegen, runner |
| `common/xlsx` | 엑셀 처리 | cmstool, codegen |
| `strcase` | 네이밍 변환 | codegen, cmstool |
