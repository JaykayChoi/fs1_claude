
-- +migrate Up

DROP TABLE IF EXISTS `accounts`;
CREATE TABLE `accounts` (
	`account_id` INT NOT NULL,
	`account_type` INT NOT NULL DEFAULT '0',
	`ban_status` INT NOT NULL DEFAULT '0',
	`ban_reason` VARCHAR(80) NULL DEFAULT NULL COLLATE 'utf8mb4_unicode_ci',
	`ban_start_dt` DATETIME NULL DEFAULT NULL,
	`ban_end_dt` DATETIME NULL DEFAULT NULL,
	`dev_account` VARCHAR(48) NULL DEFAULT NULL COLLATE 'utf8mb4_unicode_ci',
	`dev_password` VARCHAR(60) NULL DEFAULT NULL COLLATE 'utf8mb4_unicode_ci',
	`apple_id` VARCHAR(80) NULL DEFAULT NULL COLLATE 'utf8mb4_unicode_ci',
	`google_id` VARCHAR(80) NULL DEFAULT NULL COLLATE 'utf8mb4_unicode_ci',
	`email` VARCHAR(80) NULL DEFAULT NULL COLLATE 'utf8mb4_unicode_ci',
	`created_device_id` BINARY(16) NOT NULL,
	`last_login_server_id` INT NOT NULL DEFAULT '0',
	`created_dt` DATETIME(3) NOT NULL DEFAULT (CURRENT_TIMESTAMP(3)),
	`created_platform` VARCHAR(16) NOT NULL DEFAULT 'NA' COLLATE 'utf8mb4_unicode_ci',
	`last_login_dt` DATETIME NULL DEFAULT NULL,
	`last_login_device_id` BINARY(16) NULL DEFAULT NULL,
	`last_login_platform` VARCHAR(16) NOT NULL DEFAULT 'NA' COLLATE 'utf8mb4_unicode_ci',
	`last_logout_dt` DATETIME NULL DEFAULT NULL,
	`acc_play_time_sec` INT NOT NULL DEFAULT '0',
	`deleted_dt` DATETIME NULL DEFAULT NULL,
  PRIMARY KEY (`account_id`),
  UNIQUE KEY `dev_account` (`dev_account`)
);

DROP TABLE IF EXISTS `users`;
CREATE TABLE `users` (
	`user_id` INT NOT NULL AUTO_INCREMENT,
	`account_id` INT NOT NULL,
	`server_id` INT NOT NULL,
	`server_flag` TINYINT NOT NULL DEFAULT '0',
	`ban_status` INT NOT NULL DEFAULT '0',
	`last_login_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	`last_logout_dt` DATETIME NULL DEFAULT NULL,
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`user_id`) USING BTREE,
	UNIQUE INDEX `idx_users_account_id_server_id` (`account_id`, `server_id`) USING BTREE
);

DROP TABLE IF EXISTS `servers`;
CREATE TABLE `servers` (
  `server_id` INT NOT NULL,
  `cluster_id` INT NOT NULL,
  `population` INT NOT NULL DEFAULT '0',
  `created_dt` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP(),
  `updated_dt` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP(),
  PRIMARY KEY (`server_id`)
);

-- +migrate Down
    
DROP TABLE IF EXISTS `accounts`;
DROP TABLE IF EXISTS `users`;
DROP TABLE IF EXISTS `servers`;