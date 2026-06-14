
-- +migrate Up

ALTER TABLE `facilities`
	ADD COLUMN `produced_production_no` INT NOT NULL DEFAULT '0' AFTER `production_no`;

-- +migrate Down

ALTER TABLE `facilities`
	DROP COLUMN `produced_production_no`;
