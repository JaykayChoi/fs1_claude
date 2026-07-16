#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using SQLite;

namespace FS1.Backend.Local
{
    // sqlite-net maps a query row onto this plain settable POCO (primitive columns only). AuthorName
    // is NOT a guestbooks column — it is the LEFT-JOINed users.character_name, aliased `author_name`
    // in the SELECT (the go server likewise JOINs nicknames.nickname; the localbackend has no
    // nicknames table, so the display name comes from users.character_name). entry_id / owner_user_id
    // / author_user_id are 64-bit longs (SQLite INTEGER) to match the go BIGINT / uint64. *_unix_sec
    // are unix SECONDS.
    public sealed class GuestbookRow
    {
        [Column("entry_id")]
        public long EntryId { get; set; }

        [Column("owner_user_id")]
        public long OwnerUserId { get; set; }

        [Column("author_user_id")]
        public long AuthorUserId { get; set; }

        [Column("author_name")]
        public string AuthorName { get; set; }

        [Column("text")]
        public string Text { get; set; }

        [Column("created_unix_sec")]
        public long CreatedUnixSec { get; set; }
    }

    // DB-query/write layer for the localbackend guestbooks table (the "DB queries" half;
    // LocalFriendBackend is the API/business half). The ONLY place that knows the guestbook SQL.
    // Interface for test-mockability (mirrors ILocalGuildDatabase / ILocalAuctionDatabase).
    //
    // Every method operates within the ACTIVE save's user_id partition (passed as `userId`) — the
    // per-save invariant. The go `guestbooks` table is GLOBAL (PK = entry_id); the localbackend adds
    // the user_id partition, so 0..N books all live under the save's own user_id.
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): the DB/Model tier is deliberately un-anchored
    // (LOCALBACKEND.md — Local*Database ↔ wdb/* is structurally divergent: encrypted SQLite vs plain
    // MySQL). The route parity anchor lives on LocalFriendBackend.
    public interface ILocalFriendDatabase
    {
        // The next per-save guestbook entry id (MAX(entry_id)+1 for this save, 1 when none).
        // RUNTIME-SPECIFIC — NOT parity-mirrored: the go server mints a 64-bit sqflake via
        // wfriend.GenGuestbookId(); the localbackend has no sqflake infra client-side, so a per-save
        // MAX+1 is enough (single-player). Gaps from a rolled-back write are harmless (like auction ids).
        UniTask<long> GetNextEntryIdAsync(long userId);

        // Loads an owner's book newest-first (LEFT JOIN users for the author display name), capped at
        // `limit` (cms.GuestbookRingSize). Empty when the owner has no entries.
        UniTask<List<GuestbookRow>> LoadGuestbookAsync(long userId, long ownerUserId, int limit);

        // Loads a single entry's owner + author (for the delete-authorization check), or null when the
        // entry does not exist. AuthorName is unused here (returned empty).
        UniTask<GuestbookRow> GetEntryAsync(long userId, long entryId);

        // WRITE tx: INSERT the entry, then ring-trim the owner's book to the newest `ringSize` by
        // created_unix_sec. ONE atomic tx, single table (guestbooks — go lock rank 29, trivially
        // ascending). created_unix_sec is stamped by the caller (wall-clock seconds).
        UniTask SaveGuestbookWriteAsync(
            long userId, long entryId, long ownerUserId, long authorUserId, int serverId,
            string text, long createdUnixSec, int ringSize);

        // DELETE tx: remove one entry by id within the save partition. ONE atomic tx.
        UniTask SaveGuestbookDeleteAsync(long userId, long entryId);
    }

    public sealed class LocalFriendDatabase : ILocalFriendDatabase
    {
        private readonly LocalBackend backend;

        public LocalFriendDatabase(LocalBackend backend)
        {
            this.backend = backend;
        }

        public async UniTask<long> GetNextEntryIdAsync(long userId)
        {
            long max = await backend.Db.ExecuteScalarAsync<long>(
                "SELECT COALESCE(MAX(entry_id), 0) FROM guestbooks WHERE user_id = ?", userId);
            return max + 1L;
        }

        public async UniTask<List<GuestbookRow>> LoadGuestbookAsync(long userId, long ownerUserId, int limit)
        {
            return await backend.Db.QueryAsync<GuestbookRow>(
                "SELECT g.entry_id, g.owner_user_id, g.author_user_id, " +
                "COALESCE(u.character_name, '') AS author_name, g.text, g.created_unix_sec " +
                "FROM guestbooks g LEFT JOIN users u ON u.user_id = g.author_user_id " +
                "WHERE g.user_id = ? AND g.owner_user_id = ? " +
                "ORDER BY g.created_unix_sec DESC LIMIT ?",
                userId, ownerUserId, limit);
        }

        public async UniTask<GuestbookRow> GetEntryAsync(long userId, long entryId)
        {
            List<GuestbookRow> rows = await backend.Db.QueryAsync<GuestbookRow>(
                "SELECT entry_id, owner_user_id, author_user_id, '' AS author_name, text, " +
                "created_unix_sec FROM guestbooks WHERE user_id = ? AND entry_id = ?",
                userId, entryId);
            return rows.Count > 0 ? rows[0] : null;
        }

        public async UniTask SaveGuestbookWriteAsync(
            long userId, long entryId, long ownerUserId, long authorUserId, int serverId,
            string text, long createdUnixSec, int ringSize)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                // guestbooks (lock 29): INSERT the new entry.
                conn.Execute(
                    "INSERT INTO guestbooks (user_id, entry_id, owner_user_id, author_user_id, " +
                    "server_id, text, created_unix_sec) VALUES (?, ?, ?, ?, ?, ?, ?)",
                    userId, entryId, ownerUserId, authorUserId, serverId, text, createdUnixSec);

                // Ring-trim: keep only the newest `ringSize` entries for this owner (drop the rest).
                // SQLite permits referencing the DELETE target in its own subquery, so no derived-table
                // wrapper is needed (unlike the go/MySQL twin).
                conn.Execute(
                    "DELETE FROM guestbooks WHERE user_id = ? AND owner_user_id = ? AND entry_id NOT IN (" +
                    "SELECT entry_id FROM guestbooks WHERE user_id = ? AND owner_user_id = ? " +
                    "ORDER BY created_unix_sec DESC LIMIT ?)",
                    userId, ownerUserId, userId, ownerUserId, ringSize);
            });
        }

        public async UniTask SaveGuestbookDeleteAsync(long userId, long entryId)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                conn.Execute(
                    "DELETE FROM guestbooks WHERE user_id = ? AND entry_id = ?", userId, entryId);
            });
        }
    }
}
#endif
