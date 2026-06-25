#if FS1_INCLUDE_LOCALBACKEND
using FS1.Core.Base;
using SQLite;

namespace FS1.Backend.Local
{
    // sqlite-net maps query results onto a plain class with a parameterless ctor
    // and settable properties. The L2C Facility DTO uses wrapper structs
    // (FacilityId/FacilityNo/ProductionNo/I64Id/CrewNo) and a byte-backed enum
    // (EFacilityState) that sqlite-net cannot map directly (no parameterless mapping
    // for readonly structs), so this POCO uses primitive columns only and
    // FacilityModelEntry/the model convert to the wrappers. Same approach as ItemRow /
    // CrewRow / FleetRow / MailRow.
    //
    // facility_id is `long` here: SQLite stores INTEGER as signed 64-bit and sqlite-net
    // binds/reads ulong as long, so the FacilityId(ulong) bit pattern round-trips through
    // long (same signedness handling as ItemRow's item_id).
    //
    // producing_start_unix_sec is `long?` (nullable): it is a unix-seconds production-start
    // timestamp (matching go's facility.go ProducingStartTime.Unix()), and a facility that
    // is not producing carries SQL NULL for it. sqlite-net
    // maps a nullable INTEGER column onto a `long?` field, so NULL round-trips as null
    // rather than collapsing to 0 (same approach as FleetRow.MoveStartUnixSec).
    //
    // opt is the server's JSON options blob. The Facility DTO HAS an Opt field (Co_gen.cs),
    // so the model carries it (and this row exposes it) both for persistence faithfulness and
    // so LocalFacilityModel.ToDto can emit it — FacilityStore.PlacedStorageLevel parses
    // {"level":N} from it for the storage-capacity display.
    //
    // public (not internal) because it crosses public boundaries:
    // ILocalFacilityDatabase.GetActiveSaveFacilityRowsAsync returns List<FacilityRow> and
    // LocalFacilityModel.LoadFrom takes IEnumerable<FacilityRow>, so the row must be at
    // least as accessible as those members (same reason ItemRow / CrewRow / FleetRow /
    // MailRow are public). Still a plain settable POCO — sqlite-net maps onto it.
    public sealed class FacilityRow
    {
        [Column("user_id")]
        public long UserId { get; set; }

        [Column("facility_id")]
        public long FacilityId { get; set; }

        [Column("facility_no")]
        public int FacilityNo { get; set; }

        [Column("state")]
        public int State { get; set; }

        [Column("pos_x")]
        public int PosX { get; set; }

        [Column("pos_y")]
        public int PosY { get; set; }

        // A 0/1 cosmetic orientation flag the client renders as sprite flipX. PLAIN int
        // (not wrapped) — unlike pos_x/pos_y, it is NOT cheat-relevant economic state
        // (not an amount/level/resource), just a display orientation, so the in-memory
        // model holds it plain (see FacilityModelEntry.Direction). Column name `direction`.
        [Column("direction")]
        public int Direction { get; set; }

        [Column("production_no")]
        public int ProductionNo { get; set; }

        // The recipe (a production_no value, NOT an item_no) the accumulated produced_count
        // output belongs to. STICKY: it survives production_no → 0 (material-exhaust stop /
        // Keep) so getProducedItems can still grant the right products after the active recipe
        // stopped. Plain int like production_no (a recipe identity, not a cheat-relevant
        // amount). Column name `produced_production_no`.
        [Column("produced_production_no")]
        public int ProducedProductionNo { get; set; }

        [Column("produced_count")]
        public int ProducedCount { get; set; }

        // Nullable: sqlite-net maps a nullable INTEGER column to long?. NULL means the
        // facility has no recorded production-start (it is not producing); the model
        // carries the null through and ToStatusDtos emits 0 for it.
        [Column("producing_start_unix_sec")]
        public long? ProducingStartUnixSec { get; set; }

        // NOTE: there is NO assigned_crew_no column/property — the column was DROPPED
        // (Migration_0006, mirroring the server RDB drop). A facility's assigned crew
        // is a DERIVED memory view (FacilityModelEntry.AssignedCrewNo) rebuilt from the
        // crews table by LocalAssignmentRebuilder, never loaded or persisted here.

        // The server's JSON options blob. The Facility DTO HAS an Opt field (Co_gen.cs), so
        // the model carries it both for persistence faithfulness AND for emission —
        // FacilityStore.PlacedStorageLevel parses {"level":N} from it for the storage-capacity
        // display (top bar + 창고 popup).
        [Column("opt")]
        public string Opt { get; set; }
    }

    // Converts a primitive FacilityRow into the in-memory authoritative model entry
    // (LocalFacilityModel). Like the Item / Fleet mappers, the cheat-relevant numerics are
    // wrapped: state, pos_x, pos_y, and produced_count are a RAM scanner's target (a
    // facility's placement, production state, and produced amount), so each is cast IN
    // through (SecureInt) — which also guarantees those Secure* fields are never left
    // `default` (default(SecureInt) deobfuscates to a plaintext 0). facility_id /
    // facility_no / production_no / assigned_crew_no are identity/type values,
    // producing_start_unix_sec is a timestamp, direction is a cosmetic 0/1 flipX flag (NOT
    // cheat-relevant economic state), and opt is a JSON blob, so all of those carry
    // over PLAIN.
    //
    // There is no public Map(FacilityRow) -> Facility DTO form (the Item mapper has one
    // only because LocalItemDatabase exposes a DTO-form query): the facility DTO is built
    // inline in LocalFacilityModel.ToStatusDtos and ILocalFacilityDatabase exposes raw
    // rows only, so a separate Map would be dead code.
    internal static class FacilityRowMapper
    {
        // Restores a row into the in-memory authoritative model entry
        // (LocalFacilityModel). state / pos_x / pos_y / produced_count are cast IN through
        // (SecureInt); facility_id / facility_no / production_no / producing_start_unix_sec /
        // assigned_crew_no / direction / opt stay plain (direction is a cosmetic 0/1 flipX
        // flag, not a cheat-relevant numeric). Only the same-assembly
        // LocalFacilityModel.LoadFrom calls it, so it stays internal (FacilityModelEntry is
        // an internal model-only type).
        internal static FacilityModelEntry MapToModel(FacilityRow row)
        {
            return new FacilityModelEntry
            {
                FacilityId = row.FacilityId,
                FacilityNo = row.FacilityNo,
                State = (SecureInt)row.State,
                PosX = (SecureInt)row.PosX,
                PosY = (SecureInt)row.PosY,
                // PLAIN — direction is a cosmetic 0/1 flipX flag, not a cheat-relevant
                // numeric, so it carries over un-wrapped (no SecureInt).
                Direction = row.Direction,
                ProductionNo = row.ProductionNo,
                // PLAIN — produced_production_no is a recipe identity (production_no value),
                // not a cheat-relevant amount, so it carries over un-wrapped like ProductionNo.
                ProducedProductionNo = row.ProducedProductionNo,
                ProducedCount = (SecureInt)row.ProducedCount,
                ProducingStartUnixSec = row.ProducingStartUnixSec,
                // AssignedCrewNo deliberately NOT mapped (no DB column anymore) — it is
                // the DERIVED view LocalAssignmentRebuilder fills from the crew model
                // before any emission; a freshly mapped entry starts at 0 (unassigned).
                AssignedCrewNo = 0,
                Opt = row.Opt,
                // The cheat-relevant storage level parsed FROM opt ({"level":N}) — the SecureInt
                // mirror of the plaintext level the opt string (the persistence authority)
                // encodes. 0 for a non-storage / blank opt (mirrors go StorageLevel()==0).
                StorageLevel = (SecureInt)LocalFacilityModel.ParseStorageLevel(row.Opt),
            };
        }
    }
}
#endif
