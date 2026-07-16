#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Backend.Local.World;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Local
{
    // SERVER-PARITY: go/lobbyd/route/facility/facility.go#handleStatus — change both sides
    // SERVER-PARITY: go/lobbyd/route/facility/buy.go#handleBuy — change both sides
    // SERVER-PARITY: go/lobbyd/route/facility/level_up_storage.go#handleLevelUpStorage — change both sides
    // SERVER-PARITY: go/lobbyd/route/facility/change_production.go#handleChangeProduction — change both sides
    // SERVER-PARITY: go/lobbyd/route/facility/add_produced_count.go#handleAddProducedCount — change both sides
    // SERVER-PARITY: go/lobbyd/route/facility/get_produced_items.go#handleGetProducedItems — change both sides
    // SERVER-PARITY: go/lobbyd/route/facility/get_all_produced_items.go#handleGetAllProducedItems — change both sides
    // Facility domain localbackend (the "API/business" half of the domain's two-class
    // split: LocalFacilityDatabase = DB queries, this = API processing). This class is the
    // localbackend authority for the Facility domain (LOCALBACKEND.md §4 Layer 3 / the go server's
    // facility.go): it implements BOTH
    //   - ILocalStatusLoader (the LOAD half: assemble the L2C FacilityStatus from the
    //     database and publish it) with Order => 2 (the Facility slot, matching
    //     RemotePostLoginGameStateLoader's item 0 -> crew 1 -> facility 2 -> fleet 3 ->
    //     mail 4 -> track 5 order — item + crew load BEFORE facility so the load-time
    //     batch settlement below can consume materials and read the derived crew), and
    //   - IFacilityBackend (the MUTATION half: Move / Keep / Buy / AssignCrew /
    //     LevelUpStorage, faithful mirrors of go's facility handlers — plus the dev-only
    //     CheatStorageLevelAsync that LocalCheatBackend delegates to, because this backend
    //     owns the facility model/DB).
    //
    // SINGLE shared instance (the cheat-defense load-bearing invariant): the loader role
    // populates the in-memory Secure* model, and the mutation role validates against THAT
    // same model — so both roles MUST run on one object. The DI registration enforces this
    // (one Lifetime.Singleton registered As<ILocalStatusLoader>().AsSelf(), injected into
    // FacilityBackendResolverForDev as the concrete LocalFacilityBackend). Two instances
    // would let Move validate a model the loader never filled → every Move rejects
    // InvalidState (stale-model guard) even right after a successful load.
    //
    // Mirrors LocalFleetBackend for the load, plus the Move/Buy authority:
    //   - the ctor takes LocalBackend so the load stamps backend.ActiveSaveId into the
    //     model (the Move/Buy freshness guard reads LoadedForSaveId). This is pure business:
    //     the persistence tx is OWNED BY THE DB LAYER (ILocalFacilityDatabase) — the backend
    //     has NO conn / no RunInTransactionAsync / no inline SQL. This split is go-faithful:
    //     go's facility handler validates against `genv` and composes the request, then calls
    //     the atomic `wdb.Save*` persist primitive (e.g. SaveFacilityBuy, itself a cross-table
    //     facilities+items write) — backend == handler, DB layer == wdb primitive. It
    //     still uses backend.ActiveSaveId (userId + freshness) and backend.OpenedSteamId /
    //     BackupVerifiedAsync (the operation-level .bak refresh stays here — only the TX
    //     moved down); those are internal + same-assembly, accessible here;
    //   - ICmsProvider is injected for the IsMovable gate on a Placed reposition;
    //   - the model is exposed (internal Model) so the load and Move both reach the one
    //     model on this single instance.
    public sealed class LocalFacilityBackend : IFacilityBackend, ILocalStatusLoader
    {
        private readonly LocalBackend backend;
        private readonly ILocalFacilityDatabase db;
        private readonly NetworkEventBus eventBus;
        private readonly ICmsProvider cms;

        // The SHARED in-memory items model (DI singleton — the SAME instance LocalItemBackend
        // loads). Buy is a cross-domain mutation: it spends material STACK items, and items
        // have no IItemBackend, so the MODEL spend happens here (STEAM_BUILD_MODE.md —
        // item-quantity changes live inside the Facility/Mail mutation backends). Buy validates
        // material sufficiency against this Secure* model (the cheat-defense check, never the
        // display-cache ItemStore) and, after the DB buy tx commits, deducts the materials from
        // this model here (SpendStack). The matching items-TABLE deduction happens INSIDE that
        // tx, in LocalFacilityDatabase.SaveBuyAsync (via the items DB) — model and DB stay in
        // lockstep (the DB deducts during commit, the model deducts right after).
        private readonly LocalItemModel itemModel;

        // The in-memory authoritative facility model (the genv mirror; LOCALBACKEND.md §3/§4).
        // A SHARED DI singleton (like LocalItemModel / LocalTrackModel), NOT `new`d here: the
        // Facility loader populates it AND the localbackend storage-capacity gate (LocalStorageGuard,
        // invoked by the Mail/Cheat/Track Goods-grant backends) reads its PlacedStorageCapacity
        // — so the placed-storage level the gate validates against is the very state THIS
        // backend's loader/mutations maintain. The cheat-defense invariant (one model, loader +
        // mutation authority on this single backend instance) is unchanged: this backend is the
        // only thing that loads/mutates the model; the grant backends only READ its capacity.
        // (Facility wraps state / pos_x / pos_y / produced_count / storage-level in SecureInt —
        // the cheat-relevant numerics — and stamps the loaded save id for the Move/Buy/Keep
        // freshness guard.)
        private readonly LocalFacilityModel model;

        // Serializes the WHOLE of Move + Buy (validate -> tx -> mutate -> publish) on this
        // instance. Both mutations validate against the in-memory models BEFORE their first
        // await (the tx) and mutate AFTER commit, so without this lock two overlapping calls
        // (e.g. a rapid double-click while the first is awaiting its tx) would BOTH validate
        // pre-spend and BOTH commit — overspending materials, driving an item amount negative,
        // or buying two facilities past the cap. Online the go server serializes every request
        // per session (one genv, one goroutine at a time); in localbackend there is no go server
        // to serialize, so this lock plays that role. ONE lock shared by Move + Buy because they
        // share the same facility + items models — a Buy spend and a Move must not interleave
        // either. The lock is held across the tx await and the post-commit mutate+publish, so a
        // second caller blocks until the first has fully published its result.
        private readonly System.Threading.SemaphoreSlim mutationLock =
            new System.Threading.SemaphoreSlim(1, 1);

        // Track 적립 진입점 (단일 LocalTrackBackend) — Buy 의 backing-item GetItem 적립
        // (GO_RULE 훅 규칙의 localbackend 미러).
        private readonly LocalTrackBackend trackBackend;

        // The SHARED crew model (DI singleton — the SAME instance LocalCrewBackend loads).
        // AssignCrew is a cross-domain mutation: it writes crews.assigned_id, and crew has
        // no ICrewBackend, so the crew-side validation + model mutation happen HERE (the
        // LocalItemModel/Buy precedent). Keep also clears its facility's crew through it.
        private readonly LocalCrewModel crewModel;

        // The crews DB — AssignCrew persists its change-set through the crews table's own
        // tx-owning primitive (UpdateAssignmentsAsync, the go wdb.SaveCrewAssignments
        // mirror; assignCrew touches ONLY crews, so no facility SQL is involved).
        private readonly ILocalCrewDatabase crewDb;

        // The single sanctioned derived-view helper (the go RebuildDerivedAssignments
        // mirror): force-loads the crew model if needed and refills every facility/ship
        // derived assignment field. Run before EVERY assignment-showing emission and
        // before Keep (which must know the facility's current crew to clear it).
        private readonly LocalAssignmentRebuilder rebuilder;

        // The SHARED in-memory fleet model (the SAME DI singleton LocalFleetBackend loads,
        // which also owns the FirstFleet's cargo manifest). The 선창 (cargo) fallback: when a
        // facility material consume is short on the itemstore AND the FirstFleet is docked at the
        // homestead, the shortfall is drawn from the fleet's cargo (itemstore-first, then cargo)
        // — the localbackend mirror of the go server's witem.ConsumeWithCargoFallback. This backend
        // READS the cargo amount (CargoAmountByNo), splits each consume itemstore-first/cargo,
        // persists the new cargo column in the SAME consume tx (fleets after facilities), and
        // mutates the model post-commit (ApplyCargo). NEVER `new`d here — the SAME shared Secure*
        // model the Fleet loader fills, so the cheat-defense invariant (validate/mutate the model
        // the loader populated, never a Store) holds. IsFirstFleetDockedAtHomestead validates the
        // docking gate against this model's Secure* FleetModelEntry (TargetPos/Pos), never the Store.
        private readonly LocalFleetModel fleetModel;

        // The fleets DB — the cargo fallback persists the FirstFleet's new cargo column via
        // UpdateCargo(conn, …) INSIDE each consume tx (the conn-taking, synchronous DB→DB edge,
        // mirroring itemDb.DeductStack / crewDb.UpdateAssignments). The fleets UPDATE comes AFTER
        // the facilities write — canonical lock order items → facilities → fleets (GO_RULE.md;
        // documented in this file's DB-half LocalFacilityDatabase header).
        private readonly ILocalFleetDatabase fleetDb;

        // The localbackend witem mirror — the shared item-economy math/model-op layer (the go
        // world/witem twin). This backend (the route) owns the tx / lock / publish / freshness;
        // the world owns the item folds, storage gate, spend/grant builders, and the
        // itemstore-first/선창 split (ConsumeWithCargoFallback). A DI singleton (already registered
        // in ProjectLifetimeScope), resolved into the new ctor param automatically. The PURE
        // methods may be called pre-tx; the model-MUTATING ones (ConsumeStackItemToDiff /
        // ApplyGrantedRows) are called POST-COMMIT here (mutate-after-commit), and the route still
        // owns every eventBus.Publish (R8).
        private readonly LocalItemWorld itemWorld;

        // The localbackend wfleet mirror — the shared thin fleet-domain logic (the go world/wfleet
        // twin). This backend's 선창 (cargo) fallback gates on the homestead dock judgment via the
        // single LocalFleetWorld.IsFirstFleetDockedAtHomestead — both this backend and
        // LocalFleetBackend call the SAME method, so the gate can never drift between domains. A
        // DI singleton over the SAME shared LocalFleetModel this backend already injects, so the
        // gate reads the very Secure* fleet state the Fleet loader fills (the cheat-defense
        // invariant is unchanged).
        private readonly LocalFleetWorld fleetWorld;

        // The localbackend wfacility mirror — the THIN facility-domain logic (the go world/wfacility
        // twin): the freshly created facility's initial opt and the derived crew-assignment view.
        // This backend's Buy route delegates the initial-opt computation to it
        // (facilityWorld.InitialOpt), keeping the {"level":1}-for-Storage rule single-sourced (the
        // world in turn delegates to the shared LocalFacilityDatabase.InitialOptFor static the L1
        // grant router and New-Game seed also call). A DI singleton (registered in
        // ProjectLifetimeScope) over the SHARED LocalAssignmentRebuilder this backend already
        // injects.
        private readonly LocalFacilityWorld facilityWorld;

        public LocalFacilityBackend(
            LocalBackend backend, ILocalFacilityDatabase db, NetworkEventBus eventBus,
            ICmsProvider cms, LocalItemModel itemModel, LocalFacilityModel model,
            LocalTrackBackend trackBackend, LocalCrewModel crewModel,
            ILocalCrewDatabase crewDb, LocalAssignmentRebuilder rebuilder,
            LocalFleetModel fleetModel, ILocalFleetDatabase fleetDb,
            LocalItemWorld itemWorld, LocalFleetWorld fleetWorld,
            LocalFacilityWorld facilityWorld)
        {
            this.backend = backend;
            this.db = db;
            this.eventBus = eventBus;
            this.cms = cms;
            this.itemModel = itemModel;
            this.model = model;
            this.trackBackend = trackBackend;
            this.crewModel = crewModel;
            this.crewDb = crewDb;
            this.rebuilder = rebuilder;
            this.fleetModel = fleetModel;
            this.fleetDb = fleetDb;
            this.itemWorld = itemWorld;
            this.fleetWorld = fleetWorld;
            this.facilityWorld = facilityWorld;
        }

        public int Order => 2;

        // The single in-memory model, shared by the load (populates it) and Move (mutates
        // it after its tx commits) on this same backend instance. Exposed internal for the
        // editor test runner to drive the load/mutate sequence through the public surface.
        internal LocalFacilityModel Model => model;

        // The SHARED crew model — exposed public so RunBootDiSmoke can assert reference
        // equality between the DI-resolved LocalCrewModel singleton and the instance
        // injected here (the cheat-defense invariant: one model, two backends).
        public LocalCrewModel CrewModel => crewModel;

        // The localbackend facility/status authority — a faithful mirror of go's facility.go
        // handleStatus (the BATCH production-settlement write path). HISTORICALLY a pure load
        // (rows → model → publish), it is now ALSO a WRITE path: after loading the model it
        // settles elapsed production for EVERY placed, production-capable facility in ONE
        // deterministic pass (a batch addProducedCount), consuming materials cumulatively so no
        // double-spend, then publishes the SETTLED FacilityStatus (plus a cumulative
        // ItemDiffEvent) — so a returning player gets all elapsed production settled in
        // one pass instead of firing N per-facility AddProducedCount calls. This is the
        // localbackend analog of the go server serving facility/status: it is the "status-equivalent point".
        //
        // The whole settle → persist → publish block runs under mutationLock (like every other
        // mutation here) — without it a concurrent Buy/Move/Keep during the login sweep could
        // validate against a half-settled model. The settlement byte-for-byte mirrors the go server
        // settleAllFacilities + AddProducedCountAsync steps (4)-(9): facility_id-asc order, the
        // cumulative `consumed` accounting, the carry-vs-stop clock model, sticky
        // produced_production_no, NO GetItem hook (consumption only). See SettleAllFacilities.
        //
        // FORCED LOADER ORDER (the localbackend nil-guard mirror): item (Order 0) + crew (Order 1)
        // load BEFORE facility (Order 2), so at settlement time the shared item model is
        // populated (to consume materials) and the crew model is loaded (so EnsureRebuiltAsync
        // can derive AssignedCrewNo). Defensively, if the crew model is not loaded we SKIP
        // settlement and publish the unsettled status (the go server's CodeInvalidState analog —
        // in localbackend we never crash a login, we just emit the load-only status).
        //
        // SERVER-PARITY: go/lobbyd/route/facility/facility.go#handleStatus — change both sides
        public async UniTask LoadAndPublishAsync()
        {
            // Hold the lock across the whole load → settle → persist → publish block (see
            // mutationLock): the settlement mutates the item + facility models and persists, so a
            // concurrent Buy/Move/Keep must not validate against a half-settled model. Every path
            // below stays inside the try so the finally always releases.
            await mutationLock.WaitAsync();
            try
            {
                // Load the model + rebuild the derived crew view (the shared load helper).
                await LoadModelAsync();

                // Batch settlement (the go handleStatus write path). Defensive guard: only settle
                // when the crew model is loaded (EnsureRebuiltAsync force-loads it, so this should
                // always hold post-rebuild — but skip-and-publish rather than mis-settle if not).
                // The item model is load-only (no stamp); the facility model's freshly-stamped
                // LoadedForSaveId is the proxy that the post-login pass populated the shared models.
                List<Item> itemDiff = null;
                if (crewModel.LoadedForSaveId != null)
                {
                    itemDiff = await SettleAllFacilities();
                }

                // Build the response from the (now SETTLED) model and publish it — identical in
                // shape to a server response, so FacilityStore is unchanged across modes.
                var status = new FacilityStatus
                {
                    Facilities = model.ToStatusDtos(),
                };
                eventBus.Publish<FacilityStatus>(status);

                // ADDITIONALLY publish the cumulative ItemDiffEvent (negative deltas) so ItemStore
                // reflects the consumed materials — the localbackend item bridge (the AddProducedCountAsync
                // discipline; DispatchResponseEffects does not run in localbackend). Only when non-empty.
                if (itemDiff != null && itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // Loads the active save's facility rows into the authoritative model (clear-then-replace,
        // stamping the active save id for the mutation freshness guard) and rebuilds the derived
        // AssignedCrewNo view (the go DeriveAssignedCrew mirror; EnsureRebuiltAsync force-loads the
        // crew model if needed). Shared by LoadAndPublishAsync (which then settles + publishes) and
        // the test-only load path below. LoadAndPublishAsync only runs with an active save context,
        // so GetValueOrDefault() yields the real active save id.
        private async UniTask LoadModelAsync()
        {
            List<FacilityRow> rows = await db.GetActiveSaveFacilityRowsAsync();
            model.LoadFrom(rows, backend.ActiveSaveId.GetValueOrDefault());
            await rebuilder.EnsureRebuiltAsync();
        }

        // TEST-ONLY load path: load the model + rebuild + publish the (UN-settled) FacilityStatus,
        // WITHOUT running the batch settlement. The per-facility production endpoint tests
        // (AddProducedCount / GetProducedItems / ChangeProduction / AssignCrew) seed a producing
        // facility then load and exercise ONE endpoint in isolation — the go server analog is calling
        // that endpoint without a preceding facility/status, so those tests must NOT have the load
        // settle their seeded state out from under them. Production code always uses
        // LoadAndPublishAsync (which DOES settle); this exists solely so the legacy per-facility
        // tests keep their isolated semantics. public (not internal) because the editor test
        // assembly cannot see Assembly-CSharp internals (no [InternalsVisibleTo]); it is on the
        // concrete class only, NOT on IFacilityBackend / ILocalStatusLoader, so the production port
        // surface is unchanged and no production caller can reach it.
        public async UniTask LoadAndPublishWithoutSettleAsync()
        {
            await mutationLock.WaitAsync();
            try
            {
                await LoadModelAsync();
                var status = new FacilityStatus
                {
                    Facilities = model.ToStatusDtos(),
                };
                eventBus.Publish<FacilityStatus>(status);
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // Runs the localbackend facility/status BATCH production settlement — the byte-for-byte mirror
        // of go's settleAllFacilities + the per-facility AddProducedCountAsync steps (4)-(9).
        // Settles EVERY placed, production-capable facility in ONE pass, consuming shared
        // materials cumulatively (no double-spend), persists all changes in ONE atomic tx, mutates
        // the in-memory models post-commit, and returns the cumulative consumed-material itemDiff
        // (negative deltas; null/empty when nothing settled) for the caller to publish as an
        // ItemDiffEvent. Caller holds mutationLock. NO GetItem hook (consumption only).
        //
        // Determinism + no double-spend (the cumulative invariant): facilities settle in
        // facility_id ASCENDING order; `consumed` is the ONLY running state. ownedByNo(no) =
        // itemModel.OwnedAmount(no) - consumed[no] returns the LIVE owned amount MINUS what
        // earlier (lower facility_id) facilities already consumed THIS pass, so a facility's
        // affordability is net of its predecessors — facility B can only use the material facility
        // A left. The shared itemModel is NEVER mutated mid-pass; the merged spends are applied
        // ONCE, post-commit (SpendStack), keeping a mid-pass tx failure model-clean (mutate-after-
        // commit → model == DB). Each facility's spends fold into BOTH the pass-wide mergedSpends
        // (the single persisted/published total) and `consumed` (so the next facility sees the
        // reduction), each exactly once.
        //
        // Per-facility decision (the AddProducedCountAsync silent-skip mirror): ProductionNo == 0
        // or CMS recipe missing → skip; AssignedCrewNo == 0 → skip; timeCount <= 0 → skip;
        // materialCount < 1 (against the cumulative ownedByNo) → skip. A skipped facility settles
        // nothing and the pass continues (AC-4). produced = min(timeCount, materialCount); the
        // stop model is time-limited (advance producing_start_unix_sec by durationSec*produced, keep
        // production_no) vs material-limited (production_no = 0, producing_start_unix_sec PRESERVED,
        // produced_production_no STICKY). A facility that settles nothing leaves no row.
        private async UniTask<List<Item>> SettleAllFacilities()
        {
            long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            // The ONLY running ITEMSTORE state: per-item_no amount already consumed from the
            // itemstore by earlier (lower facility_id) facilities this pass. ownedByNo subtracts it
            // from the live owned amount so each facility's affordability is net of its
            // predecessors (no double-spend).
            var consumed = new Dictionary<int, long>();
            // The pass-wide merged ITEMSTORE spends (per distinct item_no) — the single total
            // persisted + applied + published. Folds every facility's itemstore consumption by
            // item_no (the cargo part is tracked separately, below).
            var mergedSpends = new Dictionary<int, long>();

            // 선창 (cargo) fallback — the SECOND cumulative map, the mirror of `consumed` for the
            // FirstFleet's cargo (the go server's settleAllFacilities consumedCargo). When the fleet
            // is docked, ownedByNo ALSO counts the cargo net of what earlier facilities already
            // drew from it (tracked here), so facility B sees the cargo facility A consumed — no
            // intra-batch double-spend. Each spend is split itemstore-first then cargo; all cargo
            // draws fold into ONE shared parsed slot list (cargoSlots), marshaled once into ONE
            // newCargoJson → ONE fleets UPDATE → ONE published fleet (the go server's single newCargo).
            bool docked = fleetWorld.IsFirstFleetDockedAtHomestead();
            fleetModel.TryGetFirstEntry(out FleetModelEntry fleet); // null-safe below
            var consumedCargo = new Dictionary<int, long>();
            List<CargoSlot> cargoSlots =
                (docked && fleet != null) ? fleetModel.ParseCargoSlots(fleet) : null;
            bool cargoChanged = false;

            // One row per facility that actually settled (the per-UPDATE payload + the post-commit
            // memory-mirror source). Built in facility_id-asc order (deterministic).
            var settlementRows = new List<FacilitySettlementRow>();
            // The settled entries paired with their row, so the post-commit model mirror can call
            // ApplyAddProducedCount on the right entry without a second lookup.
            var settledEntries = new List<(FacilityModelEntry Entry, FacilitySettlementRow Row)>();

            foreach (FacilityModelEntry entry in model.EntriesByFacilityIdAsc())
            {
                // Caller's placed check (settleFacilityOnce assumes placed) — skip anything else.
                if ((EFacilityState)(int)entry.State != EFacilityState.Placed)
                {
                    continue;
                }

                // (4) A recipe must be running and resolvable — else nothing to settle (skip).
                if (entry.ProductionNo == 0)
                {
                    continue;
                }
                CmsProductionRow prod = cms.GetProduction(entry.ProductionNo);
                if (prod == null)
                {
                    continue;
                }

                // (5) A crew must be assigned (the clock only ticks with a crew) — skip if none.
                if (entry.AssignedCrewNo == 0)
                {
                    continue;
                }

                // (6) At least one full duration must have elapsed — else nothing to settle.
                int timeCount = ComputeTimeCount(entry.ProducingStartUnixSec, prod.DurationSec, nowSec);
                if (timeCount <= 0)
                {
                    continue;
                }

                // (7) materialCount against the CUMULATIVE owned amount: fold the per-cycle
                // requirement per DISTINCT item_no (a recipe listing the same item_no twice sums
                // once — the localbackend fold-by-distinct-item_no convention, matching
                // AddProducedCountAsync), then take min over materials of floor(ownedNet /
                // perCycle). Empty materials → unbounded (= timeCount). ownedNet subtracts
                // `consumed` so facility B sees what facility A left.
                Dictionary<int, long> perCycleByNo = itemWorld.FoldMaterialNeeds(
                    prod.MaterialItemNos, prod.MaterialItemAmounts);

                int materialCount = timeCount;
                foreach (KeyValuePair<int, long> need in perCycleByNo)
                {
                    consumed.TryGetValue(need.Key, out long already);
                    long ownedNet = itemModel.OwnedAmount(need.Key) - already;
                    // ownedByNo also counts the docked cargo, net of what earlier facilities drew
                    // from it (consumedCargo) — the go server's ownedByNo cargo extension (A6).
                    if (docked && fleet != null)
                    {
                        consumedCargo.TryGetValue(need.Key, out long cargoAlready);
                        ownedNet += fleetModel.CargoAmountByNo(fleet, need.Key) - cargoAlready;
                    }
                    long affordable = ownedNet / need.Value;
                    if (affordable < materialCount)
                    {
                        materialCount = (int)affordable;
                    }
                }
                if (materialCount < 1)
                {
                    // Cannot pay even one cycle (net of prior consumption) — silent skip (AC-4).
                    continue;
                }

                // (8) produced = min(timeCount, materialCount) (>= 1). The materials consumed are
                // perCycle * produced per distinct item_no. Each spend is split ITEMSTORE-FIRST then
                // cargo, using BOTH cumulative maps so a later facility sees both reductions:
                //   invAvail = OwnedAmount - consumed[no] (clamped >= 0); invPart = min(spend, invAvail);
                //   cargoPart = spend - invPart.
                // The inv part folds into mergedSpends + consumed (the itemstore total); the cargo
                // part decrements the shared cargoSlots list + folds into consumedCargo. ownedByNo
                // above already guaranteed inv + cargo covers the spend, so cargoPart never exceeds
                // the remaining cargo. This is the localbackend mirror of the go server settleAllFacilities
                // per-spend inv-first/cargo split.
                int produced = timeCount < materialCount ? timeCount : materialCount;
                foreach (KeyValuePair<int, long> need in perCycleByNo)
                {
                    long spend = need.Value * produced;
                    // Route each spend through the SAME named batch door as the single-shot consume —
                    // the itemstore-first/선창-fallback split with the cross-facility accumulators
                    // (consumed / consumedCargo / mergedSpends) advanced BY REF and cargoSlots mutated
                    // in place, so a later (higher facility_id) facility sees both reductions (no
                    // intra-batch double-spend). The facility iteration stays here (L6). Returns whether
                    // THIS spend drew from cargo — OR it into the running flag.
                    bool drewCargo = itemWorld.ConsumeWithCargoFallbackBatch(
                        need.Key, spend, mergedSpends, cargoSlots, consumed, consumedCargo);
                    cargoChanged = cargoChanged || drewCargo;
                }

                // (9) Stop model (produced_production_no never written here — STICKY):
                //   - time-limited (materialCount >= timeCount): carry the clock forward from the
                //     ORIGINAL start by durationSec * produced (leftover sub-cycle preserved), keep
                //     production_no — production keeps running.
                //   - material-limited (materialCount < timeCount): production_no = 0 (the STOP),
                //     producing_start_unix_sec PRESERVED (NOT advanced, NOT nulled), crew left assigned.
                int newProducedCount = (int)entry.ProducedCount + produced;
                long? newStartUnixSec;
                int newProductionNo;
                if (materialCount >= timeCount)
                {
                    // ProducingStartUnixSec is non-null here (timeCount > 0 required it).
                    newStartUnixSec = entry.ProducingStartUnixSec.Value + (long)prod.DurationSec * produced;
                    newProductionNo = entry.ProductionNo;
                }
                else
                {
                    newStartUnixSec = entry.ProducingStartUnixSec;
                    newProductionNo = 0;
                }

                var row = new FacilitySettlementRow
                {
                    FacilityId = entry.FacilityId,
                    NewProducedCount = newProducedCount,
                    NewProductionNo = newProductionNo,
                    NewProducingStartUnixSec = newStartUnixSec,
                };
                settlementRows.Add(row);
                settledEntries.Add((entry, row));
            }

            // Nothing settled AND nothing to spend → skip the tx entirely (idempotency / no-op
            // pass; the go len(settled)==0 short-circuit). Return null so the caller publishes no
            // ItemDiffEvent.
            if (settlementRows.Count == 0 && mergedSpends.Count == 0)
            {
                return null;
            }

            // Marshal the merged cargo delta ONCE (the go server's single newCargo). Null when no
            // cargo was drawn (no fleets write); NULL string when the cargo emptied.
            string newCargoJson = cargoChanged
                ? LocalFleetModel.MarshalCargoSlots(cargoSlots)
                : null;
            int fleetIdx = fleet != null ? fleet.FleetIdx : 0;

            // (10) Persist (the FIRST await) — merged ITEMSTORE deductions + one facility UPDATE
            // per settled row, plus ONE fleets.cargo UPDATE when cargo was drawn, in ONE atomic tx
            // (lock order items → facilities → fleets). On a DB throw, leave all models untouched
            // (mutate-after-commit) and skip publishing — the published status below still reflects
            // the loaded (unsettled) model, so model == DB holds.
            try
            {
                await db.SaveStatusBatchSettlementAsync(
                    backend.ActiveSaveId.Value.Value, settlementRows, mergedSpends,
                    fleetIdx, newCargoJson, cargoChanged);
            }
            catch
            {
                return null;
            }

            // (11) After commit (main thread via the resumed SyncContext): mirror each settled
            // facility's post-settlement fields into the model (ApplyAddProducedCount leaves
            // produced_production_no untouched — STICKY), then deduct the merged ITEMSTORE spends
            // from the shared items model ONCE, building the cumulative NEGATIVE-delta itemDiff for
            // the ItemDiffEvent (cargo is NOT in this diff — it rides the fleet publish), mirror the
            // merged cargo decrement into the fleet model, and (when cargo changed) publish the
            // updated FirstFleet (silent cargo refresh, no ship-roster blanking — the C4 path).
            // Refresh the write-driven backup ONCE for the whole tx. NO GetItem accumulation
            // (consumption only). NO crew change.
            foreach ((FacilityModelEntry entry, FacilitySettlementRow row) in settledEntries)
            {
                model.ApplyAddProducedCount(
                    entry, row.NewProducedCount, row.NewProductionNo, row.NewProducingStartUnixSec);
            }

            List<Item> itemDiff = itemWorld.ConsumeStackItemToDiff(mergedSpends);

            if (cargoChanged && fleet != null)
            {
                fleetModel.ApplyCargo(fleet, cargoSlots);
            }

            await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

            // Publish the updated FirstFleet when cargo was drawn — co-located with the cargo
            // model mutation (the caller LoadAndPublishAsync publishes the FacilityStatus +
            // ItemDiffEvent; the fleet publish is owned here because the cargo state lives here).
            if (cargoChanged && fleet != null)
            {
                PublishCargoChangedFleet(fleet);
            }

            return itemDiff;
        }

        // The localbackend Facility-Keep authority — a faithful mirror of go's facility.go
        // handleKeep (the inverse of Move/placement: pull a Placed facility back into the
        // Inventory). Like Move, ALL read/validate/decide runs BEFORE the first await,
        // against the in-memory Secure* model (NEVER the Store, NEVER a per-request DB read);
        // the DB tx is the first await; the model mutation + BackupVerified + Publish run
        // AFTER the tx commits, on the main thread (UniTask resumes the continuation on the
        // captured SyncContext — the established Move/LocalItemBackend pattern). On a tx throw
        // the model is still untouched (we mutate only after commit), so the reject leaves
        // model==DB consistent.
        //
        // Reject codes mirror go (specific reason per rejection): not-found -> InvalidParam (go
        // conflates the missing-facility case to InvalidParam, as handleMove does); not Placed ->
        // FacilityNotPlaced; CMS row says not-keepable (or row absent) -> FacilityNotKeepable;
        // uncollected/collectable output -> FacilityOutputUncollected; stale/never-loaded model ->
        // InvalidState (the localbackend freshness guard, no go analogue — go's genv is always the live
        // session); a tx throw -> InvalidState (the established localbackend tx-throw reject — see Move).
        // go gates Keep on State==Placed && cmsRow.IsKeepable && no pending production.
        //
        // SERVER-PARITY: go/lobbyd/route/facility/facility.go#handleKeep — change both sides
        public async UniTask<NetworkResponse<FacilityKeep>> KeepAsync(
            FacilityId facilityId,
            Action<FacilityKeep> onSuccess = null,
            Action<Proto> onError = null)
        {
            // Serialize the whole mutation on this instance (see mutationLock): hold the lock
            // across validate -> tx -> mutate -> publish so a concurrent Move/Buy/Keep can't
            // validate against the same model while this call is mid-flight. Every return path
            // below stays inside the try so the finally always releases.
            await mutationLock.WaitAsync();
            try
            {
                // (1) Freshness guard (LOCALBACKEND.md G1): the in-memory model must have been
                // loaded for the CURRENTLY active save. null = never loaded; a mismatch = a
                // stale model loaded for a different save. Either way reject InvalidState.
                if (model.LoadedForSaveId == null || model.LoadedForSaveId != backend.ActiveSaveId)
                {
                    return RejectKeep(EErrorCode.InvalidState, onError);
                }

                // (2) Exists — not-found rejects InvalidParam (mirror handleMove's not-found).
                if (!model.TryGetEntry((ulong)facilityId, out FacilityModelEntry entry))
                {
                    return RejectKeep(EErrorCode.InvalidParam, onError);
                }

                // (3) State gate — go handleKeep keeps ONLY a Placed facility; anything else
                // (Inventory, Producing, …) -> FacilityNotPlaced (specific reason).
                var state = (EFacilityState)(int)entry.State;
                if (state != EFacilityState.Placed)
                {
                    return RejectKeep(EErrorCode.FacilityNotPlaced, onError);
                }

                // (4) Keepable gate — go handleKeep requires cmsRow.IsKeepable. A facility_no
                // absent from CMS yields a null row, which (like go's `!ok`) rejects
                // FacilityNotKeepable — same branch as IsKeepable==false.
                CmsFacilityRow row = cms.GetFacility((FacilityNo)entry.FacilityNo);
                if (row == null || !row.IsKeepable)
                {
                    return RejectKeep(EErrorCode.FacilityNotKeepable, onError);
                }

                // (5) Derived rebuild BEFORE the pending-production gate AND the keep (the go
                // handleKeep RebuildDerivedAssignments mirror): entry.AssignedCrewNo is derived
                // from crews.assigned_id — if the crew model was never loaded this session the
                // field is empty, which would both miscompute the pending-production gate and
                // silently strand the crew's assigned_id in the DB. The forced crew load + rebuild
                // makes the gate correct AND the clear target visible; the crew-clear itself rides
                // the SAME SQLite tx as the facilities UPDATE inside db.KeepFacilityAsync.
                await rebuilder.EnsureRebuiltAsync();

                // (5b) Pending-production gate (the go handleKeep hasPendingProduction mirror):
                // reject Keep when the facility has uncollected OR immediately-collectable output —
                // Keeping it off-map would strand it. This is the shared THREE-condition predicate
                // (produced_count > 0, OR crew + recipe + elapsed time + materials for >= 1 cycle),
                // NOT a bare produced_count check: a facility mid-run whose time has elapsed but is
                // unsettled (and still has crew + materials) must also be blocked, while one with
                // elapsed time but no crew or no materials must NOT be (the stop-model fix).
                long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                if (HasPendingProduction(entry, nowSec))
                {
                    return RejectKeep(EErrorCode.FacilityOutputUncollected, onError);
                }

                int assignedCrewNo = entry.AssignedCrewNo;

                // (6) Persist (the FIRST persisting await) — delegate to the DB layer, which
                // owns the tx: the facilities UPDATE plus (when assigned) the crew-assignment
                // clear, atomically. The new state is Inventory (plain enum int). On any DB
                // throw, reject InvalidState — the models are still untouched (mutation
                // happens only after the await returns = after commit), so model == DB holds.
                try
                {
                    await db.KeepFacilityAsync(
                        backend.ActiveSaveId.Value.Value, entry.FacilityId,
                        (int)EFacilityState.Inventory, assignedCrewNo);
                }
                catch
                {
                    return RejectKeep(EErrorCode.InvalidState, onError);
                }

                // (7) After commit (main thread via the resumed SyncContext): mutate the model
                // (ApplyKeep zeroes the derived AssignedCrewNo — the go handleKeep memory
                // zeroing mirror) AND the shared crew model (the crews-row clear's memory
                // mirror), refresh the write-driven backup (once per committed tx —
                // LOCALBACKEND.md §6 step 5), build the PLAIN DTO, publish the L2C
                // FacilityKeep so FacilityStore ingests it exactly like a server response,
                // then fire onSuccess. Explicit <FacilityKeep> on Publish avoids the
                // T=object boxing path.
                model.ApplyKeep(entry);
                if (assignedCrewNo != 0 &&
                    crewModel.TryGetEntry(assignedCrewNo, out CrewModelEntry keptCrew))
                {
                    crewModel.ApplyAssignment(keptCrew, 0, 0);
                }
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                Facility dto = model.ToDto(entry);
                var keep = new FacilityKeep { Facility = dto };
                eventBus.Publish<FacilityKeep>(keep);
                onSuccess?.Invoke(keep);

                return new NetworkResponse<FacilityKeep> { IsSuccess = true, Data = keep };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // The localbackend Facility-AssignCrew authority — a faithful mirror of go's facility.go
        // handleAssignCrew. Declarative last-write-wins: crewNo != 0 assigns that crew to
        // the target facility, auto-moving it off any other facility and auto-unassigning
        // the target's previous crew; crewNo == 0 unassigns the target's current crew.
        // crews.assigned_id is the ONLY persisted state — the facility-side AssignedCrewNo
        // is a derived memory view refreshed via the rebuilder after the write. The whole
        // change-set commits in ONE tx (crewDb.UpdateAssignmentsAsync — the go
        // SaveCrewAssignments single-batch mirror).
        //
        // Validations (same order + same reject codes as go, asserted by the parity tests):
        // crew exists; crew_assign_type == Facility (a facility-type crew may work ANY
        // facility — no per-facility whitelist); target facility exists — each →
        // InvalidParam. Freshness / tx-throw → InvalidState (the established localbackend
        // convention).
        //
        // SERVER-PARITY: go/lobbyd/route/facility/facility.go#handleAssignCrew — change both sides
        public async UniTask<NetworkResponse<FacilityAssignCrew>> AssignCrewAsync(
            FacilityId facilityId, CrewNo crewNo,
            Action<FacilityAssignCrew> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // (1) Freshness guard (LOCALBACKEND.md G1) on the facility model.
                if (model.LoadedForSaveId == null || model.LoadedForSaveId != backend.ActiveSaveId)
                {
                    return RejectAssign(EErrorCode.InvalidState, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;

                // (2) Force-load the crew model + bring every derived view current — the
                // change-set below reads the target's CURRENT crew from the derived field
                // (the go handler's RebuildDerivedAssignments call). An await before the
                // remaining validations is safe: mutationLock serializes the whole call
                // (the TargetAsync tilemap-await precedent).
                await rebuilder.EnsureRebuiltAsync();

                // (3) Target facility exists — not-found rejects InvalidParam.
                if (!model.TryGetEntry((ulong)facilityId, out FacilityModelEntry target))
                {
                    return RejectAssign(EErrorCode.InvalidParam, onError);
                }

                // Snapshot the target's CURRENT crew presence BEFORE the change-set rewrites it —
                // the producing-clock branch (step 5b) keys on it for BOTH transitions: an
                // assign-to-crewless stamps the clock (producing_start_unix_sec = now), and an
                // unassign-from-a-crewed-producing-facility STOPS production (production_no = 0,
                // clock left untouched). entry.AssignedCrewNo is the derived view freshly rebuilt
                // at step 2.
                bool wasCrewless = target.AssignedCrewNo == 0;

                int requestedCrewNo = (int)crewNo;
                var changes = new List<CrewAssignChange>();
                var affectedFacilities = new List<FacilityModelEntry> { target };
                var affectedCrews = new List<CrewModelEntry>();

                if (requestedCrewNo != 0)
                {
                    // (4) Crew exists in the user's crews.
                    if (!crewModel.TryGetEntry(requestedCrewNo, out CrewModelEntry crewEntry))
                    {
                        return RejectAssign(EErrorCode.InvalidParam, onError);
                    }

                    // (5) CMS gate: the crew must be facility-assignable. A facility-type
                    // crew may work ANY facility — there is no per-facility whitelist.
                    CmsCrewRow crewRow = cms.GetCrew((CrewNo)requestedCrewNo);
                    if (crewRow == null || crewRow.CrewAssignType != ECrewAssignType.Facility)
                    {
                        return RejectAssign(EErrorCode.InvalidParam, onError);
                    }

                    // Change-set. Target's current crew is displaced to unassigned (unless
                    // it IS the incoming crew — a no-op reassign onto the same spot).
                    int displacedNo = target.AssignedCrewNo;
                    if (displacedNo != 0 && displacedNo != requestedCrewNo)
                    {
                        changes.Add(new CrewAssignChange { CrewNo = displacedNo });
                        if (crewModel.TryGetEntry(displacedNo, out CrewModelEntry displaced))
                        {
                            affectedCrews.Add(displaced);
                        }
                    }

                    // The incoming crew leaves its old facility (the CrewAssignType
                    // partition guarantees a facility crew only ever sits on facilities) —
                    // that facility's derived field changes, so it joins the response.
                    long oldFacilityId = crewEntry.AssignedId;
                    if (oldFacilityId != 0 && oldFacilityId != target.FacilityId &&
                        model.TryGetEntry((ulong)oldFacilityId, out FacilityModelEntry oldFacility))
                    {
                        affectedFacilities.Add(oldFacility);
                    }

                    changes.Add(new CrewAssignChange
                    {
                        CrewNo = requestedCrewNo,
                        AssignedId = target.FacilityId,
                    });
                    affectedCrews.Add(crewEntry);
                }
                else
                {
                    // crewNo == 0: unassign the target's current crew. Idempotent — a
                    // crew-less target yields an empty change-set and just echoes state.
                    int currentNo = target.AssignedCrewNo;
                    if (currentNo != 0)
                    {
                        changes.Add(new CrewAssignChange { CrewNo = currentNo });
                        if (crewModel.TryGetEntry(currentNo, out CrewModelEntry current))
                        {
                            affectedCrews.Add(current);
                        }
                    }
                }

                // (5b) Producing-clock change (the go handleAssignCrew facility-clock mirror;
                // Option A — combined tx). Only ONE transition touches the facility:
                //   - assign branch (request crew != 0, was crewless, a recipe is set): STAMP
                //     producing_start_unix_sec = now — the facility starts ticking. production_no
                //     unchanged.
                //   - else: NO facility change. Removing a crew (explicit unassign OR auto-move
                //     pull) deliberately does NOT clear production_no — the recipe stays SELECTED
                //     and the facility enters the "생산 대기" state (production_no set, no crew).
                //     "Producing" is the production_no AND assigned_crew_no 2-AND (client display
                //     AND localbackend settlement both require a crew), so a crewless facility never
                //     produces even with a recipe set; re-assigning a crew restamps the clock here
                //     and resumes the recipe.
                FacilityProductionClockChange facilityClock = null;
                if (target.ProductionNo != 0 && requestedCrewNo != 0 && wasCrewless)
                {
                    // Assign onto a crewless facility with a recipe — (re)start the clock.
                    long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    facilityClock = new FacilityProductionClockChange
                    {
                        FacilityId = target.FacilityId,
                        ProductionNo = target.ProductionNo,
                        ProducingStartUnixSec = nowSec,
                    };
                }

                // (6) Persist — ONE tx for the facility clock change (when present) THEN the
                // crew change-set (Option A — the go SaveCrewAssignmentsWithFacilityClock
                // mirror; facilities before crews). On a DB throw, reject InvalidState — the
                // models are untouched (mutate-after-commit).
                try
                {
                    await db.SaveAssignCrewWithFacilityClockAsync(userId, facilityClock, changes);
                }
                catch
                {
                    return RejectAssign(EErrorCode.InvalidState, onError);
                }

                // (7) After commit: mirror the changes into the crew model, mirror the facility
                // clock change into the facility model (so the published FacilityAssignCrew —
                // which already includes `target` in affectedFacilities — carries the new clock
                // state), refresh every derived view through the single sanctioned helper (pure
                // in-memory — the crew model is loaded), refresh the backup, publish the SAME
                // L2C FacilityAssignCrew an online response carries (FacilityStore upserts every
                // entry; CrewStore upserts every crew), fire onSuccess.
                foreach (CrewAssignChange change in changes)
                {
                    if (crewModel.TryGetEntry(change.CrewNo, out CrewModelEntry changed))
                    {
                        crewModel.ApplyAssignment(changed, change.AssignedId, change.ShipCabinIdx);
                    }
                }
                if (facilityClock != null)
                {
                    model.ApplyProductionClock(
                        target, facilityClock.ProductionNo, facilityClock.ProducingStartUnixSec);
                }
                rebuilder.Rebuild();
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var assign = new FacilityAssignCrew
                {
                    Facilities = new List<Facility>(affectedFacilities.Count),
                    Crews = new List<Crew>(affectedCrews.Count),
                };
                foreach (FacilityModelEntry f in affectedFacilities)
                {
                    assign.Facilities.Add(model.ToDto(f));
                }
                foreach (CrewModelEntry crewItem in affectedCrews)
                {
                    assign.Crews.Add(crewModel.ToDto(crewItem));
                }
                eventBus.Publish<FacilityAssignCrew>(assign);
                onSuccess?.Invoke(assign);

                return new NetworkResponse<FacilityAssignCrew> { IsSuccess = true, Data = assign };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // The localbackend Facility-ChangeProduction authority — a faithful mirror of go's
        // facility/change_production.go handleChangeProduction. Sets the facility's running
        // production_no (recipe), stamping the producing clock to now only when a crew is
        // assigned (else NULL). Consumes NO materials. Blocks on uncollected output
        // (produced_count > 0) OR a fully-elapsed un-settled cycle under the CURRENT recipe
        // (full-loss prevention). Like Move/Buy, ALL read/validate/decide runs BEFORE the first
        // await against the in-memory Secure* model; the DB tx is the first await; the model
        // mutation + BackupVerified + Publish run AFTER commit. On a tx throw the model is
        // untouched (mutate-after-commit → model==DB).
        //
        // Reject codes mirror go (specific reason per rejection): not-found → InvalidParam; not
        // Placed → FacilityNotPlaced; same active recipe → FacilityAlreadyProducing; uncollected
        // output while switching to a DIFFERENT recipe → FacilityOutputUncollected; new
        // production_no absent from CMS or its FacilityNo != the facility's type → InvalidParam (a
        // bad request param). stale model / tx throw → InvalidState (the localbackend freshness /
        // tx-throw convention, no go analogue). The core invariant holds: changeProduction always
        // SETS a valid (non-zero) production_no, so it never leaves production_no==0 while
        // produced_count>0. D2 exception: re-selecting the recipe the pending output belongs to
        // (requestedNo == produced_production_no) is allowed even with produced_count>0 — it
        // resumes that recipe without stranding the output.
        //
        // SERVER-PARITY: go/lobbyd/route/facility/change_production.go#handleChangeProduction — change both sides
        public async UniTask<NetworkResponse<FacilityChangeProduction>> ChangeProductionAsync(
            FacilityId facilityId, ProductionNo productionNo,
            Action<FacilityChangeProduction> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // (1) Freshness guard (LOCALBACKEND.md G1).
                if (model.LoadedForSaveId == null || model.LoadedForSaveId != backend.ActiveSaveId)
                {
                    return RejectChangeProduction(EErrorCode.InvalidState, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;

                // (2) Exists — not-found rejects InvalidParam (mirror handleMove's not-found).
                if (!model.TryGetEntry((ulong)facilityId, out FacilityModelEntry entry))
                {
                    return RejectChangeProduction(EErrorCode.InvalidParam, onError);
                }

                // (3) State gate — go changeProduction requires State == Placed (a facility must
                // be on the map to run production); anything else → FacilityNotPlaced.
                var state = (EFacilityState)(int)entry.State;
                if (state != EFacilityState.Placed)
                {
                    return RejectChangeProduction(EErrorCode.FacilityNotPlaced, onError);
                }

                int requestedNo = (int)productionNo;

                // (4) Same-recipe guard (AC-CP1) — requesting the production_no the facility is
                // already actively running is a no-op error (go's same-recipe reject) →
                // FacilityAlreadyProducing. NOTE this is the ACTIVE production_no, distinct from
                // produced_production_no: re-selecting the recipe a STOPPED facility's pending
                // output belongs to (production_no == 0 but produced_production_no == requestedNo)
                // is the D2 resume case and is ALLOWED — it falls through (requestedNo != 0).
                if (requestedNo == entry.ProductionNo)
                {
                    return RejectChangeProduction(EErrorCode.FacilityAlreadyProducing, onError);
                }

                // STOP branch (production_no == 0): clear the active recipe — production_no → 0,
                // producing_start → NULL — keeping produced_production_no STICKY so accrued output
                // stays collectable. Allowed regardless of pending output (stopping never strands
                // it). The go stop-branch mirror; the same-recipe guard above already rejected a
                // redundant 0 on an already-stopped facility, and the CMS recipe validation +
                // output-uncollected gate below apply ONLY to selecting a real recipe.
                if (requestedNo == 0)
                {
                    try
                    {
                        await db.SaveStopProductionAsync(userId, entry.FacilityId);
                    }
                    catch
                    {
                        return RejectChangeProduction(EErrorCode.InvalidState, onError);
                    }
                    // ApplyProductionClock sets production_no + producing_start_unix_sec only —
                    // produced_production_no is untouched (sticky), matching the DB write.
                    model.ApplyProductionClock(entry, 0, null);
                    await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                    Facility stopDto = model.ToDto(entry);
                    var stopAck = new FacilityChangeProduction { Facility = stopDto };
                    eventBus.Publish<FacilityChangeProduction>(stopAck);
                    onSuccess?.Invoke(stopAck);
                    return new NetworkResponse<FacilityChangeProduction>
                    {
                        IsSuccess = true,
                        Data = stopAck,
                    };
                }

                // (5) Recipe validity (AC-CP3) — the new production_no must exist in CMS AND its
                // FacilityNo must match this facility's type. A missing row or a mismatch is a
                // bad request param → InvalidParam (go's `!ok || prod.FacilityNo != f.No`).
                CmsProductionRow newProd = cms.GetProduction(requestedNo);
                if (newProd == null || newProd.FacilityNo != entry.FacilityNo)
                {
                    return RejectChangeProduction(EErrorCode.InvalidParam, onError);
                }

                // (6) Derived rebuild BEFORE the pending-production gate AND the clock stamp (the
                // go handleChangeProduction RebuildDerivedAssignments mirror): entry.AssignedCrewNo
                // is derived from crews.assigned_id — both the predicate and the AC-CP4 clock
                // stamp below read it, so it must be current first. Exactly as AssignCrew/Keep do.
                await rebuilder.EnsureRebuiltAsync();

                // (7) Pending-production gate (AC-CP2, full-loss prevention; the go
                // handleChangeProduction hasPendingProduction mirror) — block when the CURRENT
                // recipe has uncollected OR immediately-collectable output, since re-pointing the
                // recipe now would silently strand it. The shared THREE-condition predicate
                // (produced_count > 0, OR crew + recipe + elapsed time + materials for >= 1 cycle),
                // NOT a time-only check: a facility with elapsed time but no crew or no materials
                // cannot actually produce (AddProducedCount would reject it), so it must NOT be
                // spuriously blocked from changing recipe. An idle/crewless facility passes (no
                // crew → predicate false), preserving AC-CP5.
                // D2 same-recipe-resume exception (mirrors go): re-selecting the SAME recipe the
                // pending output belongs to (requestedNo == produced_production_no) is ALLOWED even
                // with uncollected output — it resumes that recipe and restamps the clock without
                // stranding the output (produced_production_no stays the same, produced_count
                // preserved). Only switching to a DIFFERENT recipe while output is pending is
                // blocked → FacilityOutputUncollected.
                long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                if (requestedNo != entry.ProducedProductionNo && HasPendingProduction(entry, nowSec))
                {
                    return RejectChangeProduction(EErrorCode.FacilityOutputUncollected, onError);
                }

                // (8) Compute the new producing clock (AC-CP4): the clock is stamped (now)
                // ONLY when a crew is assigned, else NULL (a crewless facility holds a recipe
                // but does not tick).
                long? newStartUnixSec = entry.AssignedCrewNo != 0 ? nowSec : (long?)null;

                // (9) Persist (the FIRST await) — production_no + producing_start_unix_sec UPDATE only
                // (no material consumption). On a DB throw, reject InvalidState (model untouched).
                try
                {
                    await db.SaveChangeProductionAsync(
                        userId, entry.FacilityId, requestedNo, newStartUnixSec);
                }
                catch
                {
                    return RejectChangeProduction(EErrorCode.InvalidState, onError);
                }

                // (10) After commit: mutate the model, refresh the backup, publish
                // FacilityChangeProduction { Facility } so FacilityStore ingests the new recipe.
                model.ApplyChangeProduction(entry, requestedNo, newStartUnixSec);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                Facility dto = model.ToDto(entry);
                var ack = new FacilityChangeProduction { Facility = dto };
                eventBus.Publish<FacilityChangeProduction>(ack);
                onSuccess?.Invoke(ack);

                return new NetworkResponse<FacilityChangeProduction>
                {
                    IsSuccess = true,
                    Data = ack,
                };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // The localbackend Facility-AddProducedCount authority — a faithful mirror of go's
        // facility/add_produced_count.go handleAddProducedCount (the production STOP model).
        // Settles elapsed production time into produced_count, consuming materials: produced =
        // min(timeCount, materialCount) (>= 1 on success). Returns the consumed-material itemdiff.
        // NO GetItem hook (consumption only — AC-AP5). Like Buy, ALL validate runs BEFORE the
        // first await against the in-memory Secure* models; the DB tx is first; model mutate +
        // publish AFTER commit.
        //
        // Stop model (the two outcomes):
        //   - time-limited (materialCount >= timeCount): advance producing_start_unix_sec by
        //     durationSec * produced; production_no unchanged; crew unchanged.
        //   - material-limited (materialCount < timeCount): produced_count += produced;
        //     production_no = 0 (the STOP — a stopped facility holds no active recipe);
        //     producing_start_unix_sec PRESERVED (NOT advanced, NOT nulled); produced_production_no
        //     PRESERVED (STICKY — the accumulated output still belongs to its recipe, so
        //     getProducedItems can later grant it); crew UNCHANGED (the crew stays assigned —
        //     the stop signal is production_no = 0, NOT a crew unassign).
        //
        // Reject codes mirror go (specific reason per rejection): not-found → InvalidParam; not
        // Placed → FacilityNotPlaced; production_no == 0 or CMS recipe missing → FacilityNoRecipe;
        // no crew assigned → FacilityNoCrew; less than one duration elapsed → FacilityNotReady;
        // not enough materials for even one cycle (materialCount < 1) → InsufficientItem (the go
        // CodeInsufficientItem mirror); stale model / tx throw → InvalidState.
        //
        // produced_production_no is the bridge that lets production_no go to 0 here: even after
        // the active recipe stops, the accumulated produced_count is still attributable (via
        // produced_production_no) to the recipe that produced it, so getProducedItems grants the
        // right output. produced_production_no != 0 while produced_count > 0 is the invariant.
        //
        // SERVER-PARITY: go/lobbyd/route/facility/add_produced_count.go#handleAddProducedCount — change both sides
        public async UniTask<NetworkResponse<FacilityAddProducedCount>> AddProducedCountAsync(
            FacilityId facilityId,
            Action<FacilityAddProducedCount> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // (1) Freshness guard.
                if (model.LoadedForSaveId == null || model.LoadedForSaveId != backend.ActiveSaveId)
                {
                    return RejectAddProducedCount(EErrorCode.InvalidState, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;

                // (2) Exists — not-found rejects InvalidParam.
                if (!model.TryGetEntry((ulong)facilityId, out FacilityModelEntry entry))
                {
                    return RejectAddProducedCount(EErrorCode.InvalidParam, onError);
                }

                // (3) State gate — must be Placed.
                var state = (EFacilityState)(int)entry.State;
                if (state != EFacilityState.Placed)
                {
                    return RejectAddProducedCount(EErrorCode.FacilityNotPlaced, onError);
                }

                // (4) A recipe must be running (production_no != 0) and exist in CMS — else there
                // is no recipe to settle → FacilityNoRecipe.
                if (entry.ProductionNo == 0)
                {
                    return RejectAddProducedCount(EErrorCode.FacilityNoRecipe, onError);
                }
                CmsProductionRow prod = cms.GetProduction(entry.ProductionNo);
                if (prod == null)
                {
                    return RejectAddProducedCount(EErrorCode.FacilityNoRecipe, onError);
                }

                // (5) A crew must be assigned (the producing clock only ticks with a crew) —
                // rebuild the derived view first (the go RebuildDerivedAssignments mirror).
                await rebuilder.EnsureRebuiltAsync();
                if (entry.AssignedCrewNo == 0)
                {
                    return RejectAddProducedCount(EErrorCode.FacilityNoCrew, onError);
                }

                // (6) The clock must be set and at least one full duration must have elapsed
                // (AC-AP1) — else there is nothing to settle. ComputeTimeCount returns 0 for a
                // null clock or < one cycle, so timeCount == 0 rejects FacilityNotReady.
                int durationSec = prod.DurationSec;
                long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                int timeCount = ComputeTimeCount(entry.ProducingStartUnixSec, durationSec, nowSec);
                if (timeCount <= 0)
                {
                    return RejectAddProducedCount(EErrorCode.FacilityNotReady, onError);
                }

                // (7) materialCount = max N with inventory >= N * material_amount[i] for EVERY
                // material (AC-AP2). Empty materials → materialCount unbounded (= timeCount);
                // material_amount[i] <= 0 (incl. index out of range when MaterialItemAmounts is
                // shorter than MaterialItemNos) → treat as 1 (the buy.go:50-53 default). The
                // max-N is computed by the MULTIPLICATION form (inventory >= N*amount), NEVER by
                // division (no divide-by-zero). needByNoPerCycle folds the per-cycle requirement
                // per DISTINCT item_no (a recipe listing the same item_no twice sums it once),
                // mirroring BuyAsync's needByNo fold so validate/persist/diff agree.
                Dictionary<int, long> perCycleByNo = itemWorld.FoldMaterialNeeds(
                    prod.MaterialItemNos, prod.MaterialItemAmounts);

                // 선창 (cargo) fallback: the affordability must count the FirstFleet's cargo when
                // docked, exactly like the go server's cargo-aware ownedByNo — otherwise a facility
                // whose materials live only in cargo would settle 0 cycles in localbackend while the go server
                // settles them. Resolve the docking gate + the FirstFleet entry ONCE here, BEFORE
                // computing materialCount, and add the docked cargo amount into `owned`.
                bool docked = fleetWorld.IsFirstFleetDockedAtHomestead();
                fleetModel.TryGetFirstEntry(out FleetModelEntry fleet); // null-safe below

                // materialCount is the largest N for which inventory + (docked ? cargo : 0) covers
                // N cycles of EVERY distinct material. With no materials the set is empty, so
                // materialCount is unbounded → start at timeCount and never lower it.
                int materialCount = timeCount;
                foreach (KeyValuePair<int, long> need in perCycleByNo)
                {
                    long owned = itemModel.OwnedAmount(need.Key);
                    if (docked && fleet != null)
                    {
                        owned += fleetModel.CargoAmountByNo(fleet, need.Key);
                    }
                    // Max N with owned >= N * need.Value (need.Value > 0 guaranteed above).
                    long affordable = owned / need.Value;
                    if (affordable < materialCount)
                    {
                        materialCount = (int)affordable;
                    }
                }
                if (materialCount < 0)
                {
                    materialCount = 0;
                }

                // (7b) Production needs materials as well as time. If the inventory cannot pay
                // even one full cycle (materialCount < 1), there is nothing to settle — reject
                // InsufficientItem (the go CodeInsufficientItem mirror). After this guard
                // produced is ALWAYS >= 1 (timeCount >= 1 AND materialCount >= 1), so the stop
                // model never settles produced == 0 (a zero-material elapsed-time facility
                // ERRORS now, rather than silently producing 0). Mirrors go add_produced_count.go's
                // `if materialCount < 1 { CodeInsufficientItem }`.
                if (materialCount < 1)
                {
                    return RejectAddProducedCount(EErrorCode.InsufficientItem, onError);
                }

                // (8) produced = min(timeCount, materialCount) (>= 1). The materials actually
                // consumed are produced * per-cycle for each distinct item_no (folded).
                int produced = timeCount < materialCount ? timeCount : materialCount;

                var materialSpends = new Dictionary<int, long>();
                foreach (KeyValuePair<int, long> need in perCycleByNo)
                {
                    materialSpends[need.Key] = need.Value * produced;
                }

                // Split the actual consumption itemstore-first / 선창 (cargo). The affordability
                // above already counted docked cargo, so this split always succeeds (Ok == true) —
                // but routing it through the shared helper keeps the itemstore-part / cargo-part
                // arithmetic and the cargo decrement in ONE place (the BuyAsync discipline).
                // split.InvSpends is what the DB deducts + the model SpendStacks; the cargo part is
                // written to fleets.cargo in the same tx.
                CargoFallbackSplit split =
                    itemWorld.ConsumeWithCargoFallback(materialSpends, docked, fleet, fleetModel);
                if (!split.Ok)
                {
                    // Unreachable — the affordability gate guaranteed inv + cargo covers the spend.
                    // Defensive: treat as insufficient rather than over-consume.
                    return RejectAddProducedCount(EErrorCode.InsufficientItem, onError);
                }
                int fleetIdx = fleet != null ? fleet.FleetIdx : 0;

                // (9) Stop model (the produced_production_no model). produced_production_no is
                // never touched here (it is STICKY — the accumulated output keeps belonging to
                // its recipe). The two outcomes:
                //   - time-limited (materialCount >= timeCount): every elapsed cycle was
                //     affordable — CARRY the clock forward by durationSec * produced (preserving
                //     the leftover sub-cycle time), keep production_no, leave the crew assigned.
                //     Production keeps running.
                //   - material-limited (materialCount < timeCount): materials exhausted — produce
                //     materialCount, set production_no = 0 (the STOP — no active recipe), PRESERVE
                //     producing_start_unix_sec (NOT advanced, NOT nulled) and produced_production_no
                //     (STICKY), and leave the crew ASSIGNED (the stop signal is production_no = 0,
                //     not a crew unassign). getProducedItems later grants the output from
                //     produced_production_no even though production_no is now 0.
                int newProducedCount = (int)entry.ProducedCount + produced;
                long? newStartUnixSec;
                int newProductionNo;
                if (materialCount >= timeCount)
                {
                    // Carry from the ORIGINAL start (not now) so leftover sub-cycle time is
                    // preserved across settlements. ProducingStartUnixSec is non-null here (timeCount
                    // > 0 required it). Recipe stays active.
                    newStartUnixSec = entry.ProducingStartUnixSec.Value + (long)durationSec * produced;
                    newProductionNo = entry.ProductionNo;
                }
                else
                {
                    // Material-limited stop: clock PRESERVED, recipe STOPPED (production_no = 0),
                    // crew left assigned. produced_production_no stays as-is (STICKY) so the
                    // accumulated produced_count is still attributable to its recipe.
                    newStartUnixSec = entry.ProducingStartUnixSec;
                    newProductionNo = 0;
                }

                // (10) Persist (the FIRST await) — itemstore material deductions (split.InvSpends)
                // + facility UPDATE in ONE tx, plus the fleets.cargo UPDATE when cargo was drawn
                // (lock order items → facilities → fleets). No crew write (the crew stays
                // assigned). On a DB throw, reject InvalidState (models untouched).
                try
                {
                    await db.SaveAddProducedCountAsync(
                        userId, entry.FacilityId, newProducedCount, newProductionNo,
                        newStartUnixSec, split.InvSpends,
                        fleetIdx, split.NewCargoJson, split.CargoChanged);
                }
                catch
                {
                    return RejectAddProducedCount(EErrorCode.InvalidState, onError);
                }

                // (11) After commit: mutate the facility model (ApplyAddProducedCount leaves
                // produced_production_no untouched — STICKY), deduct the consumed ITEMSTORE
                // materials from the shared items model (building the NEGATIVE-delta itemdiff for
                // the packet + ItemDiffEvent — cargo is NOT in this diff; it rides the fleet
                // publish), mirror the cargo decrement into the fleet model. Refresh the backup,
                // publish FacilityAddProducedCount { Facility, ItemDiff } ALWAYS, ItemDiffEvent
                // ONLY when non-empty (the BuyAsync discipline), and the updated FirstFleet ONLY
                // when cargo changed. NO track accumulation (consumption, not acquisition). NO crew
                // change.
                model.ApplyAddProducedCount(
                    entry, newProducedCount, newProductionNo, newStartUnixSec);

                List<Item> itemDiff = itemWorld.ConsumeStackItemToDiff(split.InvSpends);

                if (split.CargoChanged && fleet != null)
                {
                    fleetModel.ApplyCargo(fleet, split.CargoSlots);
                }

                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                Facility dto = model.ToDto(entry);
                var ack = new FacilityAddProducedCount
                {
                    Facility = dto,
                    ItemDiff = itemDiff,
                };
                eventBus.Publish<FacilityAddProducedCount>(ack);
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
                // When cargo was drawn, publish the updated FirstFleet (silent cargo refresh, no
                // ship-roster blanking — see PublishCargoChangedFleet).
                if (split.CargoChanged && fleet != null)
                {
                    PublishCargoChangedFleet(fleet);
                }
                onSuccess?.Invoke(ack);

                return new NetworkResponse<FacilityAddProducedCount>
                {
                    IsSuccess = true,
                    Data = ack,
                };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // Per-production unit exp = single double multiply on durationSec, truncate toward zero
        // (== floor, operands >= 0); callers do INTEGER unitExp*cyclesToGrant and sum. NEVER
        // single-precision, NEVER Round. The (double) cast is LOAD-BEARING — long * float would
        // evaluate in single precision and diverge from go's float64 multiply for some inputs.
        // SERVER-PARITY: go/lobbyd/route/facility/production_util.go#facilityExpPerCycle — change both sides
        private static long FacilityExpPerCycle(int durationSec)
        {
            return (long)((double)durationSec * (double)FS1.Cms.UserExpPerProductionSec.Value);
        }

        // The localbackend Facility-GetProducedItems authority — a faithful mirror of go's
        // facility/get_produced_items.go handleGetProducedItems. A storage-clamped PARTIAL FILL at
        // whole-cycle granularity (mirroring GetAllProducedItemsAsync): grants the whole cycles that
        // fit the Goods headroom — product_amounts[i] * cyclesToGrant per product — then decrements
        // produced_count to the leftover (0 when fully collected). FIRES the GetItem hook
        // (acquisition — AC-GP4) keyed on the actually-granted amount. Like Mail.Receive (a grant),
        // it publishes ItemStatusEvent (post-state upsert) as the localbackend item bridge, and drives
        // track accumulation. Like Buy, ALL validate runs BEFORE the first await; the DB tx is first;
        // model mutate + publish AFTER commit.
        //
        // Reject codes mirror go (specific reason per rejection): not-found → InvalidParam; not
        // Placed → FacilityNotPlaced; produced_count == 0 or CMS recipe missing (defensive) →
        // FacilityNothingToCollect; storage too full for even ONE whole Goods cycle →
        // StorageCapacityExceeded (the only all-or-nothing case); stale model / tx throw →
        // InvalidState.
        //
        // Grants from produced_production_no (the recipe the accumulated output belongs to),
        // NOT production_no (the active recipe) — so a stopped facility (production_no == 0
        // after a material-exhaust / unassign stop) still grants the right products from its
        // sticky produced_production_no. On success: produced_count = the leftover and
        // produced_production_no resyncs to production_no only when fully collected (kept sticky
        // while a leftover remains). production_no itself is left UNCHANGED.
        //
        // SERVER-PARITY: go/lobbyd/route/facility/get_produced_items.go#handleGetProducedItems — change both sides
        public async UniTask<NetworkResponse<FacilityGetProducedItems>> GetProducedItemsAsync(
            FacilityId facilityId,
            Action<FacilityGetProducedItems> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // (1) Freshness guard.
                if (model.LoadedForSaveId == null || model.LoadedForSaveId != backend.ActiveSaveId)
                {
                    return RejectGetProducedItems(EErrorCode.InvalidState, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;

                // (2) Exists — not-found rejects InvalidParam.
                if (!model.TryGetEntry((ulong)facilityId, out FacilityModelEntry entry))
                {
                    return RejectGetProducedItems(EErrorCode.InvalidParam, onError);
                }

                // (3) State gate — must be Placed.
                var state = (EFacilityState)(int)entry.State;
                if (state != EFacilityState.Placed)
                {
                    return RejectGetProducedItems(EErrorCode.FacilityNotPlaced, onError);
                }

                // (4) Produced-count gate (AC-GP1) — nothing to collect → FacilityNothingToCollect.
                // CAPTURE producedCountBefore HERE, immediately after the guard and BEFORE any
                // mutation: the model mutate decrements produced_count (to 0 or the partial-fill
                // leftover), and the track accumulation must see the PRE-mutation count (reading it
                // at the hook site would grant the diff but accumulate nothing, silently killing
                // quest progress — the go track.go:82 Amount<=0 skip). producedCountBefore feeds the
                // cyclesToGrant clamp, the grant diff, AND the hook.
                int producedCountBefore = (int)entry.ProducedCount;
                if (producedCountBefore <= 0)
                {
                    return RejectGetProducedItems(EErrorCode.FacilityNothingToCollect, onError);
                }

                // (5) Recipe lookup — keyed on produced_production_no (the recipe the accumulated
                // output belongs to), NOT production_no (the active recipe). They diverge after a
                // stop (material-exhaust / unassign sets production_no = 0 but leaves
                // produced_production_no pointing at the recipe that produced the output), so the
                // grant must follow produced_production_no to grant the right products from a
                // stopped facility. The invariant (produced_production_no != 0 while
                // produced_count > 0) makes this resolvable; defensively guard a 0 pointer or a
                // missing row → FacilityNothingToCollect (defensive — nothing coherent to grant).
                CmsProductionRow prod = entry.ProducedProductionNo != 0
                    ? cms.GetProduction(entry.ProducedProductionNo)
                    : null;
                if (prod == null)
                {
                    return RejectGetProducedItems(EErrorCode.FacilityNothingToCollect, onError);
                }

                // (5b) Storage-clamped PARTIAL FILL — the whole cycles that fit the Goods headroom
                // (mirrors GetAllProducedItemsAsync's per-facility cyclesToGrant and the go
                // get_produced_items.go single path). goodsPerCycle = the per-cycle Goods capacity
                // cost (sum of the recipe's Goods product amounts, default-to-1 for a short
                // ProductAmounts — PINNED to go + the batch path; a 0 default would grant nothing
                // here while go grants 1). Non-Goods products (Material/Money/Exp) are ungated.
                List<int> productNos = prod.ProductItemNos;
                List<int> productAmounts = prod.ProductAmounts;
                int productNoCount = productNos != null ? productNos.Count : 0;

                int goodsPerCycle = 0;
                for (int i = 0; i < productNoCount; i++)
                {
                    CmsItemRow itemRow = cms.GetItem(productNos[i]);
                    if (itemRow == null || itemRow.ItemType != EItemType.Goods)
                    {
                        continue;
                    }
                    int amount = (productAmounts != null && i < productAmounts.Count)
                        ? productAmounts[i]
                        : 1;
                    goodsPerCycle += amount;
                }

                // cyclesToGrant: pure non-Goods output (goodsPerCycle == 0) is never gated → collect
                // all; otherwise grant the whole output if it fits, else the integer whole-cycle
                // count the Goods headroom (capacity − held Goods) admits.
                int cyclesToGrant;
                if (goodsPerCycle == 0)
                {
                    cyclesToGrant = producedCountBefore;
                }
                else
                {
                    long capacity = model.PlacedStorageCapacity(cms);
                    long usedGoods = LocalStorageGuard.UsedGoods(itemModel, cms);
                    long remainingGoodsRoom = capacity - usedGoods;
                    if (remainingGoodsRoom < 0)
                    {
                        remainingGoodsRoom = 0;
                    }
                    long fullGoods = (long)goodsPerCycle * producedCountBefore;
                    cyclesToGrant = fullGoods <= remainingGoodsRoom
                        ? producedCountBefore
                        : (int)(remainingGoodsRoom / goodsPerCycle);
                }

                // Storage too full for even one whole Goods cycle → reject, no state change (the
                // client mirrors this gate to avoid a doomed request). The per-item MaxAmount is
                // gated separately at (8c) on the final aggregated grants (the go OverflowItems
                // backstop mirror) — an over-cap collect rejects there instead of GrantAttachments
                // silently dropping the grant while produced_count decrements.
                if (cyclesToGrant <= 0)
                {
                    return RejectGetProducedItems(EErrorCode.StorageCapacityExceeded, onError);
                }

                // (6) Build the grant: product_amounts[i] * cyclesToGrant per product item_no, folded
                // by item_no. Skip an item_no with no CMS row (go grant-loop parity).
                var grants = new Dictionary<int, long>();
                for (int i = 0; i < productNoCount; i++)
                {
                    int productNo = productNos[i];
                    if (cms.GetItem(productNo) == null)
                    {
                        continue;
                    }
                    long perCount = (productAmounts != null && i < productAmounts.Count)
                        ? productAmounts[i]
                        : 1L;
                    long total = perCount * cyclesToGrant;
                    if (total <= 0)
                    {
                        continue;
                    }
                    grants.TryGetValue(productNo, out long running);
                    grants[productNo] = running + total;
                }

                // produced_count remainder + produced_production_no resync (mirrors the batch path):
                // fully collected → 0 + resync to the active recipe; partially collected → integer
                // leftover + keep the sticky recipe (still has output of that recipe).
                int newProducedCount = producedCountBefore - cyclesToGrant;
                int newProducedProductionNo = newProducedCount == 0
                    ? entry.ProductionNo
                    : entry.ProducedProductionNo;

                // (8) GetItem accumulation (AC-GP4) — keyed on the ACTUALLY-granted amounts (the
                // partial grant) BEFORE the tx (the BuyAsync / Mail.Receive pattern): Prepare
                // snapshots the model + builds the track upsert row threaded into the facility tx
                // (same-tx atomic commit); ApplyAndPublish mirrors the model + publishes TrackStatus
                // after commit. null on an empty/no-op accumulation — harmless.
                TrackUpsertData trackUpsert =
                    trackBackend.PrepareGetItemAccumulation(
                        grants, out TrackAccumulationResult trackResult);

                // (8b) Facility-harvest EXP grant (the go get_produced_items.go exp fold mirror).
                // ORDER-BASED track split: exp is added to `grants` AFTER PrepareGetItemAccumulation
                // above (which saw products ONLY), so exp rides the SAVE grant but is EXCLUDED from
                // GetItem tracking (the go AccumulateToDiff exclusion). Unit exp is floored ONCE per
                // production type, then INTEGER-multiplied by the clamped cyclesToGrant (the same
                // settled count the products use); cyclesToGrant widened to long BEFORE the multiply.
                // exp is non-Goods → it never fed goodsPerCycle / the storage clamp (which ran
                // pre-grants on cyclesToGrant above), so folding it here perturbs nothing. Guarded by
                // CmsEx.ExpItemNo != 0 (no Exp item defined → grant nothing, no error).
                int expItemNo = CmsEx.ExpItemNo;
                if (expItemNo != 0)
                {
                    long unitExp = FacilityExpPerCycle(prod.DurationSec);
                    long expAmount = unitExp * (long)cyclesToGrant;
                    if (expAmount > 0 && cms.GetItem(expItemNo) != null)
                    {
                        grants.TryGetValue(expItemNo, out long runningExp);
                        grants[expItemNo] = runningExp + expAmount;
                    }
                }

                // (8c) Per-item MaxAmount gate (the go OverflowItems backstop mirror,
                // get_produced_items.go). The storage clamp covers only the Goods TOTAL; an
                // over-cap item would be dropped inside GrantAttachments while produced_count
                // still decrements below — permanent output loss. Reject the whole collect
                // instead, decrementing nothing. Checked against the Secure* item model per
                // aggregated item_no; exp is included (it rides the same grant and cap).
                foreach (KeyValuePair<int, long> g in grants)
                {
                    if (!itemWorld.CheckCanInc(g.Key, g.Value))
                    {
                        return RejectGetProducedItems(EErrorCode.ItemLimitExceeded, onError);
                    }
                }

                // Part D — users.level write-only shadow: detect a level change from the produced
                // Exp output PRE-tx, against the Secure* item model (BEFORE ApplyGrantedRows mirrors
                // this grant), then thread the new level into the settlement tx.
                int? newUserLevel = null;
                int expItemNoGp = CmsEx.ExpItemNo;
                if (expItemNoGp != 0 && grants.TryGetValue(expItemNoGp, out long expDeltaGp) && expDeltaGp != 0)
                {
                    (int lvl, bool changed) = LocalUserLevel.DeltaFromGrant(itemModel, expDeltaGp);
                    if (changed)
                    {
                        newUserLevel = lvl;
                    }
                }

                // (9) Persist (the FIRST await) — grant the produced items + write the post-collect
                // produced_count + produced_production_no + the track upsert, all in ONE tx; returns
                // the granted items' post-state. On a DB throw, reject InvalidState (models untouched).
                List<ItemRow> granted;
                try
                {
                    granted = await db.SaveGetProducedItemsAsync(
                        userId, entry.FacilityId, newProducedCount, newProducedProductionNo,
                        grants, cms, trackUpsert, newUserLevel);
                }
                catch
                {
                    return RejectGetProducedItems(EErrorCode.InvalidState, onError);
                }

                // (10) After commit: mirror the new produced_count + produced_production_no into the
                // facility model (the partial-aware ApplyGetAllProducedItems, byte-identical to the
                // saved row), mirror the grant post-state into the shared items model (building the
                // ItemStatusEvent + the packet's ItemDiff), refresh the backup, publish
                // FacilityGetProducedItems { Facility, ItemDiff } AND ItemStatusEvent (the localbackend
                // grant bridge — the Mail.Receive precedent; DispatchResponseEffects does not run in
                // localbackend), then drive the GetItem accumulation (track model mirror + TrackStatus
                // publish).
                model.ApplyGetAllProducedItems(entry, newProducedCount, newProducedProductionNo);

                List<Item> itemStatus = itemWorld.ApplyGrantedRows(granted);

                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                Facility dto = model.ToDto(entry);
                var ack = new FacilityGetProducedItems
                {
                    Facility = dto,
                    ItemDiff = itemStatus,
                };
                // (a) FacilityStore ingests the collected facility (produced_count → 0).
                eventBus.Publish<FacilityGetProducedItems>(ack);
                // (b) ItemStore applies the granted post-state (upsert by id) — the manual
                // bridge the localbackend path needs (the Mail.Receive grant precedent).
                if (itemStatus.Count > 0)
                {
                    eventBus.Publish(new ItemStatusEvent(itemStatus));
                }
                // (c) GetItem 적립 반영: track model mirror + TrackStatus publish (post-commit).
                trackBackend.ApplyAndPublish(trackResult);
                onSuccess?.Invoke(ack);

                return new NetworkResponse<FacilityGetProducedItems>
                {
                    IsSuccess = true,
                    Data = ack,
                };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // The localbackend Facility-GetAllProducedItems authority — a faithful, byte-for-byte mirror of
        // go's facility/get_all_produced_items.go handleGetAllProducedItems (the "모두 획득" /
        // harvest-all batch counterpart of GetProducedItemsAsync). It collects the settled output of
        // EVERY eligible placed facility in ONE call: walk facility_id ASCENDING, spend a single
        // Goods-headroom scalar greedily, granting each facility fully if its whole Goods output
        // fits else only the whole cycles that fit (the frontier facility), and continue past the
        // frontier so a later pure-non-Goods facility still collects. Storage overflow is a
        // Goods-headroom PARTIAL FILL realized at facility-cycle granularity — NOT an all-or-nothing
        // reject. Fires the GetItem hook ONCE over the aggregated grant (GO_RULE.md §GetItem
        // Accumulation Hook). Like GetProducedItemsAsync, ALL validate runs BEFORE the first await;
        // the DB tx is first; model mutate + publish AFTER commit.
        //
        // The request has NO facilityId (cf. GetProducedItemsAsync). Reject codes mirror the go
        // batch handler: nothing collectable across all facilities → FacilityNothingToCollect
        // (the single-path code, no popup); storage too full to admit even one whole Goods cycle and
        // no pure-non-Goods facility → StorageCapacityExceeded (no save); stale model / tx throw →
        // InvalidState (the localbackend freshness / tx-throw convention).
        //
        // Each facility grants from its produced_production_no (the recipe the accumulated output
        // belongs to), so a stopped facility (production_no == 0) still grants the right products.
        // produced_count is decremented by the collected cycles; produced_production_no resyncs to
        // production_no only when FULLY collected (remainder 0), else the sticky recipe is kept so
        // the frontier facility's leftover output still grants.
        //
        // SERVER-PARITY: go/lobbyd/route/facility/get_all_produced_items.go#handleGetAllProducedItems — change both sides
        // SERVER-PARITY (INTENTIONAL DIVERGENCE): the batch produced-items path skips the per-no
        // CheckCanInc cap and headroom-clamps a partial fill at facility-cycle granularity (go's
        // get_all_produced_items.go likewise skips witem.ValidateOptionalDiff — both are all-or-nothing
        // and would defeat the partial fill). See the Goods-headroom greedy-clamp region below.
        public async UniTask<NetworkResponse<FacilityGetAllProducedItems>> GetAllProducedItemsAsync(
            Action<FacilityGetAllProducedItems> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // (1) Freshness guard.
                if (model.LoadedForSaveId == null || model.LoadedForSaveId != backend.ActiveSaveId)
                {
                    return RejectGetAllProducedItems(EErrorCode.InvalidState, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;

                // (2) Filter pass — enumerate facilities facility_id ASCENDING (the deterministic
                // frontier order; the go slices.Sort(ids) mirror, via the model's EntriesByFacilityIdAsc),
                // keeping those with the same gate as the single-facility path: Placed,
                // produced_count > 0, a valid sticky produced_production_no resolvable in CMS. An
                // ineligible facility is silently skipped (never aborts the batch). For each, resolve
                // once: the recipe, the PRE-mutation produced_count snapshot (load-bearing — see
                // below), and goodsPerCycle (the per-cycle Goods capacity cost).
                var elig = new List<EligibleFacility>();
                foreach (FacilityModelEntry entry in model.EntriesByFacilityIdAsc())
                {
                    if ((EFacilityState)(int)entry.State != EFacilityState.Placed)
                    {
                        continue;
                    }
                    int producedCountBefore = (int)entry.ProducedCount;
                    if (producedCountBefore <= 0)
                    {
                        continue;
                    }
                    if (entry.ProducedProductionNo == 0)
                    {
                        continue;
                    }
                    CmsProductionRow prod = cms.GetProduction(entry.ProducedProductionNo);
                    if (prod == null)
                    {
                        continue;
                    }

                    // goodsPerCycle: the capacity cost of one production cycle — sum over the
                    // recipe's product rows where ItemType == Goods of (ProductAmounts[i] default 1).
                    // Non-Goods products (Material/Money/Exp) add NOTHING (they are ungated). The
                    // per-product item type is resolved via cms.GetItem(productNo) keyed on the SAME
                    // ProductItemNos[i] used for the grant below (index-safe; the go handler reads
                    // ProductItemNosRows[i].ItemType, but resolving by item_no avoids any FK-row
                    // misalignment and matches LocalStorageGuard.NetGoodsDelta's Goods resolution).
                    // A short/missing ProductAmounts defaults that product's amount to 1 — PINNED to
                    // the go default and the single GetProducedItemsAsync default.
                    int goodsPerCycle = 0;
                    List<int> productNos = prod.ProductItemNos;
                    List<int> productAmounts = prod.ProductAmounts;
                    int productNoCount = productNos != null ? productNos.Count : 0;
                    for (int i = 0; i < productNoCount; i++)
                    {
                        CmsItemRow itemRow = cms.GetItem(productNos[i]);
                        if (itemRow == null || itemRow.ItemType != EItemType.Goods)
                        {
                            continue;
                        }
                        int amount = (productAmounts != null && i < productAmounts.Count)
                            ? productAmounts[i]
                            : 1;
                        goodsPerCycle += amount;
                    }

                    elig.Add(new EligibleFacility
                    {
                        Entry = entry,
                        Prod = prod,
                        ProducedCountBefore = producedCountBefore,
                        GoodsPerCycle = goodsPerCycle,
                    });
                }

                // (3) Nothing collectable across all facilities → FacilityNothingToCollect (the
                // single-path code; no popup, nothing opened). Mirrors the go len(elig) == 0 branch.
                if (elig.Count == 0)
                {
                    return RejectGetAllProducedItems(EErrorCode.FacilityNothingToCollect, onError);
                }

                // CRITICAL (same reason as GetProducedItemsAsync step 4): ProducedCountBefore was
                // snapshotted BEFORE any mutation, and the GetItem hook silently SKIPS items with
                // Amount <= 0. Both the grant diff and the hook key on the snapshot, never on the
                // post-decrement value.

                // (4) Goods headroom is a single scalar (the gate has no per-item notion) — the
                // localbackend analog of go witem.GoodsHeadroom: PlacedStorageCapacity - UsedGoods,
                // clamped at 0. We spend it greedily in facility_id order: earlier facilities fill
                // first, the frontier takes whole cycles that fit, later facilities get only what
                // room remains (and pure-non-Goods facilities always fully collect).
                long capacity = model.PlacedStorageCapacity(cms);
                long usedGoods = LocalStorageGuard.UsedGoods(itemModel, cms);
                long remainingGoodsRoom = capacity - usedGoods;
                if (remainingGoodsRoom < 0)
                {
                    remainingGoodsRoom = 0;
                }

                // The aggregated grant (per item_no, folded across every collected facility) applied
                // to inventory; the per-facility UPDATE rows; and the touched entries paired with the
                // new produced_production_no so the post-commit model mirror writes the right value.
                var grants = new Dictionary<int, long>();
                var saveRows = new List<FacilityGetAllRow>(elig.Count);
                var touched = new List<(FacilityModelEntry Entry, FacilityGetAllRow Row)>(elig.Count);

                // Aggregated facility-harvest EXP across all harvested facilities (the go
                // get_all_produced_items.go exp aggregation mirror): Σ_facility (floor(durationSec ×
                // const) × cyclesToGrant). A running int64 EXP total (NOT a seconds total) —
                // each facility's unit exp is floored ONCE then INTEGER-multiplied by its OWN
                // cyclesToGrant, summed in long. Folded into `grants` as ONE entry AFTER the track
                // prepare below (excluded from GetItem tracking). Accumulated ONLY on the harvested
                // (cyclesToGrant > 0) branch, so a frontier facility that fits zero cycles adds zero.
                long totalExp = 0;

                foreach (EligibleFacility e in elig)
                {
                    // cyclesToGrant: how many of this facility's ProducedCountBefore cycles fit.
                    int cyclesToGrant;
                    if (e.GoodsPerCycle == 0)
                    {
                        // Pure non-Goods output: never gated, always fully collected. GoodsPerCycle
                        // is 0 here so the frontier division below is never reached (no div-by-zero).
                        cyclesToGrant = e.ProducedCountBefore;
                    }
                    else
                    {
                        long fullGoods = (long)e.GoodsPerCycle * e.ProducedCountBefore;
                        if (fullGoods <= remainingGoodsRoom)
                        {
                            // Whole output fits.
                            cyclesToGrant = e.ProducedCountBefore;
                            remainingGoodsRoom -= fullGoods;
                        }
                        else
                        {
                            // Frontier facility: grant only the whole cycles that fit (integer
                            // division → exact whole-cycle remainder). Do NOT break — a later
                            // pure-non-Goods facility must still collect.
                            long cycles = remainingGoodsRoom / e.GoodsPerCycle;
                            cyclesToGrant = (int)cycles;
                            remainingGoodsRoom -= cycles * e.GoodsPerCycle;
                        }
                    }

                    // Zero cycles fit (Goods didn't fit and there is no non-Goods output): leave the
                    // facility entirely untouched, keep its produced_count for a later collect.
                    if (cyclesToGrant <= 0)
                    {
                        continue;
                    }

                    // EXP accumulation (harvested branch only): this facility's unit exp floored once
                    // then INTEGER-multiplied by its own cyclesToGrant (widened to long before the
                    // multiply), summed into the int64 total. Folded into `grants` once after the loop.
                    totalExp += FacilityExpPerCycle(e.Prod.DurationSec) * (long)cyclesToGrant;

                    // Build this facility's grant for cyclesToGrant cycles — each product (Goods or
                    // non-Goods) grants amount * cyclesToGrant, folded by item_no into the aggregate
                    // (default-to-1 PINNED, the same default the single GetProducedItemsAsync uses).
                    List<int> productNos = e.Prod.ProductItemNos;
                    List<int> productAmounts = e.Prod.ProductAmounts;
                    int productNoCount = productNos != null ? productNos.Count : 0;
                    for (int i = 0; i < productNoCount; i++)
                    {
                        int productNo = productNos[i];
                        // Parity with the go grant loop (which skips a nil ProductItemNosRows[i]):
                        // an item_no with no CMS row grants nothing on either side. Without this the
                        // unknown no would fold into `grants` and only be dropped later by
                        // GrantAttachments — making the match incidental rather than structural.
                        if (cms.GetItem(productNo) == null)
                        {
                            continue;
                        }
                        long perCount = (productAmounts != null && i < productAmounts.Count)
                            ? productAmounts[i]
                            : 1L;
                        long total = perCount * cyclesToGrant;
                        if (total <= 0)
                        {
                            continue;
                        }
                        grants.TryGetValue(productNo, out long running);
                        grants[productNo] = running + total;
                    }

                    // produced_count remainder + produced_production_no resync (mirrors the single
                    // path): fully collected → 0 + resync to the active recipe; partially collected
                    // (frontier) → integer leftover + keep the sticky recipe (still has output).
                    int newProducedCount = e.ProducedCountBefore - cyclesToGrant;
                    int newProducedProductionNo = newProducedCount == 0
                        ? e.Entry.ProductionNo
                        : e.Entry.ProducedProductionNo;

                    var row = new FacilityGetAllRow
                    {
                        FacilityId = e.Entry.FacilityId,
                        NewProducedCount = newProducedCount,
                        NewProducedProductionNo = newProducedProductionNo,
                    };
                    saveRows.Add(row);
                    touched.Add((e.Entry, row));
                }

                // (5) Storage was too full to admit even one whole Goods cycle and no facility
                // produced pure non-Goods → nothing granted → StorageCapacityExceeded (no save, no
                // popup). Mirrors the go len(saveRows) == 0 branch. The headroom clamp above
                // guarantees the granted Goods total never pushes used over capacity, so we do NOT
                // separately ride LocalStorageGuard.Check (which is all-or-nothing and would defeat
                // the partial fill); the gate invariant is honored by construction.
                if (saveRows.Count == 0)
                {
                    return RejectGetAllProducedItems(EErrorCode.StorageCapacityExceeded, onError);
                }

                // (6) GetItem accumulation (the BuyAsync / GetProducedItemsAsync pattern): compute
                // the track delta from the SAME aggregated grant BEFORE the tx, threaded into the
                // facility tx (same-tx atomic commit). null on an empty/no-op accumulation — harmless.
                TrackUpsertData trackUpsert =
                    trackBackend.PrepareGetItemAccumulation(
                        grants, out TrackAccumulationResult trackResult);

                // (6b) Aggregated facility-harvest EXP fold (the go get_all_produced_items.go exp
                // mirror). ORDER-BASED track split: added to `grants` AFTER PrepareGetItemAccumulation
                // (which saw products ONLY), so the one aggregated exp entry rides the SAVE grant but
                // is EXCLUDED from GetItem tracking. Folded AFTER the saveRows.Count == 0 early-return
                // above, so a pure-rejection path grants ZERO exp (totalExp > 0 implies a real grant —
                // exp derives from the same cyclesToGrant gate that decides saveRows membership).
                // Guarded by CmsEx.ExpItemNo != 0 (no Exp item defined → grant nothing, no error).
                int expItemNo = CmsEx.ExpItemNo;
                if (expItemNo != 0 && totalExp > 0 && cms.GetItem(expItemNo) != null)
                {
                    grants.TryGetValue(expItemNo, out long runningExp);
                    grants[expItemNo] = runningExp + totalExp;
                }

                // (6c) Per-item MaxAmount gate (the go OverflowItems backstop mirror,
                // get_all_produced_items.go — which also cap-checks the same-itemNo fold across
                // facilities). The storage clamp covers only the Goods TOTAL; an over-cap item
                // would be dropped inside GrantAttachments while every saveRow's produced_count
                // still decrements — permanent output loss across the batch. Reject the whole
                // batch instead, committing nothing. `grants` already aggregates per item_no
                // across facilities (and includes the exp fold), so one check per entry covers
                // the multi-facility same-product case.
                foreach (KeyValuePair<int, long> g in grants)
                {
                    if (!itemWorld.CheckCanInc(g.Key, g.Value))
                    {
                        return RejectGetAllProducedItems(EErrorCode.ItemLimitExceeded, onError);
                    }
                }

                // Part D — users.level write-only shadow: detect a level change from the aggregated
                // produced Exp output PRE-tx, against the Secure* item model (BEFORE ApplyGrantedRows
                // mirrors this grant), then thread the new level into the batch settlement tx.
                int? newUserLevel = null;
                if (expItemNo != 0 && grants.TryGetValue(expItemNo, out long expDeltaGa) && expDeltaGa != 0)
                {
                    (int lvl, bool changed) = LocalUserLevel.DeltaFromGrant(itemModel, expDeltaGa);
                    if (changed)
                    {
                        newUserLevel = lvl;
                    }
                }

                // (7) Persist (the FIRST await) — grant the aggregated items + write every touched
                // facility's produced_count + produced_production_no + the track upsert, all in ONE
                // tx; returns the granted items' post-state. On a DB throw, reject InvalidState
                // (models untouched).
                List<ItemRow> granted;
                try
                {
                    granted = await db.SaveGetAllProducedItemsAsync(
                        userId, saveRows, grants, cms, trackUpsert, newUserLevel);
                }
                catch
                {
                    return RejectGetAllProducedItems(EErrorCode.InvalidState, onError);
                }

                // (8) After commit: mirror each touched facility's new produced_count +
                // produced_production_no into the facility model, mirror the aggregated grant
                // post-state into the shared items model (building the ItemStatusEvent + the packet's
                // ItemDiff), refresh the backup, publish FacilityGetAllProducedItems
                // { Facilities, ItemDiff } AND ItemStatusEvent (the localbackend grant bridge — the
                // GetProducedItemsAsync precedent; DispatchResponseEffects does not run in localbackend), then
                // drive the GetItem accumulation (track model mirror + TrackStatus publish).
                foreach ((FacilityModelEntry entry, FacilityGetAllRow row) in touched)
                {
                    model.ApplyGetAllProducedItems(
                        entry, row.NewProducedCount, row.NewProducedProductionNo);
                }

                // itemStatus = the granted items' POST-STATE stack totals — used ONLY for the
                // ItemStatusEvent that upserts ItemStore (which legitimately needs the post-state).
                // ApplyGrantedRows mirrors each granted row into the items model (cost-0 ApplyGrant)
                // and returns the post-state DTO list, byte-identical to the prior inline loop.
                List<Item> itemStatus = itemWorld.ApplyGrantedRows(granted);

                // grantedByNo lets the response ItemDiff borrow each item's id/lv/opt while carrying
                // the granted DELTA (built below). Built here (NOT moved into the world) because the
                // response-diff drop-gate is GetAll-specific orchestration; last-write-wins per
                // item_no matches the prior inline build.
                var grantedByNo = new Dictionary<int, ItemRow>(granted != null ? granted.Count : 0);
                if (granted != null)
                {
                    foreach (ItemRow row in granted)
                    {
                        grantedByNo[row.ItemNo] = row;
                    }
                }

                // The response ItemDiff must carry the DELTA granted by THIS harvest (so the reward
                // popup shows the harvested "+N", not the cumulative stack), matching the online
                // handler whose ItemDiffToProtoItems emits the IncStack delta. The post-state
                // GrantAttachments stack-merge returns row.Amount + delta, so reusing it here would
                // inflate the popup for any item the player already holds. `grants` already holds the
                // per-item_no aggregated delta; borrow id/lv/opt from the post-state granted row.
                //
                // DROP gate: build the diff ONLY for item_nos present in grantedByNo (i.e. actually
                // granted). GrantAttachments drops any item whose aggregated grant would breach its
                // MaxAmount cap, and such an item_no never lands in `granted` / grantedByNo.
                // Iterating `grants` (the requested delta) instead would re-surface a dropped item
                // in the response (and the reward popup) even though nothing was granted. The (6c)
                // pre-tx CheckCanInc gate rejects any over-cap collect before the tx (mirroring the
                // go OverflowItems backstop), so a drop here is unreachable by construction — this
                // gate stays as the response-shape backstop should the two checks ever diverge.
                var responseItemDiff = new List<Item>(grantedByNo.Count);
                foreach (KeyValuePair<int, long> g in grants)
                {
                    if (g.Value <= 0)
                    {
                        continue;
                    }
                    // Skip any item_no dropped by the GrantAttachments cap (absent from grantedByNo):
                    // it was not persisted, so it must not appear in the response ItemDiff.
                    if (!grantedByNo.TryGetValue(g.Key, out ItemRow gr))
                    {
                        continue;
                    }
                    responseItemDiff.Add(new Item
                    {
                        Id = (ItemId)(ulong)gr.ItemId,
                        No = (ItemNo)g.Key,
                        Amount = (I64Id)g.Value,
                        Lv = gr.Lv,
                        Opt = gr.Opt,
                    });
                }

                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                // Build the touched facilities' post-mutation DTOs (the L2C Facilities array
                // FacilityStore upserts), facility_id-asc (the saveRows order).
                var facilitiesOut = new List<Facility>(touched.Count);
                foreach ((FacilityModelEntry entry, FacilityGetAllRow _) in touched)
                {
                    facilitiesOut.Add(model.ToDto(entry));
                }

                var ack = new FacilityGetAllProducedItems
                {
                    Facilities = facilitiesOut,
                    ItemDiff = responseItemDiff,
                };
                // (a) FacilityStore ingests every touched facility (produced_count decremented).
                eventBus.Publish<FacilityGetAllProducedItems>(ack);
                // (b) ItemStore applies the granted post-state (upsert by id) — the manual bridge the
                // localbackend path needs (the GetProducedItemsAsync grant precedent).
                if (itemStatus.Count > 0)
                {
                    eventBus.Publish(new ItemStatusEvent(itemStatus));
                }
                // (c) GetItem 적립 반영: track model mirror + TrackStatus publish (post-commit, ONCE).
                trackBackend.ApplyAndPublish(trackResult);
                onSuccess?.Invoke(ack);

                return new NetworkResponse<FacilityGetAllProducedItems>
                {
                    IsSuccess = true,
                    Data = ack,
                };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // The localbackend Facility-Buy authority — a faithful mirror of go's facility.go handleBuy.
        // Buy is the milestone's only cross-domain mutation: it spends material STACK items
        // (from the SHARED items model) AND inserts a new facility, in ONE atomic tx, then
        // publishes the L2C FacilityBuy. Like Move, ALL read/validate/decide runs BEFORE the
        // first await, against the in-memory Secure* MODELS (never the Stores, never a
        // per-request DB read); the DB tx is the first await; the model mutations +
        // BackupVerified + Publish run AFTER the tx commits, on the main thread (UniTask
        // resumes on the captured SyncContext — the established Move/LocalItemBackend pattern).
        // On a tx throw both models are still untouched (we mutate only after commit), so the
        // reject leaves model==DB consistent.
        //
        // Reject codes mirror go: no-CMS-row -> InvalidParam (buy.go:36); per-type cap
        // exceeded -> ItemLimitExceeded (buy.go:42, go's serr.CodeItemLimitExceeded);
        // insufficient material -> InsufficientItem (buy.go:54, go's serr.CodeInsufficientItem);
        // stale/never-loaded model -> InvalidState (the localbackend freshness guard, no go analogue
        // — go's genv is always the live session). A tx throw -> InvalidState (go uses
        // CodeGeneral there, but the localbackend failure is a local DB error and InvalidState is
        // the established localbackend tx-throw reject — see Move).
        //
        // SERVER-PARITY: go/lobbyd/route/facility/buy.go#handleBuy — change both sides
        //
        // Buy-place combine (B2): posX/posY/direction/state let one buy INSERT a facility row
        // ALREADY Placed at (x,y,dir) in the buy tx — no separate facility/move. state defaults
        // to Inventory (and pos/dir to 0), so every legacy FacilityNo-only caller buys to the
        // inventory at origin exactly as before. The authority validates ONLY the cheat-relevant
        // RANGE it owns — state ∈ {Inventory,Placed} and direction ∈ {0,1} → InvalidParam — and
        // does NO placement/passability check (posture 3a: placement validity is a client-side
        // pre-check, so a blocked placement never reaches here). Materials/cap atomicity is
        // unchanged: a reject consumes nothing and creates no row (the buy tx already guarantees
        // it). Mirrors go buy.go's State/Direction range check + SetFacilityPlacement.
        public async UniTask<NetworkResponse<FacilityBuy>> BuyAsync(
            FacilityNo facilityNo,
            int posX = 0, int posY = 0, int direction = 0,
            EFacilityState state = EFacilityState.Inventory,
            Action<FacilityBuy> onSuccess = null,
            Action<Proto> onError = null)
        {
            // Serialize the whole mutation on this instance (see mutationLock): hold the lock
            // across validate -> tx -> mutate -> publish so a concurrent Buy/Move can't validate
            // pre-spend against the same models while this call is mid-flight. Every return path
            // below stays inside the try so the finally always releases.
            await mutationLock.WaitAsync();
            try
            {
                // (1) Freshness guard (LOCALBACKEND.md G1): the facility model must have been
                // loaded for the CURRENTLY active save (go has no analogue — its genv is always
                // live — but in localbackend a singleton can outlive a save switch). The items model is
                // load-only and carries no stamp, but it is loaded in the same post-login pass
                // and shares the active-save lifecycle, so the facility stamp gates both. null =
                // never loaded; a mismatch = a stale model loaded for a different save.
                if (model.LoadedForSaveId == null || model.LoadedForSaveId != backend.ActiveSaveId)
                {
                    return RejectBuy(EErrorCode.InvalidState, onError);
                }

                // (1b) Placement RANGE check (buy-place, B2) — mirror go buy.go's State/Direction
                // validation. The authority owns ONLY the range: state must be Inventory(0) or
                // Placed(1), direction must be 0 or 1. A bad range is a malformed request →
                // InvalidParam (NOT InvalidState — that is reserved for the freshness/tx-throw
                // guards). NO placement/passability/owned-area check (posture 3a: placement
                // validity is a client-side pre-check via HasBlockedFootprintCell, so a blocked
                // placement never reaches here). A State=Inventory buy ignores pos/direction (it
                // mints an inventory row at origin).
                if (state != EFacilityState.Inventory && state != EFacilityState.Placed)
                {
                    return RejectBuy(EErrorCode.InvalidParam, onError);
                }
                if (direction != 0 && direction != 1)
                {
                    return RejectBuy(EErrorCode.InvalidParam, onError);
                }

                // The active save id (the freshness guard just confirmed it is non-null) — the
                // backend still owns userId + freshness; only the tx moved to the DB layer. It
                // is threaded into the DB persist call (step 5).
                long userId = backend.ActiveSaveId.Value.Value;

                int facilityNoValue = (int)facilityNo;

                // (2) CMS row exists — go buy.go:34-38 (`facilityRow, ok := cms.Facility[...]; if
                // !ok` -> InvalidParam). A facility_no absent from CMS cannot be bought.
                CmsFacilityRow row = cms.GetFacility(facilityNo);
                if (row == null)
                {
                    return RejectBuy(EErrorCode.InvalidParam, onError);
                }

                // (3) Per-type cap — go buy.go (`cms.CanIncItemAmount(currentCount, 1,
                // GetItemMaxAmount(facilityRow.ItemNoRow))`). The cap is the facility's
                // ASSOCIATED ITEM's MaxAmount (how many of this facility you may own), 0 =
                // unlimited (go's GetItemMaxAmount returns 0 for unlimited). A null ItemNoRow is
                // treated as unlimited, faithful to go feeding a nil row to GetItemMaxAmount
                // (which yields 0). STRICT cap (the fixed go CanIncItemAmount): reject when
                // currentCount + 1 > max — so a second MaxAmount=1 facility (e.g. a unique
                // storage) is rejected (the AC1 uniqueness bug fix). This was already strict.
                int currentCount = model.CountByFacilityNo(facilityNoValue);
                long max = row.ItemNoRow != null ? row.ItemNoRow.MaxAmount : 0L;
                if (max > 0 && currentCount + 1 > max)
                {
                    return RejectBuy(EErrorCode.ItemLimitExceeded, onError);
                }

                // (4) Material sufficiency — go buy.go:46-58. For each material, the required
                // amount is MaterialItemAmounts[i] when present, else 1 (go's `amount := 1; if i
                // < len(MaterialItemAmounts) { amount = ... }` — MaterialItemAmounts CAN be
                // shorter than MaterialItemNos; e.g. facility No=1 has mats=[1], amts=[]). FOLD
                // the per-index requirements into needByNo (sum req per DISTINCT item_no) BEFORE
                // validating: if a facility ever lists the same item_no twice, validating each
                // index independently against the unspent stock would let every per-index
                // HasStack pass while the CUMULATIVE spend goes negative. go guards this by
                // validating the FOLDED diff (ValidateDiff on the accumulated per-no total);
                // folding here makes validate, persist, and the post-commit diff all consume the
                // SAME per-no total, so they can never disagree. Materials are stack items, so
                // HasStack checks the Secure* amount in the shared items model (the cheat-defense
                // check; a missing entry fails HasStack -> InsufficientItem). A facility with no
                // materials (MaterialItemNos empty/null) yields an empty dict and is free.
                Dictionary<int, long> needByNo = itemWorld.FoldMaterialNeeds(
                    row.MaterialItemNos, row.MaterialItemAmounts);

                // (4b) 선창 (cargo) fallback split — validate combined availability (itemstore +
                // docked cargo) and split each material itemstore-first / cargo. This REPLACES the
                // old per-material HasStack loop: itemWorld.ConsumeWithCargoFallback checks inv +
                // (docked ? cargo : 0) >= need per material and, on Ok, yields the itemstore part
                // (InvSpends — what the DB deducts + the model SpendStacks) plus the cargo draw
                // (NewCargoJson / CargoChanged). Insufficient TOTAL → the SAME InsufficientItem
                // reject the itemstore-only path used (no new code). When not docked, cargo is not
                // counted, so InvSpends == needByNo and the result is byte-identical to before.
                bool docked = fleetWorld.IsFirstFleetDockedAtHomestead();
                fleetModel.TryGetFirstEntry(out FleetModelEntry fleet); // null-safe; split guards null
                CargoFallbackSplit split =
                    itemWorld.ConsumeWithCargoFallback(needByNo, docked, fleet, fleetModel);
                if (!split.Ok)
                {
                    return RejectBuy(EErrorCode.InsufficientItem, onError);
                }

                // (5) Persist (the FIRST await) — delegate to the DB layer, which owns the tx
                // and composes the facility insert + every material deduction into ONE atomic
                // unit (the go SaveFacilityBuy mirror; SQL/atomicity live in
                // LocalFacilityDatabase.SaveBuyAsync now). split.InvSpends is the FOLDED per-
                // distinct-item_no ITEMSTORE totals (invPart — NOT the full need; the cargo part is
                // drawn from fleets.cargo, never the itemstore), so the DB deducts each material's
                // invPart exactly once — matching the single SpendStack below. When cargo was
                // drawn, the SAME tx ALSO writes the FirstFleet's new cargo column (after the
                // facility write — lock order items → facilities → fleets). The DB mints + returns
                // the new facility_id. On any DB throw, reject InvalidState — both models are still
                // untouched (they mutate only after the await returns = after commit), so model ==
                // DB holds.
                // GetItem 적립 (GO_RULE 훅 규칙의 localbackend 미러): 시설 구매는 시설의
                // backing item number(row.ItemNo)로 적립한다 — FacilityNo 가 아님 (GetItem
                // 키는 ItemNo; go 서버 D4 와 동일 규칙). 소모 재료는 미적립 (spend 는 향후
                // SpendItem 타입의 몫). 적립 변경분은 buy tx 에 same-tx 로 들어간다.
                TrackUpsertData trackUpsert = null;
                TrackAccumulationResult trackResult = null;
                if (row.ItemNo > 0)
                {
                    var trackGrants = new Dictionary<int, long> { { row.ItemNo, 1L } };
                    trackUpsert = trackBackend.PrepareGetItemAccumulation(
                        trackGrants, out trackResult);
                }

                // Initial opt (the localbackend mirror of go wfacility.InitialOpt): a Storage-type
                // facility starts at level 1 ({"level":1}); every other type starts "{}". Computed
                // via LocalFacilityWorld.InitialOpt — the go-named wfacility entry point, which
                // delegates to the SHARED LocalFacilityDatabase.InitialOptFor static the L1 grant
                // router (InsertFacilityForGrant) + New-Game seed also call, so buy / grant / seed
                // all stamp the identical opt (one source of the rule).
                string initialOpt = facilityWorld.InitialOpt(row);

                int fleetIdx = fleet != null ? fleet.FleetIdx : 0;

                // For State=Inventory the row is born at origin (pos/dir ignored); for
                // State=Placed it is born Placed at (posX,posY,direction) in the SAME tx (B2).
                long mintedFacilityId;
                try
                {
                    mintedFacilityId = await db.SaveBuyAsync(
                        userId, facilityNoValue, initialOpt, split.InvSpends,
                        state, posX, posY, direction,
                        trackUpsert, fleetIdx, split.NewCargoJson, split.CargoChanged);
                }
                catch
                {
                    return RejectBuy(EErrorCode.InvalidState, onError);
                }

                // (6) After commit (main thread via the resumed SyncContext): mutate BOTH models,
                // refresh the write-driven backup ONCE for the whole tx (LOCALBACKEND.md §6 step
                // 5 — one call covers the facility row AND the items rows), then publish BOTH
                // events that the online bridge (NetworkClientBase.DispatchResponseEffects)
                // produces from a go server FacilityBuy response:
                //
                //   (a) FacilityBuy   → FacilityStore.HandleFacilityBuy upserts the new facility.
                //   (b) ItemDiffEvent → ItemStore.HandleItemDiff applies the material deductions.
                //
                // Without (b), localbackend Buy updates FacilityStore but not ItemStore — the inventory
                // display stays stale (Gold shows the pre-spend balance) because ItemStore does
                // NOT subscribe to FacilityBuy (it only handles
                // ItemStatus/ItemDiffEvent/ItemStatusEvent). The online bridge extracts the
                // packet's ItemDiff property and publishes an ItemDiffEvent(itemDiff), which
                // ItemStore.HandleItemDiff applies as a DELTA (existing.Amount + d.Amount, matched
                // by Id) — so the ItemDiff MUST be negative:
                //   { Id = the spent row's item_id, No = item_no, Amount = -spentAmount, Lv, Opt }
                // Id is the stable ItemStore cache key (HandleItemDiff FindIndex by Id), Lv/Opt
                // are the post-deduction row state (HandleItemDiff overwrites them
                // unconditionally). SpendStack returns the affected entry so we have Id/Lv/Opt
                // without a second lookup. FacilityBuy.ItemDiff carries the SAME negative-delta
                // list so the packet is shape-identical to the server response (the go server's
                // witem.DiffToProtoDiffWithoutState also carries negative amounts for consumed
                // stacks). ONE diff entry per distinct material (the folded total), matching the
                // single items-TABLE deduction per material the DB buy tx already applied
                // (LocalFacilityDatabase.SaveBuyAsync).
                // Mirror the DB row's placement into the model (mutate-after-commit) so the
                // in-memory entry matches the row born at (state, posX, posY, direction).
                FacilityModelEntry newEntry = model.AddBought(
                    mintedFacilityId, facilityNoValue, initialOpt, state, posX, posY, direction);

                // ITEMSTORE deltas only (split.InvSpends — the invPart). Cargo was consumed in
                // place in fleets.cargo (NOT moved into the itemstore), so it must NOT appear in
                // the item ItemDiff — it is reflected by the fleet publish below (server parity:
                // the response ItemDiff carries the itemstore deductions; the updated Fleet carries
                // the cargo change). A purely-cargo-covered material has invPart 0, so it simply
                // does not appear here.
                // SpendStack deducts each material's itemstore part and the world builds the
                // NEGATIVE-delta DTO list from the affected entries (Id/No/Lv/Opt + negated
                // invPart) — the delta ItemStore.HandleItemDiff accumulates (existing.Amount +
                // d.Amount). Byte-identical to the prior inline SpendStack loop.
                List<Item> itemDiff = itemWorld.ConsumeStackItemToDiff(split.InvSpends);

                // Mirror the cargo decrement into the fleet model (mutate-after-commit — the DB tx
                // already wrote the same JSON to fleets.cargo). Only when cargo was drawn.
                if (split.CargoChanged && fleet != null)
                {
                    fleetModel.ApplyCargo(fleet, split.CargoSlots);
                }

                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                Facility facilityDto = model.ToDto(newEntry);
                var buy = new FacilityBuy
                {
                    Facility = facilityDto,
                    ItemDiff = itemDiff,
                };
                // (a) FacilityStore ingests the new facility (HandleFacilityBuy, upsert by Id).
                eventBus.Publish<FacilityBuy>(buy);
                // (b) ItemStore applies the material deductions (HandleItemDiff, delta by Id).
                // Mirrors the online NetworkClientBase.DispatchResponseEffects path exactly —
                // same ItemDiffEvent, same negative-delta semantics, same Store handler.
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
                // (c) When cargo was drawn, publish the updated FirstFleet so FleetStore refreshes
                // its cached cargo (silent, no movement, no ship-roster blanking — see
                // PublishCargoChangedFleet). Skipped when no cargo changed (regression-safe).
                if (split.CargoChanged && fleet != null)
                {
                    PublishCargoChangedFleet(fleet);
                }
                // (d) GetItem 적립 반영: track 모델 미러 + TrackStatus publish (커밋 후).
                trackBackend.ApplyAndPublish(trackResult);
                onSuccess?.Invoke(buy);

                return new NetworkResponse<FacilityBuy> { IsSuccess = true, Data = buy };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // The localbackend Facility-LevelUpStorage authority — a faithful mirror of go's
        // facility/level_up_storage.go handleLevelUpStorage. Upgrades one storage facility to
        // its next StorageLevel, spending the next level's material STACK items (from the SHARED
        // items model) AND updating the facility's opt to {"level":N+1}, in ONE atomic tx, then
        // publishing L2C FacilityLevelUpStorage. Like Buy, ALL read/validate/decide runs BEFORE
        // the first await against the in-memory Secure* models (never the Stores, never a
        // per-request DB read); the DB tx is the first await; the model mutations +
        // BackupVerified + Publish run AFTER the tx commits, on the main thread. On a tx throw
        // both models are still untouched, so the reject leaves model==DB consistent.
        //
        // Reject codes mirror go handleLevelUpStorage (specific reason per rejection):
        // facility-not-found -> InvalidParam (level_up_storage.go:41); not a storage-type facility
        // -> InvalidParam (go:49); missing next-level row (already at max level — generic last-row,
        // no hardcoded cap) -> StorageMaxLevel (go:60); user level below the next level's
        // UnlockLevel -> StorageUnlockRequired (go:74); insufficient material -> InsufficientItem
        // (go:89); stale/never-loaded model / tx throw -> InvalidState (the localbackend freshness guard
        // + the established localbackend tx-throw reject). The user-level unlock gate is skipped when no
        // Exp item is defined (CmsEx.ExpItemNo == 0), mirroring go's `!cms.ExpItemNo.IsInvalid()`.
        //
        // SERVER-PARITY: go/lobbyd/route/facility/level_up_storage.go#handleLevelUpStorage — change both sides
        public async UniTask<NetworkResponse<FacilityLevelUpStorage>> LevelUpStorageAsync(
            FacilityId facilityId,
            Action<FacilityLevelUpStorage> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // (1) Freshness guard (LOCALBACKEND.md G1).
                if (model.LoadedForSaveId == null || model.LoadedForSaveId != backend.ActiveSaveId)
                {
                    return RejectLevelUp(EErrorCode.InvalidState, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;

                // (2) Exists — go level_up_storage.go:40-44 (`f, ok := ...; if !ok` ->
                // InvalidParam).
                if (!model.TryGetEntry((ulong)facilityId, out FacilityModelEntry entry))
                {
                    return RejectLevelUp(EErrorCode.InvalidParam, onError);
                }

                // (3) Must be a storage-type facility — go:48-52 (`facilityRow.FacilityType !=
                // FacilityTypeStorage` -> InvalidParam). A facility_no absent from CMS yields a
                // null row, which (like go's `!ok`) takes the same InvalidParam branch.
                CmsFacilityRow facRow = cms.GetFacility((FacilityNo)entry.FacilityNo);
                if (facRow == null || facRow.FacilityType != EFacilityType.Storage)
                {
                    return RejectLevelUp(EErrorCode.InvalidParam, onError);
                }

                // (4) Next level row — go:56-61. cur = the parsed Secure* storage level; the
                // target is cur+1. A missing next-level row means max level (the generic
                // last-row, no hardcoded cap) -> StorageMaxLevel.
                int nextLevel = (int)entry.StorageLevel + 1;
                CmsStorageLevelRow nextRow = cms.GetStorageLevel(nextLevel);
                if (nextRow == null)
                {
                    return RejectLevelUp(EErrorCode.StorageMaxLevel, onError);
                }

                // (5) User-level unlock gate — go:67-76. The user level derives from cumulative
                // Exp (the Exp item's total amount), via CmsEx.UserLevelFromExp (int64 totals).
                // Skipped when no Exp item is defined (CmsEx.ExpItemNo == 0), mirroring go's
                // `!cms.ExpItemNo.IsInvalid()` guard. Total Exp comes from the in-memory Secure*
                // item model (never the Store), the localbackend analog of go's
                // `s.Store().Inven.MapByItemNo[cms.ExpItemNo].GetAmount()`.
                int expItemNo = FS1.Cms.CmsEx.ExpItemNo;
                if (expItemNo != 0)
                {
                    long totalExp = itemModel.OwnedAmount(expItemNo);
                    if (FS1.Cms.CmsEx.UserLevelFromExp(totalExp) < nextRow.UnlockLevel)
                    {
                        return RejectLevelUp(EErrorCode.StorageUnlockRequired, onError);
                    }
                }

                // (6) Material sufficiency — go:80-99. FOLD the next level's parallel
                // MaterialItemNos / MaterialItemAmounts into per-distinct-item_no totals (req =
                // amount[i] when present, else 1 — go's `amount := 1; if i < len(...)`), then
                // validate each folded total against the shared Secure* items model (HasStack —
                // the cheat-defense check, never the Store). A duplicated item_no is checked
                // against its full cumulative requirement.
                Dictionary<int, long> needByNo = itemWorld.FoldMaterialNeeds(
                    nextRow.MaterialItemNos, nextRow.MaterialItemAmounts);

                // 선창 (cargo) fallback split — REPLACES the per-material HasStack loop: validate
                // itemstore + (docked ? cargo : 0) >= need per material and split itemstore-first /
                // cargo. Insufficient total → the SAME InsufficientItem reject. Not docked → cargo
                // not counted, byte-identical to before. See itemWorld.ConsumeWithCargoFallback.
                bool docked = fleetWorld.IsFirstFleetDockedAtHomestead();
                fleetModel.TryGetFirstEntry(out FleetModelEntry fleet); // null-safe; split guards null
                CargoFallbackSplit split =
                    itemWorld.ConsumeWithCargoFallback(needByNo, docked, fleet, fleetModel);
                if (!split.Ok)
                {
                    return RejectLevelUp(EErrorCode.InsufficientItem, onError);
                }

                // The new opt blob (go's `fmt.Sprintf("{\"level\":%d}", next)`).
                string newOpt = $"{{\"level\":{nextLevel}}}";

                int fleetIdx = fleet != null ? fleet.FleetIdx : 0;

                // (7) Persist (the FIRST await) — DB-owned tx: deduct each distinct material's
                // ITEMSTORE part (split.InvSpends — NOT the full need; cargo is drawn from
                // fleets.cargo) AND update the facility's opt, atomically (the SaveStorageLevelUp
                // mirror). When cargo was drawn, the SAME tx ALSO writes the FirstFleet's new cargo
                // column (after the facility write — lock order items → facilities → fleets). NO
                // GetItem accumulation here — go's handleLevelUpStorage only spends materials. On a
                // DB throw, reject InvalidState — both models still untouched (model == DB holds).
                try
                {
                    await db.SaveStorageLevelUpAsync(
                        userId, entry.FacilityId, newOpt, split.InvSpends,
                        fleetIdx, split.NewCargoJson, split.CargoChanged);
                }
                catch
                {
                    return RejectLevelUp(EErrorCode.InvalidState, onError);
                }

                // (8) After commit (main thread via the resumed SyncContext): mutate BOTH models,
                // refresh the write-driven backup ONCE for the whole tx, then publish
                // FacilityLevelUpStorage carrying:
                //   - ItemDiff: the ITEMSTORE deductions (invPart) as NEGATIVE deltas (the same
                //     online-bridge semantics Buy uses). Cargo was consumed in place in fleets.cargo
                //     (NOT moved into the itemstore), so it is NOT in this ItemDiff — it rides the
                //     fleet publish below.
                //   - Facility: the upgraded facility (new opt / parsed level).
                // FacilityStore.HandleFacilityLevelUpStorage upserts the facility by Id, and the
                // ItemStore bridge applies the deductions — exactly the two effects the online
                // NetworkClientBase.DispatchResponseEffects produces from a server response.
                model.ApplyOpt(entry, newOpt);

                List<Item> itemDiff = itemWorld.ConsumeStackItemToDiff(split.InvSpends);

                // Mirror the cargo decrement into the fleet model (mutate-after-commit). Only when
                // cargo was drawn.
                if (split.CargoChanged && fleet != null)
                {
                    fleetModel.ApplyCargo(fleet, split.CargoSlots);
                }

                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                Facility facilityDto = model.ToDto(entry);
                var levelUp = new FacilityLevelUpStorage
                {
                    ItemDiff = itemDiff,
                    Facility = facilityDto,
                };
                eventBus.Publish<FacilityLevelUpStorage>(levelUp);
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
                // When cargo was drawn, publish the updated FirstFleet (silent cargo refresh, no
                // ship-roster blanking — see PublishCargoChangedFleet).
                if (split.CargoChanged && fleet != null)
                {
                    PublishCargoChangedFleet(fleet);
                }
                onSuccess?.Invoke(levelUp);

                return new NetworkResponse<FacilityLevelUpStorage>
                {
                    IsSuccess = true,
                    Data = levelUp,
                };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // The localbackend cheat-storage-level authority — a faithful mirror of go's
        // cheat.go handleStorageLevel. Dev cheat: force-set the user's storage facility to the
        // requested level with NO material cost and NO user-level unlock gating. Owned by THIS
        // backend (the facility authority holds the facility model + DB) and delegated to from
        // LocalCheatBackend, exactly as cheat goto delegates to LocalTrackBackend. Like the
        // other mutations: validate BEFORE the first await against the in-memory Secure* model
        // (never the Store), tx is the first await, model mutate + BackupVerified + Publish
        // AFTER commit. On a tx throw the model is untouched, so the reject leaves model==DB.
        //
        // Reject codes mirror go handleStorageLevel: the requested level has no CmsStorageLevel
        // row -> InvalidParam (go cheat.go:814); no owned storage facility (any state) ->
        // InvalidState (go:836); stale/never-loaded model / tx throw -> InvalidState. Publishes
        // L2C CheatStorageLevel { Facility } so FacilityStore ingests the upgraded facility.
        public async UniTask<NetworkResponse<CheatStorageLevel>> CheatStorageLevelAsync(
            int level,
            Action<CheatStorageLevel> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // (1) Freshness guard.
                if (model.LoadedForSaveId == null || model.LoadedForSaveId != backend.ActiveSaveId)
                {
                    return RejectCheatStorage(EErrorCode.InvalidState, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;

                // (2) The requested level must correspond to an existing StorageLevel row
                // (go cheat.go:813-817 -> InvalidParam).
                if (cms.GetStorageLevel(level) == null)
                {
                    return RejectCheatStorage(EErrorCode.InvalidParam, onError);
                }

                // (3) Find the user's storage-typed facility in ANY state (go cheat.go:828-839 ->
                // InvalidState when none). force-set, no other checks (go's dev cheat).
                if (!model.TryGetStorageFacility(cms, out FacilityModelEntry entry))
                {
                    return RejectCheatStorage(EErrorCode.InvalidState, onError);
                }

                // The new opt blob (go's `fmt.Sprintf("{\"level\":%d}", packet.Level)`).
                string newOpt = $"{{\"level\":{level}}}";

                // (4) Persist (the FIRST await) — opt UPDATE only, no material cost (the
                // SaveFacilityOpt mirror). On a DB throw, reject InvalidState (model untouched).
                try
                {
                    await db.SaveFacilityOptAsync(userId, entry.FacilityId, newOpt);
                }
                catch
                {
                    return RejectCheatStorage(EErrorCode.InvalidState, onError);
                }

                // (5) After commit: mutate the model (opt + parsed level), refresh the backup,
                // publish L2C CheatStorageLevel { Facility } so FacilityStore ingests it.
                model.ApplyOpt(entry, newOpt);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                Facility facilityDto = model.ToDto(entry);
                var ack = new CheatStorageLevel { Facility = facilityDto };
                eventBus.Publish<CheatStorageLevel>(ack);
                onSuccess?.Invoke(ack);

                return new NetworkResponse<CheatStorageLevel> { IsSuccess = true, Data = ack };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // The localbackend cheat-facility-producing-start authority — a faithful mirror of go's
        // cheat.go handleFacilityProducingStart. Dev cheat: BACKDATE a producing facility's
        // producing_start_unix_sec by elapsedSec (set it to now - elapsedSec) so that much production
        // time appears already elapsed — the enabler for testing addProducedCount /
        // getProducedItems without waiting real time. Owned by THIS backend (the facility
        // authority holds the facility model + DB) and delegated to from LocalCheatBackend,
        // exactly as CheatStorageLevelAsync is. Like the other mutations: validate BEFORE the
        // first await against the in-memory Secure* model (never the Store), the tx is the first
        // await, model mutate + BackupVerified + Publish AFTER commit. On a tx throw the model is
        // untouched, so the reject leaves model==DB.
        //
        // Reject codes: facility not found → InvalidParam (mirror handleMove's not-found); the
        // facility is NOT producing (production_no == 0 OR producing_start_unix_sec == null — a
        // crewless/idle facility has no recipe/clock to backdate) → FacilityNoRecipe (go
        // cheat.go's mirror); stale/never-loaded model / tx throw → InvalidState. Publishes L2C
        // CheatFacilityProducingStart { Facility }
        // so FacilityStore ingests the backdated facility. production_no is left UNCHANGED (the
        // recipe keeps running) — only the clock moves, so the core invariant (never
        // production_no==0 while produced_count>0) is trivially preserved.
        public async UniTask<NetworkResponse<CheatFacilityProducingStart>>
            CheatFacilityProducingStartAsync(
            FacilityId facilityId, int elapsedSec,
            Action<CheatFacilityProducingStart> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // (1) Freshness guard.
                if (model.LoadedForSaveId == null || model.LoadedForSaveId != backend.ActiveSaveId)
                {
                    return RejectCheatProducingStart(EErrorCode.InvalidState, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;

                // (2) Exists — not-found rejects InvalidParam (mirror handleMove's not-found).
                if (!model.TryGetEntry((ulong)facilityId, out FacilityModelEntry entry))
                {
                    return RejectCheatProducingStart(EErrorCode.InvalidParam, onError);
                }

                // (3) The facility MUST be producing: a running recipe (production_no != 0) AND a
                // recorded clock (producing_start_unix_sec != null). A crewless/idle facility has no
                // recipe/clock to backdate, so there is nothing to cheat → FacilityNoRecipe (the go
                // handleFacilityProducingStart "not producing" reject mirror).
                if (entry.ProductionNo == 0 || entry.ProducingStartUnixSec == null)
                {
                    return RejectCheatProducingStart(EErrorCode.FacilityNoRecipe, onError);
                }

                // (4) Backdate: producing_start_unix_sec = now - elapsedSec (unix SECONDS; never *1e6).
                // A negative/zero elapsedSec simply moves the clock forward/keeps it — the cheat
                // does not clamp (dev tool), but the natural use is elapsedSec >= the recipe
                // duration so >= 1 cycle is collectable. production_no is UNCHANGED.
                long backdatedStartUnixSec =
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds() - elapsedSec;

                // (5) Persist (the FIRST await) — producing_start_unix_sec UPDATE only, no material
                // cost. On a DB throw, reject InvalidState (model untouched).
                try
                {
                    await db.SaveProducingStartAsync(userId, entry.FacilityId, backdatedStartUnixSec);
                }
                catch
                {
                    return RejectCheatProducingStart(EErrorCode.InvalidState, onError);
                }

                // (6) After commit: mutate the model (clock only — production_no preserved via
                // ApplyProductionClock with the SAME production_no), refresh the backup, publish
                // L2C CheatFacilityProducingStart { Facility } so FacilityStore ingests it.
                model.ApplyProductionClock(entry, entry.ProductionNo, backdatedStartUnixSec);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                Facility facilityDto = model.ToDto(entry);
                var ack = new CheatFacilityProducingStart { Facility = facilityDto };
                eventBus.Publish<CheatFacilityProducingStart>(ack);
                onSuccess?.Invoke(ack);

                return new NetworkResponse<CheatFacilityProducingStart>
                {
                    IsSuccess = true,
                    Data = ack,
                };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // The localbackend Facility-Move authority — a faithful mirror of go's facility.go
        // handleMove (lines ~126-177). All read/validate/decide runs BEFORE the first
        // await, against the in-memory Secure* model (NEVER the Store, NEVER a per-request
        // DB read); the DB tx is the first await; the model mutation + BackupVerified +
        // Publish run AFTER the tx commits, on the main thread (UniTask resumes the
        // continuation on the captured SyncContext — the established LocalItemBackend
        // pattern; no explicit SwitchToMainThread). On a tx throw the model is still
        // untouched (we mutate only after commit), so the reject leaves model==DB
        // consistent.
        //
        // Reject codes mirror go (specific reason per rejection): not-found -> InvalidParam
        // (facility.go:143); a bad direction (not 0/1) -> InvalidParam (the go server's direction
        // column is a 0/1 TINYINT); no-CMS-row / not-movable -> FacilityNotMovable (go's
        // `!ok || !cmsRow.IsMovable`); an unexpected facility state (the switch default) ->
        // InvalidState (genuinely invalid state, go facility.go's default branch); no active/stale
        // model + tx throw -> InvalidState (the localbackend freshness / tx-throw convention).
        //
        // direction is a 0/1 cosmetic orientation flag (the client renders it as sprite flipX).
        // It is threaded through to the model + the DB UPDATE and carried on the published
        // FacilityMove DTO so FacilityStore (which subscribes to FacilityMove directly) sees it
        // — no ItemDiff bridge is needed for Move. A PURE ROTATION (same tile, new direction)
        // still persists: the no-op short-circuit at step 4 compares direction too, so it only
        // fires when pos AND direction are unchanged (go-faithful — go persists when pos OR
        // direction changed).
        //
        // SERVER-PARITY: go/lobbyd/route/facility/facility.go#handleMove — change both sides
        public async UniTask<NetworkResponse<FacilityMove>> MoveAsync(
            FacilityId facilityId, int posX, int posY, int direction,
            Action<FacilityMove> onSuccess = null,
            Action<Proto> onError = null)
        {
            // Serialize the whole mutation on this instance (see mutationLock): hold the lock
            // across validate -> tx -> mutate -> publish so a concurrent Move/Buy can't validate
            // against the same models while this call is mid-flight. Every return path below
            // stays inside the try so the finally always releases.
            await mutationLock.WaitAsync();
            try
            {
                // (1) Freshness guard (LOCALBACKEND.md G1): the in-memory model must have been
                // loaded for the CURRENTLY active save. null = never loaded; a mismatch = a
                // stale model loaded for a different save. Either way reject InvalidState
                // (go has no analogue — go's genv is always the live session — but in localbackend a
                // singleton can outlive a save switch, so this is the localbackend-specific guard).
                if (model.LoadedForSaveId == null || model.LoadedForSaveId != backend.ActiveSaveId)
                {
                    return Reject(EErrorCode.InvalidState, onError);
                }

                // (2) Exists — go facility.go:141-145 (`item, ok := ...; if !ok` -> InvalidParam).
                if (!model.TryGetEntry((ulong)facilityId, out FacilityModelEntry entry))
                {
                    return Reject(EErrorCode.InvalidParam, onError);
                }

                // (2b) Direction is a 0/1 cosmetic flipX flag — reject any other value as
                // InvalidParam (mirror the go server, whose direction column is a TINYINT
                // 0/1). Placed BEFORE the no-op short-circuit so an out-of-range direction
                // can never sneak through a same-coords return; before persist so a bad value
                // never reaches the DB. Same reject code/shape the go server uses for a bad
                // request param (InvalidParam, like the not-found case above).
                if (direction != 0 && direction != 1)
                {
                    return Reject(EErrorCode.InvalidParam, onError);
                }

                // (3) State gate — go's switch default (facility.go:168-170): only Inventory or
                // Placed may Move; anything else -> InvalidState.
                var state = (EFacilityState)(int)entry.State;
                if (state != EFacilityState.Inventory && state != EFacilityState.Placed)
                {
                    return Reject(EErrorCode.InvalidState, onError);
                }

                // (4) Decide the new state + run the Placed-only branches (go facility.go:147-171).
                EFacilityState newState;
                if (state == EFacilityState.Placed)
                {
                    // No-op short-circuit, Placed ONLY (go facility.go:155-158): same coords ->
                    // return the CURRENT facility, NO DB write (nothing changed). (An Inventory
                    // facility at the same coords still transitions below — MN2.) Online, go
                    // returns the L2C FacilityMove and the client publishes it from the response,
                    // so publish it in localbackend too — it is idempotent
                    // (FacilityStore.HandleFacilityMove upserts by Id, so re-publishing the
                    // unchanged facility is a no-op for the Store) and keeps the published-event
                    // surface identical to the go server path. Skipping the publish here was the only Move
                    // success path that diverged from the go server path.
                    //
                    // The guard ALSO compares direction: a PURE ROTATION (same tile, new
                    // direction) DID change state and MUST persist, so it must NOT short-circuit
                    // here — otherwise the new orientation would be returned/published but never
                    // written to the DB, and a reload would lose it. This mirrors the go server,
                    // which now treats a Move as a no-op only when pos AND direction are
                    // unchanged (it persists when pos OR direction changed). entry.Direction is a
                    // plain int, so it compares directly (no Secure* unwrap).
                    if ((int)entry.PosX == posX && (int)entry.PosY == posY &&
                        entry.Direction == direction)
                    {
                        Facility currentDto = model.ToDto(entry);
                        var noopMove = new FacilityMove { Facility = currentDto };
                        eventBus.Publish<FacilityMove>(noopMove);
                        onSuccess?.Invoke(noopMove);
                        return new NetworkResponse<FacilityMove> { IsSuccess = true, Data = noopMove };
                    }

                    // IsMovable gate on a real reposition (go facility.go's `!ok || !cmsRow.IsMovable`
                    // -> CodeFacilityNotMovable). A facility_no absent from CMS yields a null row,
                    // which (like go's `!ok`) rejects FacilityNotMovable — same branch as
                    // IsMovable==false.
                    CmsFacilityRow row = cms.GetFacility((FacilityNo)entry.FacilityNo);
                    if (row == null || !row.IsMovable)
                    {
                        return Reject(EErrorCode.FacilityNotMovable, onError);
                    }

                    newState = EFacilityState.Placed;
                }
                else
                {
                    // Inventory -> placement (go facility.go:148-153): transition to Placed.
                    newState = EFacilityState.Placed;
                }

                // (5) Persist (the FIRST await) — delegate to the DB layer, which owns the tx
                // and the UPDATE SQL (SQL/atomicity live in LocalFacilityDatabase.MoveFacilityAsync
                // now). Plain values only (state is the enum's int, positions plain, direction the
                // validated 0/1 flag). The active save id is non-null here (the freshness guard at
                // step 1 confirmed it). On any DB throw, reject InvalidState — the model is still
                // untouched (mutation happens only after the await returns = after commit), so
                // model == DB holds.
                try
                {
                    await db.MoveFacilityAsync(
                        backend.ActiveSaveId.Value.Value, entry.FacilityId,
                        (int)newState, posX, posY, direction);
                }
                catch
                {
                    return Reject(EErrorCode.InvalidState, onError);
                }

                // (6) After commit (main thread via the resumed SyncContext): mutate the model,
                // refresh the write-driven backup (once per committed tx — LOCALBACKEND.md §6
                // step 5), build the PLAIN DTO, publish the L2C FacilityMove so FacilityStore
                // ingests it exactly like a server response, then fire onSuccess. Explicit
                // <FacilityMove> on Publish avoids the T=object boxing path (the <Login>
                // pattern in LocalAuthBackend).
                model.ApplyMove(entry, newState, posX, posY, direction);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                Facility dto = model.ToDto(entry);
                var move = new FacilityMove { Facility = dto };
                eventBus.Publish<FacilityMove>(move);
                onSuccess?.Invoke(move);

                return new NetworkResponse<FacilityMove> { IsSuccess = true, Data = move };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // Typed reject helpers — thin wrappers over the shared LocalReject.Create
        // (NetworkResponse is generic on the L2C payload, so each verb keeps a typed
        // alias). LocalReject resolves the code's Handle and publishes the Proto on the
        // bus so ServerErrorService toasts it, exactly as the online HandleError path
        // would — see LocalReject for the localbackend Handle policy.
        private NetworkResponse<FacilityMove> Reject(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<FacilityMove>(eventBus, code, onError);
        }

        private NetworkResponse<FacilityBuy> RejectBuy(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<FacilityBuy>(eventBus, code, onError);
        }

        private NetworkResponse<FacilityKeep> RejectKeep(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<FacilityKeep>(eventBus, code, onError);
        }

        private NetworkResponse<FacilityAssignCrew> RejectAssign(
            EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<FacilityAssignCrew>(eventBus, code, onError);
        }

        private NetworkResponse<FacilityLevelUpStorage> RejectLevelUp(
            EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<FacilityLevelUpStorage>(eventBus, code, onError);
        }

        private NetworkResponse<CheatStorageLevel> RejectCheatStorage(
            EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<CheatStorageLevel>(eventBus, code, onError);
        }

        private NetworkResponse<CheatFacilityProducingStart> RejectCheatProducingStart(
            EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<CheatFacilityProducingStart>(eventBus, code, onError);
        }

        private NetworkResponse<FacilityChangeProduction> RejectChangeProduction(
            EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<FacilityChangeProduction>(eventBus, code, onError);
        }

        private NetworkResponse<FacilityAddProducedCount> RejectAddProducedCount(
            EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<FacilityAddProducedCount>(eventBus, code, onError);
        }

        private NetworkResponse<FacilityGetProducedItems> RejectGetProducedItems(
            EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<FacilityGetProducedItems>(eventBus, code, onError);
        }

        private NetworkResponse<FacilityGetAllProducedItems> RejectGetAllProducedItems(
            EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<FacilityGetAllProducedItems>(eventBus, code, onError);
        }

        // ── 선창 (cargo) fallback for facility material consumes ──────────────────────────────
        //
        // The homestead dock gate that decides whether a facility consume may draw its shortfall
        // from the FirstFleet's 선창 (cargo) lives SOLELY on LocalFleetWorld.IsFirstFleetDockedAtHomestead
        // (the go wfleet mirror) — the four consume paths above all call
        // fleetWorld.IsFirstFleetDockedAtHomestead() so there is exactly one copy of the
        // dock-judgment rule (read its header for the precise FleetDockStatus formula + the
        // deliberate go-server divergence).

        // Publishes the FirstFleet's updated cargo to FleetStore WITHOUT a movement signal and
        // WITHOUT blanking the ship roster — the C4 fleet-publish for a 선창 (cargo) draw. A facility
        // consume that drew cargo only changed the fleet's cargo CONTENTS (pos/target unchanged), so
        // this reuses the EXISTING silent cargo-refresh path FleetStore already has for the cargo
        // load/unload domain: publishing ItemUnloadAllCargo { Fleet } routes to
        // FleetStore.HandleItemUnloadAllCargo → RefreshFleetCache, which REPLACES only the matching
        // fleet entry in `fleets` (raising the movement-silent FleetCargoChanged) and NEVER touches
        // `shipsById` — so the ship roster is preserved (the ship-roster guard). This is deliberately
        // NOT a FleetStatus publish: FleetStore.HandleFleetStatus FULL-REPLACES both the fleet list
        // AND the ship list, so a FleetStatus carrying Fleets=[updatedFleet] would blank Ships. We
        // also do NOT use the go server's per-response `fleet` field (it is not on these localbackend
        // generated response types). ItemDiff is left null — the facility path publishes its OWN
        // material ItemDiffEvent, and ItemStore does not subscribe to ItemUnloadAllCargo, so there is
        // no double-apply. The fleet is DOCKED (stationary) whenever cargo was drawn, so ToWireDto
        // takes the stationary short-circuit and never touches the tilemap (null is safe — the
        // LocalCargoBackend precedent).
        private void PublishCargoChangedFleet(FleetModelEntry fleet)
        {
            Fleet fleetDto = fleetModel.ToWireDto(fleet, null, cms);
            eventBus.Publish<ItemUnloadAllCargo>(
                new ItemUnloadAllCargo { Fleet = fleetDto, ItemDiff = null });
        }

        // computeTimeCount — the shared settlement arithmetic (the go computeTimeCount mirror):
        // floor((now - start)/durationSec), the number of FULL production cycles elapsed since
        // the producing clock started. Returns 0 when the facility is not producing
        // (producingStartUnixSec == null — a crewless/idle facility), so changeProduction's
        // collectable-cycle guard passes for an idle facility instead of computing now - 0; and
        // 0 when durationSec <= 0 (guard against a malformed recipe / divide-by-zero) or when
        // now is at/before start. Used by BOTH changeProduction's "≥1 collectable cycle" block
        // and addProducedCount's settlement. nowSec / start are unix SECONDS.
        private static int ComputeTimeCount(long? producingStartUnixSec, int durationSec, long nowSec)
        {
            if (producingStartUnixSec == null || durationSec <= 0)
            {
                return 0;
            }
            long elapsed = nowSec - producingStartUnixSec.Value;
            if (elapsed <= 0)
            {
                return 0;
            }
            return (int)(elapsed / durationSec);
        }

        // SERVER-PARITY: go/lobbyd/route/facility/production_util.go#settleBoosted — change both sides.
        // Pure mirror of the go friend-help boost primitive. Returns (a) the whole cycles elapsed in
        // [start, now) where a cycle whose START instant is in [boostStart, boostExpire) runs at the
        // reduced duration (durationSec × (1000−FriendHelpDurationReductionPermille)/1000) and every
        // other cycle at durationSec, and (b) the EXACT advanced start (zero clock drift). All-long
        // arithmetic ⇒ bit-identical to the go int64 path (like FacilityExpPerCycle). A cycle's rate is
        // decided by its START (whole-cycle, never split); the start bound stops a boost granted during
        // an offline gap from retroactively speeding up cycles that ran before it. An EMPTY window
        // (boostStart/boostExpire ≤ 0) reduces to ComputeTimeCount + the classic constant advance.
        //
        // The three constant-rate segments are advanced by O(1) division — never a per-cycle loop —
        // so a long offline gap (years) cannot become a settlement-time DoS. Unix SECONDS; 0 = none.
        //
        // PARITY-TESTED, NOT LIVE-WIRED: passive dev bots never help the PLAYER, so the player's own
        // facilities never carry a boost — live localbackend settlement stays on the unboosted
        // ComputeTimeCount path. This helper exists for go-parity + the RunLocalFriendBoost parity test.
        public static (int cycles, long newStartUnixSec) SettleBoosted(
            long startUnixSec, int durationSec, long boostStartUnixSec, long boostExpireUnixSec, long nowUnixSec)
        {
            if (startUnixSec <= 0 || durationSec <= 0)
            {
                return (0, startUnixSec);
            }
            long cur = startUnixSec;
            if (nowUnixSec <= cur)
            {
                return (0, startUnixSec);
            }
            long normalDur = durationSec;
            long boostedDur = normalDur * (1000 - FriendHelpDurationReductionPermille.Value) / 1000;
            if (boostedDur <= 0)
            {
                boostedDur = 1;
            }
            bool hasBoost = boostStartUnixSec > 0 && boostExpireUnixSec > 0
                && boostExpireUnixSec > boostStartUnixSec;
            long n = 0;

            // Take advances cur by every whole cycle of length `dur` whose START is < `startLimit` and
            // which completes by now (start+dur ≤ now), in O(1). Last eligible start = min(startLimit-1,
            // now-dur). Advances only, so a segment with nothing to take leaves cur untouched.
            void Take(long dur, long startLimit)
            {
                long bound = nowUnixSec - dur;
                if (startLimit - 1 < bound)
                {
                    bound = startLimit - 1;
                }
                if (bound < cur)
                {
                    return;
                }
                long k = (bound - cur) / dur + 1;
                cur += k * dur;
                n += k;
            }

            if (hasBoost)
            {
                Take(normalDur, boostStartUnixSec); // pre-window cycles at the normal rate
                if (cur < boostStartUnixSec)
                {
                    return ((int)n, cur); // pre-window cycle can't complete → nothing more does
                }
                Take(boostedDur, boostExpireUnixSec); // in-window cycles at the boosted rate
                if (cur < boostExpireUnixSec)
                {
                    return ((int)n, cur);
                }
            }
            Take(normalDur, nowUnixSec + 1); // post-window (or the whole span when unboosted)

            return ((int)n, cur);
        }

        // HasPendingProduction — the localbackend mirror of go production_util.go hasPendingProduction:
        // reports whether a placed facility has uncollected OR immediately-collectable production
        // output. It is the shared THREE-condition predicate that MUST gate any action which
        // would strand that output (Keep takes the facility off-map; changeProduction re-points
        // the recipe). True when EITHER:
        //   - produced_count > 0 (already-settled output waiting for getProducedItems), OR
        //   - the facility could settle >= 1 cycle right now: a crew is assigned, a recipe is set
        //     and resolvable in CMS, AND min(timeCount, materialCount) >= 1.
        //
        // Time alone is NOT sufficient: a facility with elapsed time but no crew or no materials
        // cannot actually produce (AddProducedCount would reject it), so it must NOT be
        // spuriously blocked. The caller MUST have rebuilt the derived
        // assignment view first (entry.AssignedCrewNo current). nowSec is unix SECONDS.
        private bool HasPendingProduction(FacilityModelEntry entry, long nowSec)
        {
            if ((int)entry.ProducedCount > 0)
            {
                return true;
            }
            if (entry.AssignedCrewNo == 0 || entry.ProductionNo == 0)
            {
                return false;
            }
            CmsProductionRow prod = cms.GetProduction(entry.ProductionNo);
            if (prod == null)
            {
                return false;
            }
            if (ComputeTimeCount(entry.ProducingStartUnixSec, prod.DurationSec, nowSec) < 1)
            {
                return false;
            }
            return ProductionMaterialCount(prod) >= 1;
        }

        // ProductionMaterialCount — the localbackend mirror of go production_util.go
        // productionMaterialCount: the largest N for which the shared Secure* items model can pay
        // N copies of EVERY material in the recipe, i.e. min over distinct materials of
        // floor(owned / perCycleAmount). A recipe with no materials yields int.MaxValue
        // (unbounded → produced becomes timeCount). material_amount[i] <= 0 (incl. an index past
        // a short MaterialItemAmounts) defaults to 1 (the buy.go default), folded per DISTINCT
        // item_no so a recipe listing a material twice sums its per-cycle requirement once —
        // matching AddProducedCountAsync's perCycleByNo fold so the predicate and the settlement
        // can never disagree on affordability.
        private int ProductionMaterialCount(CmsProductionRow prod)
        {
            Dictionary<int, long> perCycleByNo = itemWorld.FoldMaterialNeeds(
                prod.MaterialItemNos, prod.MaterialItemAmounts);

            long materialCount = int.MaxValue;
            foreach (KeyValuePair<int, long> need in perCycleByNo)
            {
                long affordable = itemModel.OwnedAmount(need.Key) / need.Value;
                if (affordable < materialCount)
                {
                    materialCount = affordable;
                }
            }
            return materialCount > int.MaxValue ? int.MaxValue : (int)materialCount;
        }

        // One harvestable facility plus the per-facility values resolved once in the
        // GetAllProducedItemsAsync filter pass — the localbackend mirror of the go handler's local
        // `eligible` struct. Entry is the live model entry (mutated post-commit); Prod is the
        // sticky recipe; ProducedCountBefore is the PRE-mutation produced_count snapshot
        // (load-bearing — the grant + the GetItem hook key on it, never on the post-decrement
        // value); GoodsPerCycle is the sum of this recipe's Goods product amounts (the per-cycle
        // capacity cost — non-Goods products add nothing). Private nested struct, used only inside
        // GetAllProducedItemsAsync.
        private struct EligibleFacility
        {
            public FacilityModelEntry Entry;
            public CmsProductionRow Prod;
            public int ProducedCountBefore;
            public int GoodsPerCycle;
        }
    }
}
#endif
