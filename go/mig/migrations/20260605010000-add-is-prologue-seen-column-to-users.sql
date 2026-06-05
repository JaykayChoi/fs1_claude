
-- +migrate Up

ALTER TABLE `users`
	ADD COLUMN `is_prologue_seen` TINYINT NOT NULL DEFAULT '0' AFTER `homestead_expansion_count`;


-- +migrate Down

ALTER TABLE `users`
	DROP COLUMN `is_prologue_seen`;
