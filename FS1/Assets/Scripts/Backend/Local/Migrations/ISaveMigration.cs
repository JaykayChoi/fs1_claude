#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // One forward schema/data migration for the per-user encrypted save DB.
    //
    // This mirrors the go server's sql-migrate model (see go/mig): a `migrations`
    // tracking table records which ids have been applied, and the runtime applies
    // any embedded migration not yet recorded. The differences from the server:
    //   - source is C#-EMBEDDED (this object), not a loose .sql file on disk — so it
    //     ships compiled in the binary (no Addressables/Resources timing dependency
    //     at the very-early open, and harder to tamper than a loose file), and
    //   - it runs AUTOMATICALLY and FORWARD-ONLY at open time, not via an operator CLI.
    //
    // Id: a timestamp-prefixed string ("20260531120000-initial_schema"). Ids sort
    // chronologically by ordinal string compare and MUST be unique and strictly
    // ascending across the registry (SaveMigrations.ValidateRegistry enforces this).
    // The id — NOT the SQL — is the identity recorded in the `migrations` table, so a
    // shipped migration's Id and Up MUST never be edited after release (that would
    // diverge already-migrated players from fresh ones with no way to detect it). Add
    // a NEW migration instead.
    //
    // Up: the forward SQL. MAY contain multiple ';'-terminated statements — the runner
    // splits them via SaveMigrationSql.Split and executes one at a time, because this
    // sqlite-net build's Execute prepares only the FIRST statement of a string.
    // CONSTRAINT: no ';' inside a trigger body or string literal (the splitter is a
    // naive ';' splitter; current migrations are plain DDL and comply). If a future
    // migration needs one, replace Split with a statement-aware splitter.
    //
    // Down: the reverse SQL. Authored for DEV / TEST / local-reset parity only — the
    // runtime migrator is forward-only and NEVER runs Down on a player's machine
    // (rolling a player's save back to an older schema is data loss).
    public interface ISaveMigration
    {
        string Id { get; }

        string Up { get; }

        string Down { get; }
    }
}
#endif
