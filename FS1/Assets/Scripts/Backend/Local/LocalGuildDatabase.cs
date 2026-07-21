#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using SQLite;

namespace FS1.Backend.Local
{
    // sqlite-net maps a query row onto these plain settable POCOs (primitive columns only — the CMS
    // wrapper structs sqlite-net cannot map). Mirror ItemRow / PortRow. guild_id is a 64-bit long
    // (SQLite INTEGER) to match the go BIGINT / uint64. *_unix_sec are unix SECONDS.
    public sealed class GuildRow
    {
        [Column("user_id")]
        public long UserId { get; set; }

        [Column("guild_id")]
        public long GuildId { get; set; }

        [Column("server_id")]
        public int ServerId { get; set; }

        [Column("master_user_id")]
        public long MasterUserId { get; set; }

        [Column("name")]
        public string Name { get; set; }

        [Column("join_policy")]
        public int JoinPolicy { get; set; }

        [Column("exp")]
        public long Exp { get; set; }

        [Column("emblem_no")]
        public int EmblemNo { get; set; }

        [Column("created_unix_sec")]
        public long CreatedUnixSec { get; set; }

        [Column("notice")]
        public string Notice { get; set; }
    }

    public sealed class GuildMemberRow
    {
        [Column("user_id")]
        public long UserId { get; set; }

        [Column("guild_id")]
        public long GuildId { get; set; }

        [Column("member_user_id")]
        public long MemberUserId { get; set; }

        [Column("role")]
        public int Role { get; set; }

        [Column("level")]
        public int Level { get; set; }

        [Column("contribution")]
        public long Contribution { get; set; }

        [Column("joined_unix_sec")]
        public long JoinedUnixSec { get; set; }
    }

    public sealed class GuildItemRow
    {
        [Column("user_id")]
        public long UserId { get; set; }

        [Column("guild_id")]
        public long GuildId { get; set; }

        [Column("item_no")]
        public int ItemNo { get; set; }

        [Column("amount")]
        public long Amount { get; set; }
    }

    // DB-query/write layer for the localbackend guild tables (the "DB queries" half; LocalGuildBackend
    // is the API/business half). The ONLY place that knows the guild SQL. Interface for
    // test-mockability (mirrors ILocalPortDatabase / ILocalItemDatabase). Injects ILocalItemDatabase
    // so the create gold spend + storage deposit consume + storage withdraw grant all ride the SAME
    // shared item pipeline (DeductStack / GrantAttachments) inside the guild tx — the DB->DB edge that
    // keeps items SQL in the items DB while committing atomically with the guild rows.
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): the DB/Model tier is deliberately un-anchored
    // (LOCALBACKEND.md — Local*Database ↔ wdb/* is structurally divergent: Secure* + encrypted SQLite
    // vs plain genv/MySQL). The route/world parity anchors live on LocalGuildBackend / LocalGuildWorld.
    public interface ILocalGuildDatabase
    {
        // The active save's guild / member / vault rows (empty when no active save) — the load entry
        // points for LocalGuildModel.LoadFrom. Single-player holds 0..1 guild rows.
        UniTask<List<GuildRow>> GetActiveSaveGuildRowsAsync();
        UniTask<List<GuildMemberRow>> GetActiveSaveGuildMemberRowsAsync();
        UniTask<List<GuildItemRow>> GetActiveSaveGuildItemRowsAsync();

        // The next per-save guild id (MAX(guild_id)+1 for this save, 1 when none). RUNTIME-SPECIFIC —
        // NOT parity-mirrored: the go server mints a 64-bit sqflake via wguild.GenId(); the
        // localbackend has no sqflake infra client-side, so a per-save MAX+1 is enough (single-player,
        // one guild). Gaps from a rolled-back create are harmless (like auction ids).
        UniTask<long> GetNextGuildIdAsync();

        // CREATE tx (mirror wdb.SaveGuildCreate): deduct the gold cost (skipped when goldCost <= 0)
        // then INSERT the guilds row + the master's guild_members row. ONE atomic tx, ascending lock
        // order items(8) -> guilds(20) -> guild_members(21). The localbackend has no users.guild_id
        // COLUMN (the pointer is the model's MyGuildId + the guilds-row existence), so no users write.
        // The caller validated gold sufficiency against the Secure* item model before the tx.
        UniTask SaveGuildCreateAsync(
            long userId, long guildId, int serverId, long masterUserId, string name,
            int joinPolicy, long exp, int emblemNo, long createdUnixSec,
            int goldItemNo, long goldCost);

        // DELETE tx (leave/disband): delete this save's guild + its members + applicants + vault, all
        // WHERE user_id AND guild_id. ONE atomic tx.
        UniTask SaveGuildDeleteAsync(long userId, long guildId);

        // set-emblem tx: single-table UPDATE guilds SET emblem_no.
        UniTask SaveGuildSetEmblemAsync(long userId, long guildId, int emblemNo);

        // set-notice tx: single-table UPDATE guilds SET notice.
        UniTask SaveGuildSetNoticeAsync(long userId, long guildId, string notice);

        // storage DEPOSIT tx: consume `amount` of `itemNo` from the itemstore (warehouse, DeductStack)
        // then UPSERT guild_items amount += `amount`. ONE atomic tx, ascending items(8) ->
        // guild_items(23). The caller validated warehouse sufficiency + stackable-only + slot cap
        // before the tx.
        UniTask SaveGuildStorageDepositAsync(
            long userId, long guildId, int itemNo, long amount);

        // storage WITHDRAW tx: grant `amount` of `itemNo` to the itemstore through the SHARED item
        // pipeline (GrantAttachments — the only sanctioned grant door) then DECREMENT guild_items
        // (guarded `amount >= ?`; DELETE the row at 0). Returns the granted items' POST-STATE so the
        // backend can mirror the item model + publish the ItemDiff. ONE atomic tx, ascending items(8)
        // -> guild_items(23). The caller validated vault stock before the tx. (GetItem-track /
        // users.level plumbing is go-only for the guild vault — plan P14; the localbackend withdraw is
        // a plain grant + ItemDiff publish.)
        UniTask<List<ItemRow>> SaveGuildStorageWithdrawAsync(
            long userId, long guildId, int itemNo, long amount, ICmsProvider cms);
    }

    public sealed class LocalGuildDatabase : ILocalGuildDatabase
    {
        private readonly LocalBackend backend;
        private readonly ILocalItemDatabase itemDb;

        public LocalGuildDatabase(LocalBackend backend, ILocalItemDatabase itemDb)
        {
            this.backend = backend;
            this.itemDb = itemDb;
        }

        public async UniTask<List<GuildRow>> GetActiveSaveGuildRowsAsync()
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return new List<GuildRow>();
            }
            return await backend.Db.QueryAsync<GuildRow>(
                "SELECT user_id, guild_id, server_id, master_user_id, name, join_policy, exp, " +
                "emblem_no, created_unix_sec, notice FROM guilds WHERE user_id = ?",
                backend.ActiveSaveId.Value.Value);
        }

        public async UniTask<List<GuildMemberRow>> GetActiveSaveGuildMemberRowsAsync()
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return new List<GuildMemberRow>();
            }
            return await backend.Db.QueryAsync<GuildMemberRow>(
                "SELECT gm.user_id, gm.guild_id, gm.member_user_id, gm.role, " +
                "COALESCE(u.level, 1) AS level, gm.contribution, gm.joined_unix_sec " +
                "FROM guild_members gm LEFT JOIN users u ON gm.member_user_id = u.user_id " +
                "WHERE gm.user_id = ? ORDER BY gm.joined_unix_sec",
                backend.ActiveSaveId.Value.Value);
        }

        public async UniTask<List<GuildItemRow>> GetActiveSaveGuildItemRowsAsync()
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return new List<GuildItemRow>();
            }
            return await backend.Db.QueryAsync<GuildItemRow>(
                "SELECT user_id, guild_id, item_no, amount FROM guild_items WHERE user_id = ? ORDER BY item_no",
                backend.ActiveSaveId.Value.Value);
        }

        public async UniTask<long> GetNextGuildIdAsync()
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return 1L;
            }
            long max = await backend.Db.ExecuteScalarAsync<long>(
                "SELECT COALESCE(MAX(guild_id), 0) FROM guilds WHERE user_id = ?",
                backend.ActiveSaveId.Value.Value);
            return max + 1L;
        }

        public async UniTask SaveGuildCreateAsync(
            long userId, long guildId, int serverId, long masterUserId, string name,
            int joinPolicy, long exp, int emblemNo, long createdUnixSec,
            int goldItemNo, long goldCost)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                // items (lock 8): deduct the gold cost. Skipped for a free create (goldCost <= 0). The
                // caller validated sufficiency against the Secure* item model before the tx.
                if (goldItemNo != 0 && goldCost > 0)
                {
                    itemDb.DeductStack(conn, userId, goldItemNo, goldCost);
                }

                // guilds (lock 20): INSERT the new guild row (self as master).
                conn.Execute(
                    "INSERT INTO guilds (user_id, guild_id, server_id, master_user_id, name, " +
                    "join_policy, exp, emblem_no, created_unix_sec) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?)",
                    userId, guildId, serverId, masterUserId, name, joinPolicy, exp, emblemNo, createdUnixSec);

                // guild_members (lock 21): INSERT the master membership row.
                conn.Execute(
                    "INSERT INTO guild_members (user_id, guild_id, member_user_id, role, joined_unix_sec) " +
                    "VALUES (?, ?, ?, ?, ?)",
                    userId, guildId, masterUserId, (int)EGuildRole.Master, createdUnixSec);
            });
        }

        public async UniTask SaveGuildDeleteAsync(long userId, long guildId)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                // Delete the vault, applicants, members, then the guild — all WHERE user_id AND
                // guild_id. Order is not lock-sensitive here (single-save, single-connection), but
                // children-before-parent keeps it clean.
                conn.Execute(
                    "DELETE FROM guild_items WHERE user_id = ? AND guild_id = ?", userId, guildId);
                conn.Execute(
                    "DELETE FROM guild_applicants WHERE user_id = ? AND guild_id = ?", userId, guildId);
                conn.Execute(
                    "DELETE FROM guild_members WHERE user_id = ? AND guild_id = ?", userId, guildId);
                conn.Execute(
                    "DELETE FROM guilds WHERE user_id = ? AND guild_id = ?", userId, guildId);
            });
        }

        public async UniTask SaveGuildSetEmblemAsync(long userId, long guildId, int emblemNo)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                conn.Execute(
                    "UPDATE guilds SET emblem_no = ? WHERE user_id = ? AND guild_id = ?",
                    emblemNo, userId, guildId);
            });
        }

        public async UniTask SaveGuildSetNoticeAsync(long userId, long guildId, string notice)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                conn.Execute(
                    "UPDATE guilds SET notice = ? WHERE user_id = ? AND guild_id = ?",
                    notice, userId, guildId);
            });
        }

        public async UniTask SaveGuildStorageDepositAsync(
            long userId, long guildId, int itemNo, long amount)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                // items (lock 8): consume from the warehouse stack.
                itemDb.DeductStack(conn, userId, itemNo, amount);

                // guild_items (lock 23): UPSERT amount += `amount` (a new slot inserts, an existing
                // slot tops up). The slot-cap gate ran handler-side before the tx.
                conn.Execute(
                    "INSERT INTO guild_items (user_id, guild_id, item_no, amount) VALUES (?, ?, ?, ?) " +
                    "ON CONFLICT(user_id, guild_id, item_no) DO UPDATE SET amount = amount + excluded.amount",
                    userId, guildId, itemNo, amount);
            });
        }

        public async UniTask<List<ItemRow>> SaveGuildStorageWithdrawAsync(
            long userId, long guildId, int itemNo, long amount, ICmsProvider cms)
        {
            List<ItemRow> granted = null;
            await backend.Db.RunInTransactionAsync(conn =>
            {
                // items (lock 8): grant the withdrawn goods through the SHARED grant pipeline (the
                // DB->DB edge, inside this tx). Returns the affected row's post-state.
                granted = itemDb.GrantAttachments(
                    conn, userId, new Dictionary<int, long> { { itemNo, amount } }, cms, null);

                // guild_items (lock 23): guarded decrement (the concurrency backstop — a lost race
                // matches 0 rows and rolls the tx back rather than driving the stack negative), then
                // drop a row reduced to exactly 0.
                conn.Execute(
                    "UPDATE guild_items SET amount = amount - ? " +
                    "WHERE user_id = ? AND guild_id = ? AND item_no = ? AND amount >= ?",
                    amount, userId, guildId, itemNo, amount);
                conn.Execute(
                    "DELETE FROM guild_items WHERE user_id = ? AND guild_id = ? AND item_no = ? AND amount <= 0",
                    userId, guildId, itemNo);
            });
            return granted;
        }
    }
}
#endif
