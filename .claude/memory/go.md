---
name: Go Server
description: go/ server overview — conventions, architecture, DB rules, work rules, folder status
type: project
---

# Go Server (go/)

> Details: `go/CODE.md`, `go/README.md`

## Work Rules

- On "디비 스키마 정리해줘" request: read `go/mig/migrations/` files in filename ascending order, apply Up only, update `go/mysql_schema.md`. Record last migration filename

## Reference Documents

- `go/ADAPTED_FOLDERS.md` — Structure docs for 5 adapted folders (cms, cmstool, codegen, proto, runner)
- `go/mysql_schema.md` — Final MySQL schema (migration result). Reference for DB work
- `.claude/memory/codegen.md` — Codegen pipeline details (schema, templates, generation methods)
- `.claude/memory/go_legacy_reference.md` — **MUST READ**: Differences between japchae (old project) and FS1. Read before working with old_go or restoring legacy commented code.
- `.claude/memory/go_legacy_restoration.md` — Preferred approach for restoring commented-out legacy code (diff minimization, call-site preservation, internal commenting)

## old_go/ — Previous Project Reference

**Location**: `C:/work/fs1_claude/old_go/` (git-ignored, reference only)

Previous project (japchae) Go source — identical structure to `go/` but with old module name `japchae`.
Reference when restoring commented-out code that needs helper functions or patterns.

Key reference files:
- `old_go/cms/support_item.go` — `IsUniqueType`, `IsVaultType`, `IsSimpleUniqueItemOpt`, `GetTimeContractDurationSec`, `GetItemMaxAmount`, `CanIncItemAmount`, `CanDecItemAmount`, equip slot helpers
- `old_go/cms/support.go` — general CMS helpers
- `old_go/cms/support_adv.go`, `support_hunt.go`, `support_track.go`, etc. — domain-specific helpers

**When copying**: change module import `japchae/` → `fs1/`, remove `.go` extension from imports if present.

## Folder Status

Contains files carried over from previous project (japchae). go.mod module name change `japchae`→`fs1` completed.

**Adapted:**
- `cms/`, `cmstool/`, `codegen/`, `proto/`, `runner/`

**lobbyd compilation: Success (2026-03-27)**
- ~200 files with old project CMS/Proto references block-commented with `/* */`
- Targets: genv/, wdb/, route/, world/, social/, session/, wredis/, aid/, prom/, gm/, hack/, etc.
- Searchable via `// FS1:` marker. Reference when implementing new features to restore/rewrite

**Needs cleanup:**
- `botm/`, `botv/`, `common/`, `config/`, `etcd/`, `excel/`, `jcvm/`, `log/`, `metrics/`, `mig/`, `pushd/`, `rif/`, `serr/`

## Folder Structure

| Folder | Description |
|--------|-------------|
| `lobbyd/` | Main game server |
| `cms/` | CMS (design data) |
| `cmstool/` | CMS Excel→CSV tool |
| `codegen/` | Code auto-generation |
| `common/` | Common library |
| `proto/` | Protocol definitions |
| `runner/` | Server launcher |
| `botm/`, `botv/` | Bots |
| `excel/` | Excel processing |

## Coding Style

### Naming
- Filenames: `snake_case`
- Interface: `i/I + CamelCase`, Enum: `e/E + CamelCase`, Type: `f/F + CamelCase`
- Global variables: `g/G + CamelCase` (omit G when grouped by package)
- Global functions/constants: `CamelCase`, Local variables/functions: `camelCase`
- Self reference in member functions: `this`

### Errors
- Start lowercase, wrap: `fmt.Errorf("cannot make X: %w", err)`

### Logging
- zapper (JSON), message starts uppercase, keys `CamelCase`

## API Coding Flow — CRITICAL

**Write APIs MUST follow this exact sequence:**

1. Read packet + validate
2. Read session + validate state (`session.Default(c)`)
3. **Build changes** (compute diff using in-memory state, e.g. `witem.IncItemGroupToDiff`)
4. **Save to DB** (`wdb.SaveInventory` etc.)
5. **Save to memory** (update `s.Store()` fields from the built changes)
6. **Send packet** (response)

**Why the memory save is not optional:**

`build changes` typically reads from in-memory Store state. If you save to DB but forget to update memory, the next API call in the same session will build its changes against stale memory — producing silent data-loss bugs.

Classic bug pattern: "Player buys item — DB has `gold -= 100`, `items += 1 potion`, but memory still shows old gold. Next API call computes 'can afford' from stale memory → gives another free purchase, etc." The user gets an item AND keeps the money because we rolled the money back in memory.

Read APIs (`status` endpoints) are the only exception: they just `load → cache in memory → respond`.

## Store & Cache Pattern

- `session.FSession` → `genv.FStore` (player's full game data cache)
- New Store fields must be **pointer** types (or slices, nil-checkable)
- `status` API: if nil → load from DB, cache, return. If cached → return cache.
- Non-status APIs: if Store field is nil, return `CodeInvalidState` (client must call status first)
- **Every write API must mirror its DB change into `s.Store()` before responding.** See API Coding Flow above.

## RDB Access Order — CRITICAL (deadlock prevention)

**Before writing ANY code that runs multiple table operations inside a single transaction (`gDbe.NewBatch`) — you MUST open `go/CODE.md` and verify the access order.** Writing transaction code without checking this file is a defect, even when the order happens to be correct by luck.

**Current order (authoritative source: `go/CODE.md`):**
accounts → guests → apple_accounts → google_accounts → users → nicknames → vaults → items → facilities → ... (see `go/CODE.md` for full list)

**When adding a new table:** add it to the order list in `go/CODE.md` first, then write the transaction code. If you add a table without updating CODE.md, future transactions may be written assuming a different order and deadlock in production.

## DB Rules

- Tables: plural + snake_case (e.g., `accounts`, `heroes`). No user_/player_ prefix
- Column suffixes: `_id` (ID), `_no` (CMS type), `_dt` (datetime), `_sec` (seconds), `_ms` (milliseconds)
- DB functions: `ModifySingle` (1 row), `ModifyN` (N rows), `Modify` (don't care)
- Time: server/DB local timezone (`loc=Local`), Korea (`Asia/Seoul`). Client communication uses Unix epoch (`_us`, `_um`). Use `dbe.UnixSecNow()`

## Time Field Convention

Three layers with DIFFERENT naming — do not mix them up:

| Layer | Suffix | Example | Notes |
|-------|--------|---------|-------|
| DB column | `_dt` | `end_dt`, `created_dt` | DATETIME, server/DB local tz |
| Go struct field | `XxxTime` (`time.Time`) | `EndTime`, `CreatedTime` | In-memory runtime type |
| **Proto / client-facing** (`co.yml`, `l2c.yml`, `c2l.yml`) | **`_us` or `_um`** | `end_us` (`cms.i64_id`), `reset_um` | **Unix epoch seconds or millis** |

- **DB DATETIME NULL** → scan into `sql.NullTime`, convert via `dbe.ToTime(&nt)`. NULL → `time.Time{}` (zero value)
- **Do not add a separate `HasXxx bool` flag** — use `t.IsZero()` to detect the NULL/unset state
- **Saving a zero time as NULL**: use `interface{}`; if `!t.IsZero()` pass the time, else pass `nil`. The mysql driver handles NULL correctly.
- **Never use `_dt` in proto yaml.** Client communication is always Unix epoch. Convert when mapping `wdb.FFacility.EndTime` (`time.Time`) → `co.FFacility.EndUs` (`cms.FI64Id`) via `t.Unix()`.

Example pattern:
```go
// in-memory (genv)
type FFacilityItem struct {
    EndTime time.Time // zero == DB NULL
}

// DB load (wdb/facility.go) — DB column is `end_dt`
var endDt sql.NullTime
rows.Scan(..., &endDt, ...)  // select "... end_dt ..."
item.EndTime = dbe.ToTime(&endDt)

// DB save (wdb/facility.go) — column list uses `end_dt`
var endDt any
if !f.EndTime.IsZero() { endDt = f.EndTime } else { endDt = nil }
builder.AddValues(..., endDt, ...)

// Proto mapping (route/facility/facility.go) — proto field is `end_us`
endUs := cms.FI64Id(0)
if !f.EndTime.IsZero() { endUs = cms.FI64Id(f.EndTime.Unix()) }
return co.FFacility{ ..., EndUs: endUs }

// co.yml declaration (NEVER _dt in proto)
// - name: end_us
//   type: cms.i64_id
```
