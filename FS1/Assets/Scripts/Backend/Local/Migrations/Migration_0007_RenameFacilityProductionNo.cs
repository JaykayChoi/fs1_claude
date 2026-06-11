#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #7 — rename facilities.producing_item_no → production_no, mirroring the
    // server RDB migration (20260610220654-alter-production-no-facilities-table). The
    // SEMANTICS change with the name: the column now stores a CMS production no
    // (cms Production row key) instead of a CMS item no — a facility's running
    // production is identified by the recipe, not by the item it yields (a production
    // can yield multiple item kinds).
    //
    // Native RENAME COLUMN (SQLite >= 3.25) instead of the 12-step rebuild the
    // destructive-change convention defaults to: this build already relies on
    // ALTER TABLE ... DROP COLUMN (>= 3.35, see Migration_0006.Down), so RENAME COLUMN
    // is guaranteed available, and it preserves the table's FK / index / DEFAULT shape
    // automatically — strictly less rewrite surface than a rebuild for a pure rename.
    //
    // No value backfill: no shipped flow ever wrote a non-zero value (production
    // start/collect is unimplemented; the only writer resets it to 0 on Keep), so every
    // existing row carries the DEFAULT 0, which is valid under both semantics
    // (0 = not producing).
    public sealed class Migration_0007_RenameFacilityProductionNo : ISaveMigration
    {
        public string Id => "20260611112500-rename_facility_production_no";

        public string Up =>
            @"ALTER TABLE facilities RENAME COLUMN producing_item_no TO production_no;";

        // Dev/test only — never run by the forward-only runtime migrator.
        public string Down =>
            @"ALTER TABLE facilities RENAME COLUMN production_no TO producing_item_no;";
    }
}
#endif
