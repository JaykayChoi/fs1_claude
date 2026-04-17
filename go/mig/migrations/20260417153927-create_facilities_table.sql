
-- +migrate Up

DROP TABLE IF EXISTS `facilities`;
CREATE TABLE `facilities` (
	`user_id` INT NOT NULL,
	`facility_id` BIGINT NOT NULL DEFAULT '0',
	`facility_no` INT NOT NULL,
    `state` TINYINT NOT NULL DEFAULT '0',
    `producingItemNo` INT NOT NULL DEFAULT '0',
    `producingItemAmount` INT NOT NULL DEFAULT '0',
    `pos_x` INT NOT NULL DEFAULT '0',
    `pos_y` INT NOT NULL DEFAULT '0',
    `end_dt` DATETIME DEFAULT NULL,
	`opt` JSON NOT NULL,
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    `created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`user_id`, `facility_id`),
	INDEX `idx_facilities_facility_no` (`facility_no`)
);

-- +migrate Down

DROP TABLE IF EXISTS `facilities`;