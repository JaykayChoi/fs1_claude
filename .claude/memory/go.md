---
name: Go Server
description: go/ server overview — reference docs, old_go, folder status
type: project
---

# Go Server (go/)

## Work Rules

- **If Go server work changes patterns or conventions** (new DB patterns, error handling, API flow, lock order, time handling, etc.), **update `.claude/rules/GO_RULE.md`** to match. The doc must always reflect the actual server codebase.

## Reference Documents

- `go/ADAPTED_FOLDERS.md` — Structure docs for 5 adapted folders (cms, cmstool, codegen, proto, runner)
- `go/mysql_schema.md` — Final MySQL schema (migration result). Reference for DB work
- `.claude/memory/codegen.md` — Codegen pipeline details (schema, templates, generation methods)
- `.claude/memory/go_legacy_reference.md` — **MUST READ**: Differences between japchae (old project) and FS1. Read before working with old_go or restoring legacy commented code.
- `.claude/memory/go_legacy_restoration.md` — Preferred approach for restoring commented-out legacy code (diff minimization, call-site preservation, internal commenting)

## reference/old_japchae_go/ — Previous Project Reference

**Location**: `C:/work/fs1_claude/reference/old_japchae_go/` (git-ignored, reference only)

Previous project (japchae) Go source — identical structure to `go/` but with old module name `japchae`.
Reference when restoring commented-out code that needs helper functions or patterns.

Key reference files:
- `reference/old_japchae_go/cms/support_item.go` — `IsUniqueType`, `IsVaultType`, `IsSimpleUniqueItemOpt`, `GetTimeContractDurationSec`, `GetItemMaxAmount`, `CanIncItemAmount`, `CanDecItemAmount`, equip slot helpers
- `reference/old_japchae_go/cms/support.go` — general CMS helpers
- `reference/old_japchae_go/cms/support_adv.go`, `support_hunt.go`, `support_track.go`, etc. — domain-specific helpers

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

## CMS `_no` vs DB `_id` — Key Distinction

| Suffix | Meaning | Source | Example |
|--------|---------|--------|---------|
| `_no` | CMS type number (what kind of thing) | `cmstype_gen.go` (server) / `CmsType.cs` (client) | `FacilityNo`, `CrewNo`, `ItemNo` |
| `_id` | DB unique instance ID (which specific row) | `id.yml` → codegen | `FacilityId`, `ItemId` |

- `id.yml` is **only** for DB instance IDs — never add `_no` types there
- Some entities have both (e.g. facility: `facility_no` = kind, `facility_id` = instance)
- Some entities have only `_no` and no `_id` — e.g. **crew**: `crew_no` only, no per-row unique ID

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

