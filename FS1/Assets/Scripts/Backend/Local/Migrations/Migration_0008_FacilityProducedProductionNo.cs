#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #8 — facilities.produced_production_no column, the localbackend mirror of the
    // server's `facilities.produced_production_no` column (MYSQL_SCHEMA.md). It is a
    // production_no value (a CMS Production row key, NOT an item_no) that identifies the
    // recipe the accumulated produced_count output BELONGS to. It is STICKY: unlike
    // production_no (the ACTIVE recipe, cleared to 0 on a material-exhaust stop / Keep),
    // produced_production_no SURVIVES production_no → 0 so getProducedItems can still grant
    // the right products after the active recipe has stopped (the facility stopped producing
    // but still holds collectable output of the recipe that produced it).
    //
    // Additive ALTER (the worked exemplar shape — facilities.direction / fleets.cargo): one
    // statement, no rebuild, no backfill. DEFAULT 0 is a valid game value — every shipped
    // facility row currently has produced_count 0 (production start/collect is the feature
    // this redesign lands), so a produced_production_no of 0 ("no recipe owns the output")
    // is consistent: getProducedItems gates on produced_count > 0 AND produced_production_no
    // != 0, so a 0-count / 0-recipe row grants nothing — exactly the pre-existing state.
    public sealed class Migration_0008_FacilityProducedProductionNo : ISaveMigration
    {
        public string Id => "20260613120000-facility_produced_production_no";

        public string Up =>
            @"ALTER TABLE facilities ADD COLUMN produced_production_no INTEGER NOT NULL DEFAULT 0;";

        // Dev/test only — never run by the forward-only runtime migrator. This sqlite-net
        // build supports DROP COLUMN (the direction migration's Down used it).
        public string Down =>
            @"ALTER TABLE facilities DROP COLUMN produced_production_no;";
    }
}
#endif
