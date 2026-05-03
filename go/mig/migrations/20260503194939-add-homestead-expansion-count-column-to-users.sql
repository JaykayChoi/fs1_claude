
-- +migrate Up

ALTER TABLE `users`
	ADD COLUMN `homestead_expansion_count` INT NOT NULL DEFAULT '0' AFTER `ban_status`;


-- +migrate Down

ALTER TABLE `users`
	DROP COLUMN `homestead_expansion_count`;
