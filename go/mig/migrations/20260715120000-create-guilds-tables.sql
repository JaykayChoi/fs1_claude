
-- +migrate Up

-- Guild schema. One shared MySQL across worlds, so every guild table carries a `server_id`
-- COLUMN (not a per-world DB) and every scoped query filters `WHERE server_id = ?`. `guild_id`
-- is APP-MINTED (64-bit sqflake via wguild.GenId(), NOT AUTO_INCREMENT) exactly like
-- `auctions.id`: minting it before the transaction lets every guild mutation write `users` FIRST,
-- keeping one canonical ascending lock order (users → items → guilds → guild_members →
-- guild_applicants → guild_items). `name` is GLOBALLY unique (cross-server) so the INSERT itself
-- is the uniqueness guard.

DROP TABLE IF EXISTS `guilds`;
CREATE TABLE `guilds` (
    `guild_id` BIGINT NOT NULL,
    `server_id` INT NOT NULL,
    `master_user_id` INT NOT NULL,
    `name` VARCHAR(24) NOT NULL,
    `join_policy` TINYINT NOT NULL DEFAULT 0,
    `exp` BIGINT NOT NULL DEFAULT 0,
    `emblem_no` INT NOT NULL DEFAULT 1,
    `created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`guild_id`),
    UNIQUE KEY `uk_guilds_name` (`name`),
    UNIQUE KEY `uk_guilds_master` (`master_user_id`),
    INDEX `idx_guilds_server` (`server_id`, `name`)
);

-- One guild per user (PK(user_id)), keeping the denormalized `users.guild_id` pointer 1:1 with
-- membership. `idx_guild_members_guild(guild_id, role)` serves member-list + role/cap counts.
DROP TABLE IF EXISTS `guild_members`;
CREATE TABLE `guild_members` (
    `guild_id` BIGINT NOT NULL,
    `user_id` INT NOT NULL,
    `server_id` INT NOT NULL,
    `role` TINYINT NOT NULL,
    `joined_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`user_id`),
    INDEX `idx_guild_members_guild` (`guild_id`, `role`)
);

-- Pending join requests (approval policy). `idx_guild_applicants_user(user_id)` supports clearing
-- a user's other pending applications when one is approved.
DROP TABLE IF EXISTS `guild_applicants`;
CREATE TABLE `guild_applicants` (
    `guild_id` BIGINT NOT NULL,
    `user_id` INT NOT NULL,
    `server_id` INT NOT NULL,
    `applied_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`guild_id`, `user_id`),
    INDEX `idx_guild_applicants_user` (`user_id`)
);

-- Shared per-guild storage vault, STACKABLE-ONLY by design: the table carries `item_no`+`amount`
-- only and deliberately DROPS the per-instance `item_id`/`lv`/`opt` that `items` carries for unique
-- items, so the deposit handler must reject any instanced/unique item — it can never silently
-- flatten one. PK(guild_id, item_no) — one row per distinct stackable good; the distinct-slot count
-- is capped by the current guild level's MaxStorageSlots. `amount` is BIGINT to match items.amount.
DROP TABLE IF EXISTS `guild_items`;
CREATE TABLE `guild_items` (
    `guild_id` BIGINT NOT NULL,
    `item_no` INT NOT NULL,
    `server_id` INT NOT NULL,
    `amount` BIGINT NOT NULL,
    PRIMARY KEY (`guild_id`, `item_no`),
    INDEX `idx_guild_items_guild` (`guild_id`)
);

-- Denormalized membership pointer that rides the login `users` load (0 == not in a guild). BIGINT
-- to hold the 64-bit sqflake guild_id.
ALTER TABLE `users`
    ADD COLUMN `guild_id` BIGINT NOT NULL DEFAULT 0 AFTER `server_id`;

-- +migrate Down

ALTER TABLE `users`
    DROP COLUMN `guild_id`;

DROP TABLE IF EXISTS `guild_items`;
DROP TABLE IF EXISTS `guild_applicants`;
DROP TABLE IF EXISTS `guild_members`;
DROP TABLE IF EXISTS `guilds`;
