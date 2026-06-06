
-- +migrate Up

DROP TABLE IF EXISTS `main_quests`;
CREATE TABLE `main_quests` (
    `user_id` INT NOT NULL,
    `main_quest_no` INT NOT NULL,
    `count` INT NOT NULL DEFAULT 0,
    `rewarded` TINYINT NOT NULL DEFAULT '0',
    `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`user_id`)
);

DROP TABLE IF EXISTS `play_tracks`;
CREATE TABLE `play_tracks` (
	`user_id` INT NOT NULL,
	`data` JSON NOT NULL,
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`user_id`)
);


-- +migrate Down
