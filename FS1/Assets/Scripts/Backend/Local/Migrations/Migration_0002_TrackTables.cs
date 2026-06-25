#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #2 — Track domain tables (main quest + play tracks), the localbackend mirror of
    // the server's `main_quests` / `play_tracks` MySQL tables (MYSQL_SCHEMA.md).
    //
    //   - main_quests: SINGLE row per user (PK = user_id, the server's PK shape) holding the
    //     current main quest progress {main_quest_no, count, rewarded}. NO seed row at New
    //     Game — the lazy-default rule (server R1 parity): a rowless user means "quest 1,
    //     count 0, not rewarded" in memory, and the first accumulation upsert is the first
    //     DB write. SeedDefaults is therefore intentionally absent for this domain.
    //   - play_tracks: SINGLE row per user (PK = user_id) holding the pre-accumulation
    //     counters as one JSON object (key "trackingType:cond1:cond2" -> count), mirroring
    //     the server's single-JSON-column `data` design. DEFAULT '{}' so a future
    //     non-track INSERT could omit it safely; in practice the row is created by the
    //     first accumulation upsert (same lazy rule).
    //
    // Localbackend persists track changes in the SAME tx as the granting domain's own rows
    // (R2 localbackend variant — no session flush loop exists in localbackend), via
    // LocalTrackDatabase.UpsertInTransaction on the domain tx's conn.
    public sealed class Migration_0002_TrackTables : ISaveMigration
    {
        public string Id => "20260606220000-track_tables";

        public string Up =>
            @"CREATE TABLE main_quests (
                user_id INTEGER PRIMARY KEY REFERENCES users(user_id) ON DELETE CASCADE,
                main_quest_no INTEGER NOT NULL,
                count INTEGER NOT NULL DEFAULT 0,
                rewarded INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE play_tracks (
                user_id INTEGER PRIMARY KEY REFERENCES users(user_id) ON DELETE CASCADE,
                data TEXT NOT NULL DEFAULT '{}'
            );";

        // Dev/test only — never run by the forward-only runtime migrator.
        public string Down =>
            @"DROP TABLE IF EXISTS play_tracks;
            DROP TABLE IF EXISTS main_quests;";
    }
}
#endif
