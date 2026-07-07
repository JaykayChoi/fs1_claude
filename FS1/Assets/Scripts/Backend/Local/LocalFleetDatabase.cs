#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using SQLite;

namespace FS1.Backend.Local
{
    // DB-query layer for the localbackend `fleets` table (the "DB queries" half of the
    // domain's two-class split; LocalFleetBackend is the API/business half). The ONLY
    // place that knows the fleets SQL + row shape (FleetRow / FleetRowMapper).
    //
    // The interface lets the domain's business logic be tested against a fake database
    // (no SQLite) — sidestepping the shared static async-pool crash hazard in tests
    // (LOCALBACKEND.md Testing). The concrete impl is SQLite over the shared
    // LocalBackend connection; storage is always SQLite in localbackend, so the interface is
    // for test-mockability, not runtime swapping. Mirrors ILocalCrewDatabase, with ONLY
    // the raw-row query — LocalFleetModel owns the DTO assembly (Fleet never needs a
    // direct DTO query the way Item does).
    public interface ILocalFleetDatabase
    {
        // The active save's raw fleet rows (no wrapper conversion). Empty list when no
        // active save. This is the load entry point for the in-memory authoritative
        // model (LocalFleetModel.LoadFrom): the model needs the plain row values to build
        // the L2C Fleet DTOs itself.
        UniTask<List<FleetRow>> GetActiveSaveFleetRowsAsync();

        // The active save's raw ship rows (no wrapper conversion). Empty list when no active
        // save. Load entry point for LocalFleetModel.LoadShipsFrom; the derived rosters come
        // from the crews table via LocalAssignmentRebuilder, not from here. Ships ride the
        // fleet domain (no standalone ship DB), so this query lives here.
        UniTask<List<ShipRow>> GetActiveSaveShipRowsAsync();

        // The New-Game starter-ship seed primitive, mirroring lobbyd giveDefaultShips
        // (auth/defaults.go). Conn-TAKING: it participates in the CALLER-owned New-Game
        // transaction (LocalSaveDatabase's composite) and NEVER opens its own tx. Synchronous
        // conn.* only. ship_id is minted MAX+1 per save (the localbackend minter convention — no
        // server snowflake); ship_no/fleet_idx come from the CMS row. Deliberately NO crew
        // assignment at seed time (the user removed default_ship.assigned_crew_nos from the CMS
        // schema — new saves start with zero assigned crews, matching the server). Named
        // SeedDefaultShips (not SeedDefaults) so it does not clash with the fleet seed.
        void SeedDefaultShips(SQLiteConnection conn, long userId, List<CmsDefaultShipRow> rows);

        // Places each DefaultShip's assigned_crew_no on its seeded ship (cabin 1) — call AFTER
        // both SeedDefaultShips and the crew-type default-item grants (crews rows must exist).
        void AssignDefaultShipCrews(SQLiteConnection conn, long userId, List<CmsDefaultShipRow> rows);

        // The New-Game starter-fleet seed primitive, mirroring the OUTCOME of lobbyd
        // giveDefaultFleets (auth/defaults.go). Conn-TAKING: it participates in the
        // CALLER-owned New-Game transaction (LocalSaveDatabase's composite) and NEVER opens
        // its own tx, so the fleets INSERTs commit atomically with the save row and every
        // other domain's seed. Synchronous conn.* only. fleet_idx is a natural key (row.No),
        // so there is no minted-id SQL here.
        void SeedDefaults(SQLiteConnection conn, long userId, List<CmsDefaultFleetRow> rows);

        // Persists a fleet retarget (the localbackend mirror of go wdb.SetFleetTarget): UPDATE
        // pos = the new leg's server-derived start, target = the clicked goal, and
        // move_start = now. tx-owning (mirrors MoveFacilityAsync).
        UniTask SetFleetTargetAsync(
            long userId, int fleetIdx,
            int posX, int posY, int targetX, int targetY, long moveStartSec);

        // Persists a fleet arrival (the localbackend mirror of go wdb.SetFleetArrive): UPDATE
        // pos = target (the arrival tile, or self-repair snap), and move_start = now.
        // tx-owning.
        UniTask SetFleetArriveAsync(
            long userId, int fleetIdx, int posX, int posY, long moveStartSec);

        // Persists a fleet-move (fleet/changeFleet) — the ship's fleet_idx + fleet_formation_idx
        // change AND the crew-roster change-set commit in ONE transaction, so the
        // "fleet_idx>=1 ⇒ >=1 crew" invariant is never half-applied (the localbackend mirror of go
        // wdb.SaveChangeFleet). Writes the crews rows first, then the ships UPDATE (lock order
        // crews before ships — GO_RULE.md). tx-owning. The ships UPDATE uses a plain Execute that
        // tolerates 0 rows: a no-op move (same fleet_idx + formation) matches nothing under SQLite
        // changes(), and that is a legal success, not an error — so this must NOT use a strict
        // single-row assert.
        UniTask SaveChangeFleetAsync(
            long userId, long shipId, int fleetIdx, int formationIdx, List<CrewAssignChange> changes);

        // Conn-TAKING, SYNCHRONOUS cargo-column UPDATE — the DB→DB edge the facility 선창
        // (cargo) fallback uses INSIDE a facility-consume tx (mirroring ILocalItemDatabase.DeductStack
        // / ILocalCrewDatabase.UpdateAssignments). When a docked facility consume draws its material
        // shortfall from the FirstFleet's cargo, LocalFacilityDatabase's consume primitive (SaveBuy /
        // SaveStorageLevelUp / SaveAddProducedCount / SaveStatusBatchSettlement) calls this AFTER its
        // facilities write (canonical lock order items → facilities → fleets; GO_RULE.md), so the
        // items deduction, the facilities UPDATE, and the fleets.cargo UPDATE all commit in ONE tx.
        // `newCargoJson` is the already-marshaled manifest (NULL when the cargo emptied —
        // MarshalCargoSlots returns null for an empty list, matching the column's NULL-means-empty
        // convention). It does NOT open its own tx — it runs on the caller's conn; a load/unload-style
        // standalone cargo write keeps owning its own composite tx (LocalCargoDatabase). This is the
        // fleets-table mirror of the items/crews DB→DB edges already used by SaveBuyAsync.
        void UpdateCargo(SQLiteConnection conn, long userId, int fleetIdx, string newCargoJson);
    }

    public sealed class LocalFleetDatabase : ILocalFleetDatabase
    {
        private readonly LocalBackend backend;

        public LocalFleetDatabase(LocalBackend backend)
        {
            this.backend = backend;
        }

        public async UniTask<List<FleetRow>> GetActiveSaveFleetRowsAsync()
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return new List<FleetRow>();
            }

            // No state filter (a localbackend fleet is a stationary snapshot with no state
            // column) — load every fleet row for the active save, exactly the rows the
            // model needs to publish FleetStatus.
            return await backend.Db.QueryAsync<FleetRow>(
                "SELECT user_id, fleet_idx, pos_x, pos_y, target_pos_x, target_pos_y, " +
                "move_start_unix_sec, cargo FROM fleets WHERE user_id = ?",
                backend.ActiveSaveId.Value.Value);
        }

        public async UniTask<List<ShipRow>> GetActiveSaveShipRowsAsync()
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return new List<ShipRow>();
            }

            // No state filter (a ship row is pure identity + fleet slot) — load every ship
            // row for the active save.
            return await backend.Db.QueryAsync<ShipRow>(
                "SELECT user_id, ship_id, ship_no, fleet_idx, fleet_formation_idx " +
                "FROM ships WHERE user_id = ?",
                backend.ActiveSaveId.Value.Value);
        }

        // Seeds the New-Game starter ships inside the CALLER's RunInTransactionAsync lambda
        // (LocalSaveDatabase's New-Game composite) — synchronous conn.* only.
        //
        // Column mapping (mirrors genv.FShipItem in giveDefaultShips):
        //   - ship_id: minted sequential instance id (MAX+1 per save, the localbackend facility/item minter
        //     convention; the server mints via wship.GenId() sqflake).
        //   - ship_no: row.ShipNo — the CMS ship TYPE (NOT row.No, the default-row identity).
        //     Matches the server's `No: ds.ShipNo`.
        //   - fleet_idx: row.FleetIdx — which fleet this ship belongs to.
        //   - fleet_formation_idx: row.FleetFormationIdx — its 1-based slot within that fleet
        //     (slot 1 = formation 1), mirroring go giveDefaultShips' `FleetFormationIdx: ds.FleetFormationIdx`.
        //
        // The DefaultShip crew placement (assigned_crew_no) is applied SEPARATELY by
        // AssignDefaultShipCrews AFTER the crew-type default items are seeded — in the localbackend
        // composite tx the crew grants run AFTER this ship seed, so the crews rows do not exist yet
        // here (unlike go, where giveDefaultItems seeds crews BEFORE giveDefaultShips).
        public void SeedDefaultShips(SQLiteConnection conn, long userId, List<CmsDefaultShipRow> rows)
        {
            // Idempotency guard — mirror go giveDefaultShips' `CountShips > 0` early-return
            // (defaults.go:189-195). Structurally unreachable here (fresh user_id) but mirrored for go parity.
            if (conn.ExecuteScalar<int>("SELECT COUNT(*) FROM ships WHERE user_id = ?", userId) > 0)
            {
                return;
            }

            long nextShipId = conn.ExecuteScalar<long>(
                "SELECT IFNULL(MAX(ship_id), 0) + 1 FROM ships WHERE user_id = ?",
                userId);

            foreach (CmsDefaultShipRow d in rows)
            {
                conn.Execute(
                    "INSERT INTO ships (user_id, ship_id, ship_no, fleet_idx, fleet_formation_idx) " +
                    "VALUES (?, ?, ?, ?, ?)",
                    userId,
                    nextShipId++,
                    d.ShipNo,
                    d.FleetIdx,
                    d.FleetFormationIdx);
            }
        }

        // Places each DefaultShip's assigned_crew_no on its seeded ship at cabin 1 (captain) —
        // the localbackend mirror of go giveDefaultShips' SaveCrewAssignments. Runs on the caller's
        // New-Game composite conn AFTER both SeedDefaultShips (the ships rows) AND the crew-type
        // default-item grants (the crews rows) — the localbackend seed order runs crew grants LAST,
        // so this cannot live inside SeedDefaultShips. The ship_id is re-looked-up by
        // (ship_no, fleet_idx, fleet_formation_idx), which uniquely identifies a DefaultShip's ship.
        // The referenced crew MUST be a default-seeded crew (a CMS-data invariant); a stray
        // assigned_crew_no simply no-ops here (SQLite UPDATE of 0 rows) rather than throwing.
        public void AssignDefaultShipCrews(SQLiteConnection conn, long userId, List<CmsDefaultShipRow> rows)
        {
            foreach (CmsDefaultShipRow d in rows)
            {
                if (d.AssignedCrewNo == 0)
                {
                    continue;
                }
                long shipId = conn.ExecuteScalar<long>(
                    "SELECT IFNULL(MIN(ship_id), 0) FROM ships " +
                    "WHERE user_id = ? AND ship_no = ? AND fleet_idx = ? AND fleet_formation_idx = ?",
                    userId, d.ShipNo, d.FleetIdx, d.FleetFormationIdx);
                if (shipId == 0)
                {
                    continue;
                }
                conn.Execute(
                    "UPDATE crews SET assigned_id = ?, ship_cabin_idx = 1 " +
                    "WHERE user_id = ? AND crew_no = ?",
                    shipId, userId, d.AssignedCrewNo);
            }
        }

        // Mints + inserts ONE ship row on the CALLER's conn and returns the minted ship_id — the
        // runtime ship-creation primitive for shipyard/getShip (the localbackend mirror of the go
        // server minting a fresh ship via wfleet.GenShipId() on getShip). Static + conn-taking so
        // LocalShipyardDatabase.SaveGetShipAsync can create the ship inside its shipyards→ships tx
        // while the ships SQL stays here in the fleet DB (ships ride the fleet domain — the same
        // pattern as LocalFacilityDatabase.InsertFacilityForGrant, which the item-grant router calls
        // for a facility grant). ship_id is minted MAX(ship_id)+1 per save (the localbackend minter
        // convention; the server uses a sqflake). Synchronous conn.* only — the caller owns the tx.
        public static long InsertShipForBuild(
            SQLiteConnection conn, long userId, int shipNo, int fleetIdx)
        {
            long nextShipId = conn.ExecuteScalar<long>(
                "SELECT IFNULL(MAX(ship_id), 0) + 1 FROM ships WHERE user_id = ?",
                userId);
            // fleet_formation_idx = 0: a newly-built ship starts at dock position 0 (go getShip
            // mints it at the dock; ships.fleet_formation_idx DEFAULT 0 would cover this, but the
            // column is written explicitly for parity with the go INSERT builder).
            conn.Execute(
                "INSERT INTO ships (user_id, ship_id, ship_no, fleet_idx, fleet_formation_idx) " +
                "VALUES (?, ?, ?, ?, 0)",
                userId, nextShipId, shipNo, fleetIdx);
            return nextShipId;
        }

        // Seeds the New-Game starter fleets into the fleets table inside the CALLER's
        // RunInTransactionAsync lambda (LocalSaveDatabase's New-Game composite), so it uses
        // only synchronous conn.* calls and never opens its own tx — the whole starter state
        // commits atomically.
        //
        // Column mapping (mirrors genv.FFleetItem in defaults.go):
        //   - fleet_idx: row.No (the server's `Idx: df.No`). This IS the fleet identity, so
        //     it is NOT minted — it comes straight from the default row.
        //   - pos_x/pos_y AND target_pos_x/target_pos_y: BOTH the CMS default position — a
        //     new fleet starts at rest (pos == target), matching the server.
        //   - move_start_unix_sec: NULL. The server stamps `now` because its column is NOT NULL,
        //     but the localbackend column IS nullable and localbackend fleets are stationary at-rest
        //     snapshots (the client recomputes any motion from pos/target/move_start), so
        //     seeding NULL is the deliberate localbackend divergence the load already expects
        //     (FleetRow.MoveStartUnixSec -> `?? 0L`).
        //   - cargo: NULL. A new fleet carries no cargo manifest (the load reads NULL/empty
        //     as an empty cargo list); there is no localbackend cargo mutation, so it stays NULL.
        public void SeedDefaults(SQLiteConnection conn, long userId, List<CmsDefaultFleetRow> rows)
        {
            // Idempotency guard — mirror go giveDefaultFleets' `CountFleets > 0` early-return
            // (defaults.go:134-140). Structurally unreachable here (fresh user_id) but mirrored for go parity.
            if (conn.ExecuteScalar<int>("SELECT COUNT(*) FROM fleets WHERE user_id = ?", userId) > 0)
            {
                return;
            }

            foreach (CmsDefaultFleetRow d in rows)
            {
                conn.Execute(
                    "INSERT INTO fleets " +
                    "(user_id, fleet_idx, pos_x, pos_y, target_pos_x, target_pos_y, " +
                    "move_start_unix_sec, cargo) " +
                    "VALUES (?, ?, ?, ?, ?, ?, NULL, NULL)",
                    userId,
                    d.No,
                    d.PosX,
                    d.PosY,
                    d.PosX,
                    d.PosY);
            }
        }

        // Persists a fleet retarget inside a DB-owned transaction (mirrors
        // MoveFacilityAsync's tx-owning UPDATE shape, and go wdb.SetFleetTarget's column
        // set). Writes pos = the new leg's server-derived start, target = the clicked goal,
        // and move_start.
        //
        // UNIT MISNOMER (deliberate): the column is named `move_start_unix_sec` but localbackend stores
        // Unix SECONDS, not microseconds — the localbackend fleet path is seconds end-to-end
        // (FleetMovementCalculator subtracts move_start from nowUnixSec to get elapsed
        // seconds; LocalFleetModel passes the stored value straight through). So
        // moveStartSec is written verbatim with NO *1e6 scaling. (The MySQL server uses a
        // DATETIME move_start_dt and converts to Unix seconds on the wire; the localbackend
        // column name kept the `_unix_sec` suffix from the SQLite schema's timestamp convention,
        // but the localbackend contract is seconds.)
        public async UniTask SetFleetTargetAsync(
            long userId, int fleetIdx,
            int posX, int posY, int targetX, int targetY, long moveStartSec)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                conn.Execute(
                    "UPDATE fleets SET pos_x = ?, pos_y = ?, target_pos_x = ?, " +
                    "target_pos_y = ?, move_start_unix_sec = ? WHERE user_id = ? AND fleet_idx = ?",
                    posX, posY, targetX, targetY, moveStartSec, userId, fleetIdx);
            });
        }

        // Persists a fleet arrival inside a DB-owned transaction (mirrors go
        // wdb.SetFleetArrive — pos AND target both set to the arrival tile so the row stays
        // a stationary at-rest snapshot, never silently re-launching the fleet at the next
        // session boundary). move_start = now (Unix SECONDS — see SetFleetTargetAsync's unit
        // note; NO *1e6 scaling).
        public async UniTask SetFleetArriveAsync(
            long userId, int fleetIdx, int posX, int posY, long moveStartSec)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                conn.Execute(
                    "UPDATE fleets SET pos_x = ?, pos_y = ?, target_pos_x = ?, " +
                    "target_pos_y = ?, move_start_unix_sec = ? WHERE user_id = ? AND fleet_idx = ?",
                    posX, posY, posX, posY, moveStartSec, userId, fleetIdx);
            });
        }

        // Persists a fleet-move + roster change-set in ONE DB-owned transaction (the localbackend
        // mirror of go wdb.SaveChangeFleet). The crews rows are written FIRST, then the ship's
        // fleet_idx + fleet_formation_idx — canonical lock order crews(12) → ships(14) (GO_RULE.md).
        // Both writes commit atomically so the "fleet_idx>=1 ⇒ >=1 crew" invariant can never be
        // half-applied (a crash between them can't leave a fleet-slotted ship with an empty roster,
        // or vice versa).
        //
        // The crew UPDATE loop is IDENTICAL to LocalCrewDatabase.UpdateAssignments (same SQL,
        // same column set). It is inlined here rather than routed through the crews DB deliberately:
        // injecting ILocalCrewDatabase into this class would ripple through every test-runner
        // construction of LocalFleetDatabase for no runtime benefit (the write is a trivial,
        // stable UPDATE). If the crews assignment SQL ever changes, update BOTH sites.
        //
        // The ships UPDATE (fleet_idx AND fleet_formation_idx, mirroring go SaveChangeFleet) is a
        // PLAIN Execute, deliberately NOT a strict single-row assert: moving a ship to the
        // fleet_idx + formation it already holds is a no-op that SQLite's changes() reports as 0
        // matched rows — a legal success, not an error. A single-row assert would wrongly throw on
        // that no-op and abort the whole tx.
        public async UniTask SaveChangeFleetAsync(
            long userId, long shipId, int fleetIdx, int formationIdx, List<CrewAssignChange> changes)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                if (changes != null)
                {
                    foreach (CrewAssignChange change in changes)
                    {
                        conn.Execute(
                            "UPDATE crews SET assigned_id = ?, ship_cabin_idx = ? " +
                            "WHERE user_id = ? AND crew_no = ?",
                            change.AssignedId, change.ShipCabinIdx, userId, change.CrewNo);
                    }
                }
                conn.Execute(
                    "UPDATE ships SET fleet_idx = ?, fleet_formation_idx = ? " +
                    "WHERE user_id = ? AND ship_id = ?",
                    fleetIdx, formationIdx, userId, shipId);
            });
        }

        // Cargo-column UPDATE on the CALLER's conn (the DB→DB edge for the facility 선창 fallback —
        // see the interface doc). Single-row UPDATE keyed on (user_id, fleet_idx); pos / target /
        // move_start are untouched (a cargo draw does not move the fleet — server parity). Runs
        // synchronously inside the facility-consume tx after the facilities write (lock order
        // items → facilities → fleets), so it never opens its own tx. `newCargoJson` is NULL when
        // the cargo emptied (binds as SQL NULL — the column's NULL-means-empty convention). A
        // throw out of here aborts the facility-consume tx (the backend's catch leaves the models
        // untouched — mutate-after-commit → model == DB).
        public void UpdateCargo(SQLiteConnection conn, long userId, int fleetIdx, string newCargoJson)
        {
            conn.Execute(
                "UPDATE fleets SET cargo = ? WHERE user_id = ? AND fleet_idx = ?",
                newCargoJson, userId, fleetIdx);
        }
    }
}
#endif
