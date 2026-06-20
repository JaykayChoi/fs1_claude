
-- +migrate Up

-- inn_hired_flags: a bitmask over the 3 inn slots (bit 0 = inn_crew_no_1, bit 1 =
-- inn_crew_no_2, bit 2 = inn_crew_no_3). A set bit means that slot's crew was
-- hire-ATTEMPTED-and-FAILED at this port — it "left" the inn (hidden from the client)
-- but still occupies this port for cross-port dedup until the inn resets. A SUCCESSFUL
-- hire does NOT set a bit (the crew becomes owned and is filtered by ownership instead).
-- Cleared (0) whenever the inn is (re)generated. Additive, DEFAULT 0 (no backfill).
ALTER TABLE `ports` ADD COLUMN `inn_hired_flags` TINYINT NOT NULL DEFAULT 0;


-- +migrate Down

ALTER TABLE `ports` DROP COLUMN `inn_hired_flags`;
