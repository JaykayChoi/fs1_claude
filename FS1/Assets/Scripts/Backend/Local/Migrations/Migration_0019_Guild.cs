#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #19 — the localbackend guild (길드) tables, mirroring the go server's guild schema
    // (go migrations create-guilds-tables.sql): guilds / guild_members / guild_applicants /
    // guild_items. The go tables are GLOBAL (PK = guild_id, server_id-scoped); the localbackend
    // tables are per-save, so — the localbackend invariant — every table adds a user_id partition
    // key with FK -> users(user_id) ON DELETE CASCADE, and user_id is part of every PK.
    //
    // 64-bit width (R-1): guild_id is INTEGER (SQLite 64-bit) to match the go BIGINT / uint64 guild
    // id. member_user_id / applicant_user_id / master_user_id mirror the 32-bit go user id but are
    // stored as INTEGER (SQLite has one integer type); the C# model reads them as long/UserId.
    //
    // *_unix_sec columns are unix SECONDS verbatim (never *1e6), matching the go *_dt DATETIMEs
    // surfaced on the wire as *_unix_sec.
    //
    // Single-player shape (SF-3): the localbackend degrades the multi-user social ops to no-op
    // success, so in practice guild_members ever holds exactly ONE row (the save's own user, as
    // master) and guild_applicants stays EMPTY. Both tables are still created for go schema-parity
    // and forward-consistency (a future co-op mode would populate them). guild_items is the real
    // working table — the shared vault the deposit/withdraw ops read and write.
    public sealed class Migration_0019_Guild : ISaveMigration
    {
        public string Id => "20260715000000-guild";

        public string Up =>
            @"CREATE TABLE guilds (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    guild_id INTEGER NOT NULL,
    server_id INTEGER NOT NULL DEFAULT 1,
    master_user_id INTEGER NOT NULL,
    name TEXT NOT NULL,
    join_policy INTEGER NOT NULL DEFAULT 0,
    exp INTEGER NOT NULL DEFAULT 0,
    emblem_no INTEGER NOT NULL DEFAULT 1,
    created_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, guild_id)
);
CREATE INDEX idx_guilds_user_id ON guilds(user_id);
CREATE TABLE guild_members (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    guild_id INTEGER NOT NULL,
    member_user_id INTEGER NOT NULL,
    role INTEGER NOT NULL,
    joined_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, member_user_id)
);
CREATE INDEX idx_guild_members_user_id ON guild_members(user_id);
CREATE TABLE guild_applicants (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    guild_id INTEGER NOT NULL,
    applicant_user_id INTEGER NOT NULL,
    applied_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, applicant_user_id)
);
CREATE INDEX idx_guild_applicants_user_id ON guild_applicants(user_id);
CREATE TABLE guild_items (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    guild_id INTEGER NOT NULL,
    item_no INTEGER NOT NULL,
    amount INTEGER NOT NULL,
    PRIMARY KEY (user_id, guild_id, item_no)
);
CREATE INDEX idx_guild_items_user_id ON guild_items(user_id);";

        // Dev/test only — never run by the forward-only runtime migrator.
        public string Down =>
            @"DROP TABLE guild_items;
DROP TABLE guild_applicants;
DROP TABLE guild_members;
DROP TABLE guilds;";
    }
}
#endif
