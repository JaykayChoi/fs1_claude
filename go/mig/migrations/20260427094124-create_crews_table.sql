
-- +migrate Up

DROP TABLE IF EXISTS `crews`;
CREATE TABLE `crews` (
	`user_id` INT NOT NULL,
	`crew_no` INT NOT NULL,
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    `created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`user_id`, `crew_no`)
);

ALTER TABLE `facilities`
	CHANGE COLUMN `producingItemNo` `producing_Item_no` INT NOT NULL DEFAULT '0' AFTER `state`,
	CHANGE COLUMN `producingItemAmount` `produced_count` INT NOT NULL DEFAULT '0' AFTER `producing_Item_no`,
	ADD COLUMN `producing_start_dt` DATETIME NULL DEFAULT NULL AFTER `produced_count`,
    ADD COLUMN `assigned_crew_no` INT NOT NULL DEFAULT '0' AFTER `producing_start_dt`,
	DROP COLUMN `end_dt`;


-- +migrate Down

DROP TABLE IF EXISTS `crews`;

ALTER TABLE `facilities`
	DROP COLUMN `producing_start_dt`,
	DROP COLUMN `produced_count`,
	DROP COLUMN `producing_Item_no`,
	ADD COLUMN `end_dt` DATETIME DEFAULT NULL AFTER `pos_y`;