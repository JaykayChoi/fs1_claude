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
- **A new feature's *name* MUST be decided with the user — never coin it yourself.** The name is the identifier that propagates across the codebase (type/class/file/package names, comments, docs) and becomes *the* word everyone uses for the feature; ordinary local vars, params, and one-off helpers you name yourself.
- **`server` / "서버" means BOTH the go server AND the localbackend (the Steam local-authority build) — parity is mandatory.** Any change to a `go/` handler with a localbackend twin MUST be mirrored in the matching `FS1/Assets/Scripts/Backend/Local/Local*Backend.cs` in the SAME task; the two must behave and be implemented identically, never server-only. If a change genuinely should NOT be mirrored (rare), say so and ask before skipping — never silently leave them diverged. **Never call the localbackend "offline"** — keep "offline"/"오프라인" only for the literal no-network / not-currently-playing state (e.g. "오프라인 동안 흐른 시간").
- **Once implementation has started, do NOT update spec/plan docs (`.omc/specs/`, `.omc/plans/`) to match code changes.** From that point the code + its comments are the source of truth. If a spec/plan update seems genuinely necessary, ASK the user first — never sync them on your own initiative.

### Git Rules
- **Only commit/push when the user explicitly requests it.** Never auto-commit or push on your own initiative.

### Writing Docs & Comments

**MD files (record-keeping):** English only. **No history** — no dates, strikethroughs, "changed X→Y", "previously", commit hashes, or status tables; if stale, delete it and write only the current state (how the system *is*, not how it got there). Don't create `feedback`-type memory files; record feedback/rules in this file. Subagents don't auto-load rule files — embed relevant rules in their prompt.

**Where content goes.** Default new per-symbol/per-feature mechanics to a **co-located code comment** (can't drift; loads exactly when the file is read), leaving the MD only a title + map + a **precise pointer** naming the exact file **and** symbol/region (`"the class-header comment on LocalTrackBackend"`), never a vague "see the code". Put in an MD only what's cross-cutting/multi-file, a "don't do X" policy, a convention/architecture overview, or a reference table queried whole.

**History in code comments** (MD is strict no-history above; comments are nuanced). Don't reflexively add OR strip it. Default: state how the code *is* and *why it must be*, not how it got there. Keep a history line ONLY when it stops a reader from re-introducing a real problem AND that's non-obvious from the code — even then phrase it as a forward-looking invariant ("must stay separate because <constraint>"), never a "(was a bug)"/"(fixed)" story. Test: keep the *constraint*, drop the *fact that a past version got it wrong*.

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

### Building UI from an HTML Design

When asked to build or match a UI from a design (e.g. `reference/claude_design/<feature>/project/*.dc.html`), the **design file is the spec, not a loose reference.** The #1 cause of a "이거 디자인이랑 다르잖아" result is building from the functional plan and *approximating* the visuals — fidelity tracks exactly how much of the design you actually read. Rules:

- **Read the WHOLE design BEFORE writing any UXML/USS/View** — every section/tab of the `.dc.html` AND its design-system token files (`_ds/.../tokens/colors.css`, `spacing.css`, `typography.css`). The exact colors/spacing/sizes live in the token files; **extract the real token values** (`--gold #FFD66B`, `--text-cream #FFE9B0`, …) and use them — **never invent a "plausible" color or size.** You cannot reproduce what you have not read.
- **The design governs the LOOK; "mirror existing X HUD" governs only the ARCHITECTURE.** When a plan/request names both an existing in-game pattern AND a design file, follow the existing pattern for wiring (MVVM / DI / base classes / navigation) but the DESIGN for layout, color, structure, sizes, and component shapes. If the two conflict visually, the design wins — or ask. Do NOT silently pick the existing-code look because it is easier.
- **Reproduce section by section; never approximate an un-read part.** Map each design element → an implemented element and cover every one.
- **Honor FS1 constraints the HTML ignores, and state each divergence explicitly** — never silently follow the HTML into a rule violation, never silently diverge without saying so: the guild-UI **≥22px minimum font** (the design's 12–16px text scales up, so it reads less dense than the mockup), USS has **no `linear-gradient()`** (approximate a gradient with a solid mid-tone), and **do NOT import a new art asset** (background image, stickers, icons) without asking first.
- **Confirm scope before a large rewrite:** all sections at once vs. iterate; which assets to import; and which "design elements" are actually NEW FEATURES (new backend/data/interaction), not just styling. Ask rather than guess before a big blind build.
- **A functional pass is NOT a fidelity pass. `unity-cli` cannot screenshot UI Toolkit**, so compile / DI-smoke / `resolvedStyle` checks prove the UI WORKS, never that it MATCHES the design. For any "match the design" task, get an **early visual checkpoint** — render ONE section and let the user look before building the rest — and iterate on their visual feedback. Never report a fidelity task "done" on functional evidence alone.

### Knowledge Graphs (graphify)
Two graphs: `graphify-out_unity/` (Unity client), `graphify-out_lobbyd/` (Go server). Read the relevant `GRAPH_REPORT.md` once per session before any Grep/Read when answering architecture questions, touching an unfamiliar subsystem, or implementing a brownfield feature spanning 3+ files. Skip for trivial single-file edits, config/memory/TODO tweaks, or if already read this session. One report read ≪ 50+ Grep/Read round-trips to reconstruct the same knowledge. For subagents, pass findings in the prompt rather than having the subagent re-read.
