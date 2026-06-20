#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using SQLite;
using UnityEngine;

namespace FS1.Backend.Local
{
    // DB-query layer for the offline `crews` table (the "DB queries" half of the
    // domain's two-class split; LocalCrewBackend is the API/business half). The ONLY
    // place that knows the crews SQL + row shape (CrewRow / CrewRowMapper).
    //
    // The interface lets the domain's business logic be tested against a fake database
    // (no SQLite) — sidestepping the shared static async-pool crash hazard in tests
    // (LOCALBACKEND.md Testing). The concrete impl is SQLite over the shared
    // LocalBackend connection; storage is always SQLite offline, so the interface is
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

        // The New-Game starter-crew seed primitive. lobbyd grants crews NOT via a dedicated
        // default-crew table but as a SIDE EFFECT of giveDefaultItems: a crew-type default
        // ITEM is routed out of the items table and persisted to the crews table — so this
        // primitive consumes the ITEM default rows (the SAME list passed to
        // ILocalItemDatabase.SeedDefaults) and filters crew-type. Conn-TAKING: it participates
        // in the CALLER-owned New-Game transaction (LocalSaveDatabase's composite) and NEVER
        // opens its own tx, so the crews INSERTs commit atomically with the items the
        // companion item seed wrote and every other domain's seed. Synchronous conn.* only.
        // crew_no is a natural key, so there is no minted-id SQL here.
        void SeedDefaults(SQLiteConnection conn, long userId, List<CmsDefaultItemRow> itemRows);

        // Conn-TAKING assignment-write primitive (the cross-domain DB→DB edge, mirroring
        // ILocalItemDatabase.DeductStack): writes each crew's new (assigned_id,
        // ship_cabin_idx) on the CALLER's transaction connection, so a facility keep can
        // clear its crew in the SAME tx as the facilities UPDATE (lock-order mirror:
        // facilities → crews) and the assignCrew authorities can commit a whole change-set
        // atomically. Synchronous conn.* only — never opens its own tx. The crews SQL stays
        // in the crews DB (this class) regardless of which domain's tx it runs inside.
        void UpdateAssignments(
            SQLiteConnection conn, long userId, IReadOnlyList<CrewAssignChange> changes);

        // Tx-OWNING wrapper over UpdateAssignments — the offline mirror of go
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
                "FROM crews WHERE user_id = ?",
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

        // The crew-GRANT conn-taking primitive — the offline mirror of the go server's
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
        // user already owns is a no-op (the server's ON DUPLICATE KEY no-op), never a duplicate
        // row or a tx abort. assigned_id / ship_cabin_idx take their column DEFAULT 0 (a freshly
        // granted crew is unassigned). Returns true when a NEW row was inserted (the caller then
        // publishes one L2C.CrewHire for it + mirrors it into the crew model), false when the
        // crew was already owned (nothing to publish — the grant added nothing). The caller
        // resolves crewNo from the crew-type item's CmsItemRow.CrewNoRows[0].No (the client mirror
        // of the server's row.CrewNo[0]); a crew item with no CrewNo mapping is warned+skipped by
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

        // Seeds the New-Game starter crews into the crews table inside the CALLER's
        // RunInTransactionAsync lambda (LocalSaveDatabase's New-Game composite), so it uses
        // only synchronous conn.* calls and never opens its own tx — the whole starter state
        // commits atomically.
        //
        // lobbyd grants crews NOT via a dedicated default-crew table but as a SIDE EFFECT of
        // giveDefaultItems: a crew-type default item is routed out of the items table and
        // persisted to the crews table via saveCrewsBatch (wdb/item.go:263-266 skips crew-type
        // in the items batch; wdb/crew.go:48-87 inserts (user_id, crew_no) using
        // row.CrewNo[0]). The offline item seed already excludes crew-type via
        // ItemTypeEx.BelongsInItemsTable, so those grants would be DROPPED entirely without
        // this routing.
        //
        // Mapping: for each crew-type default item, the crew_no is the CMS crew that
        // references the item — the client mirror of the server's row.CrewNo[0] is
        // CmsItemRow.CrewNoRows[0].No (ResolveForeignKeys wires CrewNoRows; Cms.cs:1134).
        // Inserted as (user_id, crew_no); the crews PK is (user_id, crew_no),
        // and the L2C Crew DTO carries that crew_no. A crew-type item with no CrewNo mapping
        // is warned + skipped, mirroring the server (crew.go:61-65).
        public void SeedDefaults(SQLiteConnection conn, long userId, List<CmsDefaultItemRow> itemRows)
        {
            foreach (CmsDefaultItemRow d in itemRows)
            {
                CmsItemRow ir = d.ItemNoRow;
                if (ir == null)
                {
                    continue;
                }
                if (!ItemTypeEx.IsCrewType(ir.ItemType))
                {
                    // Only crew-type default items become crews; everything else is handled
                    // by the item seed (items table) or the facility seed.
                    continue;
                }
                if (ir.CrewNoRows == null || ir.CrewNoRows.Count == 0)
                {
                    // Mirror the server's "Crew item has no CrewNo mapping" warn + skip.
                    Debug.LogWarning(
                        $"[NewSaveSeed] crew-type default item_no {d.ItemNo} has no CrewNo " +
                        "mapping (CmsItemRow.CrewNoRows empty); skipping crew seed.");
                    continue;
                }

                // The server uses row.CrewNo[0]; the client mirror is CrewNoRows[0].No.
                int crewNo = ir.CrewNoRows[0].No;

                // crews PK is (user_id, crew_no). A default set never grants the same crew
                // twice, but guard with OR IGNORE so a duplicated default row cannot abort the
                // New-Game tx (mirrors the server's ON DUPLICATE KEY no-op).
                conn.Execute(
                    "INSERT OR IGNORE INTO crews (user_id, crew_no) " +
                    "VALUES (?, ?)",
                    userId,
                    crewNo);
            }
        }
    }
}
#endif
