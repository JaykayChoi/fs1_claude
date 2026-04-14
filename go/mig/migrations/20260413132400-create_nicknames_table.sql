-- +migrate Up

CREATE TABLE `nicknames` (
	`user_id` INT UNSIGNED NOT NULL,
	`nickname` VARCHAR(24) NOT NULL COLLATE 'utf8mb4_unicode_ci',
	`nickname_change_count` INT NOT NULL DEFAULT '0',
	`chat_profile_image_no` INT NOT NULL DEFAULT '0',
	`created_dt` DATETIME(3) NOT NULL DEFAULT (CURRENT_TIMESTAMP(3)),
	`updated_dt` DATETIME NULL DEFAULT NULL,
	PRIMARY KEY (`user_id`),
	UNIQUE KEY `nickname` (`nickname`)
);

-- +migrate Down

DROP TABLE IF EXISTS `nicknames`;