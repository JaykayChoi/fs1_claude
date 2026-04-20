<!-- 이 파일은 CLAUDE.md의 한글 번역본입니다. Claude는 이 파일을 읽지 않습니다. -->
<!-- OMC 섹션(1~65줄)은 플러그인 자동 관리 영역이므로 번역 대상에서 제외합니다. -->

## FS1 프로젝트 규칙

### 폴더 구조 및 제한
| 폴더 | 설명 | 제한 |
|------|------|------|
| `fs1_design_docs/` | 기획 문서 (git submodule) | **파일 생성/수정 절대 금지** |
| `FS1/` | Unity 클라이언트 | C# 컨벤션: `FS1/CSHARP_CONVENTION.md` |
| `go/` | Go 서버 및 툴 | 코딩 가이드: `go/CODE.md`, `go/README.md` |


### 메모리 정책
- **세션 시작 시: `.claude/memory/MEMORY.md` 를 반드시 읽는다** — 선택 사항이 아님
- 개별 메모리 파일은 작업 관련성이 있을 때만 읽기
- 컨텍스트 효율을 위해 불필요한 문서 로딩 금지

### 에이전트 스폰 규칙
- **특정 도메인**(클라이언트, 서버 등)의 에이전트를 스폰하기 전에, 리드가 관련 메모리 파일을 먼저 읽고 (예: Unity 작업 시 `.claude/memory/client.md`) 핵심 규칙/참조를 에이전트 프롬프트에 포함해야 함
- 에이전트는 메모리 파일을 스스로 읽지 않음 — 리드가 컨텍스트 전달 책임
- brownfield 작업에서 exploration 류 서브에이전트 spawn 시: "지식 그래프" 섹션의 `GRAPH_REPORT.md` pre-read 규칙 참조

### 자동 팀 구성
실질적 작업 요청(코드 구현, 리팩토링, 디버깅, 리뷰 등) 시 작업 규모와 성격을 판단하여 `/oh-my-claudecode:team`을 자동으로 구성할 것.

**판단 기준:**
- **직접 처리**: 단순 질문, 설정 변경, 메모리 관리, 1개 파일 소규모 수정
- **소규모 팀 (2~3)**: 2~3개 파일 수정, 단일 기능 구현 → `executor` 위주
- **중규모 팀 (3~5)**: 다수 파일, 새 기능 개발 → `architect` + `executor` + `verifier` 조합
- **대규모 팀 (5+)**: 아키텍처 변경, 대규모 리팩토링 → 역할별 전문 에이전트 풀 구성
- **디버깅**: `debugger` + `tracer` 조합
- **코드 리뷰**: `code-reviewer` + `security-reviewer` 조합

사용자가 명시적으로 팀 구성을 지정하면 그것을 따른다.

### CMS/Codegen 파일 규칙
- Claude는 **codegen을 직접 실행 가능** (예: `go/codegen/codegen.exe`, `graphify` 등)
- 자동 생성 출력물을 변경하려면 **소스 스키마/디스크립터를 수정** (예: `go/codegen/schema/id.yml`, `go/codegen/protopro/desc/*.yml`) 후 codegen 재실행
- CMS 데이터 변경이 필요한 문제 발견 시 (enum 값 누락, CSV 파싱 오류 등) 내용과 선택지를 설명하고 **사용자 결정을 기다릴 것** — CMS 데이터 CSV/Excel 파일은 사용자가 직접 관리

### 메모리 파일 규칙
- `feedback` 타입 메모리 파일을 별도로 만들지 않음
- 피드백/규칙은 `CLAUDE.md`에 직접 기록

### Git 규칙
- "깃에 올려줘"라고 하면 **커밋과 푸쉬를 모두 수행** (커밋만 하지 않음)
- **사용자가 명시적으로 요청할 때만 커밋/푸쉬.** 자의적으로 커밋하거나 푸쉬하지 않음
- **푸시 시 서브모듈 처리:**
  - **커밋 해시 변경** (예: `-Subproject commit ffed303...` → `+Subproject commit b619e3e...`): **커밋에 포함**. 의도된 서브모듈 HEAD 이동이므로 반드시 기록.
  - **`-dirty` 접미사만** (해시 변경 없음): **커밋에서 제외**. 서브모듈 내부의 미커밋 변경 사항을 의미 — 서브모듈 내부에서 먼저 커밋해야 하며, dirty 포인터로 잡으면 안 됨.

### MD 파일 작성 규칙
- Claude가 기록용으로 작성하는 모든 `.md` 파일은 **영어로 작성**
- 영문 파일 작성 시 동일 폴더에 `파일명.kr.md`로 **한글 번역본을 항상 함께 생성**
- `.kr.md` 파일은 사용자 참고용이며, **Claude는 `.kr.md` 파일을 읽지 않음** (읽기 대상에서 제외)
- `.md` 파일을 **수정하거나 새로 생성할 때 반드시 대응하는 `.kr.md` 파일도 함께 업데이트/생성**할 것

> **예외 — 아래 경로는 `.kr.md` 불필요:**
> - `.omc/specs/**` (deep-interview 출력물)
> - `.omc/plans/**` (planner / ralplan / autopilot 계획서)
> - `.omc/drafts/**`, `.omc/logs/**`, `.omc/research/**`, `.omc/tmp/**` (OMC 워크플로우 아티팩트)
> - `fs1_design_docs/**` (서브모듈, 별도 관리)

> **STOP CHECK — `.md` 파일 Edit 또는 Write 후 매번 확인:**
> "이 경로가 위 예외에 해당하는가? 아니면 대응 `.kr.md`를 생성/업데이트했는가?"
> 아니오 → 지금 바로 할 것.
> "이건 그냥 config 파일이라서" 또는 "나중에 할게" 같은 합리화 금지 — Claude가 건드리는 모든 `.md`에 적용되는 규칙.

### MD 파일 중복 방지
- `.md` 파일 생성 시 **기존에 유사한 이름의 파일이 있는지** 대소문자 무관으로 검색 (`.claude/`, `FS1/`, 프로젝트 루트) — 중복 생성 대신 기존 파일을 업데이트할 것

### 지식 그래프 (graphify)
이 프로젝트는 두 개의 지식 그래프를 유지합니다:
- **Unity 클라이언트** (`FS1/Assets/Scripts`): `graphify-out_unity/`
- **Go 서버** (`go/lobbyd`, `go/cms`, `go/common`, `go/proto`): `graphify-out_lobbyd/`

규칙:
- **다음 예외 중 하나라도 해당하면 `GRAPH_REPORT.md` 읽기를 건너뜀:**
  - 현재 세션에서 이미 해당 리포트를 읽었고, 그 이후 `/compact`, `/clear`, 자동 컨텍스트 컴팩션이 발생하지 않은 경우
  - 단일 파일 사소한 편집 (rename, 오타, 한 파일 tweak)
  - config / memory / TODO 수정
  - 건드릴 파일/서브시스템에 대한 최근 세션 컨텍스트가 있는 경우
- **예외에 해당하지 않으면, 다음 중 하나일 때 Grep 으로 코드베이스를 훑기 전에 `GRAPH_REPORT.md` 를 한 번 통독:**
  - Unity/클라이언트 또는 Go/서버 아키텍처 질문에 답변할 때
  - 3+ 파일을 건드리는 brownfield 기능 구현
  - 현재 세션에서 처음 다루는 익숙하지 않은 서브시스템

> **STOP CHECK — Unity/Go 코드에서 첫 번째 Grep 또는 Read 실행 직전에 반드시 확인:**
> "이번 세션에서 이 도메인의 GRAPH_REPORT.md를 읽었는가?"
> 아니오 → 지금 당장 읽고 진행.
> "파일 하나만 빠르게 찾으면 되는데" 또는 "작은 조회라서 괜찮아" 같은 합리화는 금지 — 바로 이런 생각이 건너뛰기의 원인. 한 번 읽는 비용 << 5~10번 반복 탐색 비용.

- `explore` 류 서브에이전트를 spawn 한다면, 리포트를 다시 읽게 하지 말고 핵심 발견 내용을 프롬프트에 담아 전달.
- 비용 감각: `GRAPH_REPORT.md` 한 번 읽기 ≪ 같은 아키텍처 지식을 Grep/Read 50+ 번으로 재구성
- Unity 코드 수정 후 → `graphify FS1/Assets/Scripts --update`
- Go 서버 코드 수정 후 → `graphify go/lobbyd --update` (또는 해당 서브디렉토리)
- 그래프 재빌드/업데이트 방법: `.claude/memory/graphify_update_rule.md` (사용자가 업데이트 요청 시에만 필요)
