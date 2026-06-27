---
paths:
  - "FS1/Assets/Scripts/Backend/Local/**"
---

# SQLite Schema (localbackend / Steam build)

> This file represents the final schema produced by replaying the embedded migration
> chain (`FS1/Assets/Scripts/Backend/Local/Migrations/`). It is the per-user **encrypted**
> SQLite DB (`Application.persistentDataPath/LocalBackend_{steamId}.db`, SQLite3 Multiple
> Ciphers) that backs the localbackend Steam build. The migration chain is the sole schema
> source — there is no `EnsureSchemaAsync`. Update this file whenever a migration adds,
> drops, or changes a `CREATE TABLE` / `CREATE INDEX`. See `LOCALBACKEND.md` for the
> persistence model, in-memory `Secure*` authority, and the per-domain load/mutation
> pattern, and the `## migrations` section below for the tracking table.

## Conventions

- **One DB per Steam user.** The encryption key is derived per-SteamID, so each user gets
  their own file.
- **`user_id` is the partition key.** A save slot IS a local user (the two concepts
  coincide in localbackend mode). Every domain table keys on `user_id` with
  `FK → users(user_id) ON DELETE CASCADE`, so deleting a users row cascades all of its
  data.
- **`user_id` is DB-assigned.** `users.user_id` is `INTEGER PRIMARY KEY AUTOINCREMENT`;
  it exists only after the users INSERT (`last_insert_rowid()` inside the New-Game
  composite tx) and is never minted client-side.
- **The C# `SaveId` struct backs `users.user_id`** (a `long`). The type keeps its
  historical name to bound churn in `ISaveBackend` / save-list UI /
  `LocalBackend.ActiveSaveId`; a SaveId→UserId rename pass is a possible follow-up.
  `LocalBackend.ActiveOwnerId` likewise keeps its name but carries `users.account_id`.
- **Schema versioning is per-DB, not per row.** The applied-migration ids in the
  `migrations` table are the single version source (see `## migrations`); domain tables
  carry no version column.
- **Timestamps**: `created_at` / `last_played_at` / `updated_at` / `last_login_dt` /
  `last_logout_dt` and all `*_unix_sec` columns (`mails.created_unix_sec` / `read_unix_sec` / `expire_unix_sec`,
  `facilities.producing_start_unix_sec`, `fleets.move_start_unix_sec`) are unix **seconds** (INTEGER).
  The `_unix_sec` suffix is the wire convention (`u` = unix), matching the go server (which
  stamps `Time.Unix()` / `timeop.UnixSecNow()`) and the proto `_unix_sec` fields ("unix epoch
  seconds"). The `_dt` columns mirror the go server's DATETIME columns — SQLite has no
  DATETIME, so they store unix seconds.
- **Instance ids** (`item_id`, `mail_id`, `facility_id`) are minted `SELECT MAX(id)+1` per
  user (no server snowflake — deterministic single-player). `crew_no` / `fleet_idx` are
  natural CMS keys.
- **`PRAGMA foreign_keys = ON`** is set per connection so the CASCADEs are enforced.

## users

One row per save slot AND per localbackend user. Replaces the legacy save-files table with a
structural mirror of the go server's `users` table plus the local slot metadata —
**"server columns ∪ local slot columns"** (qualified parity, not absolute):

- **Server-parity columns**: `user_id` (AUTOINCREMENT), `account_id` (a locally-minted
  random non-zero uint — there is no accounts table in localbackend mode), `server_id` (fixed `1`
  in localbackend mode), `homestead_expansion_count`, `is_prologue_seen`, `last_login_dt` (stamped by
  `LocalAuthBackend` at auth), `last_logout_dt`.
- **Deliberately OMITTED server columns** (server-infra semantics, meaningless in localbackend mode;
  an additive migration adds them later if ever needed): `server_flag`,
  `last_lobbyd_id`, `last_pushd_id`.
- **Deliberately OMITTED index**: the go server's `UNIQUE(account_id, server_id)`. In localbackend mode
  `account_id` is randomly minted with `server_id` fixed at 1, so the unique constraint
  would turn a random collision into a New-Game INSERT failure with zero localbackend benefit
  (nothing queries by that pair in localbackend mode).
- **Local-only slot columns** (the save-slot metadata): `steam_id`, `save_name`,
  `character_name` / `settlement_name` (nullable, populated in-game), `created_at`,
  `last_played_at`, `playtime_seconds`, `save_status` (`active` or `corrupted`),
  `thumbnail_path`.

```sql
CREATE TABLE users (
    user_id INTEGER PRIMARY KEY AUTOINCREMENT,
    account_id INTEGER NOT NULL,
    server_id INTEGER NOT NULL DEFAULT 1,
    homestead_expansion_count INTEGER NOT NULL DEFAULT 0,
    is_prologue_seen INTEGER NOT NULL DEFAULT 0,
    last_login_dt INTEGER NOT NULL DEFAULT 0,
    last_logout_dt INTEGER,
    steam_id INTEGER NOT NULL,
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
CREATE INDEX idx_users_steam_lastplayed
    ON users(steam_id, last_played_at DESC);
```

## save_state

Exactly one row per users row (single-column PK — do not add a second key column). Holds
the binary save blob. (`save_blob` is currently an empty `byte[0]` — domain state lives
in the per-domain tables below, not in this blob.)

```sql
CREATE TABLE save_state (
    user_id INTEGER PRIMARY KEY REFERENCES users(user_id) ON DELETE CASCADE,
    save_blob BLOB NOT NULL,
    updated_at INTEGER NOT NULL
);
```

## items

Localbackend inventory. Folds the go server's merged inventory (items + vaults) into one table
keyed on the **instance** id (`item_id`), mirroring the go server `items` PK `(user_id,
item_id)` — not `item_no`, which would collapse distinct unique instances. Holds everything
except facility-type and crew-type items (those route elsewhere via `ItemTypeEx`). `opt` is
a JSON string. Stack-merge by `item_no` for stackable types; unique items are one row each.
`average_cost` is the weighted-average acquisition cost of the stack (smallest currency unit),
the mirror of the go server's `items.average_cost` — an ABSOLUTE per-item value the cargo
load/unload blend reads and writes (NOT a delta). It is a cheat-relevant economy value, so the
in-memory model (`LocalItemModel`) wraps it in `SecureInt`. Every seeded/normal-grant row holds
the DEFAULT 0 ("no recorded cost"); only the cargo load/unload path records a non-zero cost.

```sql
CREATE TABLE items (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    item_id INTEGER NOT NULL,
    item_no INTEGER NOT NULL,
    amount INTEGER NOT NULL,
    lv INTEGER NOT NULL,
    average_cost INTEGER NOT NULL DEFAULT 0,
    opt TEXT NOT NULL DEFAULT '{}',
    PRIMARY KEY (user_id, item_id)
);

CREATE INDEX idx_items_user_id ON items(user_id);
```

## crews

Localbackend crew ownership AND assignment. The go server `crews` table keys on `(user_id, crew_no)`
— binary ownership with no per-crew instance id — so the localbackend mirror does the same.
`crew_no` is the CMS crew identity/type. `assigned_id` + `ship_cabin_idx` are the SINGLE
persisted source of truth for crew assignment (mirroring the go server re-homing): the
facility-side view (`facilities` no longer has `assigned_crew_no`) and the ship-side roster
(the `ships` row carries no roster column) are DERIVED in memory from these columns by
`LocalAssignmentRebuilder`, never persisted.

- `assigned_id`: the INSTANCE id of the entity this crew is assigned to — a `facility_id` OR a
  `ship_id`, discriminated by the CMS crew row's `crew_assign_type`. `0` = unassigned. Held PLAIN
  on the in-memory model (a pointer/slot, not a cheat-relevant amount/cap/level; the target
  entity is independently validated by the assignCrew authority).
- `ship_cabin_idx`: the **1-BASED** cabin slot for ship-assigned crews — **cabin 1 is the
  captain's cabin** (`fleet/assignCrew` maps `crew_nos[i] → ship_cabin_idx i+1`). `0` = not on a
  ship (facility-assigned or unassigned). Persisting it is what makes a ship's roster ORDER
  survive a save reload (`assigned_id` alone is an unordered set). PLAIN on the model.

```sql
CREATE TABLE crews (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    crew_no INTEGER NOT NULL,
    assigned_id INTEGER NOT NULL DEFAULT 0,
    ship_cabin_idx INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, crew_no)
);

CREATE INDEX idx_crews_user_id ON crews(user_id);
```

## ships

Localbackend ship table, mirror of the go server `(user_id, ship_id)` key. Seeded from CMS DefaultShip
at New Game (`LocalFleetDatabase.SeedDefaultShips`, `ship_id` minted `MAX+1` per save — the localbackend
instance-id convention; `ship_no` / `fleet_idx` from the CMS row). NO crew assignment at seed
time (the user removed `default_ship.assigned_crew_nos` from the CMS schema — new saves start
with zero assigned crews). A ship belongs to a fleet via `fleet_idx`. There is NO roster
column — a ship's assigned crews are DERIVED from `crews` (rows whose `assigned_id == ship_id`,
ordered by `ship_cabin_idx` ASC; cabin 1 = captain), never persisted on the ship row. All
columns are identity/slot values (no `Secure*`). Ships ride the Fleet status surface
(`FleetStatus.Ships`) — there is no standalone ship backend/loader.

```sql
CREATE TABLE ships (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    ship_id INTEGER NOT NULL,
    ship_no INTEGER NOT NULL,
    fleet_idx INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, ship_id)
);

CREATE INDEX idx_ships_user_id ON ships(user_id);
```

## fleets

Localbackend fleet table, mirror of the go server `(user_id, fleet_idx)` key. The 4 position
columns (`pos_x` / `pos_y` / `target_pos_x` / `target_pos_y`) are the cheat-relevant
numerics the in-memory model wraps in `SecureInt`; `fleet_idx` is the plain fleet identity.
`move_start_unix_sec` is a unix-seconds timestamp and is NULLABLE — localbackend fleets are stationary
at-rest snapshots (the client recomputes motion from pos/target/move_start), so a new save
seeds it NULL. `cargo` is a JSON TEXT manifest array
(`[{"item_no":"123","amount":5,"average_cost":10}, ...]`, mirroring the go server's
`fleets.cargo` JSON; the go server serializes `item_no` as a quoted decimal string, which
the localbackend load parses tolerantly) — NULLABLE, with NULL / empty / `[]` read as an empty
cargo list, and a new save seeds it NULL.

`cargo` is mutated by two localbackend paths (both write the column inside their own composite tx):

- **Cargo load / unload** (`LocalCargoBackend` → `LocalCargoDatabase`): moves goods between the
  itemstore and the hold; an unload blends `average_cost`, a load reads it as the blend source.
- **Facility consume fallback** (`LocalFacilityBackend` → `LocalFacilityDatabase`): when a docked
  facility consume (buy / level-up / addProducedCount / login settlement) is short on the itemstore,
  it draws the shortfall from the FirstFleet's cargo (itemstore-first, then cargo). On a cargo draw,
  `AverageCost` is PRESERVED (a consume never reblends — only a load/unload does), a slot reduced to
  exactly 0 is dropped, and an emptied manifest is written back as SQL NULL. The fleets `cargo`
  UPDATE commits in the SAME tx as the items + facilities writes, AFTER the facilities write
  (canonical lock order `items → facilities → fleets`). Docked = the precise client `FleetDockStatus`
  formula (stationary AND within the homestead port's dock radius), NOT the rougher go server guard.

```sql
CREATE TABLE fleets (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    fleet_idx INTEGER NOT NULL,
    pos_x INTEGER NOT NULL DEFAULT 0,
    pos_y INTEGER NOT NULL DEFAULT 0,
    target_pos_x INTEGER NOT NULL DEFAULT 0,
    target_pos_y INTEGER NOT NULL DEFAULT 0,
    move_start_unix_sec INTEGER,
    cargo TEXT,
    PRIMARY KEY (user_id, fleet_idx)
);

CREATE INDEX idx_fleets_user_id ON fleets(user_id);
```

## mails

Localbackend mail table, mirror of the go server mail-per-`(user, mail_id)` key. `state` is the
cheat-relevant numeric the in-memory model wraps in `SecureInt` (it gates reward claiming);
attachment amounts inside the JSON are wrapped in `SecureLong`. `mail_id` / `cms_id` are
plain identity; `created_unix_sec` / `read_unix_sec` / `expire_unix_sec` are plain unix-seconds timestamps.
`attachment` is a JSON TEXT array of item rewards (`[{No, Amount}, ...]`). `title` / `body`
/ `attachment` are NULLABLE (a mail may carry none). `SenderName` / `SenderProfile` are NOT
stored — they are resolved from CMS (`cms.GetMail`) at DTO-build time.

```sql
CREATE TABLE mails (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    mail_id INTEGER NOT NULL,
    cms_id INTEGER NOT NULL,
    state INTEGER NOT NULL,
    created_unix_sec INTEGER NOT NULL,
    read_unix_sec INTEGER NOT NULL DEFAULT 0,
    expire_unix_sec INTEGER NOT NULL DEFAULT 0,
    set_expiry_on_attachment INTEGER NOT NULL DEFAULT 0,
    title TEXT,
    body TEXT,
    body_format_value INTEGER NOT NULL DEFAULT 0,
    attachment TEXT,
    PRIMARY KEY (user_id, mail_id)
);

CREATE INDEX idx_mails_user_id ON mails(user_id);
```

## facilities

Localbackend facility table, mirror of the go server `(user_id, facility_id)` key. The
cheat-relevant numerics the in-memory model wraps in `SecureInt` are `state` / `pos_x` /
`pos_y` / `produced_count` (placement, production state, produced amount). `facility_id`
is the plain instance identity, `facility_no` the CMS facility type, `production_no` the
CMS production (recipe) being run — a production no, NOT an item no (a production can
yield multiple item kinds). `produced_production_no` is the recipe (also a production no)
the accumulated `produced_count` output belongs to — it is STICKY: it survives
`production_no` → 0 (the material-exhaust / unassign stop and Keep clear `production_no`
but the accumulated output still belongs to its recipe), so `getProducedItems` grants the
right products even after the active recipe has stopped. `changeProduction` sets both to
the new recipe; `getProducedItems` resyncs `produced_production_no` to `production_no`
after granting; Keep clears both to 0. There is NO `assigned_crew_no` column — it was DROPPED for parity
with the go server re-homing: a facility's assigned crew is a DERIVED memory view
(`FacilityModelEntry.AssignedCrewNo`) rebuilt from `crews.assigned_id` by
`LocalAssignmentRebuilder`, never persisted (keeping the column would reintroduce the
dual-write divergence bug class the re-homing exists to remove). `direction` is
a 0/1 cosmetic orientation flag (the client renders it as sprite flipX) — held as a PLAIN
int on the in-memory model (NOT `SecureInt`): it is not cheat-relevant economic state
(not an amount/level/resource), just a display orientation. A Move persists it (including
a pure rotation that changed only `direction`), and a value outside {0,1} is rejected
(`InvalidParam`). `producing_start_unix_sec` is a unix-seconds timestamp and is NULLABLE (a
non-producing facility has no recorded start). `opt` is a JSON options blob held for
persistence faithfulness (the Facility DTO has no Opt field, so `ToStatusDtos` never emits
it). Inventory-state facilities also load (so a later placement Move finds them in the
cache).

```sql
CREATE TABLE facilities (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    facility_id INTEGER NOT NULL,
    facility_no INTEGER NOT NULL,
    state INTEGER NOT NULL,
    pos_x INTEGER NOT NULL DEFAULT 0,
    pos_y INTEGER NOT NULL DEFAULT 0,
    direction INTEGER NOT NULL DEFAULT 0,
    production_no INTEGER NOT NULL DEFAULT 0,
    produced_production_no INTEGER NOT NULL DEFAULT 0,
    produced_count INTEGER NOT NULL DEFAULT 0,
    producing_start_unix_sec INTEGER,
    opt TEXT NOT NULL DEFAULT '{}',
    PRIMARY KEY (user_id, facility_id)
);

CREATE INDEX idx_facilities_user_id ON facilities(user_id);
```

## main_quests

Localbackend main quest progress, mirror of the go server `main_quests` table — SINGLE row per
user (PK = user_id, the go server's PK shape) holding
`{main_quest_no, count, state, rewarded}`. No seed row at New Game: a rowless user means
"first quest, count 0, not rewarded" in memory (the go server's lazy rule), and the first
GetItem accumulation / accept upsert is the first write. `state` is `quest_state`
(0=ready: start dialogue unseen, 1=in_progress: accepted; complete/rewarded enum values
unused — `rewarded` stays the all-quests-done flag). Invariant: a quest with CMS
`PrevStartDialogueNo==0` can never be ready — `LocalTrackBackend` normalizes
ready→in_progress in memory at load (server `RefreshMainQuest` mirror), so the column
keeps the natural DEFAULT 0. `count`, the `rewarded` gate, and `state` are the
cheat-relevant values the in-memory model (`LocalTrackModel`) wraps in `Secure*`;
`main_quest_no` is plain quest identity. Track rows are written in the SAME tx as the
granting domain's own rows (mail receive / receiveAll, cheat item, facility buy —
`LocalTrackDatabase.UpsertInTransaction` on that tx's conn; lock-order mirror:
items/mails/facilities before main_quests/play_tracks).

```sql
CREATE TABLE main_quests (
    user_id INTEGER PRIMARY KEY REFERENCES users(user_id) ON DELETE CASCADE,
    main_quest_no INTEGER NOT NULL,
    count INTEGER NOT NULL DEFAULT 0,
    rewarded INTEGER NOT NULL DEFAULT 0,
    state INTEGER NOT NULL DEFAULT 0
);
```

## play_tracks

Localbackend play-track pre-accumulation counters, mirror of the go server `play_tracks` table —
SINGLE row per user (PK = user_id) holding one JSON object
(`{"trackingType:cond1:cond2": count, ...}`). Counters accumulate for every CMS MainQuest
row with `UsePlayTrack` and an accumulating tracking type, future quests included
(pre-accumulation is the feature's purpose). The in-memory model wraps the counter
values in `SecureInt`. Written in the same tx as the granting domain (see `main_quests`).

```sql
CREATE TABLE play_tracks (
    user_id INTEGER PRIMARY KEY REFERENCES users(user_id) ON DELETE CASCADE,
    data TEXT NOT NULL DEFAULT '{}'
);
```

## ports

Localbackend 여관(inn) per-port snapshot, mirror of the go server `ports` table (`(user_id, port_no)`
PK). One row per port the user has inn data for. `inn_updated_unix_sec` is the unix-SECONDS timestamp
the inn crew list was last (re)generated (localbackend wall-clock; the go server's `inn_updated_dt`
DATETIME stores the same seconds). `inn_crew_no_1/2/3` hold up to 3 hireable crew_nos packed in
order — `0` is the reserved "no crew" sentinel, so an all-zero row is the intended empty-inn
state. `inn_hired_flags` is a bitmask over those 3 slots (bit i = inn_crew_no slot i): a set bit
means that slot's crew was hire-attempted here and left the inn (hidden via the crew/port_status
owned+flag filter) but still holds this port for cross-port dedup until the inn resets. Set on
BOTH outcomes — a FAILED hire (crew leaves un-owned; the flag is the only thing hiding it) and a
SUCCESSFUL hire (redundant — owned-filter already hides it — but recorded so the row reflects the
removal); cleared to 0 when the inn (re)generates. All columns are plain (no `Secure*`): the inn data is not a
cheat-relevant amount/cap/level — which crews are offered is low-value, and the hire COST is
validated against the Secure* `items` model. Created lazily by crew/port_status (no New-Game
seed). While the owned crew count is 2 (tutorial), crew/port_status FORCES this row to
`{inn_crew_no_1 = CrewNoTutorial, inn_updated_unix_sec = 0}` (the client reads inn_updated_unix_sec == 0 as
the tutorial signal).

```sql
CREATE TABLE ports (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    port_no INTEGER NOT NULL,
    inn_updated_unix_sec INTEGER NOT NULL DEFAULT 0,
    inn_crew_no_1 INTEGER NOT NULL DEFAULT 0,
    inn_crew_no_2 INTEGER NOT NULL DEFAULT 0,
    inn_crew_no_3 INTEGER NOT NULL DEFAULT 0,
    inn_hired_flags INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, port_no)
);

CREATE INDEX idx_ports_user_id ON ports(user_id);
```

## crew_unhired_records

Localbackend per-user unhired-crew intimacy, mirror of the go server `crew_unhired_records` table
(`(user_id, crew_no)` PK, `intimacy` DEFAULT 0). Nothing writes it yet — the crew/hire tx
DELETEs the matching row (a no-op today), pending the friendship/intimacy system.

```sql
CREATE TABLE crew_unhired_records (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    crew_no INTEGER NOT NULL,
    intimacy INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, crew_no)
);

CREATE INDEX idx_crew_unhired_user_id ON crew_unhired_records(user_id);
```

## redis

The localbackend trade 시세 (market-price percent) persistence — a generic `redis(key, value)`
key/value store, the localbackend mirror of the go server's persistent Redis.

**SERVER-PARITY (INTENTIONAL DIVERGENCE).** The go server reads 시세 from persistent Redis per
request (Redis is server-side, untouchable by the client, so it is the authority as-is). The
localbackend is client-side single-player, so its 시세 authority is an in-memory `Secure*` model
(`LocalTradePricePercentModel`) loaded from this table at game-load and write-through on change; the in-RAM
percent is `SecureInt`-wrapped (cheat-defense Layer 2). This table mirrors the SAME Redis key string
the go server uses — `tradePricePercents:{serverId}:{portNo}` (serverId fixed at 1 in localbackend
mode) — but where the go server stores one Redis hash FIELD per goods, this collapses one (server,
port) key's whole goods→percent map into a single JSON-object VALUE row, e.g. `{"12":130,"45":80}`
(the granularity divergence — one row per (server, port), NOT per (server, port, goods); do not
"fix" it to per-field rows). Stores no 시세 rows until a non-100 percent is written (the model
returns the default 100 for any absent (port, goods)). See `STEAM_BUILD_MODE.md` § Trade 시세 and the
header comments on `LocalTradePricePercentModel` / `LocalTradePricePercentDatabase`.

The same generic table ALSO backs the per-port 총독 **trade tax** (천분율): key
`tradeTaxPermille:{serverId}` (serverId 1 in localbackend), value = a JSON object
`{"<portNo>": <permille>}` collapsing go's per-portNo hash FIELDs into one VALUE row (same
granularity divergence). Its in-memory authority is `LocalTradeTaxModel` (`SecureInt` per-port
permille, default 0; absent ⇒ untaxed), loaded by `LocalTradeTaxLoader` / `LocalTradeTaxDatabase`.
No tax rows until a 총독 tariff is set. (The go side stores this as a Redis hash
`tradeTaxPermille:{serverId}` field=portNo.)

The same generic table ALSO backs the phase-3 trade **buyableCount** (구매 가능 수량 / 재입고) per-user
bought tally + restock window: key `tradeBought:{serverId}:{userId}:{portNo}` (serverId 1, userId = the
active save's user_id — this is the one trade key that IS user-scoped, matching the go server's per-user
Redis key), value = a JSON object `{"reset":<windowStartUnixSec>,"items":{"<itemNo>":<count>}}`. Its
in-memory authority is `LocalTradeBoughtModel` (bought counts `SecureInt`, window-start `reset`
`SecureLong` — a RAM rollback of the anchor forces an early restock), loaded by
`LocalTradeBoughtLoader` / `LocalTradeBoughtDatabase`, advanced by wall-clock on
read (restock when `now ≥ reset + TradeGoodsRefillCycleSec`) and write-through best-effort on buy. No rows
until a buy. The go side stores the SAME key string as a Redis hash (one `state` field holding the same
JSON). Per-(port,item) stock = `Market.BaseBuyableAmount × commerce-level weight`; `0` base ⇒ stock 0 (sold out).

**NOT user-partitioned at the TABLE level** (no `user_id` column / FK): each localbackend DB is already
one user, and the 시세/tax/commerce keys are server-scoped. (The `tradeBought:` keys embed the user_id in
the KEY string for go-key parity, not as a table column.) The table is generic so further Redis-shaped
keys (phase-2 시세 mean reversion, phase-3 bought, …) reuse it.

```sql
CREATE TABLE redis (
    key TEXT PRIMARY KEY,
    value TEXT NOT NULL
);
```

## migrations

The schema-version tracking table — the single source of truth for which migrations have
been applied to this DB. It is the version source (no table carries a per-row version
column). It is the only table bootstrapped unconditionally (`SaveMigrationRunner` creates
it with `IF NOT EXISTS` before reading applied ids); every other table is created by a
migration in the chain. `id` is the timestamp-prefixed migration id (sorts chronologically
by ordinal compare); `applied_at` is unix seconds. The runner refuses to open a DB whose
`migrations` table contains an id not known to this client (a save from a newer game
version — OR a pre-rewrite dev DB carrying the old chain's ids; see below), and applies,
in ascending id order, every embedded migration whose id is absent.

```sql
CREATE TABLE IF NOT EXISTS migrations (
    id TEXT PRIMARY KEY,
    applied_at INTEGER NOT NULL
);
```

The chain is currently **thirteen entries** (the thirteenth is `Migration_0013_TradePricePercentRedisTable`,
`20260626120000-trade_sise_redis_table`, an additive `CREATE TABLE redis(key TEXT PRIMARY KEY, value
TEXT NOT NULL)` — the generic key/value store backing trade 시세, NOT user-partitioned; no backfill,
fresh saves start with no rows; the twelfth is `Migration_0012_RenameUsToUnixSec`,
`20260625120000-rename_us_to_unix_sec`, the destructive rebuild renaming every `*_us` timestamp
column to `*_unix_sec`; the eleventh is `Migration_0011_PortInnHiredFlags`,
`20260620130000-port_inn_hired_flags`, an additive `ALTER TABLE ports ADD COLUMN inn_hired_flags
INTEGER NOT NULL DEFAULT 0` mirroring the go server RDB column; no backfill — every shipped row holds
the DEFAULT 0, valid because 0 = "no inn slot hire-attempted yet"; the tenth is
`Migration_0010_PortsAndCrewUnhired`, `20260620120000-ports_and_crew_unhired`, two additive
`CREATE TABLE`s — `ports` + `crew_unhired_records` — plus their `user_id` indexes; no backfill,
fresh saves start with no rows): `Migration_0001_InitialSchema`
(`20260605120000-initial_schema`, the rewritten baseline the pre-release users refactor
collapsed the original chain into), `Migration_0002_TrackTables`
(`20260606220000-track_tables`, the `main_quests` + `play_tracks` tables),
`Migration_0003_MainQuestState` (`20260607130000-main_quest_state`, the
`main_quests.state` column), `Migration_0004_FleetCargo`
(`20260607140000-fleet_cargo`, the `fleets.cargo` JSON column),
`Migration_0005_CrewAssignmentAndShips` (`20260608120000-crew_assignment_and_ships`, the
`crews.assigned_id` + `crews.ship_cabin_idx` columns + the `ships` table — additive),
`Migration_0006_DropFacilityAssignedCrewNo` (`20260608121000-drop_facility_assigned_crew_no`,
the destructive 12-step rebuild dropping `facilities.assigned_crew_no`), `Migration_0007_RenameFacilityProductionNo` (`20260611112500-rename_facility_production_no`,
a native `ALTER TABLE … RENAME COLUMN` of `facilities.producing_item_no` → `production_no`
mirroring the go server RDB migration; no backfill — every shipped row holds the DEFAULT 0), and
`Migration_0008_FacilityProducedProductionNo`
(`20260613120000-facility_produced_production_no`, an additive
`ALTER TABLE facilities ADD COLUMN produced_production_no INTEGER NOT NULL DEFAULT 0`
mirroring the go server RDB column; no backfill — every shipped row holds the DEFAULT 0, valid
because `getProducedItems` gates on `produced_count > 0 AND produced_production_no != 0`), and
`Migration_0009_ItemAverageCost` (`20260618120000-item_average_cost`, an additive
`ALTER TABLE items ADD COLUMN average_cost INTEGER NOT NULL DEFAULT 0` mirroring the go server RDB
column; no backfill — every shipped row holds the DEFAULT 0, valid because 0 = "no recorded
acquisition cost" and only the cargo load/unload blend records a non-zero cost).
A dev DB
created before the baseline rewrite records the old chain's ids in its ledger; those are
unknown to this registry, so the open **refuses it as TooNew (preserve, never wipe)**. The
login flow then DISCARDS that refused DB automatically — `LoginView.Steam.cs` calls
`ISaveBackend.DeleteDatabaseFilesAsync` to delete the stale `LocalBackend_*.db` (+ `.bak` /
`.premig` / sidecars) under `Application.persistentDataPath` with no popup, so New Game
works on a fresh DB without any manual file cleanup. The open-flow refuse stays the
fail-safe; the login-flow delete is the deliberate discard.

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
   The static `Validate` fails fast on a duplicate / out-of-order / empty id (a
   single-entry chain is legal).
3. **Write the `Up`:**
   - *Additive* — new table, new index, or `ALTER TABLE … ADD COLUMN … NOT NULL DEFAULT …`
     (ensure the default is a valid game value, or add a backfill statement). Worked
     exemplar — the retired facilities-direction migration was exactly this shape:
     ```sql
     ALTER TABLE facilities ADD COLUMN direction INTEGER NOT NULL DEFAULT 0;
     ```
     One statement, no rebuild, no backfill: existing rows take the DEFAULT, which must be
     a valid game value (0 = the un-flipped orientation a facility effectively had before
     the column existed). Its `Down` was a single `DROP COLUMN` (this sqlite-net build
     supports it).
   - *Destructive* — drop / rename / retype a column, or change PK/FK/constraints — needs
     the SQLite **12-step rebuild**, per affected table:
     ```sql
     CREATE TABLE {t}_new ( ...the new shape, SAME FK + ON DELETE CASCADE... );
     INSERT INTO {t}_new (explicit cols) SELECT explicit cols FROM {t};
     DROP TABLE {t};
     ALTER TABLE {t}_new RENAME TO {t};
     CREATE INDEX ... ;  -- recreate that table's indexes
     ```
     Worked-exemplar rules (from the retired save_version-drop migration, which rebuilt
     all 7 tables this way): each `{t}_new` CREATE is the current schema's CREATE with
     ONLY the changed column edited — every other DEFAULT / NOT NULL / PRIMARY KEY /
     REFERENCES … ON DELETE CASCADE preserved verbatim; the `INSERT…SELECT` uses an
     IDENTICAL explicit column list on both sides (never `SELECT *`) so a column can
     never land in the wrong slot. FK enforcement is OFF during the chain (the runner
     toggles it and runs `foreign_key_check` before commit), so the DROP/RENAME dance
     does not trip the FK references between tables.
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
   fresh replay, refuse-not-wipe, old-schema TooNew refuse, FK cascade, …) and the
   affected domain runner (e.g. `Run LocalItemLoad Tests`); both must report `0 failed`.
   For a destructive migration add a golden-fixture row-content assertion to
   `RunSaveMigrationTests`.
