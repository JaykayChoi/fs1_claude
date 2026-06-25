#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #4 — fleets.cargo column, the localbackend mirror of the server's
    // `fleets.cargo` JSON column (MYSQL_SCHEMA.md). The column carries one fleet's
    // cargo manifest as a JSON array ([{"item_no":"123","amount":5,"average_cost":10}, ...]);
    // the localbackend Fleet load parses it (tolerant of the go server's quoted-decimal
    // item_no) into the Fleet DTO Cargos for wire parity. There are NO localbackend cargo
    // mutations or consumers yet — this is a load/persist passthrough only, so the
    // load round-trips it and a New-Game seed leaves it NULL.
    //
    // Additive ALTER (the worked exemplar shape — facilities.direction): one statement,
    // no rebuild, no backfill. The DEFAULT is omitted (NULL) because a fleet with no
    // cargo manifest is exactly SQL NULL → an empty cargo list (the load treats
    // NULL/empty as "no cargo"), so every pre-existing fleet row takes NULL and reads
    // as the empty list with no game-value gap.
    public sealed class Migration_0004_FleetCargo : ISaveMigration
    {
        public string Id => "20260607140000-fleet_cargo";

        public string Up =>
            @"ALTER TABLE fleets ADD COLUMN cargo TEXT NULL;";

        // Dev/test only — never run by the forward-only runtime migrator. This
        // sqlite-net build supports DROP COLUMN (the direction migration's Down used it).
        public string Down =>
            @"ALTER TABLE fleets DROP COLUMN cargo;";
    }
}
#endif
