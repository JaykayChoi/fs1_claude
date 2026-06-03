#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using FS1.Backend.Dto;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Network;

namespace FS1.Backend.Local
{
    // The Facility domain's in-memory authoritative model — the offline mirror of lobbyd's
    // `genv` facility store (LOCALBACKEND.md §3/§4). Mirrors LocalItemModel / LocalFleetModel:
    // it HOLDS the cheat-relevant numerics obfuscated and EMITS the PLAIN L2C FacilityStatus
    // DTO the FacilityStore already ingests, so the client Store is unchanged across
    // Dev/Release/Steam (the hard rule).
    //
    // What is wrapped and why:
    //   - State / PosX / PosY / ProducedCount are SecureInt: a facility's production state,
    //     its map placement, and its produced amount are exactly what a RAM scanner would
    //     hunt for, so they are the model's cheat-relevant numerics (the same role item
    //     AMOUNT plays in LocalItemModel and the 4 positions play in LocalFleetModel).
    //   - FacilityId / FacilityNo / ProducingItemNo / AssignedCrewNo are PLAIN: identity,
    //     CMS type, the produced item-no, and the assigned crew-no — not economy values.
    //   - ProducingStartUs is PLAIN (and nullable): a unix-seconds timestamp, not a value a
    //     casual cheat targets, and NULL is meaningful (not producing).
    //   - Opt is PLAIN string: the server's JSON options blob, DB-only display/persistence
    //     data (the Facility DTO has no Opt field, so it is never emitted to the client).
    //
    // Facility is a MUTATION domain (Phase 3b adds Move/Keep/Buy through IFacilityBackend),
    // so this model carries a LoadedForSaveId stamp: LoadFrom records the save id the model
    // was loaded for, and 3b's Move freshness guard rejects a mutation when
    // LoadedForSaveId != backend.ActiveSaveId (so a stale model loaded for a different save
    // can never be mutated against the wrong active save). This file ships the LOAD half
    // only; the stamp is built now so 3b reads it on the same instance.
    public sealed class LocalFacilityModel
    {
        // The authoritative facility entries. Mutated only through LoadFrom (full replace)
        // today; 3b's Move mutates a single entry after its tx commits.
        private readonly List<FacilityModelEntry> entries = new List<FacilityModelEntry>();

        // The save id this model was last loaded for (null = never loaded). Stamped by
        // LoadFrom and read by 3b's Move freshness guard. Nullable so "never loaded" is a
        // distinct state from "loaded for the empty-Guid save" — the guard compares it to
        // the backend's SaveId? ActiveSaveId, and SaveId's == lifts cleanly to nullable
        // operands.
        public SaveId? LoadedForSaveId { get; private set; }

        // The model's entries, exposed read-only so 3b's Move can locate the target
        // facility on this same instance (the backend owns the single model; the resolver
        // injects the concrete backend in 3b). LoadFrom is the only mutator today.
        internal IReadOnlyList<FacilityModelEntry> Entries => entries;

        // Replaces the model with the active save's rows — CLEAR-THEN-LOAD, never append,
        // so a reload (e.g. switching saves) cannot leave stale entries behind (full
        // replace is the only freshness guarantee). Each entry is built via
        // FacilityRowMapper.MapToModel, which sets State/PosX/PosY/ProducedCount through a
        // (SecureInt)-cast from the plain row values — so no Secure* field is ever left
        // `default` (default(SecureInt) deobfuscates to a plaintext 0 a scanner could lock
        // onto). The save id is stamped into LoadedForSaveId for 3b's freshness guard.
        public void LoadFrom(IEnumerable<FacilityRow> rows, SaveId loadedForSaveId)
        {
            entries.Clear();
            foreach (FacilityRow row in rows)
            {
                entries.Add(FacilityRowMapper.MapToModel(row));
            }
            LoadedForSaveId = loadedForSaveId;
        }

        // Builds the PLAIN L2C FacilityStatus facility list from the model for publishing.
        // The Secure* fields are unwrapped here, written as explicit double casts so the
        // Secure-to-target hop is visible (the M2 rule — C# does not chain a Secure*->int
        // implicit conversion into a second user-defined/enum conversion):
        //   - Id: plain long -> FacilityId via (FacilityId)(ulong) (the ulong hop restores
        //     the id's bit pattern, same as LocalItemModel's item id / LocalMailModel's
        //     mail id).
        //   - No: plain int -> FacilityNo wrapper, one cast.
        //   - State: SecureInt -> plain int -> EFacilityState (a `: byte` enum) via the
        //     explicit double cast (EFacilityState)(int) (the same hop LocalMailModel's
        //     State uses for EMailState).
        //   - PosX / PosY / ProducedCount: SecureInt -> plain int (the DTO fields are plain
        //     int), the single implicit deobfuscation hop, written explicit to match the
        //     wrapper-cast style of the other models.
        //   - Direction: plain int -> plain int, emitted verbatim (it is a cosmetic 0/1
        //     flipX flag, never Secure*-wrapped, so there is no deobfuscation hop).
        //   - ProducingItemNo: plain int -> ItemNo wrapper, one cast.
        //   - ProducingStartUs: null coalesces to 0L (a not-producing facility emits 0),
        //     then one (I64Id) cast (the DTO field is I64Id, like Fleet's MoveStartUs).
        //   - AssignedCrewNo: plain int -> CrewNo wrapper, one cast.
        //   - Opt is NOT emitted — the Facility DTO has no Opt field; the model holds it for
        //     persistence faithfulness only.
        public List<Facility> ToStatusDtos()
        {
            var facilities = new List<Facility>(entries.Count);
            foreach (FacilityModelEntry entry in entries)
            {
                facilities.Add(ToDto(entry));
            }
            return facilities;
        }

        // Builds the PLAIN L2C Facility DTO for ONE entry. Extracted from ToStatusDtos so
        // 3b's Move publishes the SAME shape the status load does (a single source of
        // truth for the Secure*->plain unwrap, so a load DTO and a Move DTO can never
        // drift). The explicit double casts are the M2 rule (C# does not chain a
        // Secure*->int implicit conversion into a second user-defined/enum conversion) —
        // see ToStatusDtos's field-by-field notes; the same hops apply here. internal
        // (not public) because FacilityModelEntry is an internal model-only type and only
        // same-assembly LocalFacilityBackend.MoveAsync calls it.
        internal Facility ToDto(FacilityModelEntry entry)
        {
            return new Facility
            {
                Id = (FacilityId)(ulong)entry.FacilityId,
                No = (FacilityNo)entry.FacilityNo,
                State = (EFacilityState)(int)entry.State,
                PosX = (int)entry.PosX,
                PosY = (int)entry.PosY,
                // Direction is already a plain int (no Secure* unwrap needed) — emit it
                // verbatim so the DTO carries the orientation (the client reads it for flipX).
                Direction = entry.Direction,
                ProducingItemNo = (ItemNo)entry.ProducingItemNo,
                ProducedCount = (int)entry.ProducedCount,
                ProducingStartUs = (I64Id)(entry.ProducingStartUs ?? 0L),
                AssignedCrewNo = (CrewNo)entry.AssignedCrewNo,
            };
        }

        // Locates the authoritative entry for a facility id, for 3b's Move (which mutates
        // this same instance after its tx commits). The model stores the id as a plain
        // `long FacilityId` (the FacilityId(ulong) bit pattern round-tripped through long,
        // same signedness handling as the row). The caller passes the request's
        // facilityId as a ulong; compare against the stored long via (long)facilityId so
        // the bit pattern matches regardless of sign (a high-bit id is negative as long
        // but equal on both sides of the cast). Returns false (entry = null) when absent,
        // so Move rejects not-found (InvalidParam) without a NullReferenceException.
        internal bool TryGetEntry(ulong facilityId, out FacilityModelEntry entry)
        {
            long want = (long)facilityId;
            foreach (FacilityModelEntry candidate in entries)
            {
                if (candidate.FacilityId == want)
                {
                    entry = candidate;
                    return true;
                }
            }
            entry = null;
            return false;
        }

        // Applies a committed Move to the in-memory authoritative model — called ONLY
        // after the DB tx commits (the mutate-after-commit rule: a tx throw leaves the
        // model untouched, so a reject keeps model==DB consistent). Re-wraps the Secure*
        // fields through their (SecureInt) cast so no Secure* field is ever left `default`
        // (default(SecureInt) deobfuscates to a plaintext 0 a scanner could lock onto).
        // state/pos_x/pos_y AND direction are the fields a Move changes; identity/type/opt
        // are unchanged. Direction is assigned plain (no cast — it is not Secure*); it is
        // the orientation the player chose for this Move (a pure rotation moves only it).
        internal void ApplyMove(
            FacilityModelEntry entry, EFacilityState newState, int posX, int posY, int direction)
        {
            entry.State = (SecureInt)(int)newState;
            entry.PosX = (SecureInt)posX;
            entry.PosY = (SecureInt)posY;
            entry.Direction = direction;
        }

        // Applies a committed Keep to the in-memory authoritative model — called ONLY
        // after the DB tx commits (the mutate-after-commit rule: a tx throw leaves the
        // model untouched, so a reject keeps model==DB consistent). The inverse of a
        // placement: a Placed facility is pulled back into the Inventory, so it loses its
        // map placement (pos 0,0), its assigned crew, and its producing item. Mirrors go's
        // handleKeep (state→Inventory, pos=0, assigned_crew_no=0, producing_item_no=0).
        // State / PosX are re-wrapped through their (SecureInt) cast so no Secure* field is
        // ever left `default` (default(SecureInt) deobfuscates to a plaintext 0 a scanner
        // could lock onto); ProducingItemNo / AssignedCrewNo are plain identity ints.
        // ProducedCount is NOT touched — a kept facility's produced amount is unaffected
        // (go's handleKeep only zeroes placement/crew/producing, and a Keep is gated on
        // ProducedCount==0 anyway, so it is already 0).
        internal void ApplyKeep(FacilityModelEntry entry)
        {
            entry.State = (SecureInt)(int)EFacilityState.Inventory;
            entry.PosX = (SecureInt)0;
            entry.PosY = (SecureInt)0;
            entry.AssignedCrewNo = 0;
            entry.ProducingItemNo = 0;
        }

        // Appends a freshly bought facility to the authoritative model — called ONLY after
        // Buy's DB tx commits (the mutate-after-commit rule: a tx throw leaves the model
        // untouched, so a reject keeps model==DB consistent). Mirrors go's
        // `s.Store().Facility.Add(newFacility)` after SaveFacilityBuy. The new facility is
        // State=Inventory at pos (0,0) with no production/crew (go's FFacilityItem literal:
        // State: cms.FacilityStateInventory, Opt: "{}") — a bought facility lands in the
        // inventory and is placed later via Move. Every Secure* field is built through its
        // (SecureInt) cast so none is ever left `default` (default(SecureInt) deobfuscates to
        // a plaintext 0 a scanner could lock onto) — the same discipline as ApplyMove and
        // FacilityRowMapper.MapToModel. Returns the new entry so Buy can ToDto it for the
        // published FacilityBuy.Facility (a single source for the Secure*->plain unwrap). The
        // caller passes the minted facility_id (MAX+1 per save) and the CMS facility_no.
        internal FacilityModelEntry AddBought(long facilityId, int facilityNo)
        {
            var entry = new FacilityModelEntry
            {
                FacilityId = facilityId,
                FacilityNo = facilityNo,
                State = (SecureInt)(int)EFacilityState.Inventory,
                PosX = (SecureInt)0,
                PosY = (SecureInt)0,
                // A freshly bought facility lands at the default orientation (0 = un-flipped),
                // matching the DB INSERT's explicit direction 0. Plain int (not Secure*).
                Direction = 0,
                ProducingItemNo = 0,
                ProducedCount = (SecureInt)0,
                ProducingStartUs = null,
                AssignedCrewNo = 0,
                Opt = "{}",
            };
            entries.Add(entry);
            return entry;
        }

        // The count of model entries of the given facility TYPE (facility_no) — the per-type
        // cap input for Buy (go: `len(facility.MapByFacilityNo[packet.FacilityNo])`). Reads the
        // in-memory model (never the DB / the Store), so a just-bought facility this session is
        // counted. internal — only same-assembly LocalFacilityBackend.Buy calls it.
        internal int CountByFacilityNo(int facilityNo)
        {
            int count = 0;
            foreach (FacilityModelEntry candidate in entries)
            {
                if (candidate.FacilityNo == facilityNo)
                {
                    count++;
                }
            }
            return count;
        }
    }

    // One facility in the authoritative model. Settable plain class (not a readonly record)
    // so FacilityRowMapper.MapToModel can build it field-by-field, mirroring the FacilityRow
    // POCO style. `internal` (not private) because FacilityRowMapper lives in a sibling file
    // and constructs it, and 3b's Move reaches it via LocalFacilityModel.Entries; it is not
    // part of the public model surface.
    //
    // State / PosX / PosY / ProducedCount are Secure*-wrapped — the production state, map
    // placement, and produced amount a RAM scanner targets. FacilityId / FacilityNo /
    // ProducingItemNo / AssignedCrewNo are plain identity/type ints; Direction is a plain
    // 0/1 cosmetic flipX flag (not cheat-relevant, so not Secure*); ProducingStartUs is a
    // plain nullable long timestamp (NULL = not producing); Opt is a plain JSON string
    // (DB-only, never emitted).
    internal sealed class FacilityModelEntry
    {
        public long FacilityId { get; set; }

        public int FacilityNo { get; set; }

        public SecureInt State { get; set; }

        public SecureInt PosX { get; set; }

        public SecureInt PosY { get; set; }

        // PLAIN int (NOT SecureInt) — direction is a 0/1 cosmetic orientation flag the
        // client renders as sprite flipX. Unlike PosX/PosY (a facility's map placement, a
        // RAM-scanner target), it is NOT cheat-relevant economic state: it is not an
        // amount/level/resource, just a display orientation, so wrapping it in SecureInt
        // would buy no cheat defense. Held plain to match the row/DTO plain int.
        public int Direction { get; set; }

        public int ProducingItemNo { get; set; }

        public SecureInt ProducedCount { get; set; }

        public long? ProducingStartUs { get; set; }

        public int AssignedCrewNo { get; set; }

        public string Opt { get; set; }
    }
}
#endif
