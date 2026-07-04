
-- +migrate Up

DROP TABLE IF EXISTS `shipyards`;
CREATE TABLE `shipyards` (
    `user_id` INT NOT NULL,
    `level` INT NOT NULL DEFAULT 1,
    `exp` INT NOT NULL DEFAULT 0,
    `building_ship_no` INT NOT NULL DEFAULT 0,
    `building_start_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`user_id`)
);

ALTER TABLE `users`
	ADD COLUMN `level` INT NOT NULL DEFAULT '1' AFTER `server_flag`;

-- +migrate Down

DROP TABLE IF EXISTS `shipyards`;

ALTER TABLE `users`
	DROP COLUMN `level`;
