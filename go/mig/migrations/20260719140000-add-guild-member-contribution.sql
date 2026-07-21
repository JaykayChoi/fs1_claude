
-- +migrate Up

-- Guild member contribution (기여도, B5). Display/sort only — there is no accrual source yet (like
-- guilds.exp), so it stays 0 until one lands. BIGINT to match items/vault amounts. NOT NULL DEFAULT
-- 0 so every existing member row reads a clear contribution without a backfill.
ALTER TABLE `guild_members`
    ADD COLUMN `contribution` BIGINT NOT NULL DEFAULT 0 AFTER `role`;

-- +migrate Down

ALTER TABLE `guild_members`
    DROP COLUMN `contribution`;
