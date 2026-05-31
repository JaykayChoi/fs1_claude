---
paths:
  - "FS1/Assets/Scripts/Backend/Local/**"
---

# SQLite Schema (Offline / Steam LocalBackend)

> This file represents the final schema produced by `LocalBackend.EnsureSchemaAsync`
> (`FS1/Assets/Scripts/Backend/Local/LocalBackend.cs`). It is the per-user **encrypted**
> SQLite DB (`Application.persistentDataPath/LocalBackend_{steamId}.db`, SQLite3 Multiple
> Ciphers) that backs the offline Steam build. Update this file whenever a `CREATE TABLE` /
> `CREATE INDEX` in `EnsureSchemaAsync` changes. See `LOCALBACKEND.md` for the persistence
> model, in-memory `Secure*` authority, and the per-domain load/mutation pattern.

## Conventions

- **One DB per Steam user.** The encryption key is derived per-SteamID, so each user gets
  their own file.
- **`save_id` is the partition key.** Every domain table keys on `save_id` with
  `FK → save_files(save_id) ON DELETE CASCADE`, so deleting a save row cascades all of its
  data. Each domain table also carries a `save_version` for per-row migration.
- **Timestamps**: `created_at` / `last_played_at` / `updated_at` are unix seconds (INTEGER);
  `*_us` columns are unix **microseconds** (INTEGER).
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
    save_version INTEGER NOT NULL,
    save_status TEXT NOT NULL DEFAULT 'active',
    thumbnail_path TEXT
);

-- List / sort a user's saves by most-recently played (Continue button picks saves[0]).
CREATE INDEX IF NOT EXISTS idx_save_files_steam_lastplayed
    ON save_files(steam_id, last_played_at DESC);
```

## save_state

One row per `save_files` row. Holds the binary save blob and its encoding version.
`save_version` is duplicated here as the encoding key so migration logic reads it from a
single-row lookup without a JOIN. (`save_blob` is currently an empty `byte[0]` — domain
state lives in the per-domain tables below, not in this blob.)

```sql
CREATE TABLE IF NOT EXISTS save_state (
    save_id TEXT PRIMARY KEY REFERENCES save_files(save_id) ON DELETE CASCADE,
    save_version INTEGER NOT NULL,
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
    save_version INTEGER NOT NULL,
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
    save_version INTEGER NOT NULL,
    PRIMARY KEY (save_id, crew_no)
);

CREATE INDEX IF NOT EXISTS idx_crews_save_id ON crews(save_id);
```

## fleets

Offline fleet table, mirror of the server `(user_id, fleet_idx)` keyed on `(save_id,
fleet_idx)`. The 4 position columns (`pos_x` / `pos_y` / `target_pos_x` / `target_pos_y`)
are the cheat-relevant numerics the in-memory model wraps in `SecureInt`; `fleet_idx` is the
plain fleet identity. `move_start_us` is a microsecond timestamp and is NULLABLE — offline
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
    save_version INTEGER NOT NULL,
    PRIMARY KEY (save_id, fleet_idx)
);

CREATE INDEX IF NOT EXISTS idx_fleets_save_id ON fleets(save_id);
```

## mails

Offline mail table, mirror of the server mail-per-`(user, mail_id)` keyed on `(save_id,
mail_id)`. `state` is the cheat-relevant numeric the in-memory model wraps in `SecureInt`
(it gates reward claiming); attachment amounts inside the JSON are wrapped in `SecureLong`.
`mail_id` / `cms_id` are plain identity; `created_us` / `read_us` / `expire_us` are plain
microsecond timestamps. `attachment` is a JSON TEXT array of item rewards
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
    save_version INTEGER NOT NULL,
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
plain. `producing_start_us` is a microsecond timestamp and is NULLABLE (a non-producing
facility has no recorded start). `opt` is a JSON options blob held for persistence
faithfulness (the Facility DTO has no Opt field, so `ToStatusDtos` never emits it).
Inventory-state facilities also load (so a later placement Move finds them in the cache).

```sql
CREATE TABLE IF NOT EXISTS facilities (
    save_id TEXT NOT NULL REFERENCES save_files(save_id) ON DELETE CASCADE,
    facility_id INTEGER NOT NULL,
    facility_no INTEGER NOT NULL,
    state INTEGER NOT NULL,
    pos_x INTEGER NOT NULL DEFAULT 0,
    pos_y INTEGER NOT NULL DEFAULT 0,
    producing_item_no INTEGER NOT NULL DEFAULT 0,
    produced_count INTEGER NOT NULL DEFAULT 0,
    producing_start_us INTEGER,
    assigned_crew_no INTEGER NOT NULL DEFAULT 0,
    opt TEXT NOT NULL DEFAULT '{}',
    save_version INTEGER NOT NULL,
    PRIMARY KEY (save_id, facility_id)
);

CREATE INDEX IF NOT EXISTS idx_facilities_save_id ON facilities(save_id);
```
