#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using FS1.Backend.Dto;
using FS1.Cms;
using FS1.Network;

namespace FS1.Backend.Local
{
    // The Crew domain's in-memory authoritative model — the localbackend mirror of lobbyd's
    // `genv` crew store (LOCALBACKEND.md §3/§4).
    //
    // A SHARED DI singleton (like LocalItemModel / LocalFacilityModel), NOT `new`d inside
    // LocalCrewBackend: crew assignment is a CROSS-DOMAIN effect of facility/assignCrew and
    // fleet/assignCrew — those authorities (LocalFacilityBackend / LocalFleetBackend)
    // validate against and mutate THIS model, while LocalCrewBackend remains the load-only
    // ILocalStatusLoader that fills it. One instance is the cheat-defense invariant
    // (exactly the LocalItemModel precedent for Facility.Buy's material spend);
    // RunBootDiSmoke asserts the reference equality.
    //
    // Crew remains the THIN-PLAIN case: it wraps NOTHING in Secure*. crew_no is identity;
    // assigned_id / ship_cabin_idx are POINTER/SLOT values (locked decision) — they grant
    // no resources, cannot go negative, and the target entity is independently validated
    // by the assignCrew authorities, matching the facility precedent
    // (FacilityModelEntry.AssignedCrewNo is plain). The model still HOLDS the authority
    // and EMITS PLAIN L2C DTOs.
    //
    // crews.assigned_id (+ ship_cabin_idx) is the SINGLE persisted source of truth for
    // "which crew is assigned where, in which cabin". The entity-side views
    // (FacilityModelEntry.AssignedCrewNo, ShipModelEntry.AssignedCrewNos) are DERIVED
    // memory-only state rebuilt from this model by LocalAssignmentRebuilder — never
    // persisted, never mutated except through the rebuilder / the assignCrew authorities.
    public sealed class LocalCrewModel
    {
        // The authoritative crew entries. Mutated through LoadFrom (full replace) and the
        // assignCrew authorities' ApplyAssignment calls (post-commit), so callers never
        // see a partially-rebuilt list.
        private readonly List<CrewModelEntry> entries = new List<CrewModelEntry>();

        // The save id this model was last loaded for — the localbackend freshness stamp
        // (LOCALBACKEND.md G1), mirroring LocalFacilityModel.LoadedForSaveId. Crew gained
        // the stamp when it became a mutation-validated model (the assignCrew authorities
        // and LocalAssignmentRebuilder use it to decide whether a force-load is needed);
        // the legacy load-only path simply stamps it on every LoadAndPublishAsync.
        public SaveId? LoadedForSaveId { get; private set; }

        // The authoritative entries, exposed read-only for LocalAssignmentRebuilder's
        // derived-view rebuild (it iterates every crew to refill facility/ship views).
        // internal — CrewModelEntry is an internal model-only type.
        internal IReadOnlyList<CrewModelEntry> Entries => entries;

        // Replaces the model with the active save's rows — CLEAR-THEN-LOAD, never append,
        // so a reload (e.g. switching saves) cannot leave stale entries behind, and stamps
        // the loaded save id for the freshness guard. Each entry is built via
        // CrewRowMapper.MapToModel (all plain — Crew has nothing to obfuscate).
        public void LoadFrom(IEnumerable<CrewRow> rows, SaveId? loadedForSaveId)
        {
            entries.Clear();
            foreach (CrewRow row in rows)
            {
                entries.Add(CrewRowMapper.MapToModel(row));
            }
            this.LoadedForSaveId = loadedForSaveId;
        }

        // Builds the PLAIN L2C CrewStatus crew list from the model for publishing.
        public List<Crew> ToStatusDtos()
        {
            var crews = new List<Crew>(entries.Count);
            foreach (CrewModelEntry entry in entries)
            {
                crews.Add(ToDto(entry));
            }
            return crews;
        }

        // Builds the PLAIN Crew DTO for ONE entry — the single source of truth for the
        // entry→DTO mapping, shared by the status load and the assignCrew responses (so
        // a load DTO and a mutation DTO can never drift). ship_cabin_idx deliberately
        // does NOT travel on the wire: roster order is conveyed by the ship DTO's
        // assigned_crew_nos array order instead (spec decision).
        internal Crew ToDto(CrewModelEntry entry)
        {
            return new Crew
            {
                No = (CrewNo)entry.No,
                AssignedId = (Ui64Id)(ulong)entry.AssignedId,
            };
        }

        // Locates the authoritative entry for a crew_no — the assignCrew authorities'
        // existence check (a miss rejects InvalidParam, mirroring go's crew.Map lookup).
        internal bool TryGetEntry(int crewNo, out CrewModelEntry entry)
        {
            foreach (CrewModelEntry candidate in entries)
            {
                if (candidate.No == crewNo)
                {
                    entry = candidate;
                    return true;
                }
            }
            entry = null;
            return false;
        }

        // Applies a committed assignment change to one crew — called ONLY after the DB tx
        // commits (the mutate-after-commit rule). Plain assignment (nothing Secure*).
        internal void ApplyAssignment(CrewModelEntry entry, long assignedId, int shipCabinIdx)
        {
            entry.AssignedId = assignedId;
            entry.ShipCabinIdx = shipCabinIdx;
        }

        // Appends a freshly granted crew to the authoritative model — called ONLY after a crew
        // grant's DB tx commits (the mutate-after-commit rule), the crew analogue of
        // LocalFacilityModel.AddBought. The localbackend mirror of the go applyCrewInc
        // Store().Crew.Add: a granted crew lands unassigned (assigned_id 0, ship_cabin_idx 0 —
        // the column DEFAULTs the crews-table row took), all plain (Crew wraps nothing in
        // Secure*). Used by the cheat / mail grant routing when the L1 ItemType router routed a
        // crew-type item into the crews table; the caller has already confirmed (via the router's
        // sink) that this crew_no is a NEW grant (an already-owned crew is excluded), so this is a
        // pure append. Returns the new entry so the caller can ToDto it for the published
        // L2C.CrewHire (a single source for the entry→DTO mapping).
        internal CrewModelEntry AddGranted(int crewNo)
        {
            var entry = new CrewModelEntry
            {
                No = crewNo,
                AssignedId = 0,
                ShipCabinIdx = 0,
            };
            entries.Add(entry);
            return entry;
        }
    }

    // One crew in the authoritative model. Settable plain class (not a readonly record)
    // so CrewRowMapper.MapToModel can build it field-by-field, mirroring the CrewRow POCO
    // style. `internal` (not private) because CrewRowMapper / the assignCrew authorities
    // live in sibling files and construct/mutate it; it is not part of the public model
    // surface.
    //
    // ALL fields are PLAIN (no Secure*): crew_no is identity/type; assigned_id and
    // ship_cabin_idx are pointer/slot values, not amounts/caps/levels (locked decision —
    // see the model's class comment).
    internal sealed class CrewModelEntry
    {
        public int No { get; set; }

        // facility_id or ship_id per the CMS crew row's crew_assign_type; 0 = unassigned.
        public long AssignedId { get; set; }

        // 1-based cabin slot when ship-assigned (1 = captain); 0 = not on any ship.
        public int ShipCabinIdx { get; set; }
    }
}
#endif
