
-- +migrate Up

DROP TABLE IF EXISTS `mails`;
CREATE TABLE `mails` (
  `user_id` INT NOT NULL,
  `id` INT NOT NULL,
  `cms_id` INT NOT NULL,
  `state` TINYINT NOT NULL DEFAULT 0,
  `created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
  `read_dt` DATETIME NULL DEFAULT NULL,
  `delated_dt` DATETIME NULL DEFAULT NULL,
  `expire_dt` DATETIME NULL DEFAULT NULL,
  `set_expiry_on_attachment` TINYINT NOT NULL DEFAULT 0,
  `title` VARCHAR(64) NULL DEFAULT NULL COLLATE 'utf8mb4_unicode_ci',
  `title_format_value` INT NULL DEFAULT NULL,
  `body` VARCHAR(200) NULL DEFAULT NULL COLLATE 'utf8mb4_unicode_ci',
  `body_format_value` INT NULL DEFAULT NULL,
  `attachment` JSON NULL DEFAULT NULL,
  `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
  PRIMARY KEY (`user_id`, `id`),
  INDEX `idx_mails_user_id_state_expireTimeUtc` (`user_id`, `state`, `expire_dt`)
);

DROP TABLE IF EXISTS `mail_last_ids`;
CREATE TABLE `mail_last_ids` (
  `user_id` INT NOT NULL,
  `mail_id` INT NOT NULL DEFAULT 1,
  PRIMARY KEY (`user_id`)
);

DROP TABLE IF EXISTS `mail_pendings`;
CREATE TABLE `mail_pendings` (
  `id` BIGINT NOT NULL AUTO_INCREMENT,
  `user_id` INT NOT NULL,
  `cms_id` INT NOT NULL,
  `created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
  `expire_dt` DATETIME NULL DEFAULT NULL,
  `set_expiry_on_attachment` TINYINT NOT NULL DEFAULT 0,
  `title` VARCHAR(64) NULL DEFAULT NULL COLLATE 'utf8mb4_unicode_ci',
  `title_format_value` INT NULL DEFAULT NULL,
  `body` VARCHAR(200) NULL DEFAULT NULL COLLATE 'utf8mb4_unicode_ci',
  `body_format_value` INT NULL DEFAULT NULL,
  `attachment` JSON NULL DEFAULT NULL,
  `is_valid` TINYINT NOT NULL DEFAULT 1,
  PRIMARY KEY (`id`),
  INDEX `idx_mail_pendings_user_id` (`user_id`),
  INDEX `idx_mail_pendings_user_id_isValid` (`user_id`, `is_valid`)
);

-- +migrate Down

DROP TABLE IF EXISTS `mail_pendings`;
DROP TABLE IF EXISTS `mail_last_ids`;
DROP TABLE IF EXISTS `mails`;