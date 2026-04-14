
-- +migrate Up

CREATE TABLE `apple_accounts` (
	`apple_id` VARCHAR(255) NOT NULL COLLATE 'utf8mb4_unicode_ci',
	`account_id` INT NOT NULL,
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`apple_id`)
);

CREATE TABLE `guests` (
	`device_id` BINARY(16) NOT NULL,
	`account_id` INT NOT NULL,
	PRIMARY KEY (`device_id`)
);

CREATE TABLE `google_accounts` (
	`google_id` VARCHAR(255) NOT NULL COLLATE 'utf8mb4_unicode_ci',
	`account_id` INT NOT NULL,
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`google_id`)
);


-- +migrate Down

DROP TABLE `apple_accounts`;
DROP TABLE `guests`;
DROP TABLE `google_accounts`;
