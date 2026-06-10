-- +migrate Up

ALTER TABLE `users`
	DROP COLUMN `ban_status`;

-- +migrate Down

ALTER TABLE `users`
	ADD COLUMN `ban_status` INT NOT NULL DEFAULT '0' AFTER `server_flag`;
