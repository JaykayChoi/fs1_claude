#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #9 — items.average_cost column, the localbackend mirror of the server's
    // `items.average_cost` column (MYSQL_SCHEMA.md § items). It is the weighted-average
    // ACQUISITION cost of a stack (the smallest currency unit), the value the cargo
    // load/unload blend reads and writes. It is an ABSOLUTE per-item value (NOT a delta):
    // the unload grant writes the freshly-blended cost back over the row's prior cost, and
    // the cargo slot's AverageCost is blended from the source stack's average_cost on load.
    //
    // Additive ALTER (the worked exemplar shape — facilities.direction / fleets.cargo /
    // facilities.produced_production_no): one statement, no rebuild, no backfill. DEFAULT 0
    // is a valid game value — every shipped items row currently has average_cost 0 (cargo
    // load/unload is the feature this column lands), and 0 is the natural "no recorded
    // acquisition cost" baseline the blend's cost-0 short-circuit already handles (a grant
    // onto a cost-0 stack with a cost-0 incoming stays 0). The New-Game item seed writes
    // rows WITHOUT this column, so they take the DEFAULT 0 (the seed never records a cost).
    public sealed class Migration_0009_ItemAverageCost : ISaveMigration
    {
        public string Id => "20260618120000-item_average_cost";

        public string Up =>
            @"ALTER TABLE items ADD COLUMN average_cost INTEGER NOT NULL DEFAULT 0;";

        // Dev/test only — never run by the forward-only runtime migrator. This sqlite-net
        // build supports DROP COLUMN (the direction migration's Down used it).
        public string Down =>
            @"ALTER TABLE items DROP COLUMN average_cost;";
    }
}
#endif
