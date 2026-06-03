
-- +migrate Up

ALTER TABLE `facilities`
	ADD COLUMN `direction` TINYINT NOT NULL DEFAULT (0) AFTER `pos_y`;


-- +migrate Down

ALTER TABLE `facilities`
	DROP COLUMN `direction`;