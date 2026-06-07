
-- +migrate Up

ALTER TABLE `fleets` ADD COLUMN `cargo` JSON NULL DEFAULT NULL AFTER `move_start_dt`;

-- +migrate Down

ALTER TABLE `fleets` DROP COLUMN `cargo`;