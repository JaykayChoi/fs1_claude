
-- +migrate Up

DROP TABLE IF EXISTS `vaults`;
CREATE TABLE `vaults` (
	`user_id` INT NOT NULL,
	`item_id` BIGINT NOT NULL DEFAULT '0',
	`item_no` INT NOT NULL,
	`amount` BIGINT NOT NULL DEFAULT '0',
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`user_id`, `item_id`),
	INDEX `idx_vaults_item_no` (`item_no`)
);

DROP TABLE IF EXISTS `items`;
CREATE TABLE `items` (
	`user_id` INT NOT NULL,
	`item_id` BIGINT NOT NULL DEFAULT '0',
	`item_no` INT NOT NULL,
	`amount` BIGINT NOT NULL DEFAULT '0',
	`lv` INT NOT NULL DEFAULT '0',
	`opt` JSON NOT NULL,
	`updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
	PRIMARY KEY (`user_id`, `item_id`),
	INDEX `idx_items_item_no` (`item_no`)
);


-- +migrate Down
    
DROP TABLE IF EXISTS `vaults`;
DROP TABLE IF EXISTS `items`;

