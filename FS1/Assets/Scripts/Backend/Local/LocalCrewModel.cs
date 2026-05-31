#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using FS1.Cms;
using FS1.Network;

namespace FS1.Backend.Local
{
    // The Crew domain's in-memory authoritative model — the offline mirror of lobbyd's
    // `genv` crew store (LOCALBACKEND.md §3/§4). Mirrors LocalItemModel so a future crew
    // mutation drops in identically and the 5-domain offline pattern stays uniform.
    //
    // Crew is the THIN-PLAIN case of the pattern: it keeps the full triad + model for
    // genv-parity and forward-consistency, but it wraps NOTHING in Secure*. crew_no is
    // the CMS crew identity/type, not an economy value a casual cheat targets — so there
    // is no cheat-relevant numeric field to obfuscate (contrast LocalItemModel, whose
    // item AMOUNT is SecureLong). The model still HOLDS the authority and EMITS PLAIN:
    // ToStatusDtos builds the standard L2C Crew list the CrewStore already ingests, so
    // the client Store is unchanged across Dev/Release/Steam (the hard rule).
    //
    // Crew is LOAD-ONLY (the server `crews` table has no Req* mutation). A New Game DOES
    // seed crews: lobbyd grants them as a side effect of giveDefaultItems — a crew-type
    // default item is routed to the crews table (wdb/item.go skips crew-type in the items
    // batch; wdb/crew.go inserts crew_no = item.CrewNo[0]) — and LocalSaveBackend mirrors
    // this in SeedDefaultCrews, so a fresh save loads the default crews (crew_no resolved
    // from CmsItemRow.CrewNoRows for each crew-type default item).
    public sealed class LocalCrewModel
    {
        // The authoritative crew entries. Mutated only through LoadFrom (full replace),
        // so callers never see a partially-rebuilt list.
        private readonly List<CrewModelEntry> entries = new List<CrewModelEntry>();

        // Replaces the model with the active save's rows — CLEAR-THEN-LOAD, never append,
        // so a reload (e.g. switching saves) cannot leave stale entries behind (full
        // replace is the only freshness guarantee). Each entry is built via
        // CrewRowMapper.MapToModel (all plain — Crew has nothing to obfuscate).
        public void LoadFrom(IEnumerable<CrewRow> rows)
        {
            entries.Clear();
            foreach (CrewRow row in rows)
            {
                entries.Add(CrewRowMapper.MapToModel(row));
            }
        }

        // Builds the PLAIN L2C CrewStatus crew list from the model for publishing. No is
        // the plain crew_no restored to its CrewNo wrapper via the (CrewNo) cast (CrewNo
        // has an implicit int conversion; the cast is explicit to match the wrapper-cast
        // style of LocalItemModel.ToStatusDtos). No LoadedForSaveId stamp — Crew is
        // load-only, so the saveId-freshness guard is a mutation concern that does not
        // apply here.
        public List<Crew> ToStatusDtos()
        {
            var crews = new List<Crew>(entries.Count);
            foreach (CrewModelEntry entry in entries)
            {
                crews.Add(new Crew
                {
                    No = (CrewNo)entry.No,
                });
            }
            return crews;
        }
    }

    // One crew in the authoritative model. Settable plain class (not a readonly record)
    // so CrewRowMapper.MapToModel can build it field-by-field, mirroring the CrewRow POCO
    // style. `internal` (not private) because CrewRowMapper lives in a sibling file and
    // constructs it; it is not part of the public model surface.
    //
    // No is PLAIN (no Secure*): crew_no is identity/type, not a cheat-relevant economy
    // value. Crew has no field worth obfuscating, which is the whole reason this is the
    // thin-plain case of the offline-model pattern.
    internal sealed class CrewModelEntry
    {
        public int No { get; set; }
    }
}
#endif
