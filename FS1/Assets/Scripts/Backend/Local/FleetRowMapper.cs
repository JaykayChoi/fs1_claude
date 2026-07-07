#if FS1_INCLUDE_LOCALBACKEND
using FS1.Core.Base;
using SQLite;

namespace FS1.Backend.Local
{
    // sqlite-net maps query results onto a plain class with a parameterless ctor
    // and settable properties. The L2C Fleet DTO uses wrapper structs
    // (DefaultFleetNo/I64Id) that sqlite-net cannot map directly (no parameterless
    // mapping for readonly structs), so this POCO uses primitive columns only and
    // FleetModelEntry/the model convert to the wrappers. Same approach as ItemRow /
    // CrewRow / SaveFileRow.
    //
    // move_start_unix_sec is `long?` (nullable): it is a unix-SECONDS timestamp (the `_unix_sec`
    // suffix means u(nix) s(econds), per SQLITE_SCHEMA.md Conventions — never
    // microseconds), and a localbackend fleet is a stationary at-rest snapshot whose row
    // carries SQL NULL for it (a new save never stamps a move-start). sqlite-net maps a
    // nullable INTEGER column onto a `long?` field, so NULL round-trips as null rather
    // than collapsing to 0.
    //
    // cargo is the JSON cargo manifest column (string, nullable): the localbackend mirror of
    // the server's `fleets.cargo` JSON, parsed into the Fleet DTO Cargos at wire-build
    // time. A NULL / empty / "[]" column is an empty cargo list. It is a load/persist
    // passthrough only (no localbackend cargo consumer or mutation), so the model carries the
    // raw string verbatim and the wire emit parses it.
    //
    // public (not internal) because it crosses public boundaries:
    // ILocalFleetDatabase.GetActiveSaveFleetRowsAsync returns List<FleetRow> and
    // LocalFleetModel.LoadFrom takes IEnumerable<FleetRow>, so the row must be at least
    // as accessible as those members (same reason ItemRow / CrewRow are public). Still a
    // plain settable POCO — sqlite-net maps onto it.
    // sqlite-net maps query results onto a plain class with a parameterless ctor and settable
    // properties. The L2C Ship DTO uses wrapper structs (ShipId/ShipNo/CrewNo) that sqlite-net
    // cannot map directly, so this POCO uses primitive columns only and ShipModelEntry/the
    // model convert to the wrappers. Same approach as ItemRow / CrewRow / FleetRow / FacilityRow.
    // Ships ride the fleet domain (no standalone ship row file), so the row lives here.
    //
    // ship_id is `long` here: SQLite stores INTEGER as signed 64-bit and sqlite-net
    // binds/reads ulong as long, so the ShipId(ulong) bit pattern round-trips through long
    // (same signedness handling as FacilityRow.FacilityId).
    //
    // There is NO roster column: a ship's assigned crews are DERIVED from the crews table
    // (crews.assigned_id == ship_id, ordered by ship_cabin_idx) — never persisted on the ship
    // row (the single-source-of-truth rule the re-homing established).
    public sealed class ShipRow
    {
        [Column("user_id")]
        public long UserId { get; set; }

        [Column("ship_id")]
        public long ShipId { get; set; }

        [Column("ship_no")]
        public int ShipNo { get; set; }

        [Column("fleet_idx")]
        public int FleetIdx { get; set; }

        [Column("fleet_formation_idx")]
        public int FleetFormationIdx { get; set; }
    }

    public sealed class FleetRow
    {
        [Column("user_id")]
        public long UserId { get; set; }

        [Column("fleet_idx")]
        public int FleetIdx { get; set; }

        [Column("pos_x")]
        public int PosX { get; set; }

        [Column("pos_y")]
        public int PosY { get; set; }

        [Column("target_pos_x")]
        public int TargetPosX { get; set; }

        [Column("target_pos_y")]
        public int TargetPosY { get; set; }

        // Nullable: sqlite-net maps a nullable INTEGER column to long?. NULL means the
        // localbackend fleet has no recorded move-start (it is at rest); the model carries the
        // null through and ToStatusDtos emits 0 for it.
        [Column("move_start_unix_sec")]
        public long? MoveStartUnixSec { get; set; }

        // The JSON cargo manifest, or NULL/empty for a fleet with no cargo. Carried
        // verbatim onto the model entry (Cargo) and parsed into the Fleet DTO Cargos at
        // wire-build time — a load/persist passthrough (no localbackend cargo consumer).
        [Column("cargo")]
        public string Cargo { get; set; }
    }

    // Converts a primitive FleetRow into the in-memory authoritative model entry
    // (LocalFleetModel). Like the Item mapper, the cheat-relevant numerics are wrapped:
    // the 4 positions (pos_x/pos_y/target_pos_x/target_pos_y) are a RAM scanner's target
    // (a fleet's map coordinates), so each is cast IN through (SecureInt) — which also
    // guarantees the Secure* fields are never left `default` (default(SecureInt)
    // deobfuscates to a plaintext 0). move_start_unix_sec is wrapped in SecureLong (the
    // anti-cheat-relevant move-start the full-parity localbackend Arrive gates on), preserving
    // NULL for at-rest fleets. fleet_idx is the fleet identity (not an economy value), so
    // it carries over PLAIN.
    //
    // There is no public Map(FleetRow) -> Fleet DTO form (the Item mapper has one only
    // because LocalItemDatabase exposes a DTO-form query): the fleet DTO is built inline
    // in LocalFleetModel.ToDto/ToStatusDtos and ILocalFleetDatabase exposes raw rows only,
    // so a separate Map would be dead code.
    internal static class FleetRowMapper
    {
        // Restores a row into the in-memory authoritative model entry (LocalFleetModel).
        // The 4 positions are obfuscated (cast IN through (SecureInt)); move_start_unix_sec is
        // wrapped in SecureLong only when non-NULL (a NULL row value stays a null
        // SecureLong? — never `(SecureLong)default`, which would deobfuscate to plaintext 0
        // and falsely read as a real move-start). fleet_idx stays plain. Only the
        // same-assembly LocalFleetModel.LoadFrom calls it, so it stays internal
        // (FleetModelEntry is an internal model-only type).
        internal static FleetModelEntry MapToModel(FleetRow row)
        {
            return new FleetModelEntry
            {
                FleetIdx = row.FleetIdx,
                PosX = (SecureInt)row.PosX,
                PosY = (SecureInt)row.PosY,
                TargetPosX = (SecureInt)row.TargetPosX,
                TargetPosY = (SecureInt)row.TargetPosY,
                MoveStartUnixSec = row.MoveStartUnixSec.HasValue
                    ? (SecureLong)row.MoveStartUnixSec.Value
                    : (SecureLong?)null,
                // Cargo is a plain JSON passthrough (no cheat-relevant economy value is
                // mutated in localbackend), carried verbatim and parsed at wire-build time.
                Cargo = row.Cargo,
            };
        }

        // Converts a primitive ShipRow into the in-memory authoritative ship entry (held on
        // LocalFleetModel — ships ride the fleet domain). Everything maps PLAIN (no Secure*):
        // ship_id / ship_no are identity/type, fleet_idx AND fleet_formation_idx are slot
        // pointers/indices (not an amount/cap/level — the same pointer/slot rationale as
        // crews.assigned_id). AssignedCrewNos starts null — it is the DERIVED roster
        // LocalAssignmentRebuilder fills from the crew model. Overloads MapToModel(FleetRow) by
        // parameter type.
        internal static ShipModelEntry MapToModel(ShipRow row)
        {
            return new ShipModelEntry
            {
                ShipId = row.ShipId,
                ShipNo = row.ShipNo,
                FleetIdx = row.FleetIdx,
                FleetFormationIdx = row.FleetFormationIdx,
                AssignedCrewNos = null,
            };
        }
    }
}
#endif
