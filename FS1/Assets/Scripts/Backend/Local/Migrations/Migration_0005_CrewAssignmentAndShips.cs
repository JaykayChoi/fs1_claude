#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #5 — the crew-assignment re-homing (localbackend mirror of the server RDB
    // migration 20260607235416-create-ships-table.sql):
    //
    //   - crews.assigned_id: the INSTANCE id of the entity this crew is assigned to —
    //     a facility_id OR a ship_id, discriminated by the CMS crew row's
    //     crew_assign_type. 0 = unassigned. This column (plus ship_cabin_idx) is the
    //     SINGLE persisted source of truth for crew assignment; the entity-side views
    //     (facilities' assigned crew, a ship's roster) are derived in memory from the
    //     crews table and never persisted (LocalAssignmentRebuilder).
    //   - crews.ship_cabin_idx: the 1-BASED cabin slot for ship-assigned crews —
    //     cabin 1 is the CAPTAIN's cabin (fleet/assignCrew maps crew_nos[i] →
    //     ship_cabin_idx i+1). 0 = not on any ship (facility-assigned or unassigned).
    //     Persisting the cabin index is what makes the ship's roster ORDER survive a
    //     save reload (assigned_id alone is an unordered set).
    //   - ships: the per-save ship table (mirror of the server `ships` table —
    //     user_id, ship_id, ship_no, fleet_idx). Seeded from CMS DefaultShip at New
    //     Game (LocalFleetDatabase.SeedDefaultShips, MAX+1 minted ship_id); a ship belongs
    //     to a fleet via fleet_idx. No roster column — the roster derives from crews.
    //
    // Additive only (ALTER ADD COLUMN + CREATE TABLE): existing crews rows take the
    // DEFAULT 0 = unassigned, which is exactly the pre-feature truth (no crew was
    // assignable before this migration), so there is no backfill. The companion
    // DESTRUCTIVE half (dropping facilities.assigned_crew_no) is Migration_0006.
    public sealed class Migration_0005_CrewAssignmentAndShips : ISaveMigration
    {
        public string Id => "20260608120000-crew_assignment_and_ships";

        public string Up =>
            @"ALTER TABLE crews ADD COLUMN assigned_id INTEGER NOT NULL DEFAULT 0;
ALTER TABLE crews ADD COLUMN ship_cabin_idx INTEGER NOT NULL DEFAULT 0;
CREATE TABLE ships (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    ship_id INTEGER NOT NULL,
    ship_no INTEGER NOT NULL,
    fleet_idx INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, ship_id)
);
CREATE INDEX idx_ships_user_id ON ships(user_id);";

        // Dev/test only — never run by the forward-only runtime migrator. This
        // sqlite-net build supports DROP COLUMN (the fleet_cargo migration's Down used it).
        public string Down =>
            @"DROP TABLE ships;
ALTER TABLE crews DROP COLUMN ship_cabin_idx;
ALTER TABLE crews DROP COLUMN assigned_id;";
    }
}
#endif
