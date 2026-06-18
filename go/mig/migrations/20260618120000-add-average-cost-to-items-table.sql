
-- +migrate Up

ALTER TABLE `items` ADD COLUMN `average_cost` INT NOT NULL DEFAULT '0' AFTER `lv`;

-- +migrate Down

ALTER TABLE `items` DROP COLUMN `average_cost`;
