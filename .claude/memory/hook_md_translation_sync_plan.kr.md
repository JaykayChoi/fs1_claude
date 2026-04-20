---
name: MD 번역 동기화 훅 계획
description: .md ↔ .kr.md 쌍 업데이트를 강제하는 훅 구현 계획
type: project
---

# 훅 계획: MD 번역 동기화

## 문제

프로젝트 규칙 (`.claude/CLAUDE.md` — MD 파일 작성 규칙):

> `.md` 파일을 **수정 또는 생성할 때**, 대응되는 `.kr.md` 파일도 **항상 함께 업데이트/생성**한다.

실제로 Claude는 이 규칙을 여러 번 놓쳤다 — 예: `CLAUDE.md`만 업데이트하고 `CLAUDE.kr.md` 누락, memory `.md` 수정 후 `.kr.md` 방치. 결과: **조용한 드리프트(silent drift)**. 한글 번역이 더 이상 권위 있는 영문 원본을 반영하지 못한다.

훅을 사용하면 이 조용한 드리프트를 **즉각적인 컨텍스트 내 리마인더** 또는 **하드 블록**으로 바꿀 수 있다.

## 목표

1. 감시 범위 내 `.md` 파일을 수정하는 모든 `Edit` / `Write` / `MultiEdit` **탐지**.
2. 대응되는 `.kr.md`가 (a) 존재하고 (b) 같은 세션/턴에 업데이트되었는지 **검증**.
3. 턴 종료 전 드리프트를 수정하도록 Claude에게 **안내** — 비차단 system-reminder 또는 고정 수정까지 툴 사용 차단 중 택일.
4. **스킵**: 범위 밖 파일 (서드파티 서브모듈, 자동 생성 등), 또는 frontmatter로 명시 옵트아웃한 파일.

## 감시 범위

다음 경로의 파일은 `.kr.md` 쌍을 요구한다:

- `.claude/CLAUDE.md` (및 `.claude/*.md` 기록용 최상위 파일)
- `.claude/memory/**/*.md`
- `FS1/*.md` (예: `CLIENT_ARCHITECTURE.md`, `CSHARP_CONVENTION.md`, `UI_GUIDE.md`)

명시적 제외:

- `fs1_design_docs/**` (서브모듈, 별도 관리)
- `.omc/specs/**`, `.omc/plans/**`, `.omc/drafts/**`, `.omc/logs/**`, `.omc/research/**`, `.omc/tmp/**` (OMC 워크플로우 아티팩트 — deep-interview 출력물, planner / ralplan / autopilot 계획서; 스킬이 소비하는 단기 아티팩트)
- 자동 생성 파일 (표준 헤더 마커로 탐지)
- `.kr.md` 접미사를 가진 파일 자체 (`.kr.kr.md` 방지)
- 캐시/벤더 디렉토리 내 `README.md`

## 옵션 분석

### 옵션 A — 선언적 hookify 룰 (경고만)

`.claude/hookify.md-translation-sync.local.md`를 추가하여 `event: file`, `tool_matcher: "Edit|Write|MultiEdit"`와 `.md$`이면서 `.kr.md$`이 아닌 정규식 조건 사용. 액션: `.kr.md` 경로를 가리키는 `warn` 메시지 발행.

**장점:** 스크립팅 불필요, 즉시 사용 가능, 기존 `hookify.protect-*.local.md` 패턴과 일치.
**단점:** 선언적 룰 엔진은 아마도 "`filename.kr.md` 존재 여부 확인"이나 "같은 턴에 수정되었는지"를 체크하지 못함. 경로 패턴 매치만 가능. 모든 `.md` 수정마다 경고가 뜨면 `.kr.md`를 이미 업데이트 중일 때도 false positive.

### 옵션 B — Python PostToolUse 훅 (권장)

Python 스크립트를 `.claude/hooks/md_translation_sync.py`에 추가 (또는 기존 `pretooluse.py` 확장). `Edit|Write|MultiEdit`에 대해 PostToolUse에 등록.

**흐름:**

1. 툴 호출 페이로드에서 `file_path` 읽기.
2. 범위 밖, `.kr.md` 자체, 제외 목록에 해당하면 조기 종료.
3. `kr_path = replace_suffix(file_path, ".md", ".kr.md")` 계산.
4. 존재 여부 체크:
   - 없음 → Claude에게 지금 생성하라는 *system-reminder* 발행 (비차단 경고).
5. 신선도 체크:
   - 두 파일 모두 존재하되 `mtime(en) > mtime(kr) + 10초` → 영문만 업데이트됐고 이번 턴에 `.kr.md` 매치 수정 없음. 이동 전에 동기화하라는 *system-reminder* 발행.
6. 행복한 경로에선 아무것도 발행 안 함.

**장점:** 정밀한 존재/신선도 체크, 확장 용이 (세션 단위 추적, diff 기반 체크).
**단점:** 몇 줄의 Python 필요. 기존 훅 규약 준수 필요 (`.claude/hooks/`의 다른 훅 참조, 혹은 `hookify` 플러그인 ABI 준수).

### 옵션 C — Stop 훅 요약

세션 `Stop` 이벤트에서 실행: 감시 범위를 순회하여 sibling `.kr.md`보다 mtime이 N초 이상 큰 모든 `.md`를 찾아 요약 리마인더 발행.

**장점:** 간접적으로 생긴 드리프트 포착 (예: 린터에 의한, 다른 에이전트에 의한).
**단점:** 턴 끝에만 발동 — 수정은 *다음* 턴에 이루어짐 (같은 턴 아님). 옵션 B의 **보완재**로 적합, 대체재는 아님.

## 권장 접근

**옵션 B를 주(主) 훅으로** 구현 (즉시, 편집별 피드백) 하고 **옵션 C를 안전망으로** 추가 (B가 놓친 것 포착). 옵션 A는 스킵 — 선언적 엔진으로는 여기서 중요한 존재/신선도 체크가 너무 제한적이다.

## 구현 계획

### Phase 1 — 핵심 PostToolUse 훅 (옵션 B)

1. `.claude/hooks/md_translation_sync.py` 생성:
   - stdin에서 PostToolUse 이벤트 JSON 파싱.
   - `tool_name`, `tool_input.file_path` 추출.
   - 범위 필터 + 제외 목록 적용.
   - 존재 및 신선도 체크 수행.
   - 위반 시 stdout으로 `<system-reminder>` 블록 출력 ("영문 변경을 반영하도록 `경로/to/파일.kr.md`를 지금 업데이트하라").
2. 훅 등록. 두 경로:
   - (a) hookify 플러그인이 PostToolUse 스크립트 훅을 지원하면, `event: post_tool_use` (또는 등가)의 새 `.claude/hookify.md-translation-sync.local.md` 추가하여 스크립트 실행.
   - (b) 지원하지 않으면, `.claude/settings.json` → `hooks.PostToolUse`에 `command: "python .claude/hooks/md_translation_sync.py"`로 등록.
3. 가짜 이벤트 페이로드로 스크립트 단위 테스트: 쌍 없음, stale 쌍, 신선한 쌍, 범위 밖 경로, `.kr.md` 자체.

### Phase 2 — Stop 안전망 (옵션 C)

1. 동일 스크립트 확장 (또는 sibling)하여 `Stop`에서 실행:
   - 감시 범위 순회, `(en_path, kr_path, en_mtime, kr_mtime)` 튜플 수집.
   - 불일치를 통합 리마인더로 보고.
2. `settings.json`의 `hooks.Stop`에 등록.

### Phase 3 — 설정 & 튜닝

1. 범위 목록 + 제외 목록을 JSON 설정으로 이동: `.claude/hooks/md_translation_sync.config.json` — 스크립트 수정 없이 범위 조정 가능.
2. 의도적으로 한글 쌍이 없는 파일을 위한 opt-out frontmatter 플래그 추가 (예: `no-kr-translation: true`).
3. 신선도 임계값 튜닝 (10초 시작, 쌍을 순차 편집 중 false positive가 나오면 상향).

## 생성/수정 파일

| 경로 | 용도 |
|------|------|
| `.claude/hooks/md_translation_sync.py` | 메인 스크립트 (Phase 1 & 2) |
| `.claude/hooks/md_translation_sync.config.json` | 범위 + 제외 설정 (Phase 3) |
| `.claude/hookify.md-translation-sync.local.md` | Hookify 등록 (지원되면) |
| `.claude/settings.json` | `hooks.PostToolUse` / `hooks.Stop` 하 폴백 등록 |
| `.claude/CLAUDE.md` / `.kr.md` | MD 작성 규칙에 훅 동작 기록 |

## 검증

- `.kr.md` 쌍 없이 새 `.md` 파일 생성 → 훅이 즉시 리마인더 발행.
- `.kr.md` 건드리지 않고 기존 `.md` 편집 → 훅이 `.kr.md` 경로 참조 리마인더 발행.
- 신선도 윈도우 내 두 파일 편집 → 훅 침묵.
- `fs1_design_docs/**/*.md` 편집 → 훅 침묵 (범위 밖).
- `.claude/memory/foo.kr.md` 직접 편집 → 훅 침묵 (파일이 `.kr.md`로 끝남).

## 비목표

- 자동 번역 (Claude가 한글 내용을 의도적으로 작성해야 함).
- 편집 자체 차단 (리마인더만 원함 — 차단은 정당한 2단계 편집을 방해).
- 한국어 외 다른 언어로의 번역.

## 오픈 질문

- hookify 플러그인이 현재 PostToolUse급 이벤트 + 스크립트 실행을 지원하는가? 아니면 `settings.json`으로 등록 필요.
- Stop 시 보고가 리뷰 편의를 위해 diff (`git diff` HEAD 대비)를 생성할지, 아니면 불일치 쌍 목록만 나열할지?
- 파일 이름이 변경된 경우 (Git 리네임 감지 vs. 원시 `os.stat`)와 어떻게 상호작용할지?
