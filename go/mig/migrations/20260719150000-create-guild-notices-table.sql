
-- +migrate Up

-- Guild notice feed (알림, B6). One row per guild social event (application / approved / rejected /
-- kicked / role_changed), written best-effort AFTER the triggering op commits (a single-table INSERT,
-- never inside the op's tx — a lost notice on a crash is acceptable, like the best-effort pushd
-- notifications). `notice_id` is AUTO_INCREMENT (the table is only ever written single-table, so no
-- pre-tx sqflake mint is needed). `actor_user_id` is who the event is about (applicant / kicked
-- member / role-changed member); the display name is joined from `nicknames` at read time.
-- `is_read` is a per-guild shared flag (mark-read clears the whole feed for the guild).
DROP TABLE IF EXISTS `guild_notices`;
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

-- +migrate Down

DROP TABLE IF EXISTS `guild_notices`;
