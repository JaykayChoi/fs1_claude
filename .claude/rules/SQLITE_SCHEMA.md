---
paths:
  - "FS1/Assets/Scripts/Backend/Local/**"
---

# SQLite Schema (localbackend / Steam build)

> The final schema produced by replaying the embedded migration chain
> (`FS1/Assets/Scripts/Backend/Local/Migrations/`) — the per-user **encrypted** SQLite DB
> (`Application.persistentDataPath/LocalBackend_{steamId}.db`). The migration chain is the sole
> schema source (no `EnsureSchemaAsync`). Update this file whenever a migration changes a
> `CREATE TABLE` / `CREATE INDEX`. Persistence model, in-memory `Secure*` authority, the
> per-domain load/mutation pattern, and the migration-add workflow + open-flow: `LOCALBACKEND.md`
> (§3, §6, §7).

## Conventions

- **One DB per Steam user**; `user_id` is the partition key — every domain table keys on it with
  `FK → users(user_id) ON DELETE CASCADE`. `users.user_id` is `AUTOINCREMENT` (DB-assigned).
- **All `*_unix_sec` and `*_dt` columns are unix SECONDS** (SQLite has no DATETIME; mirrors the go
  server / proto `_unix_sec`).
- **Instance ids** (`item_id`, `mail_id`, `facility_id`, `ship_id`) are minted `MAX(id)+1` per user;
  `crew_no` / `fleet_idx` / `port_no` are natural CMS keys.
- **`PRAGMA foreign_keys = ON`** per connection. Schema version = the applied ids in `migrations`.

## users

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
    thumbnail_path TEXT,
    level INTEGER NOT NULL DEFAULT 1,
    profile_image_no INTEGER NOT NULL DEFAULT 0,
    intro TEXT NOT NULL DEFAULT ''
);

CREATE INDEX idx_users_steam_lastplayed
    ON users(steam_id, last_played_at DESC);
```

`level` is a **write-only shadow** of the user level (go MySQL `users.level` parity, DEFAULT 1).
Gameplay never reads it — the level is still derived on demand from the Exp item
(`CmsEx.UserLevelFromExp`). It is written IN-tx whenever an Exp grant crosses a UserLevel threshold
(Part D: detection `LocalUserLevel.DeltaFromGrant`, write `LocalUserLevel.WriteInTransaction`).

`profile_image_no` + `intro` are the profile-edit fields (친구 domain #5/#7). The go server keeps
them on `nicknames` (`chat_profile_image_no` / `intro`), but the localbackend has no `nicknames`
table (the name is `users.character_name`), so both live here. `profile_image_no` is an owned-crew
icon (`crew_no`); `intro` is the one-line intro capped by the backend at `ProfileIntroMaxLength`.

## save_state

```sql
CREATE TABLE save_state (
    user_id INTEGER PRIMARY KEY REFERENCES users(user_id) ON DELETE CASCADE,
    save_blob BLOB NOT NULL,
    updated_at INTEGER NOT NULL
);
```

## items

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

```sql
CREATE TABLE ships (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    ship_id INTEGER NOT NULL,
    ship_no INTEGER NOT NULL,
    fleet_idx INTEGER NOT NULL DEFAULT 0,
    fleet_formation_idx INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, ship_id)
);

CREATE INDEX idx_ships_user_id ON ships(user_id);
```

## shipyards

One row per user (shipyard build state). `building_ship_no` = the ship currently being built,
`0` = idle; `building_start_unix_sec` = unix SECONDS the build started (`0` while idle). The wire
value gates on `building_ship_no == 0` (a stale start on an idle row is never emitted — go/localbackend
parity). A rowless user is the default `{level 1, exp 0, building 0, start 0}` (the buildShip/getShip
persist uses INSERT-OR-REPLACE to materialize the row on first mutation, so new saves need no seed).

```sql
CREATE TABLE shipyards (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    level INTEGER NOT NULL DEFAULT 1,
    exp INTEGER NOT NULL DEFAULT 0,
    building_ship_no INTEGER NOT NULL DEFAULT 0,
    building_start_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id)
);

CREATE INDEX idx_shipyards_user_id ON shipyards(user_id);
```

## fleets

`cargo` is a JSON TEXT manifest array (`[{"item_no":"123","amount":5,"average_cost":10}, ...]`);
NULL / empty / `[]` = no cargo.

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

`attachment` is a JSON TEXT array of item rewards (`[{No, Amount}, ...]`; a unique-item
attachment additionally carries `Lv`/`Opt` — see the `AttachmentJson` POCO in
`MailRowMapper.cs`).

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

`production_no` = the CMS production (recipe) being run; `produced_production_no` = the recipe the
accumulated `produced_count` belongs to (sticky — survives `production_no` → 0). No
`assigned_crew_no` column (a facility's crew is derived from `crews.assigned_id`).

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

Single row per user; a rowless user = "first quest, count 0, not rewarded".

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

Single row per user; `data` is one JSON object (`{"trackingType:cond1:cond2": count, ...}`).

```sql
CREATE TABLE play_tracks (
    user_id INTEGER PRIMARY KEY REFERENCES users(user_id) ON DELETE CASCADE,
    data TEXT NOT NULL DEFAULT '{}'
);
```

## ports

여관(inn) per-port snapshot. `inn_crew_no_1/2/3` pack up to 3 hireable crew_nos (`0` = none).
`inn_hired_flags` is a bitmask over those 3 slots — a set bit = that slot's crew left the inn but
still holds the port for cross-port dedup until reset.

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

```sql
CREATE TABLE crew_unhired_records (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    crew_no INTEGER NOT NULL,
    intimacy INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, crew_no)
);

CREATE INDEX idx_crew_unhired_user_id ON crew_unhired_records(user_id);
```

## auctions

ACTIVE auction (거래소) listings only — the localbackend twin of the go server's uwo-style
hot/cold split (row existence == listed; a buy MOVES the row into `auction_sales` inside the buy
tx). `id` is minted `MAX(id)+1` across BOTH auction tables (ids stay unique through the move).
`server_id` / `seller_user_id` / `bidder_user_id` are inert schema-parity columns in
single-player (one implicit world; every listing is the save user's own; no claim lock);
`extra` is the unique-listing lv/opt JSON (NULL for stackable); `create_unix_sec` is the
ACTIVATION (buyable-from) instant, not the insert time. See the header comment on
`Migration_0017_Auctions.cs`.

`seller_name` is the seller display name denormalized at register time (go parity; in
single-player always the save's `users.character_name`, fallback "Player").

```sql
CREATE TABLE auctions (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    id INTEGER NOT NULL,
    server_id INTEGER NOT NULL DEFAULT 1,
    seller_user_id INTEGER NOT NULL,
    seller_name TEXT NOT NULL DEFAULT '',
    bidder_user_id INTEGER NOT NULL DEFAULT 0,
    product_category INTEGER NOT NULL DEFAULT 0,
    product_no INTEGER NOT NULL,
    price INTEGER NOT NULL,
    count INTEGER NOT NULL DEFAULT 1,
    extra TEXT,
    create_unix_sec INTEGER NOT NULL DEFAULT 0,
    expiration_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, id)
);

CREATE INDEX idx_auctions_user_id ON auctions(user_id);
```

## auction_sales

The auction sale archive (`state` 1=sold → 2=done after receiveProceeds).

```sql
CREATE TABLE auction_sales (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    id INTEGER NOT NULL,
    server_id INTEGER NOT NULL DEFAULT 1,
    seller_user_id INTEGER NOT NULL,
    buyer_user_id INTEGER NOT NULL,
    state INTEGER NOT NULL DEFAULT 1,
    product_category INTEGER NOT NULL DEFAULT 0,
    product_no INTEGER NOT NULL,
    price INTEGER NOT NULL,
    count INTEGER NOT NULL DEFAULT 1,
    extra TEXT,
    create_unix_sec INTEGER NOT NULL DEFAULT 0,
    expiration_unix_sec INTEGER NOT NULL DEFAULT 0,
    transaction_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, id)
);

CREATE INDEX idx_auction_sales_user_id ON auction_sales(user_id);
```

## guilds

The save's own guild (길드) — the localbackend mirror of the go `guilds` table. The go table is
GLOBAL (PK = guild_id, server_id-scoped); the localbackend adds the `user_id` partition key (FK →
users CASCADE, the per-save invariant) and single-player holds 0..1 rows (the save's own guild).
`guild_id` is INTEGER (SQLite 64-bit) to match the go BIGINT/uint64; minted per-save as
`MAX(guild_id)+1` (runtime-specific, NOT parity-mirrored — go mints a sqflake). `exp` drives the
DERIVED level (never stored); it stays 0 this build (no exp source → every guild is level 1).
`server_id` is inert (always 1 in single-player, auction parity). `created_unix_sec` is unix SECONDS.

```sql
CREATE TABLE guilds (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    guild_id INTEGER NOT NULL,
    server_id INTEGER NOT NULL DEFAULT 1,
    master_user_id INTEGER NOT NULL,
    name TEXT NOT NULL,
    join_policy INTEGER NOT NULL DEFAULT 0,
    exp INTEGER NOT NULL DEFAULT 0,
    emblem_no INTEGER NOT NULL DEFAULT 1,
    created_unix_sec INTEGER NOT NULL DEFAULT 0,
    notice TEXT NOT NULL DEFAULT '',
    PRIMARY KEY (user_id, guild_id)
);

CREATE INDEX idx_guilds_user_id ON guilds(user_id);
```

## guild_members

The membership source of truth (guild_members mirror). Single-player holds exactly ONE row per
guild — the save user as Master (the social ops that would add foreign members are no-op, SF-3).
`role` is the EGuildRole enum (0=Master, 1=Vice, 2=Member). `joined_unix_sec` is unix SECONDS.

```sql
CREATE TABLE guild_members (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    guild_id INTEGER NOT NULL,
    member_user_id INTEGER NOT NULL,
    role INTEGER NOT NULL,
    joined_unix_sec INTEGER NOT NULL DEFAULT 0,
    contribution INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, member_user_id)
);

CREATE INDEX idx_guild_members_user_id ON guild_members(user_id);
```

## guild_applicants

Pending join applications (guild_applicants mirror). INERT in single-player — join/approve/reject
are no-op (SF-3), so this table stays EMPTY. Created for go schema-parity + forward-consistency.

```sql
CREATE TABLE guild_applicants (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    guild_id INTEGER NOT NULL,
    applicant_user_id INTEGER NOT NULL,
    applied_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, applicant_user_id)
);

CREATE INDEX idx_guild_applicants_user_id ON guild_applicants(user_id);
```

## guild_items

The shared per-guild vault (guild_items mirror) — STACKABLE-ONLY by design: `item_no`+`amount`
only, no `item_id`/`lv`/`opt`, so the deposit path rejects any unique/instanced/Money item
(`GuildStorageItemNotStackable`) rather than flatten it. Distinct-slot count ≤ the current level's
`MaxStorageSlots`. Deposit/withdraw are gated on the first fleet being docked at the homestead.

```sql
CREATE TABLE guild_items (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    guild_id INTEGER NOT NULL,
    item_no INTEGER NOT NULL,
    amount INTEGER NOT NULL,
    PRIMARY KEY (user_id, guild_id, item_no)
);

CREATE INDEX idx_guild_items_user_id ON guild_items(user_id);
```

## friends / friend_requests / friend_blocks / guestbooks / friend_give_daily / friend_daily / facility_help_boosts

The friend (친구) domain — the localbackend mirror of the go server's friend tables (go
create-friends-tables.sql), each with the per-save `user_id` partition + FK CASCADE. Friend is
fundamentally online; in the localbackend the friend graph is DEV-ONLY procedural bots (release =
empty) and bots are PASSIVE, so `friend_requests` and `facility_help_boosts` stay empty in practice
(a help never lands a receiver-side boost on the player's own facilities). `guestbooks` is the
working table (the player writes on a bot's book). `entry_id` / `facility_id` are INTEGER (SQLite
64-bit, matching the go BIGINT); all `*_unix_sec` are unix SECONDS.

```sql
CREATE TABLE friends (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    friend_user_id INTEGER NOT NULL,
    server_id INTEGER NOT NULL DEFAULT 1,
    intimacy INTEGER NOT NULL DEFAULT 0,
    created_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, friend_user_id)
);
CREATE INDEX idx_friends_user_id ON friends(user_id);

CREATE TABLE friend_requests (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    target_user_id INTEGER NOT NULL,
    server_id INTEGER NOT NULL DEFAULT 1,
    status INTEGER NOT NULL DEFAULT 0,
    created_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, target_user_id)
);
CREATE INDEX idx_friend_requests_user_id ON friend_requests(user_id);

CREATE TABLE friend_blocks (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    blocked_user_id INTEGER NOT NULL,
    server_id INTEGER NOT NULL DEFAULT 1,
    created_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, blocked_user_id)
);
CREATE INDEX idx_friend_blocks_user_id ON friend_blocks(user_id);

CREATE TABLE guestbooks (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    entry_id INTEGER NOT NULL,
    owner_user_id INTEGER NOT NULL,
    author_user_id INTEGER NOT NULL,
    server_id INTEGER NOT NULL DEFAULT 1,
    text TEXT NOT NULL,
    created_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, entry_id)
);
CREATE INDEX idx_guestbooks_user_id ON guestbooks(user_id);

CREATE TABLE friend_give_daily (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    friend_user_id INTEGER NOT NULL,
    server_id INTEGER NOT NULL DEFAULT 1,
    cnt INTEGER NOT NULL DEFAULT 0,
    reset_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, friend_user_id)
);
CREATE INDEX idx_friend_give_daily_user_id ON friend_give_daily(user_id);

CREATE TABLE friend_daily (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    server_id INTEGER NOT NULL DEFAULT 1,
    give_total INTEGER NOT NULL DEFAULT 0,
    receive_total INTEGER NOT NULL DEFAULT 0,
    reset_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id)
);

CREATE TABLE facility_help_boosts (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    facility_id INTEGER NOT NULL,
    server_id INTEGER NOT NULL DEFAULT 1,
    boost_start_unix_sec INTEGER NOT NULL DEFAULT 0,
    expire_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, facility_id)
);
CREATE INDEX idx_facility_help_boosts_user_id ON facility_help_boosts(user_id);
```

## redis

Generic key/value store — the localbackend mirror of the go server's persistent Redis (trade 시세 /
총독 tax, plus the auction 시세 day buckets `auction:salePrices:{serverId}:{category}:{productNo}:{day}`
= JSON `{count,sum,min,max}`, written in the buy tx and lazily pruned past the display window —
see the LocalAuctionWorld 시세 section for why these buckets use direct SQL with no `Secure*`
model); the same Redis key strings, JSON values. NOT user-partitioned (each DB is one user). See
`STEAM_BUILD_MODE.md` § Trade 시세 and `LOCALBACKEND_NO_COUNTERPART.md`.

```sql
CREATE TABLE redis (
    key TEXT PRIMARY KEY,
    value TEXT NOT NULL
);
```

## migrations

The version source — the set of applied migration ids (domain tables carry no version column).
Bootstrapped `IF NOT EXISTS`; every other table is created by a migration in the chain. The runner
applies absent ids forward-only at open and refuses a DB carrying an id this client does not ship
(a newer save — preserve, never wipe). `applied_at` is unix seconds.

```sql
CREATE TABLE IF NOT EXISTS migrations (
    id TEXT PRIMARY KEY,
    applied_at INTEGER NOT NULL
);
```

## Changing the schema

Add an `ISaveMigration` to `SaveMigrations.All` (`Backend/Local/Migrations/`) in ascending id order
with a forward-only `Up` (additive `ALTER TABLE … ADD COLUMN`, or the SQLite 12-step table rebuild
for a destructive change); never edit a shipped migration's `Id` / `Up`. Then apply the C# ripple
(the domain's RowMapper POCO + `LocalXDatabase` SELECT/INSERT/SeedDefaults column lists), update the
CREATE blocks above, and run `Run SaveMigration Tests` + the affected domain runner. Runtime
open-flow + refuse-never-wipe: `LOCALBACKEND.md` §7.
