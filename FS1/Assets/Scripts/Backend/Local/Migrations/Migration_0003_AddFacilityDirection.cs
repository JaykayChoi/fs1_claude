#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #3 — add the `direction` column to the facilities table.
    //
    // `direction` is a 0/1 cosmetic orientation flag (the client renders it as sprite
    // flipX). The online go server added the same column in its own migration
    // (`20260603182932-add-direction-column-to-facilities-table` — `ADD COLUMN direction
    // TINYINT NOT NULL DEFAULT (0) AFTER pos_y`); this is the offline mirror. The id reuses
    // the go migration's timestamp prefix for traceability — the two registries are
    // independent, and `20260603182932-...` sorts strictly after Migration #2's
    // `20260531120100-...` under SaveMigrations.Validate's ordinal compare (they diverge at
    // the month digit: `06` > `05`).
    //
    // This is ADDITIVE — a single `ALTER TABLE … ADD COLUMN … NOT NULL DEFAULT 0` — so it
    // needs neither the 12-step table rebuild Migration #2 used (that was a destructive
    // column DROP) nor a backfill: existing rows take the DEFAULT 0 (a valid game value —
    // the un-flipped orientation), which is exactly the orientation a facility had before
    // direction existed.
    //
    // The single `;`-terminated statement is safe for the runner's naive `;` splitter (no
    // `;` inside any string literal here).
    public sealed class Migration_0003_AddFacilityDirection : ISaveMigration
    {
        public string Id => "20260603182932-add_facility_direction";

        public string Up =>
            @"ALTER TABLE facilities ADD COLUMN direction INTEGER NOT NULL DEFAULT 0;";

        // Dev/test only — never run by the forward-only runtime migrator. A plain ADD COLUMN
        // reverses with a single DROP COLUMN (this sqlite-net build supports it; no 12-step
        // rebuild needed for the reverse of an additive change).
        public string Down =>
            @"ALTER TABLE facilities DROP COLUMN direction;";
    }
}
#endif
