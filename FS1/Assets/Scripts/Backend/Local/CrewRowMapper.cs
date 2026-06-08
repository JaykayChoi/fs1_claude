#if FS1_INCLUDE_LOCALBACKEND
using SQLite;

namespace FS1.Backend.Local
{
    // sqlite-net maps query results onto a plain class with a parameterless ctor
    // and settable properties. The L2C Crew DTO uses the CrewNo wrapper struct that
    // sqlite-net cannot map directly (no parameterless mapping for readonly structs),
    // so this POCO uses primitive columns only and CrewModelEntry/the model convert to
    // the wrapper. Same approach as ItemRow / SaveFileRow / SaveStateRow.
    //
    // public (not internal) because it crosses public boundaries:
    // ILocalCrewDatabase.GetActiveSaveCrewRowsAsync returns List<CrewRow> and
    // LocalCrewModel.LoadFrom takes IEnumerable<CrewRow>, so the row must be at least
    // as accessible as those members (same reason ItemRow is public). Still a plain
    // settable POCO — sqlite-net maps onto it.
    public sealed class CrewRow
    {
        [Column("user_id")]
        public long UserId { get; set; }

        [Column("crew_no")]
        public int CrewNo { get; set; }

        // The INSTANCE id of the entity this crew is assigned to — a facility_id OR a
        // ship_id, discriminated by the CMS crew row's crew_assign_type. 0 = unassigned.
        // crews.assigned_id (+ ship_cabin_idx) is the SINGLE persisted source of truth
        // for assignment; entity-side views derive from it (LocalAssignmentRebuilder).
        [Column("assigned_id")]
        public long AssignedId { get; set; }

        // The 1-BASED cabin slot for ship-assigned crews (cabin 1 = the captain's
        // cabin; fleet/assignCrew maps crew_nos[i] → i+1). 0 = not on any ship.
        // Persisting it is what makes roster ORDER survive a save reload.
        [Column("ship_cabin_idx")]
        public int ShipCabinIdx { get; set; }
    }

    // Converts a primitive CrewRow into the in-memory authoritative model entry
    // (LocalCrewModel). Unlike the Item mapper there is no Secure* conversion: Crew
    // has NO cheat-relevant numeric field — crew_no is the CMS crew identity/type, and
    // assigned_id / ship_cabin_idx are POINTER/SLOT values (they grant no resources,
    // cannot go negative, and the target entity is independently validated by the
    // assignCrew authorities), matching the crew model's "wraps nothing in Secure*"
    // contract and the facility precedent (FacilityModelEntry.AssignedCrewNo is plain).
    // So everything maps PLAIN.
    //
    // There is also no public Map(CrewRow) -> Crew DTO form (the Item mapper has one
    // only because LocalItemDatabase exposes a DTO-form query): the crew DTO is built
    // inline in LocalCrewModel.ToStatusDtos and ILocalCrewDatabase exposes raw rows
    // only, so a separate Map would be dead code.
    internal static class CrewRowMapper
    {
        // Restores a row into the in-memory authoritative model entry (LocalCrewModel).
        // All fields carry over as plain primitives (no wrapper, no Secure* — see the
        // class comment). Only the same-assembly LocalCrewModel.LoadFrom calls it, so it
        // stays internal (CrewModelEntry is an internal model-only type).
        internal static CrewModelEntry MapToModel(CrewRow row)
        {
            return new CrewModelEntry
            {
                No = row.CrewNo,
                AssignedId = row.AssignedId,
                ShipCabinIdx = row.ShipCabinIdx,
            };
        }
    }
}
#endif
