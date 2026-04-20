# FS1 Project Memory Index

> This project uses internal memory: `.claude/memory/`

## Memory Management Rules

1. **MEMORY.md registers only top-level hubs** — only category documents like `go.md`, `client.md`, `game_concept.md` are linked here
2. **Sub-topics are linked in hub documents** — `codegen.md`, `mysql_schema.md`, etc. go in `go.md` or `client.md` reference sections, not here
3. **In-project reference docs follow the same rule** — project docs like `go/mysql_schema.md` are linked from `go.md`/`client.md`
4. **When creating a new memory file** — read the relevant category hub first (go.md/client.md), add link to its reference section. Only add to MEMORY.md for new top-level categories
5. **When deciding where to record** — check not only `.claude/memory/` files but also project docs linked from hubs (go/CODE.md, go/ADAPTED_FOLDERS.md, FS1/CLIENT_ARCHITECTURE.md, etc.) to avoid duplication and find the right location
6. **Language rule (applies to ALL edits, not just new files)** — all `.md` memory files must be written in English. Always create/update the corresponding `.kr.md` translation alongside. This applies to inline edits of existing files too, not just new file creation. **Exception:** files under `.omc/specs/`, `.omc/plans/`, `.omc/drafts/`, `.omc/logs/`, `.omc/research/`, `.omc/tmp/`, and `fs1_design_docs/**` do NOT require `.kr.md` pairs (transient workflow artifacts or externally managed submodule). `fs1_design_docs/**` files are design docs written in **Korean** (not English) — no `.kr.md` needed and do NOT translate to English.

## Required Reading Per Task

- Client (FS1/) work → [client.md](client.md)
- Server (go/) work → [go.md](go.md)

## Project

- [game_concept.md](game_concept.md) — Game concept summary (genre, core systems, worldbuilding)
- [art.md](art.md) — Art pipeline rules, sprite conversion methods, asset references
- [tile_grid_system.md](tile_grid_system.md) — Tile/grid spec, island design, passability, Y-sort, objects
- [TODO.md](TODO.md) — Active TODO list. Completed items are deleted, not checked off.
- [graphify_update_rule.md](graphify_update_rule.md) — Graph rebuild/update mechanics. Read only when user explicitly requests a graph update.
