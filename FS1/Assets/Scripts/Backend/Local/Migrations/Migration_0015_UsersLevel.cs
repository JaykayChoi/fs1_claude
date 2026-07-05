#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #15 — the users.level WRITE-ONLY SHADOW column (localbackend mirror of the go
    // MySQL `users.level INT NOT NULL DEFAULT 1`). Whenever an Exp-item grant crosses a
    // UserLevel threshold, the grant's tx-owning SaveXxxAsync writes the new
    // CmsEx.UserLevelFromExp(totalExp) here IN THE SAME transaction (Part D — detection is
    // centralized in LocalUserLevel.DeltaFromGrant, the write threads per persist method).
    //
    // It is a WRITE-ONLY shadow: gameplay NEVER reads it back — the user level is still derived
    // on demand from the Exp item's owned amount (CmsEx.UserLevelFromExp). The column exists only
    // so the localbackend save carries the same denormalized level the go server persists (schema
    // parity + future queryability). DEFAULT 1 matches the go MySQL default (F7) — the value is
    // functionally irrelevant since nothing reads it, but matching avoids a SQLITE↔MYSQL
    // discrepancy. Additive ALTER, DEFAULT 1, no backfill.
    public sealed class Migration_0015_UsersLevel : ISaveMigration
    {
        public string Id => "20260705120100-users_level";

        public string Up =>
            @"ALTER TABLE users ADD COLUMN level INTEGER NOT NULL DEFAULT 1;";

        // Dev/test only — never run by the forward-only runtime migrator.
        public string Down =>
            @"ALTER TABLE users DROP COLUMN level;";
    }
}
#endif
