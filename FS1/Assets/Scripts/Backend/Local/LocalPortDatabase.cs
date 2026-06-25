#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using SQLite;

namespace FS1.Backend.Local
{
    // sqlite-net maps a query row onto this plain settable POCO (primitive columns only —
    // PortNo etc. are plain ints, not the CMS wrapper structs sqlite-net cannot map). Mirrors
    // CrewRow / ItemRow. inn_updated_unix_sec is unix SECONDS (the localbackend _unix_sec convention).
    public sealed class PortRow
    {
        [Column("user_id")]
        public long UserId { get; set; }

        [Column("port_no")]
        public int PortNo { get; set; }

        [Column("inn_updated_unix_sec")]
        public long InnUpdatedUnixSec { get; set; }

        [Column("inn_crew_no_1")]
        public int InnCrewNo1 { get; set; }

        [Column("inn_crew_no_2")]
        public int InnCrewNo2 { get; set; }

        [Column("inn_crew_no_3")]
        public int InnCrewNo3 { get; set; }

        [Column("inn_hired_flags")]
        public int InnHiredFlags { get; set; }
    }

    // DB-query layer for the localbackend `ports` + `crew_unhired_records` tables (the "DB queries"
    // half; LocalPortBackend is the API/business half). The ONLY place that knows the ports SQL.
    // Interface for test-mockability (mirrors ILocalCrewDatabase / ILocalItemDatabase).
    public interface ILocalPortDatabase
    {
        // The active save's raw port rows (empty when no active save) — the load entry point for
        // LocalPortModel.LoadFrom.
        UniTask<List<PortRow>> GetActiveSavePortRowsAsync();

        // Upsert one port's inn snapshot (full 3-column write every time, 0 for absent slots),
        // mirroring the server wdb.SavePortInn. Its own single-table tx (ports rank 18 — touched
        // alone, like the server).
        UniTask SavePortInnAsync(
            long userId, int portNo, long innUpdatedSec, int crew1, int crew2, int crew3, int hiredFlags);

        // The atomic localbackend hire tx (the wdb.SaveCrewHire mirror): deduct the hire cost stack
        // (skipped when hireItemNo == 0), INSERT the granted crew row, upsert the GetItem track row
        // (trackUpsert; null = no-op), DELETE the crew_unhired_records row, and upsert the ports
        // inn_hired_flags marking the hired crew's slot consumed — all on ONE connection. Lock order
        // items → crews → main_quests/play_tracks → crew_unhired_records → ports. The caller
        // validates the port row exists before calling.
        UniTask SaveCrewHireAsync(
            long userId, int hireItemNo, long hireItemAmount, int crewNo, int backingItemNo, ICmsProvider cms,
            int portNo, long innUpdatedSec, int innCrew1, int innCrew2, int innCrew3, int innHiredFlags,
            TrackUpsertData trackUpsert);
    }

    public sealed class LocalPortDatabase : ILocalPortDatabase
    {
        private readonly LocalBackend backend;
        private readonly ILocalItemDatabase itemDb;

        public LocalPortDatabase(LocalBackend backend, ILocalItemDatabase itemDb)
        {
            this.backend = backend;
            this.itemDb = itemDb;
        }

        public async UniTask<List<PortRow>> GetActiveSavePortRowsAsync()
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return new List<PortRow>();
            }
            return await backend.Db.QueryAsync<PortRow>(
                "SELECT user_id, port_no, inn_updated_unix_sec, inn_crew_no_1, inn_crew_no_2, inn_crew_no_3, inn_hired_flags " +
                "FROM ports WHERE user_id = ? ORDER BY port_no",
                backend.ActiveSaveId.Value.Value);
        }

        public async UniTask SavePortInnAsync(
            long userId, int portNo, long innUpdatedSec, int crew1, int crew2, int crew3, int hiredFlags)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                UpsertPortInn(conn, userId, portNo, innUpdatedSec, crew1, crew2, crew3, hiredFlags);
            });
        }

        // Full ports upsert (conn-taking, so it can ride a LARGER transaction — e.g. SaveCrewHireAsync
        // folds the inn_hired_flags write into the grant tx). Writes inn_updated_unix_sec + all three
        // inn_crew_no columns + the inn_hired_flags bitmask every time (0 for absent slots) so a shrink
        // (3→1 after dedup) cannot leave a stale crew_no/flag behind. ON CONFLICT = insert/update same.
        internal static void UpsertPortInn(
            SQLiteConnection conn, long userId, int portNo, long innUpdatedSec,
            int crew1, int crew2, int crew3, int hiredFlags)
        {
            conn.Execute(
                "INSERT INTO ports (user_id, port_no, inn_updated_unix_sec, inn_crew_no_1, inn_crew_no_2, inn_crew_no_3, inn_hired_flags) " +
                "VALUES (?, ?, ?, ?, ?, ?, ?) " +
                "ON CONFLICT(user_id, port_no) DO UPDATE SET " +
                "inn_updated_unix_sec = excluded.inn_updated_unix_sec, " +
                "inn_crew_no_1 = excluded.inn_crew_no_1, " +
                "inn_crew_no_2 = excluded.inn_crew_no_2, " +
                "inn_crew_no_3 = excluded.inn_crew_no_3, " +
                "inn_hired_flags = excluded.inn_hired_flags",
                userId, portNo, innUpdatedSec, crew1, crew2, crew3, hiredFlags);
        }

        public async UniTask SaveCrewHireAsync(
            long userId, int hireItemNo, long hireItemAmount, int crewNo, int backingItemNo, ICmsProvider cms,
            int portNo, long innUpdatedSec, int innCrew1, int innCrew2, int innCrew3, int innHiredFlags,
            TrackUpsertData trackUpsert)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                // items (lock 8): deduct the hire cost stack. Skipped for a free crew
                // (hireItemNo == 0). The caller (LocalPortBackend) already validated sufficiency
                // against the Secure* LocalItemModel before opening the tx.
                if (hireItemNo != 0 && hireItemAmount > 0)
                {
                    itemDb.DeductStack(conn, userId, hireItemNo, hireItemAmount);
                }

                // crews (lock 12): route the crew-type backing item through the SHARED item-grant
                // pipeline (GrantAttachments ITEMTYPE router → GrantCrew → idempotent crews upsert),
                // NEVER a direct InsertCrewForGrant — the mandatory rule (see GrantAttachments header /
                // go witem.IncItemGroupToDiff). The router type-routes + per-item caps identically to
                // go. sink = null: the crew row is still routed correctly to the crews table; the
                // caller mirrors the crew model by the known crew_no post-commit (model == DB).
                itemDb.GrantAttachments(
                    conn, userId, new Dictionary<int, long> { { backingItemNo, 1L } }, cms, null);

                // main_quests (lock 15) + play_tracks (lock 16): GetItem accumulation upsert for the
                // granted crew's backing item (null = no-op). BEFORE crew_unhired/ports to keep the
                // lock order ascending. Same-tx so the quest progress commits with the grant.
                LocalTrackDatabase.UpsertInTransaction(conn, userId, trackUpsert);

                // crew_unhired_records (lock 17): no-op today — nothing writes it yet.
                // TODO hire: 친밀도에 따른 고용 시스템 구현 후 메모리에서도 제거 해야 됨
                conn.Execute(
                    "DELETE FROM crew_unhired_records WHERE user_id = ? AND crew_no = ?",
                    userId, crewNo);

                // ports inn_hired_flags upsert (lock 18, last) — mark the hired crew's inn slot
                // consumed in the SAME tx as the grant (the localbackend mirror of wdb.SaveCrewHire).
                UpsertPortInn(conn, userId, portNo, innUpdatedSec, innCrew1, innCrew2, innCrew3, innHiredFlags);
            });
        }
    }
}
#endif
