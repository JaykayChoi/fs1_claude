#if FS1_INCLUDE_LOCALBACKEND
using FS1.Cms;
using SQLite;

namespace FS1.Backend.Local
{
    // Part D — the users.level WRITE-ONLY SHADOW helper (the localbackend mirror of the go server's
    // centralized-detection / per-route-write split). users.level is a denormalized copy of the user
    // level that the go server keeps on its users row; gameplay NEVER reads it back (the level is
    // still derived on demand from the Exp item via CmsEx.UserLevelFromExp), so this exists only for
    // go↔localbackend schema parity.
    //
    // The split (mirrors go: witem.UserLevelDeltaFromDiff detects, the route's Save* writes):
    //   - DETECTION is centralized HERE (DeltaFromGrant) — every localbackend Exp-granting site
    //     (facility production settlement, cheat item, mail receive) calls it, so a future grant site
    //     is covered by using the one helper. It reads the CURRENT owned Exp from the Secure* item
    //     MODEL (the authority, never the display Store) and MUST run PRE-apply (before the grant
    //     mirrors into LocalItemModel), or the "old" total is already the post-grant amount.
    //   - The WRITE threads per tx-owning SaveXxxAsync (WriteInTransaction) — there is no single
    //     in-tx item funnel on the localbackend, so the write commits inside each grant's own tx
    //     (same-tx correctness, exactly like the go per-route Save*). The post-commit ApplyGranted*
    //     funnel must NOT host it (it runs after the tx).
    public static class LocalUserLevel
    {
        // Computes whether an Exp-item grant of `pendingExpDelta` crosses a UserLevel threshold.
        // Reads the pre-grant owned Exp from the Secure* item model — call PRE-apply. Returns
        // (newLevel, changed): changed == false (newLevel == 0) when the Exp item is undefined
        // (CmsEx.ExpItemNo == 0), the delta is 0, or the level is unchanged.
        public static (int newLevel, bool changed) DeltaFromGrant(
            LocalItemModel itemModel, long pendingExpDelta)
        {
            int expItemNo = CmsEx.ExpItemNo;
            if (expItemNo == 0)
            {
                return (0, false);
            }
            return DeltaFromGrant(itemModel.OwnedAmount(expItemNo), pendingExpDelta);
        }

        // Value overload for callers that reach the Exp model through another seam (the mail backend
        // reads it via LocalItemWorld.OwnedAmount). `currentOwnedExp` is the pre-grant owned Exp
        // amount (the Secure* authority). Same PRE-apply requirement + return semantics.
        public static (int newLevel, bool changed) DeltaFromGrant(
            long currentOwnedExp, long pendingExpDelta)
        {
            if (CmsEx.ExpItemNo == 0 || pendingExpDelta == 0)
            {
                return (0, false);
            }

            int oldLevel = CmsEx.UserLevelFromExp(currentOwnedExp);
            int newLevel = CmsEx.UserLevelFromExp(currentOwnedExp + pendingExpDelta);
            if (oldLevel == newLevel)
            {
                return (0, false);
            }
            return (newLevel, true);
        }

        // Emits `UPDATE users SET level = ?` on the CALLER's conn when newLevel != null (the WRITE
        // half — called INSIDE the grant tx alongside the domain's own writes, so users.level commits
        // atomically with the Exp grant). null = no level change → no-op. Synchronous conn.* only
        // (never opens its own tx). Mirrors LocalTrackDatabase.UpsertInTransaction's threading.
        public static void WriteInTransaction(SQLiteConnection conn, long userId, int? newLevel)
        {
            if (newLevel.HasValue)
            {
                conn.Execute(
                    "UPDATE users SET level = ? WHERE user_id = ?",
                    newLevel.Value, userId);
            }
        }
    }
}
#endif
