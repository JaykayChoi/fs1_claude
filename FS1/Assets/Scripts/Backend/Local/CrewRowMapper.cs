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
        [Column("save_id")]
        public string SaveId { get; set; }

        [Column("crew_no")]
        public int CrewNo { get; set; }

        [Column("save_version")]
        public int SaveVersion { get; set; }
    }

    // Converts a primitive CrewRow into the in-memory authoritative model entry
    // (LocalCrewModel). Unlike the Item mapper there is no Secure* conversion: Crew
    // has NO cheat-relevant numeric field — crew_no is the CMS crew identity/type, not
    // an economy quantity a RAM scanner would target — so everything maps PLAIN.
    //
    // There is also no public Map(CrewRow) -> Crew DTO form (the Item mapper has one
    // only because LocalItemDatabase exposes a DTO-form query): the crew DTO is built
    // inline in LocalCrewModel.ToStatusDtos and ILocalCrewDatabase exposes raw rows
    // only, so a separate Map would be dead code.
    internal static class CrewRowMapper
    {
        // Restores a row into the in-memory authoritative model entry (LocalCrewModel).
        // crew_no carries over as the plain primitive (no wrapper, no Secure* — Crew has
        // nothing cheat-relevant to obfuscate). Only the same-assembly
        // LocalCrewModel.LoadFrom calls it, so it stays internal (CrewModelEntry is an
        // internal model-only type).
        internal static CrewModelEntry MapToModel(CrewRow row)
        {
            return new CrewModelEntry
            {
                No = row.CrewNo,
            };
        }
    }
}
#endif
