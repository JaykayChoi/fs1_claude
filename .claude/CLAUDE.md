<!-- OMC:START -->
<!-- OMC:VERSION:4.14.3 -->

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

### Working Style
- When two requested goals conflict and cannot both be achieved, pick the better one and proceed — but always report the dropped alternative separately so the user can review and choose later. Never silently drop a requested goal.
- **Locked plan decisions are re-validated at implementation start, not just trusted.** Before coding from a pre-approved plan/spec, run an explicit assumption-check pass: for each locked decision, ask whether the premise it was locked under still holds in FS1's ACTUAL topology (one shared MySQL across servers — world scoping is a `server_id` COLUMN, not a separate DB; single internal currency; localbackend twin exists). A reference architecture's implicit guarantees do NOT survive porting (e.g. uwo's per-world DB made auction server-scoping implicit — porting the column-less schema silently made it global). Make each implicit guarantee explicit or reject it, and surface the delta to the user before building on it.
- **When building a new feature, the feature name that represents it MUST be decided with the user — never coin it on your own.** A "feature name" is the identifier that names the *feature/system as a whole* and propagates across the codebase (type/class/file/package names, the term used in comments and docs. This does NOT apply to ordinary local variables, parameters, or one-off helpers — those you name yourself. The test: if the name will become *the* word everyone uses to refer to this feature, ask first; if it's incidental to one function, just write it.
- **Server + LocalBackend parity is mandatory — and when the user says "서버" it means BOTH targets.** Any change to a `go/` server handler that has a localbackend twin MUST be mirrored in the matching `FS1/Assets/Scripts/Backend/Local/Local*Backend.cs` in the SAME task — never server-only. Likewise any request phrased as "서버" applies to `go/` AND the localbackend together by default — never just one (see `.claude/rules/LOCALBACKEND.md`). If a server change genuinely should NOT be mirrored (rare), say so explicitly and ask before skipping it — do not silently leave them diverged.
- **Subagent deliverables must be written to a file, not returned as the final message.** Subagent final messages are intermittently lost in transit (only a short closing line arrives, and the content is unrecoverable afterward). For any subagent whose report matters (explore findings, reviews), instruct it to Write the full deliverable to a file (e.g. under `.omc/state/`) and read that file back; treat the chat reply as a status line only. Exception — plan mode is read-only, so file output is impossible there: have the subagent return a structured final message and re-request (SendMessage) or retry if it arrives truncated.
- **Once implementation has started, do NOT update spec/plan docs (`.omc/specs/`, `.omc/plans/`) to match code changes.** From that point the code + its comments are the source of truth. If a spec/plan update seems genuinely necessary, ASK the user first — never sync them on your own initiative.

### Terminology — "offline" / "오프라인" is BANNED as a name for the LocalBackend
- The **official term for the LocalBackend implementation / Steam build / local-authority mode is `localbackend`** — never "offline". Do not write "offline backend", "offline build", "offline mode", "the offline path", "오프라인 백엔드", "오프라인 빌드" etc. Use `localbackend` (lowercase, the official term) in all NEW comments and `.md` files.
- **EXCEPTION — keep "offline" / "오프라인" when it means the LITERAL real-world concept** (no network connection, or time elapsed while the player was NOT playing). E.g. "time elapsed while offline / 오프라인 동안 흐른 시간", "expiry uses wall-clock so a clock rollback while offline…" — these stay. The ban is only on using "offline" as a SYNONYM for the localbackend implementation, which dangerously conflates the real-offline concept with the build name.
- **The test:** if the word names *which backend / which build* → `localbackend`. If it names *the no-network / not-currently-playing state* → keep "offline". When unsure, prefer `localbackend` for anything describing the implementation's behavior.

### Terminology — `server` is the umbrella; use `go server` for the online authority
- The backend-authority concept **`server`** has TWO kinds: **`go server`** (the lobbyd online server, `go/`) and **`localbackend`** (the Steam local-authority build). `localbackend`'s official counterpart term is **`go server`**, never bare "server".
- **When a sentence names the online/lobbyd authority specifically — or contrasts it with localbackend — write `go server`, not just `server`.** E.g. "the go server validates X; the localbackend mirrors it", "mirror of the go server's `genv.TradeWorldStore`", "go-server parity".
- **Keep bare `server` only for** the umbrella concept (a statement true of EITHER authority), or transport/shape-level uses where the go/local distinction is irrelevant (`server response`, `server-aligned time`, `server-state cache`, HTTP `server`). When unsure whether a `server` means the go server specifically, prefer `go server`.

### Git Rules
- **Only commit/push when the user explicitly requests it.** Never auto-commit or push on your own initiative.
- **Submodule handling on push:**
  - **Commit hash change** (e.g. `-Subproject commit ffed303...` → `+Subproject commit b619e3e...`): **include in the commit**. This is an intentional submodule HEAD move that must be recorded.
  - **`-dirty` suffix only** (no hash change): **exclude from the commit**. This indicates uncommitted changes inside the submodule — those must be committed from within the submodule repo first, not captured as a dirty pointer.

### MD File Writing Rules
- All `.md` files written by Claude for record-keeping must be **written in English**
- `.kr.md` files are maintained by the user only; **Claude must NOT read, write, or otherwise touch `.kr.md` files** — ignore them entirely
- **No history**: do not write dates, strikethroughs, "changed from X to Y", "previously", "now uses", commit hashes, or status tables tracking when something was done. If content is now stale, **delete it entirely and write only the current state**. The doc must read as a fresh snapshot of how the system *is*, not a log of how it got there.
- When spawning a subagent for a specific domain, embed relevant rules in the prompt — agents don't auto-load rule files
- Do not create separate `feedback`-type memory files. Record feedback/rules directly in this file

### MD vs Code-Comment Split (read BEFORE writing or updating any MD)
Before adding content to any `.md`, decide **where it belongs** based on how each surface is loaded into context. Putting content in the wrong place silently breaks enforcement — a rule moved into a code comment is invisible to an agent that never opens that file.

**Loading model — this determines everything:**

| Surface | When it enters context |
|---|---|
| `CLAUDE.md` | **Always** (injected every session) |
| `.claude/rules/*.md` (`paths:`) | **Proactively, before editing** a file matching the path |
| `.claude/memory/*.md` | On demand only (must be read deliberately; index: `.claude/memory/MEMORY.md`) |
| `.claude/guide/*.md` | On demand only — step-by-step recipes (art / animation / build); browse by filename |
| **Code comments** | **Only when that exact file/region is opened and read** |

**Move to a code comment** (leave the MD with title + map + a precise pointer) when the content is **both**: (a) local to a single code location, **and** (b) only needed while editing that file. Co-located detail can't drift and shows up at the right moment because the file is read anyway. Example pattern: `LOCALBACKEND.md` keeps the domain map and says *"read the header comment on each `LocalXxxBackend` before touching a domain."*

**Keep in MD** (never move to a comment) when the content is any of:
- needed **before** a file is opened, or spans **multiple files** (cross-cutting)
- a **"don't do X" policy** or workflow rule (no natural code home)
- a **convention or architecture overview** (`CSHARP_CONVENTION`, `DI_GUIDE`) — must load proactively
- **reference tables** meant to be queried whole (`SQLITE_SCHEMA`, `MYSQL_SCHEMA`)

**Pointer precision is mandatory.** A pointer must name the exact file **and** symbol/region (`"read the class-header comment on LocalTrackBackend"`), never a vague `"see the code"`. A vague pointer gets ignored and the detail is lost.

**Default for new per-symbol/per-feature mechanics:** write it as a co-located code comment; the MD carries only the map and the precise pointer, not the mechanics themselves.

### Code-Comment History — judge necessity, don't reflexively add OR strip
The MD "No history" rule above is strict for `.md` snapshots. Code comments are more nuanced: do **not** reflexively add history, and do **not** reflexively strip it either. Before writing any history-flavored line in a code comment — "previously…", "used to…", "this was a bug", "we changed X→Y", "this approach was wrong", "(fixed)", a date — stop and ask whether a future reader genuinely needs it. Most of the time they don't, and it's wasted noise.
- **Default:** write the comment as a fresh statement of how the code *is* and *why it must be that way* — not a narrative of how it got there. Good: *"these tokens are per-scene because the additive transition starts the Ocean guide before the Homestead scene unloads."* Waste: *"we used to share one cts and it was wrong (this bug)."*
- **Keep history ONLY when** it materially stops a future reader from re-introducing a real problem AND that reason is non-obvious from the current code. Even then, phrase it as a **forward-looking invariant/guard** ("must stay separate because <constraint>"), never as a story about the past mistake or a "(was a bug)" / "(fixed)" tag.
- **The test:** keep the *constraint* that justifies the current shape; drop the *fact that a past version got it wrong*. The first prevents regressions; the second is just storytelling. When unsure, omit the history and state only the present rationale.

### MD File Duplicate Prevention
- When creating `.md` files, **always search for existing files with similar names** (case-insensitive, across `.claude/`, `FS1/`, project root) before creating new ones — update existing files instead of creating duplicates

### Folder Structure
| Folder | Description |
|--------|-------------|
| `FS1/` | Unity client |
| `go/` | Go server and tools |
| `reference/` | Read-only archive (hook-protected: no edits/deletes; creating new files is allowed) |
| `fs1_design_docs/` | Design-doc git submodule — user-managed, hook-protected (exception: `07. Tech/Cheat (Console command).md` is Claude-editable) |
| `docs/` | HTML mirror of the `.md` docs, generated by `/docs-sync` |
| `graphify-out_unity/`, `graphify-out_lobbyd/` | Knowledge graphs (see Knowledge Graphs section) |

### CMS/Codegen File Rules
- Claude **CAN run codegen** directly (e.g. `go/codegen/codegen.exe`, `graphify`, etc.)
- To change auto-generated output, **edit the source schema/descriptor** (e.g. `go/codegen/schema/id.yml`, `go/codegen/protopro/desc/*.yml`) and re-run codegen
- When issues are found that require CMS data changes (missing enum value, CSV parse error, etc.), explain the issue with options and **wait for user decision** — CMS data CSV/Excel files are managed directly by the user

### Unity Editor Automation Rules
- Unity Editor tasks (Inspector wiring, scene edits, component setup) are handled directly via `unity-cli` — never ask the user. See `.claude/rules/UNITY_CLI.md` (auto-attached on FS1/ edits) for commands.
- **Always run `unity-cli status --ignore-version-mismatch` first** before assuming the editor is unavailable. A connection error on one command does not mean the editor is closed.

### Knowledge Graphs (graphify)
Two graphs: `graphify-out_unity/` (Unity client), `graphify-out_lobbyd/` (Go server). Read the relevant `GRAPH_REPORT.md` once per session before any Grep/Read when answering architecture questions, touching an unfamiliar subsystem, or implementing a brownfield feature spanning 3+ files. Skip for trivial single-file edits, config/memory/TODO tweaks, or if already read this session. One report read ≪ 50+ Grep/Read round-trips to reconstruct the same knowledge. For subagents, pass findings in the prompt rather than having the subagent re-read.
