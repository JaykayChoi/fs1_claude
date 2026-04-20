<!-- OMC:START -->
<!-- OMC:VERSION:4.11.6 -->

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

<!-- User customizations -->
## FS1 Project Rules

### Memory Policy
- **On session start: MUST read `.claude/memory/MEMORY.md`** — this is not optional
- Read individual memory files only when relevant to the current task
- Do not load unnecessary documents for context efficiency

### Agent Spawning Rules
- **Before spawning agents for a specific domain** (client, server, etc.), the lead MUST read the relevant memory files first (e.g., `.claude/memory/client.md` for Unity work) and embed key rules/references in the agent's prompt
- Agents do not read memory files on their own — the lead is responsible for propagating context
- For exploration-style subagents on brownfield work, see Knowledge Graphs section for the `GRAPH_REPORT.md` pre-read requirement

### Auto Team Composition
When receiving substantial work requests (code implementation, refactoring, debugging, review, etc.), assess the scale and nature of the work to automatically compose `/oh-my-claudecode:team`.

**Criteria:**
- **Direct handling**: Simple questions, config changes, memory management, minor edits to 1 file
- **Small team (2~3)**: 2~3 file edits, single feature implementation → primarily `executor`
- **Medium team (3~5)**: Multiple files, new feature development → `architect` + `executor` + `verifier` combo
- **Large team (5+)**: Architecture changes, large-scale refactoring → specialized agent pool per role
- **Debugging**: `debugger` + `tracer` combo
- **Code review**: `code-reviewer` + `security-reviewer` combo

Follow the user's explicit team composition if specified.

### Memory File Rules
- Do not create separate `feedback` type memory files
- Record feedback/rules directly in `CLAUDE.md`

### Git Rules
- When the user says "깃에 올려줘" (push to git), **always commit AND push** (not just commit)
- **Only commit/push when the user explicitly requests it.** Never auto-commit or push on your own initiative.
- **Submodule handling on push:**
  - **Commit hash change** (e.g. `-Subproject commit ffed303...` → `+Subproject commit b619e3e...`): **include in the commit**. This is an intentional submodule HEAD move that must be recorded.
  - **`-dirty` suffix only** (no hash change): **exclude from the commit**. This indicates uncommitted changes inside the submodule — those must be committed from within the submodule repo first, not captured as a dirty pointer.

### MD File Writing Rules
- All `.md` files written by Claude for record-keeping must be **written in English**
- When writing an English file, **always create a Korean translation** in the same folder as `filename.kr.md`
- `.kr.md` files are for user reference only; **Claude must NOT read `.kr.md` files** (excluded from reading targets)
- When **modifying or creating** a `.md` file, **always update/create the corresponding `.kr.md` file** as well

> **Exceptions — NO `.kr.md` required for these paths:**
> - `.omc/specs/**` (deep-interview outputs)
> - `.omc/plans/**` (planner / ralplan / autopilot plans)
> - `.omc/drafts/**`, `.omc/logs/**`, `.omc/research/**`, `.omc/tmp/**` (OMC workflow artifacts)
> - `fs1_design_docs/**` (submodule, separately managed)

> **STOP CHECK — after every `.md` file Edit or Write:**
> Ask yourself: "Is this path in the exceptions above? If not, did I create/update the corresponding `.kr.md`?"
> If NO → do it NOW before moving on.
> Do NOT rationalize with "this is just a config file" or "I'll do it later" — the rule applies to every `.md` Claude touches outside the exception paths.



### MD File Duplicate Prevention
- When creating `.md` files, **always search for existing files with similar names** (case-insensitive, across `.claude/`, `FS1/`, project root) before creating new ones — update existing files instead of creating duplicates

### Folder Structure and Restrictions
| Folder | Description | Restrictions |
|--------|-------------|-------------|
| `fs1_design_docs/` | Design documents (git submodule) | |
| `FS1/` | Unity client | C# convention: `FS1/CSHARP_CONVENTION.md` |
| `go/` | Go server and tools | Coding guide: `go/CODE.md`, `go/README.md` |


### AI Image Generation Rules
- Claude does **NOT generate images directly**. When new image assets are needed (tiles, sprites, UI art, etc.), **create a prompt and request the user to generate it**.
- Provide the exact prompt text, target resolution, and output path.
- Wait for the user to confirm the image is ready before processing/integrating it.

### CMS/Codegen File Rules
- Claude **CAN run codegen** directly (e.g. `go/codegen/codegen.exe`, `graphify`, etc.)
- To change auto-generated output, **edit the source schema/descriptor** (e.g. `go/codegen/schema/id.yml`, `go/codegen/protopro/desc/*.yml`) and re-run codegen
- When issues are found that require CMS data changes (missing enum value, CSV parse error, etc.), explain the issue with options and **wait for user decision** — CMS data CSV/Excel files are managed directly by the user

### Knowledge Graphs (graphify)
This project has two knowledge graphs:
- **Unity client** (`FS1/Assets/Scripts`): `graphify-out_unity/`
- **Go server** (`go/lobbyd`, `go/cms`, `go/common`, `go/proto`): `graphify-out_lobbyd/`

Rules:
- **Skip `GRAPH_REPORT.md` reading if ANY of these exceptions apply:**
  - Already read the relevant report earlier in this session AND no `/compact`, `/clear`, or automatic context compaction has happened since
  - Trivial single-file edit (rename, typo, one-file tweak)
  - Config, memory, or TODO tweak
  - You have recent session context for the exact file/subsystem being touched
- **If no exception applies, read `GRAPH_REPORT.md` (single pass) before Grep-walking the codebase when ANY of these hold:**
  - Answering Unity/client OR Go/server architecture questions
  - Implementing a brownfield feature that touches 3+ files
  - Touching an unfamiliar subsystem (first time in this session)

> **STOP CHECK — enforce this before the very first Grep or Read on Unity/Go code:**
> Ask yourself: "Have I read GRAPH_REPORT.md this session for this domain?"
> If NO → read it NOW, before any Grep/Read.
> Do NOT rationalize with "I'll just find one file quickly" or "this is a small lookup" — those are the exact thoughts that cause skipping. The check costs one read; skipping costs 5–10 round-trips.

- If spawning an `explore`-style subagent, pass the relevant report findings in its prompt instead of having the subagent re-read the report.
- Cost intuition: one `GRAPH_REPORT.md` read ≪ 50+ Grep/Read round-trips to reconstruct the same architecture knowledge
- After modifying Unity code, run `graphify FS1/Assets/Scripts --update` to keep the Unity graph current
- After modifying Go server code, run `graphify go/lobbyd --update` (or relevant subdir) to keep the server graph current
- How to rebuild/update the graph: `.claude/memory/graphify_update_rule.md` (only needed when user requests update)
