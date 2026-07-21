---
paths:
  - "go/mig/migrations/**"
  - "go/lobbyd/**/*.go"
  - "go/common/wdb/**"
---

# MySQL Schema

> This file represents the final schema result from `go/mig/migrations/` migration files.
> Regenerate with `/db-schema-update` after editing any migration.

## accounts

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

```sql
CREATE TABLE `users` (
	`user_id` INT NOT NULL AUTO_INCREMENT,
	`account_id` INT NOT NULL,
	`server_id` INT NOT NULL,
	`guild_id` BIGINT NOT NULL DEFAULT '0',
	`server_flag` TINYINT NOT NULL DEFAULT '0',
	`level` INT NOT NULL DEFAULT '1',
	`homestead_expansion_count` INT NOT NULL DEFAULT '0',
	`is_prologue_seen` TINYINT NOT NULL DEFAULT '0',
	`last_login_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	`last_logout_dt` DATETIME NULL DEFAULT NULL,
	`last_lobbyd_id` INT NOT NULL DEFAULT '0',
	`last_pushd_id` INT NOT NULL DEFAULT '0',
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`user_id`) USING BTREE,
	UNIQUE INDEX `idx_users_account_id_server_id` (`account_id`, `server_id`) USING BTREE,
	INDEX `idx_users_last_lobbyd_id` (`last_lobbyd_id`),
	INDEX `idx_users_last_pushd_id` (`last_pushd_id`),
	INDEX `idx_users_recommend` (`server_id`, `level`, `last_login_dt`)
);
```

## servers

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

```sql
CREATE TABLE `items` (
	`user_id` INT NOT NULL,
	`item_id` BIGINT NOT NULL DEFAULT '0',
	`item_no` INT NOT NULL,
	`amount` BIGINT NOT NULL DEFAULT '0',
	`lv` INT NOT NULL DEFAULT '0',
	`average_cost` INT NOT NULL DEFAULT '0',
	`opt` JSON NOT NULL,
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`user_id`, `item_id`),
	INDEX `idx_items_item_no` (`item_no`)
);
```

## nicknames

```sql
CREATE TABLE `nicknames` (
	`user_id` INT UNSIGNED NOT NULL,
	`nickname` VARCHAR(24) NOT NULL COLLATE 'utf8mb4_unicode_ci',
	`nickname_change_count` INT NOT NULL DEFAULT '0',
	`chat_profile_image_no` INT NOT NULL DEFAULT '0',
	`intro` VARCHAR(60) NOT NULL DEFAULT '' COLLATE 'utf8mb4_unicode_ci',
	`created_dt` DATETIME(3) NOT NULL DEFAULT (CURRENT_TIMESTAMP(3)),
	`updated_dt` DATETIME NULL DEFAULT NULL,
	PRIMARY KEY (`user_id`),
	UNIQUE KEY `nickname` (`nickname`)
);
```

## apple_accounts

```sql
CREATE TABLE `apple_accounts` (
	`apple_id` VARCHAR(255) NOT NULL COLLATE 'utf8mb4_unicode_ci',
	`account_id` INT NOT NULL,
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`apple_id`)
);
```

## guests

```sql
CREATE TABLE `guests` (
	`device_id` BINARY(16) NOT NULL,
	`account_id` INT NOT NULL,
	PRIMARY KEY (`device_id`)
);
```

## google_accounts

```sql
CREATE TABLE `google_accounts` (
	`google_id` VARCHAR(255) NOT NULL COLLATE 'utf8mb4_unicode_ci',
	`account_id` INT NOT NULL,
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`google_id`)
);
```

## facilities

```sql
CREATE TABLE `facilities` (
	`user_id` INT NOT NULL,
	`facility_id` BIGINT NOT NULL DEFAULT '0',
	`facility_no` INT NOT NULL,
	`state` TINYINT NOT NULL DEFAULT '0',
	`production_no` INT NOT NULL DEFAULT '0',
	`produced_production_no` INT NOT NULL DEFAULT '0',
	`produced_count` INT NOT NULL DEFAULT '0',
	`producing_start_dt` DATETIME NULL DEFAULT NULL,
	`pos_x` INT NOT NULL DEFAULT '0',
	`pos_y` INT NOT NULL DEFAULT '0',
	`direction` TINYINT NOT NULL DEFAULT (0),
	`opt` JSON NOT NULL,
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	`created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`user_id`, `facility_id`),
	INDEX `idx_facilities_facility_no` (`facility_no`)
);
```

## crews

```sql
CREATE TABLE `crews` (
	`user_id` INT NOT NULL,
	`crew_no` INT NOT NULL,
	`assigned_id` BIGINT NOT NULL DEFAULT '0',
	`ship_cabin_idx` TINYINT NOT NULL DEFAULT '0',
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	`created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`user_id`, `crew_no`)
);
```

## fleets

```sql
CREATE TABLE `fleets` (
	`user_id` INT NOT NULL,
	`fleet_idx` INT NOT NULL,
	`pos_x` INT NOT NULL DEFAULT 0,
	`pos_y` INT NOT NULL DEFAULT 0,
	`target_pos_x` INT NOT NULL DEFAULT 0,
	`target_pos_y` INT NOT NULL DEFAULT 0,
	`move_start_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	`cargo` JSON NULL DEFAULT NULL,
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	`created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`user_id`, `fleet_idx`)
);
```

## mails

```sql
CREATE TABLE `mails` (
  `user_id` INT NOT NULL,
  `id` BIGINT NOT NULL,
  `cms_id` INT NOT NULL,
  `state` TINYINT NOT NULL DEFAULT 0,
  `created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
  `read_dt` DATETIME NULL DEFAULT NULL,
  `deleted_dt` DATETIME NULL DEFAULT NULL,
  `expire_dt` DATETIME NULL DEFAULT NULL,
  `set_expiry_on_attachment` TINYINT NOT NULL DEFAULT 0,
  `title` VARCHAR(64) NULL DEFAULT NULL COLLATE 'utf8mb4_unicode_ci',
  `body` VARCHAR(200) NULL DEFAULT NULL COLLATE 'utf8mb4_unicode_ci',
  `body_format_value` INT NULL DEFAULT NULL,
  `attachment` JSON NULL DEFAULT NULL,
  `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
  PRIMARY KEY (`user_id`, `id`),
  INDEX `idx_mails_user_id_state_expire_dt` (`user_id`, `state`, `expire_dt`)
);
```

## mail_pendings

```sql
CREATE TABLE `mail_pendings` (
  `id` BIGINT NOT NULL AUTO_INCREMENT,
  `user_id` INT NOT NULL,
  `cms_id` INT NOT NULL,
  `created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
  `expire_dt` DATETIME NULL DEFAULT NULL,
  `set_expiry_on_attachment` TINYINT NOT NULL DEFAULT 0,
  `title` VARCHAR(64) NULL DEFAULT NULL COLLATE 'utf8mb4_unicode_ci',
  `body` VARCHAR(200) NULL DEFAULT NULL COLLATE 'utf8mb4_unicode_ci',
  `body_format_value` INT NULL DEFAULT NULL,
  `attachment` JSON NULL DEFAULT NULL,
  `is_valid` TINYINT NOT NULL DEFAULT 1,
  PRIMARY KEY (`id`),
  INDEX `idx_mail_pendings_user_id` (`user_id`),
  INDEX `idx_mail_pendings_user_id_isValid` (`user_id`, `is_valid`)
);
```

## main_quests

```sql
CREATE TABLE `main_quests` (
    `user_id` INT NOT NULL,
    `main_quest_no` INT NOT NULL,
    `count` INT NOT NULL DEFAULT 0,
    `state` TINYINT NOT NULL DEFAULT '0',
    `rewarded` TINYINT NOT NULL DEFAULT '0',
    `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`user_id`)
);
```

## play_tracks

```sql
CREATE TABLE `play_tracks` (
	`user_id` INT NOT NULL,
	`data` JSON NOT NULL,
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`user_id`)
);
```

## ships

```sql
CREATE TABLE `ships` (
    `user_id` INT NOT NULL,
    `ship_id` BIGINT NOT NULL,
	`ship_no` INT NOT NULL,
    `fleet_idx` INT NOT NULL DEFAULT '0',
    `fleet_formation_idx` INT NOT NULL DEFAULT '0',
    `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`user_id`, `ship_id`)
);
```

## ports

```sql
CREATE TABLE `ports` (
    `user_id` INT NOT NULL,
    `port_no` INT NOT NULL,
    `inn_updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    `inn_crew_no_1` INT NOT NULL DEFAULT '0',
    `inn_crew_no_2` INT NOT NULL DEFAULT '0',
    `inn_crew_no_3` INT NOT NULL DEFAULT '0',
    `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    `inn_hired_flags` TINYINT NOT NULL DEFAULT 0,
    PRIMARY KEY (`user_id`, `port_no`)
);
```

## crew_unhired_records

```sql
CREATE TABLE `crew_unhired_records` (
    `user_id` INT NOT NULL,
    `crew_no` INT NOT NULL,
    `intimacy` TINYINT NOT NULL DEFAULT '0',
    `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`user_id`, `crew_no`)
);
```

## shipyards

```sql
CREATE TABLE `shipyards` (
    `user_id` INT NOT NULL,
    `level` INT NOT NULL DEFAULT 1,
    `exp` INT NOT NULL DEFAULT 0,
    `building_ship_no` INT NOT NULL DEFAULT 0,
    `building_start_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`user_id`)
);
```

## auctions

ACTIVE marketplace listings only (uwo-style hot/cold split: row existence == listed; a buy MOVES
the row into `auction_sales` inside the buy tx, so this table is bounded by
users × AuctionMaxListingsPerUser). `id` is sqflake-minted (globally unique, PK without user
scope); `server_id` scopes the shared board per world; `bidder_user_id` is the reserved
purchase-claim lock (0 = unclaimed — see the BINDING CONTRACT comment on
`genv.FAuctionProduct.BidderUserId`); `create_dt` is the ACTIVATION (buyable-from) instant.

`seller_name` is the seller's nickname DENORMALIZED at register time (the Redis-served browse
path has no `nicknames` join); a later nickname change does not update existing listings.

```sql
CREATE TABLE `auctions` (
    `id` BIGINT NOT NULL,
    `server_id` INT NOT NULL,
    `seller_user_id` INT NOT NULL,
    `seller_name` VARCHAR(24) NOT NULL DEFAULT '',
    `bidder_user_id` INT NOT NULL DEFAULT 0,
    `product_category` TINYINT NOT NULL DEFAULT 0,
    `product_no` INT NOT NULL,
    `price` BIGINT NOT NULL,
    `count` INT NOT NULL DEFAULT 1,
    `extra` JSON NULL DEFAULT NULL,
    `create_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    `expiration_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`id`),
    INDEX `idx_auctions_seller_user_id` (`seller_user_id`),
    INDEX `idx_auctions_server_id_expiration_dt` (`server_id`, `expiration_dt`)
);
```

## auction_sales

The sale archive (`state` 1=sold → 2=done after receiveProceeds), touched only by per-seller
point lookups; the row keeps the `auctions` id it moved in with.

```sql
CREATE TABLE `auction_sales` (
    `id` BIGINT NOT NULL,
    `server_id` INT NOT NULL,
    `seller_user_id` INT NOT NULL,
    `buyer_user_id` INT NOT NULL,
    `state` TINYINT NOT NULL DEFAULT 1,
    `product_category` TINYINT NOT NULL DEFAULT 0,
    `product_no` INT NOT NULL,
    `price` BIGINT NOT NULL,
    `count` INT NOT NULL DEFAULT 1,
    `extra` JSON NULL DEFAULT NULL,
    `create_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    `expiration_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    `transaction_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`id`),
    INDEX `idx_auction_sales_seller_user_id_state` (`seller_user_id`, `state`)
);
```

## guilds

```sql
CREATE TABLE `guilds` (
    `guild_id` BIGINT NOT NULL,
    `server_id` INT NOT NULL,
    `master_user_id` INT NOT NULL,
    `name` VARCHAR(24) NOT NULL,
    `join_policy` TINYINT NOT NULL DEFAULT 0,
    `exp` BIGINT NOT NULL DEFAULT 0,
    `emblem_no` INT NOT NULL DEFAULT 1,
    `notice` VARCHAR(200) NOT NULL DEFAULT '',
    `created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`guild_id`),
    UNIQUE KEY `uk_guilds_name` (`name`),
    UNIQUE KEY `uk_guilds_master` (`master_user_id`),
    INDEX `idx_guilds_server` (`server_id`, `name`)
);
```

## guild_members

```sql
CREATE TABLE `guild_members` (
    `guild_id` BIGINT NOT NULL,
    `user_id` INT NOT NULL,
    `server_id` INT NOT NULL,
    `role` TINYINT NOT NULL,
    `contribution` BIGINT NOT NULL DEFAULT 0,
    `joined_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`user_id`),
    INDEX `idx_guild_members_guild` (`guild_id`, `role`)
);
```

## guild_applicants

```sql
CREATE TABLE `guild_applicants` (
    `guild_id` BIGINT NOT NULL,
    `user_id` INT NOT NULL,
    `server_id` INT NOT NULL,
    `message` VARCHAR(200) NOT NULL DEFAULT '',
    `applied_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`guild_id`, `user_id`),
    INDEX `idx_guild_applicants_user` (`user_id`)
);
```

## guild_items

```sql
CREATE TABLE `guild_items` (
    `guild_id` BIGINT NOT NULL,
    `item_no` INT NOT NULL,
    `server_id` INT NOT NULL,
    `amount` BIGINT NOT NULL,
    PRIMARY KEY (`guild_id`, `item_no`),
    INDEX `idx_guild_items_guild` (`guild_id`)
);
```

## friends

Symmetric friend edge stored as TWO rows per friendship (A→B, B→A); `intimacy` is per-edge but
bumped on both rows together, so they stay equal. Delete removes both rows.

```sql
CREATE TABLE `friends` (
    `user_id` INT NOT NULL,
    `friend_user_id` INT NOT NULL,
    `server_id` INT NOT NULL,
    `intimacy` INT NOT NULL DEFAULT 0,
    `created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`user_id`, `friend_user_id`)
);
```

## friend_requests

Pending requests: `user_id` = requester, `target_user_id` = recipient. A resolved request is
DELETEd (accept → `friends`, decline → gone); `status` (0=pending) is kept for forward-compat.

```sql
CREATE TABLE `friend_requests` (
    `user_id` INT NOT NULL,
    `target_user_id` INT NOT NULL,
    `server_id` INT NOT NULL,
    `status` TINYINT NOT NULL DEFAULT 0,
    `created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`user_id`, `target_user_id`),
    INDEX `idx_friend_requests_target` (`target_user_id`)
);
```

## friend_blocks

Full mutual block: `user_id` = blocker, `blocked_user_id` = blocked. Exclusion queries test both
directions; `idx_friend_blocks_blocked` serves the reverse lookup.

```sql
CREATE TABLE `friend_blocks` (
    `user_id` INT NOT NULL,
    `blocked_user_id` INT NOT NULL,
    `server_id` INT NOT NULL,
    `created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`user_id`, `blocked_user_id`),
    INDEX `idx_friend_blocks_blocked` (`blocked_user_id`)
);
```

## guestbooks

Guestbook entries; `entry_id` is app-minted sqflake (like `guild_id`). Most-recent-N ring buffer
per owner (trimmed on write); `idx_guestbooks_owner` serves the newest-first list + ring trim.

```sql
CREATE TABLE `guestbooks` (
    `entry_id` BIGINT NOT NULL,
    `owner_user_id` INT NOT NULL,
    `author_user_id` INT NOT NULL,
    `server_id` INT NOT NULL,
    `text` VARCHAR(200) NOT NULL,
    `created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`entry_id`),
    INDEX `idx_guestbooks_owner` (`owner_user_id`, `created_dt`)
);
```

## friend_give_daily

Per-(helper, friend) daily give count (enforces `FriendHelpGivePerFriendDaily`); `reset_dt` stamps
the count's day for the reset-boundary check.

```sql
CREATE TABLE `friend_give_daily` (
    `user_id` INT NOT NULL,
    `friend_user_id` INT NOT NULL,
    `server_id` INT NOT NULL,
    `cnt` INT NOT NULL DEFAULT 0,
    `reset_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`user_id`, `friend_user_id`)
);
```

## friend_daily

Per-user daily totals: `give_total` (enforces `FriendHelpGiveTotalDaily`), `receive_total`
(enforces `FriendHelpReceiveTotalDaily`). Both reset on the global `reset_cycle_hour` boundary.

```sql
CREATE TABLE `friend_daily` (
    `user_id` INT NOT NULL,
    `server_id` INT NOT NULL,
    `give_total` INT NOT NULL DEFAULT 0,
    `receive_total` INT NOT NULL DEFAULT 0,
    `reset_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`user_id`)
);
```

## facility_help_boosts

The help-buff SIDE TABLE (ADR "A′"): a wall-clock boost WINDOW `[boost_start_dt, expire_dt)` per
(owner, facility). Written ONLY by `friend_help`, READ at every facility settlement seam. `user_id`
= the facility OWNER, so owner facility saves never touch it (no cross-user clobber); no
`facilities` ALTER. The window is bounded at BOTH ends so a help granted during an offline gap
(when `producing_start` is frozen) cannot retroactively boost cycles that ran before the help — only
cycles whose start instant falls in `[boost_start_dt, expire_dt)` run at the −10% rate.
`boost_start_dt` = when the current active help streak began (unchanged while topping up an active
boost); `expire_dt` = `min(now+FriendHelpBuffMaxSec, max(now,prev_expire)+FriendHelpBuffUnitSec)`.

```sql
CREATE TABLE `facility_help_boosts` (
    `user_id` INT NOT NULL,
    `facility_id` BIGINT NOT NULL,
    `server_id` INT NOT NULL,
    `boost_start_dt` DATETIME NOT NULL,
    `expire_dt` DATETIME NOT NULL,
    PRIMARY KEY (`user_id`, `facility_id`)
);
```

## guild_notices

```sql
CREATE TABLE `guild_notices` (
    `notice_id` BIGINT NOT NULL AUTO_INCREMENT,
    `guild_id` BIGINT NOT NULL,
    `server_id` INT NOT NULL,
    `kind` TINYINT NOT NULL,
    `actor_user_id` INT NOT NULL DEFAULT 0,
    `is_read` TINYINT NOT NULL DEFAULT 0,
    `created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`notice_id`),
    INDEX `idx_guild_notices_guild` (`guild_id`, `created_dt`)
);
```
