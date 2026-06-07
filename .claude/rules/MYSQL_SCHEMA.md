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
	`server_flag` TINYINT NOT NULL DEFAULT '0',
	`ban_status` INT NOT NULL DEFAULT '0',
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
	INDEX `idx_users_last_pushd_id` (`last_pushd_id`)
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
	`producing_Item_no` INT NOT NULL DEFAULT '0',
	`produced_count` INT NOT NULL DEFAULT '0',
	`producing_start_dt` DATETIME NULL DEFAULT NULL,
	`assigned_crew_no` INT NOT NULL DEFAULT '0',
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

`state` is `quest_state` (0=ready: start dialogue unseen, 1=in_progress: accepted; the
complete/rewarded enum values are unused by main quest — `rewarded` stays the
all-quests-done flag). Rowless users derive state in memory (lazy — status never
INSERTs). Invariant: a quest with `PrevStartDialogueNo==0` can never be ready —
`RefreshMainQuest` normalizes ready→in_progress in memory at every status load
(self-heals backfilled rows and CMS Prev changes; the DB keeps the natural DEFAULT 0).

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
