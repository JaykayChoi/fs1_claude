---
paths:
  - "FS1/Assets/Scripts/Backend/Local/**"
---

# SQLite Schema (Offline / Steam LocalBackend)

> This file represents the final schema produced by replaying the embedded migration
> chain (`FS1/Assets/Scripts/Backend/Local/Migrations/`). It is the per-user **encrypted**
> SQLite DB (`Application.persistentDataPath/LocalBackend_{steamId}.db`, SQLite3 Multiple
> Ciphers) that backs the offline Steam build. The migration chain is the sole schema
> source — there is no `EnsureSchemaAsync`. Update this file whenever a migration adds,
> drops, or changes a `CREATE TABLE` / `CREATE INDEX`. See `LOCALBACKEND.md` for the
> persistence model, in-memory `Secure*` authority, and the per-domain load/mutation
> pattern, and the `## migrations` section below for the tracking table.

## Conventions

- **One DB per Steam user.** The encryption key is derived per-SteamID, so each user gets
  their own file.
- **`save_id` is the partition key.** Every domain table keys on `save_id` with
  `FK → save_files(save_id) ON DELETE CASCADE`, so deleting a save row cascades all of its
  data.
- **Schema versioning is per-DB, not per row.** The applied-migration ids in the
  `migrations` table are the single version source (see `## migrations`); domain tables
  carry no version column.
- **Timestamps**: `created_at` / `last_played_at` / `updated_at` and all `*_us` columns
  (`mails.created_us` / `read_us` / `expire_us`, `facilities.producing_start_us`,
  `fleets.move_start_us`) are unix **seconds** (INTEGER). The `_us` suffix is the wire
  convention (`u` = unix), matching the go server (which stamps `Time.Unix()` /
  `timeop.UnixSecNow()`) and the proto `_us` fields ("unix epoch seconds").
- **Instance ids** (`item_id`, `mail_id`, `facility_id`) are minted `SELECT MAX(id)+1` per
  save (no server snowflake — deterministic single-player). `crew_no` / `fleet_idx` are
  natural CMS keys.
- **`PRAGMA foreign_keys = ON`** is set per connection so the CASCADEs are enforced.

## save_files

One row per save slot. `steam_id` links the save to a Steam account; `owner_id` is the
in-game AccountId minted at CreateNew time. `character_name` / `settlement_name` are
populated in-game and nullable. `save_status` is `active` or `corrupted`.

```sql
CREATE TABLE IF NOT EXISTS save_files (
    save_id TEXT PRIMARY KEY,
    steam_id INTEGER NOT NULL,
    owner_id INTEGER NOT NULL,
    save_name TEXT NOT NULL,
    character_name TEXT,
    settlement_name TEXT,
    created_at INTEGER NOT NULL,
    last_played_at INTEGER NOT NULL,
    playtime_seconds INTEGER NOT NULL DEFAULT 0,
    save_status TEXT NOT NULL DEFAULT 'active',
    thumbnail_path TEXT
);

-- List / sort a user's saves by most-recently played (Continue button picks saves[0]).
CREATE INDEX IF NOT EXISTS idx_save_files_steam_lastplayed
    ON save_files(steam_id, last_played_at DESC);
```

## save_state

One row per `save_files` row. Holds the binary save blob. (`save_blob` is currently an
empty `byte[0]` — domain state lives in the per-domain tables below, not in this blob.)

```sql
CREATE TABLE IF NOT EXISTS save_state (
    save_id TEXT PRIMARY KEY REFERENCES save_files(save_id) ON DELETE CASCADE,
    save_blob BLOB NOT NULL,
    updated_at INTEGER NOT NULL
);
```

## items

Offline inventory. Folds the server's merged inventory (items + vaults) into one table
keyed on the **instance** id (`item_id`), mirroring the server `items` PK `(user_id,
item_id)` — not `item_no`, which would collapse distinct unique instances. Holds everything
except facility-type and crew-type items (those route elsewhere via `ItemTypeEx`). `opt` is
a JSON string. Stack-merge by `item_no` for stackable types; unique items are one row each.

```sql
CREATE TABLE IF NOT EXISTS items (
    save_id TEXT NOT NULL REFERENCES save_files(save_id) ON DELETE CASCADE,
    item_id INTEGER NOT NULL,
    item_no INTEGER NOT NULL,
    amount INTEGER NOT NULL,
    lv INTEGER NOT NULL,
    opt TEXT NOT NULL DEFAULT '{}',
    PRIMARY KEY (save_id, item_id)
);

CREATE INDEX IF NOT EXISTS idx_items_save_id ON items(save_id);
```

## crews

Offline crew ownership. The server `crews` table keys on `(user_id, crew_no)` — binary
ownership with no per-crew instance id — so the offline mirror uses `(save_id, crew_no)`.
`crew_no` is the CMS crew identity/type, not an economy value, so there is no amount column:
a row's mere existence means "owned".

```sql
CREATE TABLE IF NOT EXISTS crews (
    save_id TEXT NOT NULL REFERENCES save_files(save_id) ON DELETE CASCADE,
    crew_no INTEGER NOT NULL,
    PRIMARY KEY (save_id, crew_no)
);

CREATE INDEX IF NOT EXISTS idx_crews_save_id ON crews(save_id);
```

## fleets

Offline fleet table, mirror of the server `(user_id, fleet_idx)` keyed on `(save_id,
fleet_idx)`. The 4 position columns (`pos_x` / `pos_y` / `target_pos_x` / `target_pos_y`)
are the cheat-relevant numerics the in-memory model wraps in `SecureInt`; `fleet_idx` is the
plain fleet identity. `move_start_us` is a unix-seconds timestamp and is NULLABLE — offline
fleets are stationary at-rest snapshots (the client recomputes motion from
pos/target/move_start), so a new save seeds it NULL.

```sql
CREATE TABLE IF NOT EXISTS fleets (
    save_id TEXT NOT NULL REFERENCES save_files(save_id) ON DELETE CASCADE,
    fleet_idx INTEGER NOT NULL,
    pos_x INTEGER NOT NULL DEFAULT 0,
    pos_y INTEGER NOT NULL DEFAULT 0,
    target_pos_x INTEGER NOT NULL DEFAULT 0,
    target_pos_y INTEGER NOT NULL DEFAULT 0,
    move_start_us INTEGER,
    PRIMARY KEY (save_id, fleet_idx)
);

CREATE INDEX IF NOT EXISTS idx_fleets_save_id ON fleets(save_id);
```

## mails

Offline mail table, mirror of the server mail-per-`(user, mail_id)` keyed on `(save_id,
mail_id)`. `state` is the cheat-relevant numeric the in-memory model wraps in `SecureInt`
(it gates reward claiming); attachment amounts inside the JSON are wrapped in `SecureLong`.
`mail_id` / `cms_id` are plain identity; `created_us` / `read_us` / `expire_us` are plain
unix-seconds timestamps. `attachment` is a JSON TEXT array of item rewards
(`[{No, Amount}, ...]`). `title` / `body` / `attachment` are NULLABLE (a mail may carry
none). `SenderName` / `SenderProfile` are NOT stored — they are resolved from CMS
(`cms.GetMail`) at DTO-build time.

```sql
CREATE TABLE IF NOT EXISTS mails (
    save_id TEXT NOT NULL REFERENCES save_files(save_id) ON DELETE CASCADE,
    mail_id INTEGER NOT NULL,
    cms_id INTEGER NOT NULL,
    state INTEGER NOT NULL,
    created_us INTEGER NOT NULL,
    read_us INTEGER NOT NULL DEFAULT 0,
    expire_us INTEGER NOT NULL DEFAULT 0,
    set_expiry_on_attachment INTEGER NOT NULL DEFAULT 0,
    title TEXT,
    body TEXT,
    body_format_value INTEGER NOT NULL DEFAULT 0,
    attachment TEXT,
    PRIMARY KEY (save_id, mail_id)
);

CREATE INDEX IF NOT EXISTS idx_mails_save_id ON mails(save_id);
```

## facilities

Offline facility table, mirror of the server `(user_id, facility_id)` keyed on `(save_id,
facility_id)`. The cheat-relevant numerics the in-memory model wraps in `SecureInt` are
`state` / `pos_x` / `pos_y` / `produced_count` (placement, production state, produced
amount). `facility_id` is the plain instance identity, `facility_no` the CMS facility type,
`producing_item_no` the item being produced, `assigned_crew_no` the assigned crew — all
plain. `direction` is a 0/1 cosmetic orientation flag (the client renders it as sprite
flipX) — held as a PLAIN int on the in-memory model (NOT `SecureInt`): it is not
cheat-relevant economic state (not an amount/level/resource), just a display orientation. A
Move persists it (including a pure rotation that changed only `direction`), and a value
outside {0,1} is rejected (`InvalidParam`). `producing_start_us` is a unix-seconds timestamp
and is NULLABLE (a non-producing facility has no recorded start). `opt` is a JSON options
blob held for persistence faithfulness (the Facility DTO has no Opt field, so `ToStatusDtos`
never emits it). Inventory-state facilities also load (so a later placement Move finds them
in the cache).

```sql
CREATE TABLE IF NOT EXISTS facilities (
    save_id TEXT NOT NULL REFERENCES save_files(save_id) ON DELETE CASCADE,
    facility_id INTEGER NOT NULL,
    facility_no INTEGER NOT NULL,
    state INTEGER NOT NULL,
    pos_x INTEGER NOT NULL DEFAULT 0,
    pos_y INTEGER NOT NULL DEFAULT 0,
    direction INTEGER NOT NULL DEFAULT 0,
    producing_item_no INTEGER NOT NULL DEFAULT 0,
    produced_count INTEGER NOT NULL DEFAULT 0,
    producing_start_us INTEGER,
    assigned_crew_no INTEGER NOT NULL DEFAULT 0,
    opt TEXT NOT NULL DEFAULT '{}',
    PRIMARY KEY (save_id, facility_id)
);

CREATE INDEX IF NOT EXISTS idx_facilities_save_id ON facilities(save_id);
```

## migrations

The schema-version tracking table — the single source of truth for which migrations have
been applied to this DB. It is the version source (no table carries a per-row version
column). It is the only table bootstrapped unconditionally (`SaveMigrationRunner` creates it with `IF NOT EXISTS` before
reading applied ids); every other table is created by a migration in the chain. `id` is the
timestamp-prefixed migration id (sorts chronologically by ordinal compare); `applied_at` is
unix seconds. The runner refuses to open a DB whose `migrations` table contains an id not
known to this client (a save from a newer game version), and applies, in ascending id order,
every embedded migration whose id is absent.

```sql
CREATE TABLE IF NOT EXISTS migrations (
    id TEXT PRIMARY KEY,
    applied_at INTEGER NOT NULL
);
```

## Changing the schema (migration workflow)

The migration chain is the ONLY way to change this schema — there is no
`EnsureSchemaAsync`. At open, `SaveMigrationRunner` applies, **forward-only and in
ascending id order**, every embedded migration whose id is not yet in the DB's
`migrations` table; existing player saves migrate in place and are **never wiped** for a
version reason (the open-flow lanes + refuse-not-wipe guarantee live in `LOCALBACKEND.md`
§7). To change the schema:

1. **Add a migration file** `Backend/Local/Migrations/Migration_NNNN_<name>.cs`
   implementing `ISaveMigration`:
   - `Id` — a new `"YYYYMMDDhhmmss-<name>"` id, unique and strictly greater than every
     existing id.
   - `Up` — the forward SQL (may hold several `;`-separated statements; the runner splits
     and runs them one at a time).
   - `Down` — the reverse SQL, **DEV/TEST only** (the forward-only runtime never runs it).
2. **Register it** in `SaveMigrations.All` (`SaveMigrations.cs`) in ascending id order.
   The static `Validate` fails fast on a duplicate / out-of-order / empty id.
3. **Write the `Up`:**
   - *Additive* — new table, new index, or `ALTER TABLE … ADD COLUMN … NOT NULL DEFAULT …`
     (ensure the default is a valid game value, or add a backfill statement).
   - *Destructive* — drop / rename / retype a column, or change PK/FK/constraints — needs
     the SQLite **12-step rebuild**: `CREATE TABLE {t}_new (…new shape, **same FK + ON
     DELETE CASCADE**…)` → `INSERT INTO {t}_new (explicit cols) SELECT explicit cols FROM
     {t}` (never `SELECT *`; column order must line up) → `DROP TABLE {t}` → `ALTER TABLE
     {t}_new RENAME TO {t}` → recreate that table's indexes. FK enforcement is OFF during
     the chain (the runner toggles it and runs `foreign_key_check` before commit), so the
     rebuild is safe.
   - Constraint: no `;` inside a string literal or trigger body — the splitter is a naive
     `;` splitter (a statement-aware splitter is a follow-up if a trigger is ever needed).
4. **NEVER edit a shipped migration's `Id` or `Up`.** That diverges already-migrated
   players from fresh installs with no way to detect it — add a NEW migration instead.
   (Pre-release, before any build with the migration has shipped, editing it in place is
   acceptable; once shipped it is immutable.)
5. **Apply the C# ripple** when a column changes: update the domain's RowMapper POCO and
   its `LocalXDatabase` SELECT / INSERT / `SeedDefaults` column lists (and any DTO field).
   A missed site fails at compile or at test runtime; grep the changed column's name
   across `FS1/Assets/` as the completeness gate.
6. **Update this file** to the new final schema — it is a fresh snapshot, not a log.
7. **Test**: `unity-cli menu "FS1/Test/Run SaveMigration Tests"` (migration safety —
   legacy absorption, refuse-not-wipe, FK cascade, row-content preservation, …) and the
   affected domain runner (e.g. `Run LocalItemLoad Tests`); both must report `0 failed`.
   For a destructive migration add a golden-fixture row-content assertion to
   `RunSaveMigrationTests`.
