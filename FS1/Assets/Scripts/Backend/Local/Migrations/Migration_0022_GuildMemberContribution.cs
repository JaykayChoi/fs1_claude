#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #22 — the guild member contribution (기여도, B5) column, mirroring the go migration
    // 20260719140000-add-guild-member-contribution.sql. Display/sort only — there is no accrual source
    // yet (like guilds.exp), so it stays 0. INTEGER (SQLite 64-bit) to match the go BIGINT.
    public sealed class Migration_0022_GuildMemberContribution : ISaveMigration
    {
        public string Id => "20260719140000-guild-member-contribution";

        public string Up =>
            "ALTER TABLE guild_members ADD COLUMN contribution INTEGER NOT NULL DEFAULT 0;";

        // Dev/test only — never run by the forward-only runtime migrator.
        public string Down =>
            "ALTER TABLE guild_members DROP COLUMN contribution;";
    }
}
#endif
