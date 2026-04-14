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

## API Coding Flow

1. Read packet + validate
2. Read session + validate state (`session.Default(c)`)
3. Save to DB (don't touch session)
4. Save session
5. Send packet

## Store & Cache Pattern

- `session.FSession` → `genv.FStore` (player's full game data cache)
- New Store fields must be **pointer** types
- `status` API: if nil, load from DB; otherwise return cache
- Non-status APIs: if nil, return `CodeInvalidState` (client must call status first)

## DB Rules

- Tables: plural + snake_case (e.g., `accounts`, `heroes`). No user_/player_ prefix
- Column suffixes: `_id` (ID), `_no` (CMS type), `_dt` (datetime), `_sec` (seconds), `_ms` (milliseconds)
- DB functions: `ModifySingle` (1 row), `ModifyN` (N rows), `Modify` (don't care)
- Time: server/DB local timezone (`loc=Local`), Korea (`Asia/Seoul`). Client communication uses Unix epoch (`_us`, `_um`). Use `dbe.UnixSecNow()`
- Transaction lock order: accounts → guests → users → vaults → items → mails → shops → heroes → mates → equips → jobs → quests (see go/CODE.md for full list)
