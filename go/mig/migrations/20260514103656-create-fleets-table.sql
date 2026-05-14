
-- +migrate Up

DROP TABLE IF EXISTS `fleets`;
CREATE TABLE `fleets` (
	`user_id` INT NOT NULL,
    `fleet_idx` INT NOT NULL,
	`pos_x` INT NOT NULL DEFAULT 0,
    `pos_y` INT NOT NULL DEFAULT 0,
	`target_pos_x` INT NOT NULL DEFAULT 0,
    `target_pos_y` INT NOT NULL DEFAULT 0,
	`move_start_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    `created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`user_id`, `fleet_idx`)
);

-- +migrate Down

DROP TABLE IF EXISTS `fleets`;