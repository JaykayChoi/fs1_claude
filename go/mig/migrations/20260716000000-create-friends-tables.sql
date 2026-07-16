
-- +migrate Up

-- Friend (친구) schema. One shared MySQL across worlds, so every friend table carries a
-- `server_id` COLUMN (not a per-world DB) and every scoped query filters `WHERE server_id = ?`.
-- Friendship, recommendation, search, visit and help all operate within the SAME `server_id`.
--
-- Lock ranks (GO_RULE.md §RDB Locking Order — appended AFTER auction_sales(25), one rank per
-- table): friends(26), friend_requests(27), friend_blocks(28), guestbooks(29),
-- friend_give_daily(30), friend_daily(31), facility_help_boosts(32). The friend_help transaction
-- acquires the ascending subsequence items(8) → main_quests(16) → friends(26) →
-- friend_give_daily(30) → friend_daily(31) → facility_help_boosts(32); it never locks
-- facilities(11) (the boost lives in the side table, written only here — the separate settlement
-- tx is what locks facilities and READS facility_help_boosts).

-- Symmetric friend edge, stored as TWO rows per friendship (A→B and B→A), mirroring guild_members'
-- symmetric shape: a `WHERE user_id = ?` list needs no OR. `intimacy` is per-edge but bumped on
-- BOTH rows when either side helps, so the two rows stay equal. Delete removes both rows.
DROP TABLE IF EXISTS `friends`;
CREATE TABLE `friends` (
    `user_id` INT NOT NULL,
    `friend_user_id` INT NOT NULL,
    `server_id` INT NOT NULL,
    `intimacy` INT NOT NULL DEFAULT 0,
    `created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`user_id`, `friend_user_id`)
);

-- Pending friend requests. `user_id` = requester, `target_user_id` = recipient. PK blocks a
-- duplicate request in the same direction; idx_friend_requests_target serves the "incoming
-- requests to me" query fetched on UI open. `status` is 0=pending today (a resolved request is
-- DELETEd — accept moves to `friends`, decline just deletes); the column is kept for forward-compat.
DROP TABLE IF EXISTS `friend_requests`;
CREATE TABLE `friend_requests` (
    `user_id` INT NOT NULL,
    `target_user_id` INT NOT NULL,
    `server_id` INT NOT NULL,
    `status` TINYINT NOT NULL DEFAULT 0,
    `created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`user_id`, `target_user_id`),
    INDEX `idx_friend_requests_target` (`target_user_id`)
);

-- Full mutual block. `user_id` = blocker, `blocked_user_id` = blocked. Recommend/search/visit/
-- help/guestbook are all hidden BOTH ways, so the exclusion queries test this table in both
-- directions — idx_friend_blocks_blocked serves the reverse (am I blocked BY someone) lookup.
DROP TABLE IF EXISTS `friend_blocks`;
CREATE TABLE `friend_blocks` (
    `user_id` INT NOT NULL,
    `blocked_user_id` INT NOT NULL,
    `server_id` INT NOT NULL,
    `created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`user_id`, `blocked_user_id`),
    INDEX `idx_friend_blocks_blocked` (`blocked_user_id`)
);

-- Guestbook entries. `entry_id` is APP-MINTED (64-bit sqflake via wfriend.GenGuestbookId(), like
-- guild_id / auctions.id) so a new entry's id mints identically on go + the SQLite mirror.
-- Most-recent-N ring buffer per owner (older entries trimmed by the write handler);
-- idx_guestbooks_owner serves the newest-first list + the ring trim. `text` capped by the handler
-- at GuestbookTextMaxLength(100); VARCHAR(200) leaves multibyte headroom (matches mails.body).
DROP TABLE IF EXISTS `guestbooks`;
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

-- Per-(helper, friend) daily give count — enforces FriendHelpGivePerFriendDaily(3). `reset_dt`
-- stamps the count's day; a help whose reset_dt is before the current reset boundary resets cnt to 0.
DROP TABLE IF EXISTS `friend_give_daily`;
CREATE TABLE `friend_give_daily` (
    `user_id` INT NOT NULL,
    `friend_user_id` INT NOT NULL,
    `server_id` INT NOT NULL,
    `cnt` INT NOT NULL DEFAULT 0,
    `reset_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`user_id`, `friend_user_id`)
);

-- Per-user daily totals — give_total enforces FriendHelpGiveTotalDaily(30), receive_total
-- enforces FriendHelpReceiveTotalDaily(30). Both reset on the global reset_cycle_hour boundary
-- via `reset_dt`.
DROP TABLE IF EXISTS `friend_daily`;
CREATE TABLE `friend_daily` (
    `user_id` INT NOT NULL,
    `server_id` INT NOT NULL,
    `give_total` INT NOT NULL DEFAULT 0,
    `receive_total` INT NOT NULL DEFAULT 0,
    `reset_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`user_id`)
);

-- The help-buff SIDE TABLE (ADR "A′"): a wall-clock boost WINDOW [boost_start_dt, expire_dt) per
-- (owner, facility). Written ONLY by friend_help; READ at every facility settlement seam. `user_id`
-- is the facility OWNER (the boost recipient). Because owner facility saves never touch this table,
-- a cross-user help can never clobber the owner's concurrent facility write. No facilities ALTER.
--
-- WHY a start bound (not just expire): settlement walks from the facility's producing_start, which
-- is FROZEN while the owner is offline. If the window were [producing_start, expire) a help granted
-- during a long offline gap would retroactively speed up cycles that ran BEFORE the help. Bounding
-- the boost to cycles whose start instant falls in [boost_start_dt, expire_dt) confines the −10%
-- to real production time inside the help window. `boost_start_dt` = when the current active help
-- streak began (unchanged while topping up an active boost); `expire_dt` = the end instant
-- (min(now+FriendHelpBuffMaxSec, max(now,prev_expire)+FriendHelpBuffUnitSec)).
DROP TABLE IF EXISTS `facility_help_boosts`;
CREATE TABLE `facility_help_boosts` (
    `user_id` INT NOT NULL,
    `facility_id` BIGINT NOT NULL,
    `server_id` INT NOT NULL,
    `boost_start_dt` DATETIME NOT NULL,
    `expire_dt` DATETIME NOT NULL,
    PRIMARY KEY (`user_id`, `facility_id`)
);

-- One-line profile intro on nicknames (reuses the existing chat_profile_image_no as the unified
-- profile image; only the intro is new). Capped by the handler at ProfileIntroMaxLength(30);
-- VARCHAR(60) leaves multibyte headroom.
ALTER TABLE `nicknames`
    ADD COLUMN `intro` VARCHAR(60) NOT NULL DEFAULT '' AFTER `chat_profile_image_no`;

-- Recommendation index: the recommend query filters users by (server_id, level BETWEEN ?±range)
-- ordered by last_login_dt DESC, so this composite index turns a full-population filesort into a
-- bounded index range scan over the level band.
ALTER TABLE `users`
    ADD INDEX `idx_users_recommend` (`server_id`, `level`, `last_login_dt`);

-- +migrate Down

ALTER TABLE `users`
    DROP INDEX `idx_users_recommend`;
ALTER TABLE `nicknames`
    DROP COLUMN `intro`;
DROP TABLE IF EXISTS `facility_help_boosts`;
DROP TABLE IF EXISTS `friend_daily`;
DROP TABLE IF EXISTS `friend_give_daily`;
DROP TABLE IF EXISTS `guestbooks`;
DROP TABLE IF EXISTS `friend_blocks`;
DROP TABLE IF EXISTS `friend_requests`;
DROP TABLE IF EXISTS `friends`;
