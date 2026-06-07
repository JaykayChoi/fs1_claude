
-- +migrate Up

DROP TABLE IF EXISTS `ships`;
CREATE TABLE `ships` (
    `user_id` INT NOT NULL,
    `ship_id` BIGINT NOT NULL,
	`ship_no` INT NOT NULL,
    `assigned_crew_nos` JSON NOT NULL,
    `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`user_id`, `ship_id`)
);

-- +migrate Down

DROP TABLE IF EXISTS `ships`;
