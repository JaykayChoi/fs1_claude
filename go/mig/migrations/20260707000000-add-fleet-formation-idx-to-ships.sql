
-- +migrate Up

-- fleet_formation_idx = a ship's slot position within its fleet. 0 = dock (not in any fleet);
-- 1..10 = the fleet slot number, front slot = 1 (NOT 0 — 0 is reserved for the dock). Front slots
-- fill contiguously.
-- dock ships (fleet_idx = 0) keep 0. Additive column, DEFAULT 0, no backfill needed
-- (existing rows read as position 0 until the next changeFleet stamps them).
ALTER TABLE `ships`
	ADD COLUMN `fleet_formation_idx` INT NOT NULL DEFAULT 0 AFTER `fleet_idx`;

-- +migrate Down

ALTER TABLE `ships`
	DROP COLUMN `fleet_formation_idx`;
