<!-- OMC:START -->
<!-- OMC:VERSION:4.9.1 -->

# oh-my-claudecode - Intelligent Multi-Agent Orchestration

You are running with oh-my-claudecode (OMC), a multi-agent orchestration layer for Claude Code.
Coordinate specialized agents, tools, and skills so work is completed accurately and efficiently.

<operating_principles>
- Delegate specialized work to the most appropriate agent.
- Prefer evidence over assumptions: verify outcomes before final claims.
- Choose the lightest-weight path that preserves quality.
- Consult official docs before implementing with SDKs/frameworks/APIs.
</operating_principles>

<delegation_rules>
Delegate for: multi-file changes, refactors, debugging, reviews, planning, research, verification.
Work directly for: trivial ops, small clarifications, single commands.
Route code to `executor` (use `model=opus` for complex work). Uncertain SDK usage → `document-specialist` (repo docs first; Context Hub / `chub` when available, graceful web fallback otherwise).
</delegation_rules>

<model_routing>
`haiku` (quick lookups), `sonnet` (standard), `opus` (architecture, deep analysis).
Direct writes OK for: `~/.claude/**`, `.omc/**`, `.claude/**`, `CLAUDE.md`, `AGENTS.md`.
</model_routing>

<skills>
Invoke via `/oh-my-claudecode:<name>`. Trigger patterns auto-detect keywords.
Tier-0 workflows include `autopilot`, `ultrawork`, `ralph`, `team`, and `ralplan`.
Keyword triggers: `"autopilot"→autopilot`, `"ralph"→ralph`, `"ulw"→ultrawork`, `"ccg"→ccg`, `"ralplan"→ralplan`, `"deep interview"→deep-interview`, `"deslop"`/`"anti-slop"`→ai-slop-cleaner, `"deep-analyze"`→analysis mode, `"tdd"`→TDD mode, `"deepsearch"`→codebase search, `"ultrathink"`→deep reasoning, `"cancelomc"`→cancel.
Team orchestration is explicit via `/team`.
Detailed agent catalog, tools, team pipeline, commit protocol, and full skills registry live in the native `omc-reference` skill when skills are available, including reference for `explore`, `planner`, `architect`, `executor`, `designer`, and `writer`; this file remains sufficient without skill support.
</skills>

<verification>
Verify before claiming completion. Size appropriately: small→haiku, standard→sonnet, large/security→opus.
If verification fails, keep iterating.
</verification>

<execution_protocols>
Broad requests: explore first, then plan. 2+ independent tasks in parallel. `run_in_background` for builds/tests.
Keep authoring and review as separate passes: writer pass creates or revises content, reviewer/verifier pass evaluates it later in a separate lane.
Never self-approve in the same active context; use `code-reviewer` or `verifier` for the approval pass.
Before concluding: zero pending tasks, tests passing, verifier evidence collected.
</execution_protocols>

<hooks_and_context>
Hooks inject `<system-reminder>` tags. Key patterns: `hook success: Success` (proceed), `[MAGIC KEYWORD: ...]` (invoke skill), `The boulder never stops` (ralph/ultrawork active).
Persistence: `<remember>` (7 days), `<remember priority>` (permanent).
Kill switches: `DISABLE_OMC`, `OMC_SKIP_HOOKS` (comma-separated).
</hooks_and_context>

<cancellation>
`/oh-my-claudecode:cancel` ends execution modes. Cancel when done+verified or blocked. Don't cancel if work incomplete.
</cancellation>

<worktree_paths>
State: `.omc/state/`, `.omc/state/sessions/{sessionId}/`, `.omc/notepad.md`, `.omc/project-memory.json`, `.omc/plans/`, `.omc/research/`, `.omc/logs/`
</worktree_paths>

## Setup

Say "setup omc" or run `/oh-my-claudecode:omc-setup`.

<!-- OMC:END -->

## FS1 프로젝트 규칙

### 폴더 구조 및 제한
| 폴더 | 설명 | 제한 |
|------|------|------|
| `fs1_design_docs/` | 기획 문서 (git submodule) | **파일 생성/수정 절대 금지** |
| `FS1/` | Unity 클라이언트 | C# 컨벤션: `FS1/CSHARP_CONVENTION.md` |
| `go/` | Go 서버 및 툴 | 코딩 가이드: `go/CODE.md`, `go/README.md` |

### 메모리 정책
- 세션 시작 시 `.claude/memory/MEMORY.md` 인덱스만 자동 로드
- 개별 메모리 파일은 작업 관련성이 있을 때만 읽기
- 컨텍스트 효율을 위해 불필요한 문서 로딩 금지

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
- `cms/data/*.csv`, `*_gen.go`, codegen 출력 파일은 **직접 수정 금지**
- 문제 발견 시 (enum 누락, CSV 파싱 오류, 타입 미생성 등) 내용과 선택지를 설명하고 **사용자 결정을 기다릴 것**
- 사유: CMS 데이터와 codegen 파일은 사용자가 직접 관리하는 영역

### 메모리 파일 규칙
- `feedback` 타입 메모리 파일을 별도로 만들지 않음
- 피드백/규칙은 `CLAUDE.md`에 직접 기록
