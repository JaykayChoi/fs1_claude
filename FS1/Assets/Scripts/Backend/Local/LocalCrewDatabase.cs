#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using SQLite;

namespace FS1.Backend.Local
{
    // DB-query layer for the localbackend `crews` table (the "DB queries" half of the
    // domain's two-class split; LocalCrewBackend is the API/business half). The ONLY
    // place that knows the crews SQL + row shape (CrewRow / CrewRowMapper).
    //
    // The interface lets the domain's business logic be tested against a fake database
    // (no SQLite) — sidestepping the shared static async-pool crash hazard in tests
    // (LOCALBACKEND.md Testing). The concrete impl is SQLite over the shared
    // LocalBackend connection; storage is always SQLite in localbackend, so the interface is
    // for test-mockability, not runtime swapping. Mirrors ILocalItemDatabase, but with
    // ONLY the raw-row query — Crew has no DTO-form method because LocalCrewModel owns
    // the DTO assembly (Crew never needs a direct DTO query the way Item does).
    public interface ILocalCrewDatabase
    {
        // The active save's raw crew rows (no wrapper conversion). Empty list when no
        // active save. This is the load entry point for the in-memory authoritative
        // model (LocalCrewModel.LoadFrom): the model needs the plain row values to build
        // the L2C Crew DTOs itself.
        UniTask<List<CrewRow>> GetActiveSaveCrewRowsAsync();

        // Conn-TAKING assignment-write primitive (the cross-domain DB→DB edge, mirroring
        // ILocalItemDatabase.DeductStack): writes each crew's new (assigned_id,
        // ship_cabin_idx) on the CALLER's transaction connection, so a facility keep can
        // clear its crew in the SAME tx as the facilities UPDATE (lock-order mirror:
        // facilities → crews) and the assignCrew authorities can commit a whole change-set
        // atomically. Synchronous conn.* only — never opens its own tx. The crews SQL stays
        // in the crews DB (this class) regardless of which domain's tx it runs inside.
        void UpdateAssignments(
            SQLiteConnection conn, long userId, IReadOnlyList<CrewAssignChange> changes);

        // Tx-OWNING wrapper over UpdateAssignments — the localbackend mirror of go
        // wdb.SaveCrewAssignments: ALL row updates of one assignCrew change-set commit in
        // ONE transaction (a fleet/assignCrew moving a crew off ship B onto ship A touches
        // multiple rows that must never half-commit). Used by the assignCrew authorities,
        // whose own domain rows are untouched (assignCrew writes ONLY crews).
        UniTask UpdateAssignmentsAsync(long userId, IReadOnlyList<CrewAssignChange> changes);
    }

    // One crew's new assignment state for UpdateAssignments. AssignedId 0 = unassign;
    // ShipCabinIdx is 1-BASED for ship assignments (cabin 1 = captain) and MUST be 0 for
    // facility assignments and unassigns. Mirrors go wdb.FCrewAssignChange.
    public sealed class CrewAssignChange
    {
        public int CrewNo { get; set; }
        public long AssignedId { get; set; }
        public int ShipCabinIdx { get; set; }
    }

    public sealed class LocalCrewDatabase : ILocalCrewDatabase
    {
        private readonly LocalBackend backend;

        public LocalCrewDatabase(LocalBackend backend)
        {
            this.backend = backend;
        }

        public async UniTask<List<CrewRow>> GetActiveSaveCrewRowsAsync()
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return new List<CrewRow>();
            }

            // No state filter (Crew has no state) — load every crew row for the active
            // save, exactly the rows the model needs to publish CrewStatus. assigned_id /
            // ship_cabin_idx ride along: they are the single persisted assignment state
            // the derived facility/ship views rebuild from.
            return await backend.Db.QueryAsync<CrewRow>(
                "SELECT user_id, crew_no, assigned_id, ship_cabin_idx " +
                "FROM crews WHERE user_id = ? ORDER BY crew_no",
                backend.ActiveSaveId.Value.Value);
        }

        // Writes each change's (assigned_id, ship_cabin_idx) on the CALLER's tx conn —
        // see the interface doc (the DeductStack-style cross-domain DB→DB edge).
        // Synchronous conn.* only; never opens its own tx.
        public void UpdateAssignments(
            SQLiteConnection conn, long userId, IReadOnlyList<CrewAssignChange> changes)
        {
            foreach (CrewAssignChange change in changes)
            {
                conn.Execute(
                    "UPDATE crews SET assigned_id = ?, ship_cabin_idx = ? " +
                    "WHERE user_id = ? AND crew_no = ?",
                    change.AssignedId, change.ShipCabinIdx, userId, change.CrewNo);
            }
        }

        // Tx-owning wrapper (the go wdb.SaveCrewAssignments mirror): one transaction for
        // the whole change-set. An empty change-set is a no-op without opening a tx.
        public async UniTask UpdateAssignmentsAsync(
            long userId, IReadOnlyList<CrewAssignChange> changes)
        {
            if (changes == null || changes.Count == 0)
            {
                return;
            }
            await backend.Db.RunInTransactionAsync(conn =>
                UpdateAssignments(conn, userId, changes));
        }

        // The crew-GRANT conn-taking primitive — the localbackend mirror of the go server's
        // saveCrewsBatch crew-INSERT branch (wdb/crew.go), routed FROM
        // LocalItemDatabase.GrantAttachments when a granted item classifies crew-type
        // (ItemTypeEx.IsCrewType). STATIC + conn-taking (the LocalTrackDatabase.UpsertInTransaction
        // precedent): it runs INSIDE the items-grant tx on the CALLER's conn so the crew row
        // commits atomically with the rest of the grant, and it carries NO DI dependency — that
        // is deliberate, because LocalFacilityDatabase already injects ILocalItemDatabase, so
        // injecting the crew/facility DBs back into LocalItemDatabase would form a DI cycle. A
        // static conn-taking method sidesteps the cycle entirely (the crews SQL still lives here,
        // in the crews DB, regardless of which domain's tx invokes it).
        //
        // Crew ownership is binary, keyed by crew_no (no per-instance id), so the grant is an
        // idempotent crew_no upsert — INSERT OR IGNORE, exactly like SeedDefaults: a crew the
        // user already owns is a no-op (the go server's ON DUPLICATE KEY no-op), never a duplicate
        // row or a tx abort. assigned_id / ship_cabin_idx take their column DEFAULT 0 (a freshly
        // granted crew is unassigned). Returns true when a NEW row was inserted (the caller then
        // publishes one L2C.CrewHire for it + mirrors it into the crew model), false when the
        // crew was already owned (nothing to publish — the grant added nothing). The caller
        // resolves crewNo from the crew-type item's CmsItemRow.CrewNoRows[0].No (the client mirror
        // of the go server's row.CrewNo[0]); a crew item with no CrewNo mapping is warned+skipped by
        // the caller before reaching here (mirroring SeedDefaults).
        public static bool InsertCrewForGrant(SQLiteConnection conn, long userId, int crewNo)
        {
            // changes() reports rows actually inserted; OR IGNORE makes an already-owned crew a
            // no-op (0 changes), so this distinguishes a real grant from a redundant one.
            int before = conn.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM crews WHERE user_id = ? AND crew_no = ?", userId, crewNo);
            if (before > 0)
            {
                return false;
            }
            conn.Execute(
                "INSERT OR IGNORE INTO crews (user_id, crew_no) VALUES (?, ?)",
                userId, crewNo);
            return true;
        }
    }
}
#endif
