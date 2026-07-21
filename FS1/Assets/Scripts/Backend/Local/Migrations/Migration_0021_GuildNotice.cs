#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #21 — the guild notice (공지, B1) column on the localbackend guilds table, mirroring
    // the go migration 20260719120000-add-guild-notice.sql (ALTER guilds ADD notice). TEXT NOT NULL
    // DEFAULT '' so every existing save's guild reads a clear notice with no backfill. Edited by the
    // manager via IGuildBackend.SetNoticeAsync; length-capped at LocalGuildWorld.GuildNoticeMaxLength.
    public sealed class Migration_0021_GuildNotice : ISaveMigration
    {
        public string Id => "20260719120000-guild-notice";

        public string Up =>
            "ALTER TABLE guilds ADD COLUMN notice TEXT NOT NULL DEFAULT '';";

        // Dev/test only — never run by the forward-only runtime migrator.
        public string Down =>
            "ALTER TABLE guilds DROP COLUMN notice;";
    }
}
#endif
