#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #12 — rename every `*_us` timestamp column to `*_unix_sec`, a pure
    // identifier rename mirroring the codebase-wide `us` → `unix_sec` term change (the
    // `_us` token read like micro/milli-seconds; `_unix_sec` is unambiguous unix epoch
    // seconds). The stored VALUES are unchanged — every column already held unix seconds,
    // so no transform/backfill: a RENAME COLUMN copies the values verbatim.
    //
    // Native RENAME COLUMN per column (same mechanism as Migration_0007), not the 12-step
    // rebuild: a pure rename preserves each table's type/affinity/DEFAULT/NULLability/FK/
    // index shape automatically. A fresh DB creates the `_us` columns in 0001/0006/0010
    // then renames them here; an existing DB renames in place. Both converge to identical
    // `_unix_sec` columns — existing dev saves are preserved (not dropped).
    //
    // The shipped migrations 0001/0006/0010 keep `_us` in their frozen `Up` bodies (never
    // edit a shipped migration's Up); the live column name after this migration is
    // `_unix_sec`. That `_us` survives ONLY inside the frozen migration history — a
    // deliberate, documented consequence of forward-only immutability.
    //
    // NOTE: the proto/wire field `inn_updated_sec` (a `_sec`, not a `_us`) is intentionally
    // NOT renamed; only the localbackend SQLite column `ports.inn_updated_us` (a real `_us`)
    // moves here.
    public sealed class Migration_0012_RenameUsToUnixSec : ISaveMigration
    {
        public string Id => "20260625120000-rename_us_to_unix_sec";

        public string Up =>
            @"ALTER TABLE fleets RENAME COLUMN move_start_us TO move_start_unix_sec;
              ALTER TABLE facilities RENAME COLUMN producing_start_us TO producing_start_unix_sec;
              ALTER TABLE mails RENAME COLUMN created_us TO created_unix_sec;
              ALTER TABLE mails RENAME COLUMN read_us TO read_unix_sec;
              ALTER TABLE mails RENAME COLUMN expire_us TO expire_unix_sec;
              ALTER TABLE ports RENAME COLUMN inn_updated_us TO inn_updated_unix_sec;";

        // Dev/test only — never run by the forward-only runtime migrator.
        public string Down =>
            @"ALTER TABLE fleets RENAME COLUMN move_start_unix_sec TO move_start_us;
              ALTER TABLE facilities RENAME COLUMN producing_start_unix_sec TO producing_start_us;
              ALTER TABLE mails RENAME COLUMN created_unix_sec TO created_us;
              ALTER TABLE mails RENAME COLUMN read_unix_sec TO read_us;
              ALTER TABLE mails RENAME COLUMN expire_unix_sec TO expire_us;
              ALTER TABLE ports RENAME COLUMN inn_updated_unix_sec TO inn_updated_us;";
    }
}
#endif
