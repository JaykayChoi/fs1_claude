
-- +migrate Up

DROP TABLE IF EXISTS `ships`;
CREATE TABLE `ships` (
    `user_id` INT NOT NULL,
    `ship_id` BIGINT NOT NULL,
	`ship_no` INT NOT NULL,
    `fleet_idx` INT NOT NULL DEFAULT '0',
    `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`user_id`, `ship_id`)
);

ALTER TABLE `facilities`
	DROP COLUMN `assigned_crew_no`;

ALTER TABLE `crews`
	ADD COLUMN `assigned_id` BIGINT NOT NULL DEFAULT '0' AFTER `crew_no`,
    ADD COLUMN `ship_cabin_idx` TINYINT NOT NULL DEFAULT '0' AFTER `assigned_id`;

-- +migrate Down

DROP TABLE IF EXISTS `ships`;

ALTER TABLE `facilities`
	ADD COLUMN `assigned_crew_no` INT NOT NULL DEFAULT '0' AFTER `producing_start_dt`;

ALTER TABLE `crews`
	DROP COLUMN `assigned_id`,
    DROP COLUMN `ship_cabin_idx`;