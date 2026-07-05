#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #14 — the per-user `shipyards` table (localbackend mirror of the go server's
    // rdb `shipyards` table). One row per user holding the shipyard's level/exp curve state
    // plus the single in-progress build slot:
    //   - level: the shipyard level (CmsEx.ShipyardLevelFromExp(exp)); DEFAULT 1 = a fresh
    //     shipyard, matching the go MySQL `shipyards.level INT NOT NULL DEFAULT 1`.
    //   - exp: cumulative shipyard exp; each getShip adds the built ship's ShipyardExp.
    //   - building_ship_no: the ship_no currently being built, 0 = idle (no build). This is the
    //     SINGLE idle truth on BOTH runtimes (the go ToProtoShipyard + localbackend ToWireDto both
    //     gate the wire building_start on building_ship_no == 0, never on a timestamp).
    //   - building_start_unix_sec: unix SECONDS the current build started (0 while idle). Verbatim
    //     seconds — never *1e6 (the _unix_sec = unix-seconds convention, SQLITE_SCHEMA.md).
    //
    // A user with NO shipyards row is treated as the default `{level 1, exp 0, building 0, start 0}`
    // (LocalShipyardModel stamps that on an empty load; the go LoadShipyard returns NewShipyard()
    // on sql.ErrNoRows), so new saves need no seed — the buildShip/getShip persist uses
    // INSERT-OR-REPLACE to materialize the row on first mutation. Additive (CREATE TABLE); existing
    // saves gain an empty table and default to `{1,0,0,0}` until their first build.
    public sealed class Migration_0014_Shipyards : ISaveMigration
    {
        public string Id => "20260705120000-shipyards";

        public string Up =>
            @"CREATE TABLE shipyards (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    level INTEGER NOT NULL DEFAULT 1,
    exp INTEGER NOT NULL DEFAULT 0,
    building_ship_no INTEGER NOT NULL DEFAULT 0,
    building_start_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id)
);
CREATE INDEX idx_shipyards_user_id ON shipyards(user_id);";

        // Dev/test only — never run by the forward-only runtime migrator.
        public string Down =>
            @"DROP TABLE shipyards;";
    }
}
#endif
