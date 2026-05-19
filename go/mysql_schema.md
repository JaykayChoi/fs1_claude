# MySQL Schema

> This file represents the final schema result from `go/mig/migrations/` migration files.
> Last applied migration: `20260517012634-add-last-lobbyd-pushd-columns-to-users.sql`

## accounts

Account information. Manages login authentication (dev/apple/google/email) and ban status.

```sql
CREATE TABLE `accounts` (
	`account_id` INT NOT NULL,
	`account_type` INT NOT NULL DEFAULT '0',
	`ban_status` INT NOT NULL DEFAULT '0',
	`ban_reason` VARCHAR(80) NULL DEFAULT NULL COLLATE 'utf8mb4_unicode_ci',
	`ban_start_dt` DATETIME NULL DEFAULT NULL,
	`ban_end_dt` DATETIME NULL DEFAULT NULL,
	`dev_account` VARCHAR(48) NULL DEFAULT NULL COLLATE 'utf8mb4_unicode_ci',
	`dev_password` VARCHAR(60) NULL DEFAULT NULL COLLATE 'utf8mb4_unicode_ci',
	`apple_id` VARCHAR(80) NULL DEFAULT NULL COLLATE 'utf8mb4_unicode_ci',
	`google_id` VARCHAR(80) NULL DEFAULT NULL COLLATE 'utf8mb4_unicode_ci',
	`email` VARCHAR(80) NULL DEFAULT NULL COLLATE 'utf8mb4_unicode_ci',
	`created_device_id` BINARY(16) NOT NULL,
	`last_login_server_id` INT NOT NULL DEFAULT '0',
	`created_dt` DATETIME(3) NOT NULL DEFAULT (CURRENT_TIMESTAMP(3)),
	`created_platform` VARCHAR(16) NOT NULL DEFAULT 'NA' COLLATE 'utf8mb4_unicode_ci',
	`last_login_dt` DATETIME NULL DEFAULT NULL,
	`last_login_device_id` BINARY(16) NULL DEFAULT NULL,
	`last_login_platform` VARCHAR(16) NOT NULL DEFAULT 'NA' COLLATE 'utf8mb4_unicode_ci',
	`last_logout_dt` DATETIME NULL DEFAULT NULL,
	`acc_play_time_sec` INT NOT NULL DEFAULT '0',
	`deleted_dt` DATETIME NULL DEFAULT NULL,
  PRIMARY KEY (`account_id`),
  UNIQUE KEY `dev_account` (`dev_account`)
);
```

## users

User information. A single account can have multiple users across different servers.

```sql
CREATE TABLE `users` (
	`user_id` INT NOT NULL AUTO_INCREMENT,
	`account_id` INT NOT NULL,
	`server_id` INT NOT NULL,
	`server_flag` TINYINT NOT NULL DEFAULT '0',
	`ban_status` INT NOT NULL DEFAULT '0',
	`homestead_expansion_count` INT NOT NULL DEFAULT '0',
	`last_login_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	`last_logout_dt` DATETIME NULL DEFAULT NULL,
	`last_lobbyd_id` INT NOT NULL DEFAULT '0',
	`last_pushd_id` INT NOT NULL DEFAULT '0',
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`user_id`) USING BTREE,
	UNIQUE INDEX `idx_users_account_id_server_id` (`account_id`, `server_id`) USING BTREE,
	INDEX `idx_users_last_lobbyd_id` (`last_lobbyd_id`),
	INDEX `idx_users_last_pushd_id` (`last_pushd_id`)
);
```

## servers

Server list. Per-cluster server management.

```sql
CREATE TABLE `servers` (
  `server_id` INT NOT NULL,
  `cluster_id` INT NOT NULL,
  `population` INT NOT NULL DEFAULT '0',
  `created_dt` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP(),
  `updated_dt` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP(),
  PRIMARY KEY (`server_id`)
);
```

## vaults

Currency/stackable items vault. Stores flat-amount items (gold, gems, etc.) per user.

```sql
CREATE TABLE `vaults` (
	`user_id` INT NOT NULL,
	`item_id` BIGINT NOT NULL DEFAULT '0',
	`item_no` INT NOT NULL,
	`amount` BIGINT NOT NULL DEFAULT '0',
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`user_id`, `item_id`),
	INDEX `idx_vaults_item_no` (`item_no`)
);
```

## items

Equipment/unique items. Stores individual items with level and option JSON per user.

```sql
CREATE TABLE `items` (
	`user_id` INT NOT NULL,
	`item_id` BIGINT NOT NULL DEFAULT '0',
	`item_no` INT NOT NULL,
	`amount` BIGINT NOT NULL DEFAULT '0',
	`lv` INT NOT NULL DEFAULT '0',
	`opt` JSON NOT NULL,
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`user_id`, `item_id`),
	INDEX `idx_items_item_no` (`item_no`)
);
```

## nicknames

User nickname and chat profile. One per user.

```sql
CREATE TABLE `nicknames` (
	`user_id` INT UNSIGNED NOT NULL,
	`nickname` VARCHAR(24) NOT NULL COLLATE 'utf8mb4_unicode_ci',
	`nickname_change_count` INT NOT NULL DEFAULT '0',
	`chat_profile_image_no` INT NOT NULL DEFAULT '0',
	`created_dt` DATETIME(3) NOT NULL DEFAULT (CURRENT_TIMESTAMP(3)),
	`updated_dt` DATETIME NULL DEFAULT NULL,
	PRIMARY KEY (`user_id`),
	UNIQUE KEY `nickname` (`nickname`)
);
```

## apple_accounts

Apple login mapping. Links Apple ID to account.

```sql
CREATE TABLE `apple_accounts` (
	`apple_id` VARCHAR(255) NOT NULL COLLATE 'utf8mb4_unicode_ci',
	`account_id` INT NOT NULL,
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`apple_id`)
);
```

## google_accounts

Google login mapping. Links Google ID to account.

```sql
CREATE TABLE `google_accounts` (
	`google_id` VARCHAR(255) NOT NULL COLLATE 'utf8mb4_unicode_ci',
	`account_id` INT NOT NULL,
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`google_id`)
);
```

## guests

Guest login mapping. Links device ID to account.

```sql
CREATE TABLE `guests` (
	`device_id` BINARY(16) NOT NULL,
	`account_id` INT NOT NULL,
	PRIMARY KEY (`device_id`)
);
```

## facilities

Island facilities. Stores facility state, production info, crew assignment, position, and options per user.

```sql
CREATE TABLE `facilities` (
	`user_id` INT NOT NULL,
	`facility_id` BIGINT NOT NULL DEFAULT '0',
	`facility_no` INT NOT NULL,
    `state` TINYINT NOT NULL DEFAULT '0',
    `producing_Item_no` INT NOT NULL DEFAULT '0',
    `produced_count` INT NOT NULL DEFAULT '0',
    `producing_start_dt` DATETIME NULL DEFAULT NULL,
    `assigned_crew_no` INT NOT NULL DEFAULT '0',
    `pos_x` INT NOT NULL DEFAULT '0',
    `pos_y` INT NOT NULL DEFAULT '0',
	`opt` JSON NOT NULL,
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    `created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`user_id`, `facility_id`),
	INDEX `idx_facilities_facility_no` (`facility_no`)
);
```

## crews

Crew members assigned to facilities. Stores which crews a user owns.

```sql
CREATE TABLE `crews` (
	`user_id` INT NOT NULL,
	`crew_no` INT NOT NULL,
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    `created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`user_id`, `crew_no`)
);
```

## fleets

Per-user fleets. Stores fleet world position indexed by fleet slot.

`pos_x` / `pos_y` are the **server-derived previous-leg expected_pos** —
each `/fleet/target` write captures `ExpectedPosition(item, now, speed)`
of the live leg as the new leg's start, rounded via `int32(math.Round(...))`
per AC #5.5. The client no longer ships its own position to the server.
`target_pos_x` / `target_pos_y` is the requested destination; when
`pos_x == target_pos_x && pos_y == target_pos_y` the fleet is stationary.

`move_start_dt` is the **start of the current leg** (server clock), used by
`ExpectedPosition` and `EtaArrivalUnix` to compute the live leg's elapsed
distance along the A* path. NULL (Go `time.Time{}`) means "no active leg" —
either the row was just seeded, or the fleet is at rest. On
`/fleet/target` the column is stamped to `nowFn()`. On `/fleet/arrive`
success and on stuck-position self-repair (the path the row enters when
`MaybeRepairStuckPosition` snaps `pos` onto a navigable tile, or when
`handleArrive` falls back to its `radius=50` snap) the column is **also**
stamped to `nowFn()` — the fleet is parked at the new pos/target, and the
"last touched" timestamp survives in the DB row for ops investigations even
though `toProtoFleet`'s stationary short-circuit emits `MoveStartUs=0` to
the client.

```sql
CREATE TABLE `fleets` (
	`user_id` INT NOT NULL,
    `fleet_idx` INT NOT NULL,
	`pos_x` INT NOT NULL DEFAULT 0,
    `pos_y` INT NOT NULL DEFAULT 0,
	`target_pos_x` INT NOT NULL DEFAULT 0,
	`target_pos_y` INT NOT NULL DEFAULT 0,
	`move_start_dt` DATETIME NULL DEFAULT NULL,
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    `created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`user_id`, `fleet_idx`)
);
```

## Relationships

- `users.account_id` → `accounts.account_id` (1:N, one account can have multiple server users)
- `users.server_id` → `servers.server_id` (N:1, server the user belongs to)
- `vaults.user_id` → `users.user_id` (N:1, vault rows belong to a user)
- `items.user_id` → `users.user_id` (N:1, item rows belong to a user)
- `nicknames.user_id` → `users.user_id` (1:1, one nickname per user)
- `apple_accounts.account_id` → `accounts.account_id` (N:1, apple login to account)
- `google_accounts.account_id` → `accounts.account_id` (N:1, google login to account)
- `guests.account_id` → `accounts.account_id` (N:1, guest device to account)
- `facilities.user_id` → `users.user_id` (N:1, facility rows belong to a user)
- `crews.user_id` → `users.user_id` (N:1, crew rows belong to a user)
- `facilities.assigned_crew_no` → `crews.crew_no` (N:1, crew assigned to a facility)
- `fleets.user_id` → `users.user_id` (N:1, fleet rows belong to a user)
