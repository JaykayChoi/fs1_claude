
-- +migrate Up

ALTER TABLE `facilities`
	CHANGE COLUMN `producing_Item_no` `production_no` INT NOT NULL DEFAULT '0' AFTER `state`;

-- +migrate Down

ALTER TABLE `facilities`
	CHANGE COLUMN `production_no` `producing_Item_no` INT NOT NULL DEFAULT '0' AFTER `state`;