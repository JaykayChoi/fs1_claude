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
        void SeedDefaults(SQLiteConnection conn, string saveId, List<CmsDefaultItemRow> itemRows);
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
            // save, exactly the rows the model needs to publish CrewStatus.
            return await backend.Db.QueryAsync<CrewRow>(
                "SELECT save_id, crew_no, save_version FROM crews WHERE save_id = ?",
                backend.ActiveSaveId.Value.ToString());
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
        // Inserted as (save_id, crew_no, save_version); the crews PK is (save_id, crew_no),
        // and the L2C Crew DTO carries that crew_no. A crew-type item with no CrewNo mapping
        // is warned + skipped, mirroring the server (crew.go:61-65).
        public void SeedDefaults(SQLiteConnection conn, string saveId, List<CmsDefaultItemRow> itemRows)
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

                // crews PK is (save_id, crew_no). A default set never grants the same crew
                // twice, but guard with OR IGNORE so a duplicated default row cannot abort the
                // New-Game tx (mirrors the server's ON DUPLICATE KEY no-op).
                conn.Execute(
                    "INSERT OR IGNORE INTO crews (save_id, crew_no, save_version) " +
                    "VALUES (?, ?, ?)",
                    saveId,
                    crewNo,
                    LocalBackend.CurrentSaveVersion);
            }
        }
    }
}
#endif
