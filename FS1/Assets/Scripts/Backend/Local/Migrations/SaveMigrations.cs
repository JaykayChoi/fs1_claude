#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;

namespace FS1.Backend.Local
{
    // The ordered registry of every embedded save-DB migration. This is the single
    // source of truth for the schema — there is no EnsureSchemaAsync; a fresh DB
    // replays this chain from the start, and an existing DB applies only the ids it
    // has not recorded in its `migrations` table.
    //
    // ORDER MATTERS: All must be in strictly-ascending Id order. The static ctor runs
    // ValidateRegistry() the first time the type is touched (before any migration can
    // execute), so a malformed registry fails the editor/build immediately rather than
    // silently mis-applying. This is the structural guard that makes hand-authoring
    // safe without a `mig new` scaffolding tool.
    public static class SaveMigrations
    {
        // Append new migrations here, in ascending Id order. NEVER edit a shipped
        // migration's Id or Up (it would diverge already-migrated players from fresh
        // ones with no way to detect it) — add a new one instead.
        // Single-entry chain: the pre-release rewrite collapsed the original three
        // migrations into the rewritten 0001 (see its file comment). Validate allows a
        // single-entry chain (it only enforces non-empty/unique/ascending ids).
        public static readonly IReadOnlyList<ISaveMigration> All = new ISaveMigration[]
        {
            new Migration_0001_InitialSchema(),
            new Migration_0002_TrackTables(),
            new Migration_0003_MainQuestState(),
            new Migration_0004_FleetCargo(),
            new Migration_0005_CrewAssignmentAndShips(),
            new Migration_0006_DropFacilityAssignedCrewNo(),
            new Migration_0007_RenameFacilityProductionNo(),
            new Migration_0008_FacilityProducedProductionNo(),
            new Migration_0009_ItemAverageCost(),
            new Migration_0010_PortsAndCrewUnhired(),
            new Migration_0011_PortInnHiredFlags(),
            new Migration_0012_RenameUsToUnixSec(),
            new Migration_0013_TradePricePercentRedisTable(),
            new Migration_0014_Shipyards(),
            new Migration_0015_UsersLevel(),
            new Migration_0016_ShipFleetFormationIdx(),
            new Migration_0017_Auctions(),
            new Migration_0018_AuctionSellerName(),
            new Migration_0019_Guild(),
            new Migration_0020_Friend(),
            new Migration_0021_GuildNotice(),
            new Migration_0022_GuildMemberContribution(),
        };

        static SaveMigrations()
        {
            Validate(All);
        }

        // Throws if the list is not a valid migration chain: any null entry, any
        // null/empty Id, a duplicate Id, or ids not in strictly-ascending ordinal
        // order. Ordinal compare matches the timestamp-prefixed id sort the runner
        // relies on. Public so the editor test runner (a separate assembly that cannot
        // see internals) can assert it rejects malformed lists without mutating the
        // real registry.
        public static void Validate(IReadOnlyList<ISaveMigration> migrations)
        {
            if (migrations == null)
            {
                throw new System.InvalidOperationException(
                    "SaveMigrations registry is null.");
            }

            string previousId = null;
            for (int i = 0; i < migrations.Count; i++)
            {
                ISaveMigration migration = migrations[i];
                if (migration == null)
                {
                    throw new System.InvalidOperationException(
                        $"SaveMigrations[{i}] is null.");
                }
                if (string.IsNullOrEmpty(migration.Id))
                {
                    throw new System.InvalidOperationException(
                        $"SaveMigrations[{i}] has a null/empty Id.");
                }
                if (previousId != null)
                {
                    int order = string.CompareOrdinal(previousId, migration.Id);
                    if (order == 0)
                    {
                        throw new System.InvalidOperationException(
                            $"SaveMigrations has a duplicate Id '{migration.Id}'.");
                    }
                    if (order > 0)
                    {
                        throw new System.InvalidOperationException(
                            $"SaveMigrations ids are not in ascending order: " +
                            $"'{previousId}' precedes '{migration.Id}'.");
                    }
                }
                previousId = migration.Id;
            }
        }
    }
}
#endif
