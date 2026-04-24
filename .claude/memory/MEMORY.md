# FS1 Project Memory Index

> This project uses internal memory: `.claude/memory/`

## Memory Management Rules

1. **MEMORY.md registers only top-level hubs** — only category documents like `go.md`, `client.md`, `game_concept.md` are linked here
2. **Sub-topics are linked in hub documents** — `codegen.md`, `go_legacy_reference.md`, etc. go in `go.md` or `client.md` reference sections, not here
3. **In-project reference docs follow the same rule** — project docs like `go/mysql_schema.md` are linked from `go.md`/`client.md`
4. **When creating a new memory file** — read the relevant category hub first (go.md/client.md), add link to its reference section. Only add to MEMORY.md for new top-level categories
5. **When deciding where to record** — check not only `.claude/memory/` files but also project docs linked from hubs (go/ADAPTED_FOLDERS.md, `.claude/rules/`, etc.) to avoid duplication and find the right location
6. **Language rule** — see CLAUDE.md "MD File Writing Rules" for the full `.kr.md` policy and exceptions

## Required Reading Per Task

- Client (FS1/) work → [client.md](client.md)
- Server (go/) work → [go.md](go.md)

## Project

- [game_concept.md](game_concept.md) — Game concept summary (genre, core systems, worldbuilding)
- [art.md](art.md) — Art pipeline rules, sprite conversion methods, asset references
- [tile_grid_system.md](tile_grid_system.md) — Tile/grid spec, island design, passability, Y-sort, objects
- [ocean_system.md](ocean_system.md) — Ocean scene architecture (rendering, ship, pathfinding, port markers)
- [TODO.md](TODO.md) — Active TODO list. Completed items are deleted, not checked off.
