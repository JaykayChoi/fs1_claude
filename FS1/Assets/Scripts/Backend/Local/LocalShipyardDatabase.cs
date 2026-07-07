#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using SQLite;

namespace FS1.Backend.Local
{
    // DB-query + DB-write layer for the localbackend `shipyards` table (the "DB queries" half of
    // the domain's two-class split; LocalShipyardBackend is the API/business half). The ONLY
    // place that knows the shipyards SQL + row shape (ShipyardRow).
    //
    // The interface lets the domain's business logic be tested against a fake database (no SQLite),
    // sidestepping the shared static async-pool crash hazard in tests (LOCALBACKEND.md Testing).
    // The concrete impl is SQLite over the shared LocalBackend connection.
    public interface ILocalShipyardDatabase
    {
        // The active save's shipyard row(s) (no wrapper conversion) — one row per user under the
        // PK, so this is a 0-or-1 element list. Empty when the user has no shipyards row yet
        // (LocalShipyardModel then stamps the {1,0,0,0} default). Load entry point for
        // LocalShipyardModel.LoadFrom.
        UniTask<List<ShipyardRow>> GetActiveSaveShipyardRowsAsync();

        // buildShip persist (the go wdb.SaveBuildShip mirror): deduct each distinct material once at
        // its folded total via itemDb.DeductStack on THIS conn (the DB→DB edge), THEN write the
        // shipyards row (building slot + start), THEN (when cargoChanged) write the FirstFleet's new
        // 선창 cargo column, all in ONE atomic tx. Lock order items(8) → shipyards(13) → fleets(15) —
        // ascending, so a docked-선창 build that draws its material shortfall from cargo commits the
        // gold/material deduct AND the cargo decrement atomically (the SaveFacilityBuy cross-domain
        // pattern, NOT a separate LocalFleetDatabase call). `level`/`exp` are unchanged by a build
        // (passed through so the whole-row INSERT-OR-REPLACE keeps them). buildingStartSec is unix
        // SECONDS (never *1e6). cargoChanged == false ⇒ no fleets write (byte-identical to the
        // itemstore-only build). A DB error throws and the backend's catch leaves its models untouched
        // (mutate-after-commit).
        UniTask SaveBuildShipAsync(
            long userId, int level, int exp, int buildingShipNo, long buildingStartSec,
            IReadOnlyDictionary<int, long> spends,
            int fleetIdx, string newCargoJson, bool cargoChanged);

        // getShip persist (the go wdb.SaveGetShip mirror): clear the build slot + advance the
        // exp/level curve on the shipyards row, THEN INSERT the freshly-built ships row (fleet_idx =
        // fleetIdx), all in ONE atomic tx. Lock order shipyards(13) → ships(14). Returns the minted
        // ship_id (MAX(ship_id)+1 per save — the localbackend minter convention). building_ship_no is
        // set to 0 and building_start_unix_sec to 0 (idle; the wire value gates on
        // building_ship_no == 0 anyway, F4). A DB error throws and the backend's catch leaves its
        // models untouched.
        UniTask<long> SaveGetShipAsync(
            long userId, int newLevel, int newExp, int newShipNo, int fleetIdx);
    }

    public sealed class LocalShipyardDatabase : ILocalShipyardDatabase
    {
        private readonly LocalBackend backend;

        // The items DB, injected so SaveBuildShipAsync can deduct build materials inside the
        // shipyards tx (the DB→DB edge; DeductStack is the shared conn-taking spend primitive the
        // facility/buy tx also uses, so the items UPDATE commits atomically with the shipyards
        // write). Only DeductStack is called here, only from inside SaveBuildShipAsync's tx.
        private readonly ILocalItemDatabase itemDb;

        // The fleets DB, injected so SaveBuildShipAsync can write the FirstFleet's new 선창 cargo
        // column inside the SAME shipyards tx when a docked build drew its material shortfall from
        // cargo (the SaveFacilityBuy cross-domain pattern — UpdateCargo runs on THIS conn, the DB→DB
        // edge, AFTER the shipyards write to keep lock order items → shipyards → fleets). Only
        // UpdateCargo is called, only from inside SaveBuildShipAsync's tx when cargoChanged.
        private readonly ILocalFleetDatabase fleetDb;

        public LocalShipyardDatabase(
            LocalBackend backend, ILocalItemDatabase itemDb, ILocalFleetDatabase fleetDb)
        {
            this.backend = backend;
            this.itemDb = itemDb;
            this.fleetDb = fleetDb;
        }

        public async UniTask<List<ShipyardRow>> GetActiveSaveShipyardRowsAsync()
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return new List<ShipyardRow>();
            }

            return await backend.Db.QueryAsync<ShipyardRow>(
                "SELECT user_id, level, exp, building_ship_no, building_start_unix_sec " +
                "FROM shipyards WHERE user_id = ?",
                backend.ActiveSaveId.Value.Value);
        }

        public async UniTask SaveBuildShipAsync(
            long userId, int level, int exp, int buildingShipNo, long buildingStartSec,
            IReadOnlyDictionary<int, long> spends,
            int fleetIdx, string newCargoJson, bool cargoChanged)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                // Lock order items(8) → shipyards(13) → fleets(15): deduct each distinct material
                // (itemstore part) once at its folded total FIRST (the DB→DB edge — the UPDATE runs on
                // THIS conn, inside this tx), then materialize the shipyards row, then (when a docked
                // build drew from cargo) write the FirstFleet's new cargo column.
                if (spends != null)
                {
                    foreach (KeyValuePair<int, long> kv in spends)
                    {
                        itemDb.DeductStack(conn, userId, kv.Key, kv.Value);
                    }
                }

                // INSERT-OR-REPLACE the whole row (materializes a rowless user's shipyard on first
                // build, and overwrites the existing row otherwise — the localbackend analog of the go
                // ON DUPLICATE KEY UPDATE). level/exp are carried through unchanged; only the build
                // slot + start change on a build.
                conn.Execute(
                    "INSERT OR REPLACE INTO shipyards " +
                    "(user_id, level, exp, building_ship_no, building_start_unix_sec) " +
                    "VALUES (?, ?, ?, ?, ?)",
                    userId, level, exp, buildingShipNo, buildingStartSec);

                // 선창 (cargo) fallback — write the FirstFleet's new cargo column AFTER the
                // items+shipyards writes (lock order items → shipyards → fleets) when the docked cargo
                // covered part of the material shortfall. The DB→DB edge keeps the fleets SQL in the
                // fleets DB. cargoChanged == false ⇒ byte-identical to the itemstore-only build.
                if (cargoChanged)
                {
                    fleetDb.UpdateCargo(conn, userId, fleetIdx, newCargoJson);
                }
            });
        }

        public async UniTask<long> SaveGetShipAsync(
            long userId, int newLevel, int newExp, int newShipNo, int fleetIdx)
        {
            long mintedShipId = 0;
            await backend.Db.RunInTransactionAsync(conn =>
            {
                // Lock order shipyards(13) → ships(14): write the cleared+advanced shipyard row FIRST,
                // then insert the built ship. building slot cleared to 0; start reset to 0 (idle —
                // the wire value gates on building_ship_no == 0, F4).
                conn.Execute(
                    "INSERT OR REPLACE INTO shipyards " +
                    "(user_id, level, exp, building_ship_no, building_start_unix_sec) " +
                    "VALUES (?, ?, ?, 0, 0)",
                    userId, newLevel, newExp);

                // Mint + insert the ships row through the shared static (ships ride the fleet
                // domain; the ship SQL lives in LocalFleetDatabase, mirroring how a facility grant
                // routes through LocalFacilityDatabase.InsertFacilityForGrant).
                mintedShipId = LocalFleetDatabase.InsertShipForBuild(conn, userId, newShipNo, fleetIdx);
            });
            return mintedShipId;
        }
    }

    // sqlite-net maps query results onto a plain class with a parameterless ctor and settable
    // properties. The co.Shipyard DTO uses wrapper structs (ShipNo/I64Id) that sqlite-net cannot
    // map directly, so this POCO uses primitive columns only and LocalShipyardModel converts to
    // the wrappers. Same approach as FleetRow / ItemRow / ShipRow. Public because it crosses the
    // ILocalShipyardDatabase boundary (returned from GetActiveSaveShipyardRowsAsync).
    public sealed class ShipyardRow
    {
        [Column("user_id")]
        public long UserId { get; set; }

        [Column("level")]
        public int Level { get; set; }

        [Column("exp")]
        public int Exp { get; set; }

        [Column("building_ship_no")]
        public int BuildingShipNo { get; set; }

        // Unix SECONDS the current build started (0 while idle). NOT NULL INTEGER DEFAULT 0, so it
        // always round-trips a real long. The wire value gates on building_ship_no == 0, so a stale
        // start on an idle row is never observable (F4).
        [Column("building_start_unix_sec")]
        public long BuildingStartUnixSec { get; set; }
    }
}
#endif
