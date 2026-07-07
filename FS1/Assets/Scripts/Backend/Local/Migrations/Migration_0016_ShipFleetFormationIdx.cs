#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #16 — ships.fleet_formation_idx (localbackend mirror of the go MySQL
    // `ships.fleet_formation_idx INT NOT NULL DEFAULT 0`). A ship's slot position within its
    // fleet: 0 = dock (not in any fleet — dock ships keep 0); 1..10 = the fleet slot NUMBER,
    // front slot = 1 (NOT 0 — 0 is reserved for the dock). Front slots fill contiguously (only
    // the lowest empty slot is composable). changeFleet stamps the value; the fleet grid renders
    // each ship into the slot == its fleet_formation_idx.
    //
    // Additive ALTER, DEFAULT 0, no backfill (existing ship rows read as position 0 until
    // the next changeFleet stamps them). SQLITE↔MYSQL schema parity.
    public sealed class Migration_0016_ShipFleetFormationIdx : ISaveMigration
    {
        public string Id => "20260707000000-ship_fleet_formation_idx";

        public string Up =>
            @"ALTER TABLE ships ADD COLUMN fleet_formation_idx INTEGER NOT NULL DEFAULT 0;";

        // Dev/test only — never run by the forward-only runtime migrator.
        public string Down =>
            @"ALTER TABLE ships DROP COLUMN fleet_formation_idx;";
    }
}
#endif
