#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using FS1.Backend.Dto;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Network;

namespace FS1.Backend.Local
{
    // The Facility domain's in-memory authoritative model — the localbackend mirror of lobbyd's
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
    //   - FacilityId / FacilityNo / ProductionNo / AssignedCrewNo are PLAIN: identity,
    //     CMS type, the running production-no, and the assigned crew-no — not economy values.
    //   - ProducingStartUnixSec is PLAIN (and nullable): a unix-seconds timestamp, not a value a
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

        // The model's entries in facility_id ASCENDING order — the deterministic iteration
        // order the facility/status batch settlement requires (the go settleAllFacilities
        // `slices.Sort(ids)` mirror). Materials are a contested finite pool across all placed
        // facilities in one pass, and Go map iteration / the localbackend list insertion order are
        // both arbitrary, so a fixed facility_id-asc order makes "which facility wins the scarce
        // material" reproducible AND byte-identical between the server and this localbackend.
        // Returns a fresh sorted snapshot (the caller does not mutate the underlying list during
        // the pass — it folds spends into a side accumulator and persists after). internal —
        // only same-assembly LocalFacilityBackend.SettleAllFacilities consumes it.
        internal List<FacilityModelEntry> EntriesByFacilityIdAsc()
        {
            var sorted = new List<FacilityModelEntry>(entries);
            sorted.Sort((a, b) => a.FacilityId.CompareTo(b.FacilityId));
            return sorted;
        }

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
        //   - ProductionNo: plain int -> ProductionNo wrapper, one cast.
        //   - ProducingStartUnixSec: null coalesces to 0L (a not-producing facility emits 0),
        //     then one (I64Id) cast (the DTO field is I64Id, like Fleet's MoveStartUnixSec).
        //   - AssignedCrewNo: plain int -> CrewNo wrapper, one cast.
        //   - Opt: plain string, emitted verbatim — the Facility DTO HAS an Opt field
        //     (Co_gen.cs), and FacilityStore.PlacedStorageLevel parses {"level":N} from it
        //     for the storage-capacity display; the server's ToProtoFacility emits it the
        //     same way, so localbackend must too (else placed-storage capacity reads as 0 in localbackend).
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
                ProductionNo = (ProductionNo)entry.ProductionNo,
                // Plain int -> ProductionNo wrapper, one cast (a production_no value, like
                // ProductionNo). STICKY across production_no → 0 so the client can still show /
                // collect the stopped recipe's output.
                ProducedProductionNo = (ProductionNo)entry.ProducedProductionNo,
                ProducedCount = (int)entry.ProducedCount,
                ProducingStartUnixSec = (I64Id)(entry.ProducingStartUnixSec ?? 0L),
                AssignedCrewNo = (CrewNo)entry.AssignedCrewNo,
                // Opt IS emitted — the Facility DTO HAS an Opt field (Co_gen.cs), and
                // FacilityStore.PlacedStorageLevel parses {"level":N} from it to drive the
                // storage-capacity display (top bar + 창고 popup). The server's ToProtoFacility
                // emits it identically (wfacility/facility.go), so the localbackend DTO must carry it
                // too — otherwise a placed storage's capacity reads as 0 in localbackend even though the
                // model/DB hold the correct level.
                Opt = entry.Opt,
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
        // map placement (pos 0,0), its assigned crew, and its running production. Mirrors go's
        // handleKeep (state→Inventory, pos=0, assigned_crew_no=0, production_no=0).
        // State / PosX are re-wrapped through their (SecureInt) cast so no Secure* field is
        // ever left `default` (default(SecureInt) deobfuscates to a plaintext 0 a scanner
        // could lock onto); ProductionNo / AssignedCrewNo are plain identity ints.
        // ProducedCount is NOT touched — a kept facility's produced amount is unaffected
        // (go's handleKeep only zeroes placement/crew/producing, and a Keep is gated on
        // ProducedCount==0 anyway, so it is already 0).
        internal void ApplyKeep(FacilityModelEntry entry)
        {
            entry.State = (SecureInt)(int)EFacilityState.Inventory;
            entry.PosX = (SecureInt)0;
            entry.PosY = (SecureInt)0;
            entry.AssignedCrewNo = 0;
            entry.ProductionNo = 0;
            // Cleared with ProductionNo: a kept-then-re-placed facility is a clean slate, so
            // no stranded output recipe survives (go handleKeep zeroes produced_production_no).
            entry.ProducedProductionNo = 0;
        }

        // Appends a freshly bought facility to the authoritative model — called ONLY after
        // Buy's DB tx commits (the mutate-after-commit rule: a tx throw leaves the model
        // untouched, so a reject keeps model==DB consistent). Mirrors go's
        // `s.Store().Facility.Add(newFacility)` after SaveFacilityBuy. The new facility is
        // State=Inventory at pos (0,0) with no production/crew — a bought facility lands in the
        // inventory and is placed later via Move. Every Secure* field is built through its
        // (SecureInt) cast so none is ever left `default` (default(SecureInt) deobfuscates to
        // a plaintext 0 a scanner could lock onto) — the same discipline as ApplyMove and
        // FacilityRowMapper.MapToModel. Returns the new entry so Buy can ToDto it for the
        // published FacilityBuy.Facility (a single source for the Secure*->plain unwrap). The
        // caller passes the minted facility_id (MAX+1 per save), the CMS facility_no, and the
        // initial opt (the localbackend mirror of go wfacility.InitialOpt: {"level":1} for a
        // Storage-type facility, "{}" otherwise) — the parsed StorageLevel is derived from it.
        internal FacilityModelEntry AddBought(
            long facilityId, int facilityNo, string opt,
            EFacilityState state = EFacilityState.Inventory,
            int posX = 0, int posY = 0, int direction = 0)
        {
            var entry = new FacilityModelEntry
            {
                FacilityId = facilityId,
                FacilityNo = facilityNo,
                // Placement DEFAULTS to Inventory/origin so the grant-side callers
                // (LocalGrantSideEffectPublisher / cheat) mirror an inventory row as before.
                // facility/buy with State=Placed passes the real placement so the model entry
                // matches the DB row born Placed at (x,y,dir) (B2) — model == DB post-commit.
                State = (SecureInt)(int)state,
                PosX = (SecureInt)posX,
                PosY = (SecureInt)posY,
                // Orientation: 0 = un-flipped (the inventory default), or the bought-place
                // direction. Plain int (not Secure*) — a cosmetic flipX, not economic state.
                Direction = direction,
                ProductionNo = 0,
                // A freshly bought facility produces nothing and owns no output, so the
                // produced-output recipe is 0 (matching the DB INSERT's produced_production_no 0).
                ProducedProductionNo = 0,
                ProducedCount = (SecureInt)0,
                ProducingStartUnixSec = null,
                AssignedCrewNo = 0,
                Opt = opt,
                StorageLevel = (SecureInt)ParseStorageLevel(opt),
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

        // The count of PLACED (state >= Placed) facilities of the given type (facility_no) —
        // the localbackend PlaceFacility main-quest completion source (mirrors go
        // wtrack.IsMainQuestCompleted's PlaceFacility branch: count
        // facility.MapByFacilityNo[cond1] entries with State >= Placed). Same in-memory-model
        // read + state filter as PlacedStorageCapacity. internal — LocalTrackBackend calls it.
        internal int CountPlacedByFacilityNo(int facilityNo)
        {
            int count = 0;
            foreach (FacilityModelEntry candidate in entries)
            {
                if (candidate.FacilityNo == facilityNo &&
                    (EFacilityState)(int)candidate.State >= EFacilityState.Placed)
                {
                    count++;
                }
            }
            return count;
        }

        // Locates the FIRST storage-typed facility in ANY state (the cheat-storage-level
        // target). go cheatStorageLevel scans the user's facilities for a FacilityType ==
        // Storage in any state; this mirrors that over the in-memory model. Returns false when
        // none is owned, so the caller rejects InvalidState. internal — same-assembly callers.
        internal bool TryGetStorageFacility(ICmsProvider cms, out FacilityModelEntry entry)
        {
            foreach (FacilityModelEntry candidate in entries)
            {
                CmsFacilityRow row = cms.GetFacility((FacilityNo)candidate.FacilityNo);
                if (row != null && row.FacilityType == EFacilityType.Storage)
                {
                    entry = candidate;
                    return true;
                }
            }
            entry = null;
            return false;
        }

        // The Goods capacity granted by the user's PLACED storage facility, or 0 if there is
        // none (the localbackend mirror of go witem.StorageCapacity). Scans the in-memory model
        // (never the Store / DB) for the FIRST facility that is (a) storage-typed
        // (cms.GetFacility(no).FacilityType == Storage) and (b) State >= Placed — design
        // rule: any on-map state grants capacity, only Inventory (kept off-map) grants
        // none; mirrors go StorageCapacity and the client FacilityStore display. Returns
        // cms.StorageLevel[level].Capacity for its parsed Secure* level — 0 when no storage
        // is placed or the level row is missing (level 0 / beyond the table). The capacity
        // gate (LocalStorageGuard) validates Goods grants against this. internal — the
        // localbackend grant backends call it.
        internal long PlacedStorageCapacity(ICmsProvider cms)
        {
            foreach (FacilityModelEntry candidate in entries)
            {
                if ((EFacilityState)(int)candidate.State < EFacilityState.Placed)
                {
                    continue;
                }
                CmsFacilityRow facRow = cms.GetFacility((FacilityNo)candidate.FacilityNo);
                if (facRow == null || facRow.FacilityType != EFacilityType.Storage)
                {
                    continue;
                }
                // StorageLevel is 0 for a blank/malformed opt; cms.StorageLevel rows are 1..N,
                // so a 0 (or out-of-range) level resolves to a missing row -> 0 capacity.
                CmsStorageLevelRow levelRow = cms.GetStorageLevel((int)candidate.StorageLevel);
                if (levelRow == null)
                {
                    return 0;
                }
                return levelRow.Capacity;
            }
            return 0;
        }

        // Applies a committed storage opt change to the in-memory authoritative model —
        // called ONLY after the level-up / cheat-storage-level DB tx commits (mutate-after-
        // commit: a tx throw leaves the model untouched). Opt stays the persistence/wire
        // authority; the parsed level is re-derived from it through (SecureInt) so the cheat-
        // relevant level mirror never drifts from the opt string and is never left `default`.
        // Mirrors go's FFacilityItem.SetOpt (which re-parses storageLevel from the new opt).
        internal void ApplyOpt(FacilityModelEntry entry, string newOpt)
        {
            entry.Opt = newOpt;
            entry.StorageLevel = (SecureInt)ParseStorageLevel(newOpt);
        }

        // Applies a committed changeProduction to the in-memory authoritative model — called
        // ONLY after the DB tx commits (mutate-after-commit: a tx throw leaves the model
        // untouched, so a reject keeps model==DB consistent). The go handleChangeProduction
        // mirror: set the new running production_no and the producing clock (now when a crew
        // is assigned, NULL otherwise). produced_count is NOT touched — it is preserved across
        // a changeProduction. Normally it is already 0 (a recipe switch is gated on no pending
        // output), but the D2 same-recipe-resume case re-selects the recipe the pending output
        // belongs to WITH produced_count>0, and that output must survive the resume. ProductionNo
        // is a plain identity int; ProducingStartUnixSec is a plain nullable timestamp — no Secure*
        // re-wrap needed.
        internal void ApplyChangeProduction(
            FacilityModelEntry entry, int productionNo, long? producingStartUnixSec)
        {
            entry.ProductionNo = productionNo;
            // changeProduction sets BOTH the active recipe AND the produced-output recipe to
            // the new production_no: a changeProduction is gated on produced_count == 0, so no
            // OLD output is stranded, and the new recipe owns whatever this facility produces
            // next (the go handleChangeProduction sets produced_production_no = production_no).
            entry.ProducedProductionNo = productionNo;
            entry.ProducingStartUnixSec = producingStartUnixSec;
        }

        // Applies a committed addProducedCount settlement to the in-memory authoritative model
        // — called ONLY after the DB tx commits (mutate-after-commit). The go
        // handleAddProducedCount mirror: write the new produced_count (the cheat-relevant
        // amount, re-wrapped through (SecureInt) so it is never left `default`), the
        // (possibly cleared) production_no, and the advanced/preserved producing clock. The
        // CALLER computes newProductionNo per the stop model (production_no is cleared to 0 on
        // the material-limited stop, unchanged when time-limited). produced_production_no is
        // DELIBERATELY NOT touched here — it is STICKY: a material-limited stop sets
        // production_no = 0 but the accumulated output still belongs to the recipe in
        // produced_production_no, so getProducedItems can later grant it. Leaving it as-is is
        // the whole point of the field.
        internal void ApplyAddProducedCount(
            FacilityModelEntry entry, int newProducedCount, int newProductionNo,
            long? producingStartUnixSec)
        {
            entry.ProducedCount = (SecureInt)newProducedCount;
            entry.ProductionNo = newProductionNo;
            entry.ProducingStartUnixSec = producingStartUnixSec;
        }

        // Applies a committed getProducedItems collection to the in-memory authoritative model
        // — called ONLY after the DB tx commits (mutate-after-commit). The go
        // handleGetProducedItems mirror: zero produced_count (the produced output was granted),
        // leaving production_no and the producing clock unchanged (the recipe stays set so the
        // facility keeps producing). produced_count is re-wrapped through (SecureInt) so the
        // Secure* field is never left `default`. RESYNC produced_production_no = production_no:
        // the stranded output was just collected, so the produced-output recipe pointer follows
        // the ACTIVE recipe again — when production stopped (production_no == 0) this clears it
        // to 0 too (nothing is producing AND nothing is owed). Mirrors go handleGetProducedItems
        // setting produced_production_no = production_no after zeroing produced_count.
        internal void ApplyGetProducedItems(FacilityModelEntry entry)
        {
            entry.ProducedCount = (SecureInt)0;
            entry.ProducedProductionNo = entry.ProductionNo;
        }

        // Applies one facility's committed harvest-all (getAllProducedItems) collection to the
        // in-memory authoritative model — called ONLY after the batch DB tx commits (mutate-after-
        // commit). The go handleGetAllProducedItems per-facility memory mirror: write the new
        // produced_count remainder (the cheat-relevant amount, re-wrapped through (SecureInt) so it
        // is never left `default`) AND the new produced_production_no the caller computed per the
        // partial-fill stop model. Unlike ApplyGetProducedItems (always zeroes and column-resyncs
        // produced_production_no = production_no), the batch path may FULLY collect a facility
        // (newProducedCount == 0 → caller resyncs produced_production_no to production_no) OR
        // PARTIALLY collect the frontier facility (newProducedCount > 0 → caller keeps the sticky
        // produced_production_no so the leftover output still grants from its recipe). The caller
        // (LocalFacilityBackend.GetAllProducedItemsAsync) supplies BOTH values pre-computed, exactly
        // matching the row written to the DB, so the model and DB stay byte-identical.
        // production_no / the producing clock are NOT touched (the recipe keeps running, same as the
        // single-facility collect).
        internal void ApplyGetAllProducedItems(
            FacilityModelEntry entry, int newProducedCount, int newProducedProductionNo)
        {
            entry.ProducedCount = (SecureInt)newProducedCount;
            entry.ProducedProductionNo = newProducedProductionNo;
        }

        // Applies a committed assignCrew producing-clock change to the in-memory authoritative
        // model — called ONLY after the assignCrew DB tx commits (mutate-after-commit). The go
        // handleAssignCrew facility-clock mirror: an assign-to-crewless stamps the clock (now);
        // an unassign-from-a-producing-facility sets production_no = 0 (the stop signal) while
        // leaving producing_start_unix_sec UNTOUCHED (the caller passes the current value). Both
        // fields are plain (production_no identity int / clock nullable timestamp).
        // produced_production_no is NOT touched here — it is STICKY (any accumulated output
        // still belongs to its recipe), so the unassign-stop preserves it exactly as the
        // material-exhaust stop does.
        internal void ApplyProductionClock(
            FacilityModelEntry entry, int newProductionNo, long? producingStartUnixSec)
        {
            entry.ProductionNo = newProductionNo;
            entry.ProducingStartUnixSec = producingStartUnixSec;
        }

        // Parses a facility opt JSON blob's `level` field ({"level":N}), the localbackend mirror of
        // go's storageLevel parse in FFacilityItem.SetOpt. Returns 0 for a null / empty / "{}"
        // / malformed opt (a non-storage facility, or one whose level is unencoded) — matching
        // go's StorageLevel()==0 for an unparsed opt; cms StorageLevel rows are 1..N, so a 0
        // resolves to no level. A parse failure is swallowed (returns 0) so a malformed opt can
        // never throw on the load/mutate path. internal static so FacilityRowMapper (load) and
        // AddBought (buy) feed the same parse the level-up/cheat path uses.
        internal static int ParseStorageLevel(string opt)
        {
            if (string.IsNullOrEmpty(opt) || opt == "{}")
            {
                return 0;
            }
            try
            {
                FacilityOptJson parsed =
                    Newtonsoft.Json.JsonConvert.DeserializeObject<FacilityOptJson>(opt);
                return parsed != null ? parsed.Level : 0;
            }
            catch (Newtonsoft.Json.JsonException e)
            {
                // Falling back to 0 keeps the load/mutate path crash-free, but for a
                // storage facility a malformed opt silently means capacity 0 (every
                // Goods grant blocked) — log the breadcrumb so the corrupted blob is
                // diagnosable. Mirrors the go SetOpt warn.
                UnityEngine.Debug.LogWarning(
                    $"[LocalFacilityModel] Malformed facility opt JSON — storage level falls back to 0. opt={opt} ({e.Message})");
                return 0;
            }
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
    // ProductionNo / AssignedCrewNo are plain identity/type ints; Direction is a plain
    // 0/1 cosmetic flipX flag (not cheat-relevant, so not Secure*); ProducingStartUnixSec is a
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

        public int ProductionNo { get; set; }

        // The recipe (a production_no value) the accumulated ProducedCount output belongs to.
        // STICKY: it survives ProductionNo → 0 (material-exhaust stop / Keep) so
        // getProducedItems can still grant the right products after the active recipe stopped.
        // Set together with ProductionNo on changeProduction; resynced to ProductionNo on
        // getProducedItems; cleared to 0 on Keep. PLAIN int (a recipe identity, like
        // ProductionNo — not a cheat-relevant amount, so not SecureInt).
        public int ProducedProductionNo { get; set; }

        public SecureInt ProducedCount { get; set; }

        public long? ProducingStartUnixSec { get; set; }

        public int AssignedCrewNo { get; set; }

        // The server's JSON options blob — the PERSISTENCE + WIRE authority for a facility's
        // opt state (the Facility DTO carries it; the DB stores it). Storage facilities encode
        // their upgrade level here as {"level":N}; every other type is "{}". Plain string
        // (the JSON-at-rest is plaintext; the parsed level below is the Secure* mirror).
        public string Opt { get; set; }

        // The storage upgrade level parsed FROM Opt ({"level":N}) — the cheat-relevant numeric
        // (it gates Goods capacity), so it is the SecureInt mirror of the plaintext level in
        // Opt. Opt stays the persistence/wire authority; this is the obfuscated runtime value
        // the capacity gate reads. 0 for a non-storage facility or a blank/malformed opt
        // (mirrors go FFacilityItem.StorageLevel() returning 0 for an unparsed opt; cms
        // StorageLevel rows are 1..N, so a 0 resolves to no capacity). Re-derived through its
        // (SecureInt) cast on every opt write so it is never left `default`.
        public SecureInt StorageLevel { get; set; }
    }

    // Newtonsoft target for a facility `opt` JSON blob's level field — {"level":N}. Storage
    // facilities encode their upgrade level here (the localbackend mirror of go's
    // wfacility.InitialOpt / SetOpt's storageLevel parse). A blank / "{}" / malformed opt
    // leaves Level at 0 (the default), matching go's StorageLevel()==0 for an unparsed opt.
    // Unknown extra keys are ignored (Newtonsoft default). Plain settable POCO.
    internal sealed class FacilityOptJson
    {
        [Newtonsoft.Json.JsonProperty("level")]
        public int Level { get; set; }
    }
}
#endif
