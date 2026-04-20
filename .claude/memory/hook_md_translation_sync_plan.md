---
name: MD translation sync hook plan
description: Implementation plan for a hook that enforces .md ↔ .kr.md pair updates
type: project
---

# Hook Plan: MD Translation Sync

## Problem

Project rule (`.claude/CLAUDE.md` — MD File Writing Rules):

> When **modifying or creating** a `.md` file, **always update/create the corresponding `.kr.md` file** as well.

In practice Claude has forgotten this rule multiple times — e.g. `CLAUDE.md` updated without `CLAUDE.kr.md`, scope .md files edited leaving the `.kr.md` stale. The consequence is silent drift: the Korean translation no longer reflects the authoritative English source.

A hook can turn this silent drift into an immediate, in-context reminder or a hard block.

## Goals

1. **Detect** every `Edit` / `Write` / `MultiEdit` that touches a `.md` file in watched scopes.
2. **Validate** that the matching `.kr.md` (a) exists and (b) was updated in the same session/turn.
3. **Prompt** Claude to fix the drift before the turn ends — either as a non-blocking system-reminder, or as a hard block on further tool use until fixed.
4. **Skip**: files that are out of scope (e.g. third-party submodules, generated files), or files that explicitly opt out via frontmatter.

## Watched Scopes

Files under these paths require `.kr.md` pairs:

- `.claude/CLAUDE.md` (and any top-level `.claude/*.md` record-keeping file)
- `.claude/memory/**/*.md`
- `FS1/*.md` (e.g. `CLIENT_ARCHITECTURE.md`, `CSHARP_CONVENTION.md`, `UI_GUIDE.md`)

Explicitly excluded:

- `fs1_design_docs/**` (submodule, separately managed)
- `.omc/specs/**`, `.omc/plans/**`, `.omc/drafts/**`, `.omc/logs/**`, `.omc/research/**`, `.omc/tmp/**` (OMC workflow artifacts — deep-interview outputs, planner / ralplan / autopilot plans; transient skill-consumed artifacts)
- Auto-generated files (detected via a standard header marker)
- Files with `.kr.md` suffix themselves (never require a `.kr.kr.md`)
- `**/README.md` living inside a dependency cache or vendored copy

## Options Analysis

### Option A — Declarative hookify rule (warn-only)

Add `.claude/hookify.md-translation-sync.local.md` with `event: file`, `tool_matcher: "Edit|Write|MultiEdit"`, and a regex condition against `.md$` but not `.kr.md$`. Action: emit a `warn` message referencing the `.kr.md` path.

**Pros:** zero scripting, instantly available, mirrors existing `hookify.protect-*.local.md` patterns.
**Cons:** the declarative rule engine likely cannot check "does `filename.kr.md` exist?" or "was it modified in the same turn?". It can only pattern-match the file path. A pure warning fires on every `.md` edit — noisy false positives when the `.kr.md` is already being updated.

### Option B — Python PostToolUse hook (preferred)

Add a Python script at `.claude/hooks/md_translation_sync.py` (or extend the existing `pretooluse.py`) and register it under PostToolUse for `Edit|Write|MultiEdit`.

**Flow:**

1. Read the tool invocation payload (`file_path`).
2. Early-exit if the path is out of watched scope, is itself `.kr.md`, or is in the exclusion list.
3. Derive `kr_path = replace_suffix(file_path, ".md", ".kr.md")`.
4. Check existence:
   - Missing → emit a *system-reminder* asking Claude to create it now (non-blocking warning level).
5. Check freshness:
   - Both files exist, but `mtime(en) > mtime(kr) + 10 seconds` → the English version was updated without a matching `.kr.md` edit in this turn. Emit a *system-reminder* asking Claude to sync before moving on.
6. Emit nothing on happy path.

**Pros:** precise existence / freshness check, easy to extend (session-level tracking, diff-based checks).
**Cons:** a few lines of Python; must match the existing hook invocation convention (see other hooks in `.claude/hooks/` if present, or follow the `hookify` plugin ABI).

### Option C — Stop hook summarization

Run on session `Stop` event: walk the watched scopes, find every `.md` whose mtime exceeds the sibling `.kr.md` mtime by > N seconds, and emit a summary reminder.

**Pros:** catches drift introduced indirectly (e.g. by linter, by another agent).
**Cons:** only fires at end of turn — the fix happens in the *next* turn, not the same one. Better as a complement to Option B, not a replacement.

## Recommended Approach

Implement **Option B as the primary hook** (immediate, per-edit feedback) and **Option C as a safety net** (catches anything Option B missed). Skip Option A — the declarative engine is too limited for the existence/freshness checks that matter here.

## Implementation Plan

### Phase 1 — Core PostToolUse hook (Option B)

1. Create `.claude/hooks/md_translation_sync.py`:
   - Parse the PostToolUse event JSON from stdin.
   - Extract `tool_name`, `tool_input.file_path`.
   - Apply the scope filter + exclusion list.
   - Run existence and freshness checks.
   - On violation, print a `<system-reminder>` block to stdout describing the expected action ("Update `path/to/file.kr.md` now to reflect the English change").
2. Register the hook. Two paths:
   - (a) If the hookify plugin supports PostToolUse script hooks, add a new `.claude/hookify.md-translation-sync.local.md` with `event: post_tool_use` (or equivalent) that shells out to the script.
   - (b) If not, register via `.claude/settings.json` → `hooks.PostToolUse` with `command: "python .claude/hooks/md_translation_sync.py"`.
3. Unit-test the script with fabricated event payloads: missing pair, stale pair, fresh pair, out-of-scope path, `.kr.md` itself.

### Phase 2 — Stop-time safety net (Option C)

1. Extend the same script (or a sibling) to run on `Stop`:
   - Walk the watched scopes, collect `(en_path, kr_path, en_mtime, kr_mtime)` tuples.
   - Report mismatches as a consolidated reminder.
2. Register under `hooks.Stop` in `settings.json`.

### Phase 3 — Config & tuning

1. Move the scope list + exclusion list into a JSON config file: `.claude/hooks/md_translation_sync.config.json` so scope can be tweaked without editing the script.
2. Add an opt-out front-matter flag (e.g. `no-kr-translation: true`) for files that intentionally have no Korean pair.
3. Tune the freshness threshold (start at 10 s, raise if false-positives appear when the pair is being edited in sequence).

## Files to Create / Modify

| Path | Purpose |
|------|---------|
| `.claude/hooks/md_translation_sync.py` | Main script (Phases 1 & 2) |
| `.claude/hooks/md_translation_sync.config.json` | Scope + exclusion config (Phase 3) |
| `.claude/hookify.md-translation-sync.local.md` | Hookify registration (if supported) |
| `.claude/settings.json` | Fallback registration under `hooks.PostToolUse` / `hooks.Stop` |
| `.claude/CLAUDE.md` / `.kr.md` | Record the hook behavior in MD File Writing Rules |

## Verification

- Create a new `.md` file with no `.kr.md` pair → hook emits a reminder immediately.
- Edit an existing `.md` without touching its `.kr.md` → hook emits a reminder referencing the `.kr.md` path.
- Edit both files within the freshness window → hook stays silent.
- Edit `fs1_design_docs/**/*.md` → hook stays silent (out of scope).
- Edit `.claude/memory/foo.kr.md` directly → hook stays silent (file ends in `.kr.md`).

## Non-Goals

- Automatic translation (Claude should still author the Korean content deliberately).
- Blocking the edit itself (we only want a reminder; blocking would interrupt legitimate two-step edits).
- Translating content across languages other than Korean.

## Open Questions

- Does the hookify plugin currently support PostToolUse-class events with script execution? If not, registration must go through `settings.json`.
- Should the Stop-time report attempt to produce a diff (`git diff` against HEAD) for reviewer convenience, or just list mismatched pairs?
- How should the rule interact with renamed files (Git rename detection vs. raw `os.stat`)?
