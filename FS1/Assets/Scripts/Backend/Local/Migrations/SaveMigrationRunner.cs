#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using SQLite;
using UnityEngine;

namespace FS1.Backend.Local
{
    // The forward-only runtime migration runner — the C# equivalent of `go/mig`'s
    // `sql-migrate up`, run automatically at DB open instead of by an operator CLI.
    //
    // Split into PlanAsync (decide what to do) and ApplyAsync (do it) so LocalBackend
    // can take its rolling pre-migration `.premig` snapshot BETWEEN them (only when
    // something will actually be applied) — the snapshot needs LocalBackend's file
    // paths / key / pool-reset, which live there, while the SQL lives here.
    //
    // Safety contract (enforced by LocalBackend's open-flow, see EnsureOpenLockedAsync):
    //   - TooNew (an applied id this binary does not know) → PlanAsync flags it; the
    //     caller REFUSES and touches nothing. Never a migration, never a wipe.
    //   - ApplyAsync runs the WHOLE pending chain in ONE transaction. A throw rolls the
    //     transaction back (RunInTransactionAsync) and propagates — the caller treats
    //     that as "refuse + preserve", NEVER as corruption-to-recreate.
    public static class SaveMigrationRunner
    {
        // The only unconditionally-bootstrapped table: the applied-migration ledger.
        private const string MigrationsTableDdl =
            "CREATE TABLE IF NOT EXISTS migrations (" +
            "    id TEXT PRIMARY KEY," +
            "    applied_at INTEGER NOT NULL" +
            ");";

        // Outcome of PlanAsync: either the DB is too new (an applied id we don't ship),
        // or there is a (possibly empty) ordered list of migrations to apply.
        public sealed class MigrationPlan
        {
            public bool TooNew { get; }

            public IReadOnlyList<ISaveMigration> Pending { get; }

            private MigrationPlan(bool tooNew, IReadOnlyList<ISaveMigration> pending)
            {
                TooNew = tooNew;
                Pending = pending;
            }

            public static MigrationPlan NewerThanClient()
            {
                return new MigrationPlan(true, System.Array.Empty<ISaveMigration>());
            }

            public static MigrationPlan ToApply(IReadOnlyList<ISaveMigration> pending)
            {
                return new MigrationPlan(false, pending);
            }
        }

        // Ensures the `migrations` ledger exists, then compares the recorded ids to the
        // embedded registry:
        //   - any recorded id NOT in the registry → the DB was written by a NEWER client
        //     → TooNew (the caller refuses, file untouched).
        //   - otherwise → the registry entries not yet recorded, in ascending order.
        public static async UniTask<MigrationPlan> PlanAsync(SQLiteAsyncConnection db)
        {
            await db.ExecuteAsync(MigrationsTableDdl);

            List<string> appliedList = await db.QueryScalarsAsync<string>(
                "SELECT id FROM migrations;");
            var applied = new HashSet<string>(appliedList);

            var embedded = new HashSet<string>();
            foreach (ISaveMigration migration in SaveMigrations.All)
            {
                embedded.Add(migration.Id);
            }

            // TooNew: the ledger contains an id this build does not ship. Because ids
            // are timestamp-prefixed and a newer client's migration file literally does
            // not exist in this (older) binary, this detects "made by a newer version"
            // with no integer version to compare.
            foreach (string appliedId in applied)
            {
                if (!embedded.Contains(appliedId))
                {
                    Debug.LogWarning(
                        $"[SaveMigrationRunner] DB has applied migration '{appliedId}' " +
                        "which this client does not know — treating as newer-than-client.");
                    return MigrationPlan.NewerThanClient();
                }
            }

            var pending = new List<ISaveMigration>();
            foreach (ISaveMigration migration in SaveMigrations.All)
            {
                if (!applied.Contains(migration.Id))
                {
                    pending.Add(migration);
                }
            }

            return MigrationPlan.ToApply(pending);
        }

        // Applies the pending chain in ONE transaction and records each id. FK
        // enforcement is toggled OFF/ON OUTSIDE the transaction (PRAGMA foreign_keys is
        // a no-op inside a transaction) so the 12-step table rebuilds future migrations
        // use are safe; foreign_key_check runs INSIDE the tx and throws on any violation
        // (the throw rolls the whole chain back). WAL is checkpointed afterward so the
        // main file is self-contained for the subsequent .bak snapshot.
        //
        // The FK re-enable is in a finally: the connection pool is a single shared
        // static, so a thrown migration that skipped `foreign_keys = ON` would leave
        // CASCADEs disabled on the pooled connection for later operations.
        public static async UniTask ApplyAsync(
            SQLiteAsyncConnection db, IReadOnlyList<ISaveMigration> pending)
        {
            if (pending == null || pending.Count == 0)
            {
                return;
            }

            long now = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            await db.ExecuteAsync("PRAGMA foreign_keys = OFF;");
            try
            {
                await db.RunInTransactionAsync(conn =>
                {
                    foreach (ISaveMigration migration in pending)
                    {
                        List<string> statements = SaveMigrationSql.Split(migration.Up);
                        if (statements.Count == 0)
                        {
                            throw new System.InvalidOperationException(
                                $"Migration '{migration.Id}' has no executable Up statements.");
                        }
                        foreach (string statement in statements)
                        {
                            conn.Execute(statement);
                        }
                        conn.Execute(
                            "INSERT INTO migrations (id, applied_at) VALUES (?, ?);",
                            migration.Id, now);
                        Debug.Log(
                            $"[SaveMigrationRunner] applied {migration.Id} " +
                            $"({statements.Count} statement(s)).");
                    }

                    // Verify referential integrity AFTER the chain, inside the tx, so a
                    // violation rolls everything back. foreign_key_check returns a row
                    // PER violation (0 rows == clean); Query (not Execute) consumes rows.
                    List<FkViolationRow> violations =
                        conn.Query<FkViolationRow>("PRAGMA foreign_key_check;");
                    if (violations.Count != 0)
                    {
                        throw new System.InvalidOperationException(
                            $"foreign_key_check found {violations.Count} violation(s) " +
                            "after migration; rolling back.");
                    }
                });
            }
            finally
            {
                // ALWAYS re-enable, even if the chain threw — the pooled connection
                // would otherwise keep FK enforcement off for subsequent operations.
                await db.ExecuteAsync("PRAGMA foreign_keys = ON;");
            }

            // Fold the WAL back into the main file so the subsequent .bak snapshot is
            // complete. Returns a row → ExecuteScalar (same reason as BackupVerifiedAsync).
            await db.ExecuteScalarAsync<int>("PRAGMA wal_checkpoint(TRUNCATE);");
        }

        // Minimal POCO for consuming PRAGMA foreign_key_check rows. Only the row COUNT
        // matters; the single mapped column keeps sqlite-net's mapper happy.
        private sealed class FkViolationRow
        {
            [Column("table")]
            public string Table { get; set; }
        }
    }
}
#endif
