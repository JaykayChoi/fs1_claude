#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using SQLite;

namespace FS1.Backend.Local
{
    // DB-query + DB-write layer for the localbackend `facilities` table (the "DB" half of the
    // domain's two-class split; LocalFacilityBackend is the API/business half). The ONLY
    // place that knows the facilities SQL + row shape (FacilityRow / FacilityRowMapper) AND
    // the place that OWNS the facility-mutation transactions: the backend owns no tx / no
    // conn / no SQL. The backend validates against its in-memory Secure* model, then calls
    // the methods here to persist — exactly as the go server's handlers validate against
    // `genv` and call the `wdb` save functions.
    //
    // This layer is go-faithful: each method mirrors a real cross-table `wdb` save PRIMITIVE.
    // SaveBuyAsync mirrors go's `wdb.SaveFacilityBuy`, which itself writes facilities + items
    // in one batch — wdb routinely composes multiple tables inside a single atomic primitive
    // (e.g. `saveInventoryBatch` fans one item diff across vaults/items/facilities/crews). The
    // split that mirrors go is: the handler/backend validates against its in-memory model and
    // composes the request; the wdb/DB layer owns the atomic persist primitive. (The one place
    // localbackend diverges from go's layering is the NEW-GAME seed composer — see
    // LocalSaveDatabase — not these facility-mutation primitives.)
    //
    // Canonical lock order (mirrors the go server's GO_RULE.md numbered list): when a
    // consume also draws materials from the first fleet's 선창 (cargo fallback), the UPDATE
    // fleets write comes AFTER the facilities write — order `items → facilities → fleets`
    // (fleets sits after facilities, before main_quests). The cargo-consuming saves below
    // keep that order; saves that touch only items+facilities are an unchanged subsequence.
    //
    // The interface lets the domain's business logic be tested against a fake database
    // (no SQLite) — sidestepping the shared static async-pool crash hazard in tests
    // (LOCALBACKEND.md Testing). The concrete impl is SQLite over the shared
    // LocalBackend connection; storage is always SQLite in localbackend, so the interface is
    // for test-mockability, not runtime swapping. Mirrors ILocalFleetDatabase for the
    // raw-row load — LocalFacilityModel owns the DTO assembly (Facility never needs a
    // direct DTO query the way Item does) — plus the two mutation methods.
    public interface ILocalFacilityDatabase
    {
        // The active save's raw facility rows (no wrapper conversion, no state filter).
        // Empty list when no active save. This is the load entry point for the in-memory
        // authoritative model (LocalFacilityModel.LoadFrom): the model needs the plain row
        // values to wrap state/positions/produced-count in Secure* and build the L2C
        // Facility DTOs itself.
        UniTask<List<FacilityRow>> GetActiveSaveFacilityRowsAsync();

        // Persists a committed Move in ONE tx: UPDATE the facility's state + position +
        // direction. The backend validates against its Secure* model first and passes plain
        // values (state is already the enum's int; direction is the validated 0/1 flag). Owns
        // its own RunInTransactionAsync — the backend has no conn / no SQL; on a DB error this
        // throws and the backend's catch rejects with its model untouched (model == DB).
        UniTask MoveFacilityAsync(
            long userId, long facilityId, int state, int posX, int posY, int direction);

        // Persists a committed Keep in ONE tx: UPDATE the facility back into the Inventory
        // — set state, zero pos_x/pos_y, production_no (the inverse of a placement; the
        // go handleKeep mirror) — AND clear the assigned crew's crews.assigned_id /
        // ship_cabin_idx in the SAME transaction (the go KeepFacility batch mirror, lock
        // order facilities → crews). assignedCrewNo is the crew currently assigned to this
        // facility (the DERIVED view — the backend must run LocalAssignmentRebuilder first
        // or it cannot know which crew to clear); 0 = no crew, skip the clear. Two separate
        // txs would open a crash window leaving an Inventory facility whose former crew
        // still points at it — and a kept facility can later be deleted, leaving
        // crews.assigned_id dangling. The backend validates against its Secure* model first
        // and passes the plain Inventory state int. Owns its own RunInTransactionAsync; on
        // a DB error this throws and the backend's catch rejects with its model untouched.
        UniTask KeepFacilityAsync(long userId, long facilityId, int state, int assignedCrewNo);

        // The go `SaveFacilityBuy` mirror — facility insert + inventory deduction in ONE tx
        // (atomic). Mints the new facility_id = MAX(facility_id)+1 for the save, INSERTs the
        // new facilities row (State=Inventory at pos (0,0), no production/crew, the given
        // `opt`), and deducts each DISTINCT material stack by its folded total via the items DB
        // (itemDb.DeductStack on the SAME conn — the deliberate DB→DB edge that keeps the
        // items SQL in the items DB while still being inside the facility-buy tx). `opt` is the
        // initial opt the backend computes via the go wfacility.InitialOpt mirror ({"level":1}
        // for a Storage facility, "{}" otherwise). `spends` is the already-folded per-item_no
        // totals (one DeductStack per distinct material). Returns the minted facility_id. Owns
        // its own RunInTransactionAsync — the backend has no conn / no SQL; on a DB error this
        // throws and the backend's catch rejects with its models untouched (model == DB).
        // `trackUpsert` (null 허용): GetItem 적립(시설의 backing item)의 track 행 upsert 를
        // 이 tx 의 마지막에 함께 기록 (R2 localbackend same-tx 규칙).
        // 선창 (cargo) fallback (cargoChanged): when the docked-fleet cargo covered part of the
        // material shortfall, the consume tx ALSO writes the FirstFleet's new cargo column AFTER
        // the items+facility writes (lock order items → facilities → fleets). `fleetIdx` +
        // `newCargoJson` (the already-marshaled manifest, NULL when emptied) are the fleets UPDATE
        // payload; `cargoChanged == false` ⇒ no fleets write (byte-identical to the itemstore-only
        // path). The cargo column is written via fleetDb.UpdateCargo on THIS tx's conn (the DB→DB
        // edge, mirroring itemDb.DeductStack).
        UniTask<long> SaveBuyAsync(
            long userId, int facilityNo, string opt, IReadOnlyDictionary<int, long> spends,
            EFacilityState state = EFacilityState.Inventory,
            int posX = 0, int posY = 0, int direction = 0,
            TrackUpsertData trackUpsert = null,
            int fleetIdx = 0, string newCargoJson = null, bool cargoChanged = false);

        // Persists a storage level-up in ONE tx (the go `wdb.SaveStorageLevelUp` mirror):
        // deduct the next level's material stacks (itemDb.DeductStack on the SAME conn — the
        // DB→DB edge) AND UPDATE the storage facility's opt to the new {"level":N} blob, lock
        // order items(8) -> facilities(11). `spends` is the already-folded per-item_no material
        // totals; `newOpt` is the new opt the backend computed. tx-owning — the backend has no
        // conn / no SQL; on a DB error this throws and the backend's catch rejects with its
        // models untouched (model == DB).
        // 선창 (cargo) fallback (cargoChanged): same tail as SaveBuyAsync — the FirstFleet's new
        // cargo column is written AFTER the items+facility writes (lock order items → facilities →
        // fleets) when the docked cargo covered part of the material shortfall; cargoChanged ==
        // false ⇒ no fleets write.
        UniTask SaveStorageLevelUpAsync(
            long userId, long facilityId, string newOpt,
            IReadOnlyDictionary<int, long> spends,
            int fleetIdx = 0, string newCargoJson = null, bool cargoChanged = false);

        // Persists a cheat storage-level force-set in ONE tx (the go `wdb.SaveFacilityOpt`
        // mirror): UPDATE the storage facility's opt to the requested {"level":N} blob. No
        // material cost (dev cheat). tx-owning — the backend has no conn / no SQL; on a DB
        // error this throws and the backend's catch rejects with its model untouched.
        UniTask SaveFacilityOptAsync(long userId, long facilityId, string newOpt);

        // Cheat facilityProducingStart persist — UPDATE producing_start_unix_sec ONLY (no other
        // column, no material cost; dev cheat). producingStartUnixSec is the BACKDATED unix-seconds
        // value the backend computed (now - elapsedSec); production_no / produced_count are
        // left untouched so the facility keeps its running recipe and only its clock moves.
        // producing_start_unix_sec is unix SECONDS (never *1e6 — the _unix_sec = unix-seconds convention).
        // tx-owning — the backend has no conn / no SQL; on a DB error this throws and the
        // backend's catch rejects with its model untouched (mutate-after-commit → model == DB).
        UniTask SaveProducingStartAsync(long userId, long facilityId, long producingStartUnixSec);

        // The New-Game starter-facility seed primitive, mirroring the OUTCOME of lobbyd
        // giveDefaultFacilities (auth/defaults.go). Conn-TAKING: it participates in the
        // CALLER-owned New-Game transaction (LocalSaveDatabase's composite) and NEVER opens
        // its own tx, so the facilities INSERTs commit atomically with the save row and every
        // other domain's seed. Synchronous conn.* only. The minted facility_id (MAX+1 per
        // save) is SQL, so it lives here. Only IsOwned default-facility rows are seeded
        // (the go server's `if !df.IsOwned { continue }`).
        void SeedDefaults(SQLiteConnection conn, long userId, List<CmsDefaultFacilityRow> rows);

        // changeProduction persist (the go SaveFacilityChangeProduction mirror) — UPDATE the
        // facility's production_no + produced_production_no + producing_start_unix_sec in ONE tx. No
        // item diff (changeProduction consumes no materials). changeProduction sets BOTH the
        // active recipe (production_no) AND the produced-output recipe (produced_production_no)
        // to the new value: it is gated on produced_count == 0, so no old output is stranded
        // and the new recipe owns whatever this facility produces next. producingStartUnixSec is null
        // when no crew is assigned (the clock is stamped only with a crew), written as NULL.
        // tx-owning — the backend has no conn / no SQL; on a DB error this throws and the
        // backend's catch rejects with its model untouched (mutate-after-commit → model == DB).
        UniTask SaveChangeProductionAsync(
            long userId, long facilityId, int productionNo, long? producingStartUnixSec);

        // changeProduction STOP persist (production_no → 0): clear the active recipe and the
        // producing clock (producing_start_unix_sec → NULL) while leaving produced_production_no
        // STICKY so accrued produced_count stays collectable. The localbackend mirror of the go
        // stop branch (SaveFacilityChangeProduction with 0 + the current produced_production_no
        // + zero clock). Distinct from SaveChangeProductionAsync, which sets BOTH recipe columns.
        // tx-owning; on a DB error this throws and the backend's catch rejects (model == DB).
        UniTask SaveStopProductionAsync(long userId, long facilityId);

        // addProducedCount persist (the go SaveFacilityAddProducedCount mirror, stop model) —
        // deduct each distinct material stack by its folded total via the items DB
        // (itemDb.DeductStack on the SAME conn — the DB→DB edge), THEN UPDATE the facility's
        // produced_count + production_no + producing_start_unix_sec, all in ONE tx (lock order
        // items(8) → facilities(11)). `materialSpends` is the already-folded per-item_no
        // consumption totals (empty when the recipe has no materials). The stop model does NOT
        // touch the crew (the crew stays assigned through a material-exhaust stop — the facility
        // simply stops by clearing production_no = 0). produced_production_no is DELIBERATELY
        // NOT in the SET: it is STICKY, so the material-exhaust stop leaves it pointing at the
        // recipe the accumulated produced_count belongs to (getProducedItems later grants from
        // it). The caller passes the new production_no (0 on the material-limited stop, unchanged
        // when time-limited) and producingStartUnixSec (carried-forward when time-limited, the
        // unchanged current value when material-limited — the stop model never nulls it here).
        // tx-owning.
        // 선창 (cargo) fallback (cargoChanged): same tail as SaveBuyAsync — the FirstFleet's new
        // cargo column is written AFTER the items+facility writes (lock order items → facilities →
        // fleets) when the docked cargo covered part of the material shortfall; cargoChanged ==
        // false ⇒ no fleets write.
        UniTask SaveAddProducedCountAsync(
            long userId, long facilityId, int newProducedCount, int productionNo,
            long? producingStartUnixSec, IReadOnlyDictionary<int, long> materialSpends,
            int fleetIdx = 0, string newCargoJson = null, bool cargoChanged = false);

        // getProducedItems persist (the go SaveFacilityGetProducedItems mirror) — grant the
        // produced output items via the items DB (itemDb.GrantAttachments on the SAME conn —
        // the DB→DB edge) THEN UPDATE the facility's produced_count + produced_production_no to the
        // caller's post-collect values (bound params), all in ONE tx (lock order items(8) →
        // facilities(11)). The collect is a storage-clamped partial fill, so `newProducedCount` is
        // the remainder (0 when fully collected, the integer whole-cycle leftover otherwise) and
        // `newProducedProductionNo` is resynced to production_no when fully collected, kept sticky
        // while a leftover remains. `grants` is the per-item_no grant totals
        // (product_amounts[i] * cyclesToGrant, folded by item_no). Returns each granted row's
        // POST-STATE so the backend mirrors it into the shared items model + builds the
        // ItemStatusEvent (the localbackend grant bridge). `trackUpsert` (null 허용): the GetItem
        // accumulation track-row upsert is written at the END of this tx (same-tx, lock-order
        // mirror: items/facilities < main_quests/play_tracks) so the granted output's quest
        // progress commits atomically with the grant. tx-owning.
        // `newUserLevel` (null 허용): Part D — when the produced output's Exp grant crosses a
        // UserLevel threshold, the caller passes the new level and it is written to users.level IN
        // THIS tx.
        UniTask<List<ItemRow>> SaveGetProducedItemsAsync(
            long userId, long facilityId, int newProducedCount, int newProducedProductionNo,
            IReadOnlyDictionary<int, long> grants, ICmsProvider cms,
            TrackUpsertData trackUpsert = null, int? newUserLevel = null);

        // getAllProducedItems (harvest-all "모두 획득") batch persist (the go
        // SaveFacilityGetAllProducedItems mirror) — grant the AGGREGATED produced output items via
        // the items DB (itemDb.GrantAttachments on the SAME conn — the DB→DB edge; stack-merge by
        // item_no across ALL collected facilities), THEN issue one facilities UPDATE per touched
        // row writing the new produced_count remainder + new produced_production_no, all in ONE
        // atomic tx (lock order items(8) → facilities(11)). Like SaveGetProducedItemsAsync (now also
        // a partial fill), each row's produced_production_no is the caller's pre-computed value per
        // the partial-fill stop model (fully collected → resync to production_no; frontier-partial →
        // keep the sticky recipe), an explicit bound param NOT a column-to-column SET; the only
        // difference is this writes N rows vs one. `grants` is the per-item_no
        // aggregated grant totals (folded across every collected facility); `rows` is one entry per
        // touched facility. Returns each granted row's POST-STATE so the backend mirrors it into the
        // shared items model + builds the ItemStatusEvent (the localbackend grant bridge). `trackUpsert`
        // (null 허용): the GetItem accumulation track-row upsert is written at the END of this tx
        // (same-tx, lock-order mirror: items/facilities < main_quests/play_tracks) so the granted
        // output's quest progress commits atomically with the grant. tx-owning — on a DB error this
        // throws and the backend's catch leaves both models untouched (mutate-after-commit).
        // `newUserLevel` (null 허용): Part D — when the aggregated produced output's Exp grant
        // crosses a UserLevel threshold, the caller passes the new level and it is written to
        // users.level IN THIS tx.
        UniTask<List<ItemRow>> SaveGetAllProducedItemsAsync(
            long userId, IReadOnlyList<FacilityGetAllRow> rows,
            IReadOnlyDictionary<int, long> grants, ICmsProvider cms,
            TrackUpsertData trackUpsert = null, int? newUserLevel = null);

        // assignCrew combined-tx persist (Option A — the go SaveCrewAssignmentsWithFacilityClock
        // mirror) — open ONE tx and, when `facilityClock != null`, issue the facilities
        // production-clock UPDATE FIRST (lock order facilities(11) before crews(12)), then the
        // crews change-set via crewDb.UpdateAssignments(conn, …) on the SAME conn. Only the
        // ASSIGN-to-a-crewless-facility START touches the facility (removing a crew keeps the
        // recipe — the 생산 대기 model), so it is at most one change. A null facilityClock behaves
        // identically to UpdateAssignmentsAsync (crews only). The facility write and the crew
        // write commit atomically — a crash window between them would leave the producing clock
        // inconsistent with crew presence (the dual-write divergence Option A removes). tx-owning.
        // An empty change-set with a null clock is a no-op (no tx).
        UniTask SaveAssignCrewWithFacilityClockAsync(
            long userId, FacilityProductionClockChange facilityClock,
            IReadOnlyList<CrewAssignChange> changes);

        // facility/status BATCH settlement persist (the go SaveFacilityStatusBatchSettlement
        // mirror) — apply the MERGED material deductions (every settled facility's consumption
        // folded into one per-item_no total) AND one facilities UPDATE per settled row, all in
        // ONE atomic tx (lock order items(8) → facilities(11); GO_RULE.md). `mergedSpends` is the
        // pass-wide per-distinct-item_no total — each material is deducted exactly ONCE at its
        // summed amount via itemDb.DeductStack on the SAME conn (the DB→DB edge), so the contested
        // material lands as a single net deduction per stack (NOT per facility). Each settlement
        // row is the stop-model result for one facility: produced_count + production_no
        // (0 on the material-limited stop, unchanged when time-limited) + producing_start_unix_sec
        // (advanced when time-limited, the unchanged current value when material-limited).
        // produced_production_no is DELIBERATELY NOT in any SET — it is STICKY (the
        // SaveAddProducedCountAsync discipline). The crew is NOT touched (a material-exhaust stop
        // leaves the crew assigned). tx-owning — on a DB error this throws and the backend's catch
        // path leaves both models untouched (mutate-after-commit → model == DB). The caller MUST
        // skip this entirely when there is nothing to persist (no rows AND no spends).
        // 선창 (cargo) fallback (cargoChanged): the batch can ALSO draw cargo (the settle's
        // cumulative consumedCargo accounting folds every facility's cargo draw into ONE merged
        // delta), so the FirstFleet's new cargo column is written ONCE AFTER the items+facility
        // writes (lock order items → facilities → fleets) when cargoChanged; cargoChanged == false
        // ⇒ no fleets write. ONE fleets UPDATE per settle pass (not per facility).
        UniTask SaveStatusBatchSettlementAsync(
            long userId, IReadOnlyList<FacilitySettlementRow> rows,
            IReadOnlyDictionary<int, long> mergedSpends,
            int fleetIdx = 0, string newCargoJson = null, bool cargoChanged = false);
    }

    // One settled facility's persisted fields for the facility/status batch settlement (the
    // per-UPDATE payload; the go wdb.FFacilitySettlementRow mirror). FacilityId identifies the
    // row; NewProducedCount / NewProductionNo / NewProducingStartUnixSec are the stop-model result.
    // produced_production_no is intentionally absent — it is STICKY and never written by the
    // batch path.
    public sealed class FacilitySettlementRow
    {
        public long FacilityId { get; set; }
        public int NewProducedCount { get; set; }
        public int NewProductionNo { get; set; }
        public long? NewProducingStartUnixSec { get; set; }
    }

    // One touched facility's persisted fields for the getAllProducedItems (harvest-all) batch — the
    // per-UPDATE payload (the go wdb.FFacilityGetAllRow mirror). FacilityId identifies the row;
    // NewProducedCount is the leftover remainder after this facility's collected cycles
    // (0 = fully collected, > 0 = the frontier facility's whole-cycle leftover);
    // NewProducedProductionNo is the produced-output recipe pointer the caller computed per the
    // partial-fill stop model (resynced to production_no when fully collected, the sticky recipe
    // kept when partially collected). production_no and the producing clock are NOT in the SET —
    // harvest-all only collects output; it never changes the active recipe or the clock.
    public sealed class FacilityGetAllRow
    {
        public long FacilityId { get; set; }
        public int NewProducedCount { get; set; }
        public int NewProducedProductionNo { get; set; }
    }

    // One facility's producing-clock change for the assignCrew combined tx (Option A). Mirrors
    // the go FFacilityProductionClockChange. A nil/null instance means "no facility change"
    // (the crew-only path); a non-null instance MUST carry FacilityId != 0 — the primitive
    // asserts this (a zero FacilityId would silently UPDATE the wrong row). ProductionNo is the
    // recipe to write: the current recipe (with ProducingStartUnixSec = now-seconds) on an
    // assign-to-crewless start, or 0 (with ProducingStartUnixSec = the unchanged current value) on an
    // unassign-while-producing STOP. The primitive writes production_no + producing_start_unix_sec
    // only; produced_production_no is NEVER touched here (STICKY — the accumulated output keeps
    // belonging to its recipe even after the active recipe stops).
    public sealed class FacilityProductionClockChange
    {
        public long FacilityId { get; set; }
        public int ProductionNo { get; set; }
        public long? ProducingStartUnixSec { get; set; }
    }

    public sealed class LocalFacilityDatabase : ILocalFacilityDatabase
    {
        private readonly LocalBackend backend;

        // The items DB, injected so SaveBuyAsync can deduct facility-buy materials inside the
        // facility tx while the items SQL stays in the items DB (the deliberate DB→DB edge).
        // Resolved by VContainer (both DBs are registered in ProjectLifetimeScope). DeductStack
        // is the only method called here, and only from inside SaveBuyAsync's tx (so it shares
        // this tx's conn).
        private readonly ILocalItemDatabase itemDb;

        // The crews DB, injected so KeepFacilityAsync can clear the kept facility's crew
        // assignment inside the keep tx while the crews SQL stays in the crews DB (the
        // same DB→DB edge as itemDb.DeductStack; the go KeepFacility batch mirror).
        private readonly ILocalCrewDatabase crewDb;

        // The fleets DB, injected so the 선창 (cargo) fallback can write the FirstFleet's new
        // cargo column inside a facility-consume tx while the fleets SQL stays in the fleets DB
        // (the same DB→DB edge as itemDb.DeductStack). UpdateCargo is the only method called
        // here, and only from the cargo-fallback tail of the 4 consume primitives (after their
        // facilities write — lock order items → facilities → fleets).
        //
        // It is the LAST ctor param with a default of null SOLELY so the many editor test helpers
        // that construct a LocalFacilityDatabase for a non-cargo path (the 3-arg form) keep
        // compiling — production ALWAYS injects the registered ILocalFleetDatabase singleton (the
        // DI container resolves every ctor param against its registrations regardless of the
        // default; VContainer's "default is ignored, it throws on an UNregistered param" caveat
        // does not bite here because ILocalFleetDatabase IS registered in ProjectLifetimeScope).
        // A consume that actually draws cargo would NPE on a null fleetDb, but no production graph
        // can reach that with a null — only a test that exercises the cargo path must pass a real
        // LocalFleetDatabase (and the cargo tests do).
        private readonly ILocalFleetDatabase fleetDb;

        public LocalFacilityDatabase(
            LocalBackend backend, ILocalItemDatabase itemDb, ILocalCrewDatabase crewDb,
            ILocalFleetDatabase fleetDb = null)
        {
            this.backend = backend;
            this.itemDb = itemDb;
            this.crewDb = crewDb;
            this.fleetDb = fleetDb;
        }

        // The facility-GRANT conn-taking primitive — the localbackend mirror of the go server's
        // saveFacilitiesBatch facility-INSERT branch (wdb/facility.go), routed FROM
        // LocalItemDatabase.GrantAttachments when a granted item classifies facility-type
        // (ItemTypeEx.IsFacilityType). STATIC + conn-taking (the LocalTrackDatabase.UpsertInTransaction
        // and InsertCrewForGrant precedent): it runs INSIDE the items-grant tx on the CALLER's
        // conn so the facility row commits atomically with the rest of the grant, and it carries
        // NO DI dependency — deliberate, because LocalFacilityDatabase already injects
        // ILocalItemDatabase, so injecting the facility DB back into LocalItemDatabase would form a
        // DI cycle. A static conn-taking method sidesteps the cycle (the facilities SQL still lives
        // here, in the facilities DB, regardless of which domain's tx invokes it).
        //
        // Mints a new facility_id = MAX(facility_id)+1 for the save (the localbackend instance-id
        // convention, identical to SaveBuyAsync / SeedDefaults — NOT a go-server snowflake) and
        // INSERTs the row at State=Inventory, pos (0,0), direction 0, no production/crew, with the
        // given `opt` (the localbackend mirror of go wfacility.InitialOpt: {"level":1} for a Storage
        // facility, "{}" otherwise — the caller computes it from the resolved facility_no's CMS
        // row). A granted facility lands in the Inventory and is placed later via Move, exactly
        // like a bought facility (the go applyFacilityInc Inventory-state mirror). Returns the
        // minted facility_id so the caller publishes one L2C.FacilityBuy carrying the new
        // facility + mirrors it into the facility model (AddBought) under the SAME minted id —
        // the single id source so DB row, model, and event all agree. The caller resolves
        // facility_no from the facility-type item's CmsItemRow.FacilityNoRows[0].No (the client
        // mirror of the go server's row.FacilityNo[0]; mail/cheat grants carry no chosen FacilityNo,
        // so the [0] fallback is the deliberate DD4 path); an item with no FacilityNo mapping is
        // warned+skipped by the caller before reaching here.
        public static long InsertFacilityForGrant(
            SQLiteConnection conn, long userId, int facilityNo, string opt,
            EFacilityState state = EFacilityState.Inventory,
            int posX = 0, int posY = 0, int direction = 0)
        {
            long minted = conn.ExecuteScalar<long>(
                "SELECT IFNULL(MAX(facility_id), 0) + 1 FROM facilities WHERE user_id = ?",
                userId);

            // No production/produced output, NULL producing clock, the computed initial opt.
            // (assigned_crew_no no longer exists — assignment lives on crews.) The placement
            // (state / pos_x / pos_y / direction) DEFAULTS to Inventory/origin so every grant
            // caller (the L1 ItemType router, New-Game seed, cheat/mail facility grants) mints
            // an inventory row exactly as before; facility/buy with State=Placed passes the
            // real placement so the buy INSERTs a row already Placed at (x,y,dir) in the buy
            // tx (B2 — go saveFacilitiesBatch mirror, no separate Move). Placement validity is
            // NOT checked here (posture 3a, client-side); the BuyAsync caller validates only
            // the State/Direction RANGE.
            conn.Execute(
                "INSERT INTO facilities " +
                "(user_id, facility_id, facility_no, state, pos_x, pos_y, direction, " +
                "production_no, produced_production_no, produced_count, " +
                "producing_start_unix_sec, opt) " +
                "VALUES (?, ?, ?, ?, ?, ?, ?, 0, 0, 0, NULL, ?)",
                userId, minted, facilityNo, (int)state, posX, posY, direction, opt);
            return minted;
        }

        // Computes a freshly created facility's initial opt — the localbackend mirror of go
        // wfacility.InitialOpt: a Storage-type facility starts at {"level":1} so its level is
        // not lost across a relog; every other type carries no per-instance opt state ("{}").
        // Shared by InsertFacilityForGrant (the grant router) and the buy path so both seed the
        // same opt. A null CMS row (broken FK) falls back to "{}" like go's nil-row path.
        public static string InitialOptFor(CmsFacilityRow row)
        {
            return row != null && row.FacilityType == EFacilityType.Storage
                ? "{\"level\":1}"
                : "{}";
        }

        public async UniTask<List<FacilityRow>> GetActiveSaveFacilityRowsAsync()
        {
            if (!backend.ActiveSaveId.HasValue)
            {
                return new List<FacilityRow>();
            }

            // No state filter — load EVERY facility row for the active save, including
            // Inventory-state facilities. A placement Move transitions an
            // Inventory facility to Placed, so it must be cache-resident before its first
            // Move; filtering by state here would hide it from the model. Every column is
            // listed so the POCO is fully populated (a dropped column would silently read
            // its default). assigned_crew_no is NOT here — the column was dropped
            // (Migration_0006); the assigned crew derives from crews via
            // LocalAssignmentRebuilder.
            return await backend.Db.QueryAsync<FacilityRow>(
                "SELECT user_id, facility_id, facility_no, state, pos_x, pos_y, direction, " +
                "production_no, produced_production_no, produced_count, producing_start_unix_sec, " +
                "opt FROM facilities WHERE user_id = ?",
                backend.ActiveSaveId.Value.Value);
        }

        // Move persist (the go `wdb` save-facility mirror). Mirrors LocalSaveBackend:
        // RunInTransactionAsync takes a SYNCHRONOUS Action<SQLiteConnection> (plain values
        // only — state is the enum's int, positions plain, direction the validated 0/1 flag).
        // The SQL bind order is state, pos_x, pos_y, direction, user_id, facility_id (NOT the
        // method-parameter order). direction is persisted on EVERY Move (including a pure
        // rotation that changed only direction — the backend's guard lets such a Move reach
        // here precisely so the new orientation lands in the DB). A DB error throws out of
        // here and the backend's catch rejects InvalidState with its model still untouched
        // (the mutate-after-commit rule keeps model == DB).
        public async UniTask MoveFacilityAsync(
            long userId, long facilityId, int state, int posX, int posY, int direction)
        {
            await backend.Db.RunInTransactionAsync(conn =>
                conn.Execute(
                    "UPDATE facilities SET state = ?, pos_x = ?, pos_y = ?, direction = ? " +
                    "WHERE user_id = ? AND facility_id = ?",
                    state, posX, posY, direction, userId, facilityId));
        }

        // Keep persist (the go `wdb.KeepFacility` mirror, inverse of Move). Mirrors
        // MoveFacilityAsync: RunInTransactionAsync takes a SYNCHRONOUS Action<SQLiteConnection>
        // (plain values only — state is the Inventory enum's int). The Keep pulls a Placed
        // facility back into the Inventory, so it zeroes the placement (pos_x/pos_y) and the
        // running production (production_no) in the facilities UPDATE — and, when the
        // facility had an assigned crew, clears that crew's crews.assigned_id /
        // ship_cabin_idx via crewDb.UpdateAssignments on this SAME conn (the DB→DB edge;
        // lock-order mirror facilities → crews). One tx keeps the two writes atomic — see
        // the interface doc for the dangling-assignment crash window this closes.
        // produced_count is NOT touched (a Keep is gated on produced_count==0, so it is
        // already 0). A DB error throws out of here and the backend's catch rejects
        // InvalidState with its model still untouched (the mutate-after-commit rule keeps
        // model == DB).
        public async UniTask KeepFacilityAsync(
            long userId, long facilityId, int state, int assignedCrewNo)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                conn.Execute(
                    "UPDATE facilities SET state = ?, pos_x = 0, pos_y = 0, " +
                    "production_no = 0, produced_production_no = 0 " +
                    "WHERE user_id = ? AND facility_id = ?",
                    state, userId, facilityId);

                if (assignedCrewNo != 0)
                {
                    crewDb.UpdateAssignments(conn, userId, new[]
                    {
                        new CrewAssignChange { CrewNo = assignedCrewNo },
                    });
                }
            });
        }

        // Buy persist — the go `SaveFacilityBuy` mirror: the facility INSERT and EVERY item
        // deduction run in ONE tx (atomic), so a buy can never charge materials without
        // persisting the facility (or vice versa). RunInTransactionAsync takes a SYNCHRONOUS
        // Action<SQLiteConnection> (plain values only); the minted facility_id is captured in
        // a closure var (the LocalSaveBackend minter pattern — localbackend mints MAX(id)+1 per
        // save, NOT a go-server snowflake). Each distinct material is deducted exactly once at
        // its folded total via itemDb.DeductStack on this SAME conn (so the items UPDATE is
        // inside this tx). A DB error throws out of here and the backend's catch rejects
        // InvalidState with its models still untouched (mutate-after-commit → model == DB).
        public async UniTask<long> SaveBuyAsync(
            long userId, int facilityNo, string opt, IReadOnlyDictionary<int, long> spends,
            EFacilityState state = EFacilityState.Inventory,
            int posX = 0, int posY = 0, int direction = 0,
            TrackUpsertData trackUpsert = null,
            int fleetIdx = 0, string newCargoJson = null, bool cargoChanged = false)
        {
            long minted = 0;
            await backend.Db.RunInTransactionAsync(conn =>
            {
                // Create the bought facility through the SAME conn-taking primitive the L1
                // ItemType router uses for a facility GRANT (InsertFacilityForGrant) instead of a
                // bespoke inline INSERT — so buy and grant mint the facility_id + write the row
                // through ONE code path (the localbackend mirror of the go unification, where buy now
                // routes facility creation through saveFacilitiesBatch rather than its old
                // dedicated SaveFacilityBuy INSERT). The primitive mints MAX(facility_id)+1, writes
                // State=Inventory at pos (0,0) / direction 0 / no production, with the given `opt`
                // (the InitialOpt the backend computed: {"level":1} for Storage, "{}" otherwise),
                // and returns the minted id — the single id source the model AddBought + the
                // FacilityBuy event payload also consume. The placement (state/pos/direction)
                // is forwarded so a buy-place (State=Placed) INSERTs the row already Placed at
                // (x,y,dir) in this tx (B2); State=Inventory keeps the default origin row.
                minted = InsertFacilityForGrant(
                    conn, userId, facilityNo, opt, state, posX, posY, direction);

                // One DeductStack per DISTINCT material, deducting its folded total — so a
                // duplicated item_no is spent exactly once at its summed amount. DeductStack
                // runs the items UPDATE on THIS conn (the DB→DB edge), so it is inside this tx.
                foreach (KeyValuePair<int, long> kv in spends)
                {
                    itemDb.DeductStack(conn, userId, kv.Key, kv.Value);
                }

                // 선창 (cargo) fallback — write the FirstFleet's new cargo column AFTER the
                // items+facility writes (lock order items → facilities → fleets) when the docked
                // cargo covered part of the material shortfall. The DB→DB edge keeps the fleets
                // SQL in the fleets DB. cargoChanged == false ⇒ byte-identical to the itemstore-only
                // buy. Sits BEFORE the track upsert (main_quests/play_tracks are the last lock rank).
                if (cargoChanged)
                {
                    fleetDb.UpdateCargo(conn, userId, fleetIdx, newCargoJson);
                }

                // GetItem 적립(시설의 backing item)의 track upsert — 같은 tx 의 마지막
                // (items/facilities < main_quests/play_tracks 락 순서). null 이면 no-op.
                LocalTrackDatabase.UpsertInTransaction(conn, userId, trackUpsert);
            });
            return minted;
        }

        // Storage level-up persist — the go `wdb.SaveStorageLevelUp` mirror: the material
        // deductions and the storage facility's opt UPDATE run in ONE tx (atomic), so a
        // level-up can never charge materials without persisting the new level (or vice versa).
        // Lock order items(8) -> facilities(11): every DeductStack runs first, then the opt
        // UPDATE. Each distinct material is deducted exactly once at its folded total via
        // itemDb.DeductStack on THIS conn (the DB→DB edge). A DB error throws out of here and
        // the backend's catch rejects with its models untouched (mutate-after-commit).
        public async UniTask SaveStorageLevelUpAsync(
            long userId, long facilityId, string newOpt,
            IReadOnlyDictionary<int, long> spends,
            int fleetIdx = 0, string newCargoJson = null, bool cargoChanged = false)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                foreach (KeyValuePair<int, long> kv in spends)
                {
                    itemDb.DeductStack(conn, userId, kv.Key, kv.Value);
                }

                conn.Execute(
                    "UPDATE facilities SET opt = ? WHERE user_id = ? AND facility_id = ?",
                    newOpt, userId, facilityId);

                // 선창 (cargo) fallback — fleets AFTER facilities (lock order); see SaveBuyAsync.
                if (cargoChanged)
                {
                    fleetDb.UpdateCargo(conn, userId, fleetIdx, newCargoJson);
                }
            });
        }

        // Cheat storage-level force-set persist — the go `wdb.SaveFacilityOpt` mirror: UPDATE
        // the storage facility's opt to the requested {"level":N} blob in ONE tx. No material
        // cost (dev cheat). A DB error throws out of here and the backend's catch rejects with
        // its model untouched (mutate-after-commit).
        public async UniTask SaveFacilityOptAsync(long userId, long facilityId, string newOpt)
        {
            await backend.Db.RunInTransactionAsync(conn =>
                conn.Execute(
                    "UPDATE facilities SET opt = ? WHERE user_id = ? AND facility_id = ?",
                    newOpt, userId, facilityId));
        }

        // Cheat facilityProducingStart persist — UPDATE producing_start_unix_sec ONLY (the go
        // cheat SaveFacilityProducingStart mirror). No material cost, no other column changed:
        // production_no / produced_count are left as-is so only the producing clock is
        // backdated. producingStartUnixSec is a plain long (NOT null — the cheat is gated on the
        // facility already producing, so it always has a recorded start to backdate); it is
        // unix SECONDS (never *1e6). A DB error throws out of here and the backend's catch
        // rejects InvalidState with its model untouched (mutate-after-commit → model == DB).
        public async UniTask SaveProducingStartAsync(
            long userId, long facilityId, long producingStartUnixSec)
        {
            await backend.Db.RunInTransactionAsync(conn =>
                conn.Execute(
                    "UPDATE facilities SET producing_start_unix_sec = ? " +
                    "WHERE user_id = ? AND facility_id = ?",
                    producingStartUnixSec, userId, facilityId));
        }

        // changeProduction persist — UPDATE production_no + producing_start_unix_sec in ONE tx (no
        // item diff; changeProduction consumes no materials). producingStartUnixSec is a long? bound
        // directly: sqlite-net binds a null long? as SQL NULL, matching the column's NULLABLE
        // shape (a crewless facility has no recorded start). producing_start_unix_sec is unix SECONDS
        // (never *1e6 — the _unix_sec = unix-seconds convention). A DB error throws out of here and the
        // backend's catch rejects InvalidState with its model untouched (mutate-after-commit).
        public async UniTask SaveChangeProductionAsync(
            long userId, long facilityId, int productionNo, long? producingStartUnixSec)
        {
            await backend.Db.RunInTransactionAsync(conn =>
                conn.Execute(
                    "UPDATE facilities SET production_no = ?, produced_production_no = ?, " +
                    "producing_start_unix_sec = ? WHERE user_id = ? AND facility_id = ?",
                    productionNo, productionNo, producingStartUnixSec, userId, facilityId));
        }

        // STOP: production_no → 0, producing_start_unix_sec → NULL; produced_production_no is NOT in
        // the SET (sticky), so accrued output stays collectable. The go stop-branch mirror.
        public async UniTask SaveStopProductionAsync(long userId, long facilityId)
        {
            await backend.Db.RunInTransactionAsync(conn =>
                conn.Execute(
                    "UPDATE facilities SET production_no = 0, producing_start_unix_sec = NULL " +
                    "WHERE user_id = ? AND facility_id = ?",
                    userId, facilityId));
        }

        // addProducedCount persist (stop model) — deduct each distinct material once at its
        // folded total via itemDb.DeductStack on THIS conn (the DB→DB edge), THEN UPDATE
        // produced_count + production_no + producing_start_unix_sec — all in ONE atomic tx (lock order
        // items(8) → facilities(11); GO_RULE.md). `materialSpends` is empty when the recipe has
        // no materials, so the loop is a no-op and only the facilities UPDATE runs.
        // producingStartUnixSec is a long? bound directly (the carried-forward value when
        // time-limited, or the unchanged current value when material-limited — the stop model
        // never nulls it here). The crew is NOT touched (it stays assigned through a
        // material-exhaust stop). produced_production_no is NOT in the SET — it is STICKY, so the
        // stop leaves it pointing at the recipe the accumulated output belongs to. A DB error
        // throws and the backend's catch rejects with its models untouched (mutate-after-commit).
        public async UniTask SaveAddProducedCountAsync(
            long userId, long facilityId, int newProducedCount, int productionNo,
            long? producingStartUnixSec, IReadOnlyDictionary<int, long> materialSpends,
            int fleetIdx = 0, string newCargoJson = null, bool cargoChanged = false)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                if (materialSpends != null)
                {
                    foreach (KeyValuePair<int, long> kv in materialSpends)
                    {
                        itemDb.DeductStack(conn, userId, kv.Key, kv.Value);
                    }
                }

                conn.Execute(
                    "UPDATE facilities SET produced_count = ?, production_no = ?, " +
                    "producing_start_unix_sec = ? WHERE user_id = ? AND facility_id = ?",
                    newProducedCount, productionNo, producingStartUnixSec, userId, facilityId);

                // 선창 (cargo) fallback — fleets AFTER facilities (lock order); see SaveBuyAsync.
                if (cargoChanged)
                {
                    fleetDb.UpdateCargo(conn, userId, fleetIdx, newCargoJson);
                }
            });
        }

        // getProducedItems persist — grant the produced output items via itemDb.GrantAttachments
        // on THIS conn (the DB→DB edge; stack-merge by item_no, unique items one row each, the
        // shared grant routing), THEN UPDATE produced_count + produced_production_no to the caller's
        // post-collect values, all in ONE atomic tx (lock order items(8) → facilities(11)). The
        // collect is a storage-clamped partial fill, so produced_count is the remainder (0 when the
        // whole output fit) and produced_production_no is a bound param (resynced when fully
        // collected, kept sticky on a partial leftover) — same shape as SaveGetAllProducedItemsAsync.
        // The minted/merged items' POST-STATE is captured in a closure var and returned so the
        // backend mirrors it into the shared items model (model == DB). A DB error throws and the
        // backend's catch rejects with its models untouched.
        public async UniTask<List<ItemRow>> SaveGetProducedItemsAsync(
            long userId, long facilityId, int newProducedCount, int newProducedProductionNo,
            IReadOnlyDictionary<int, long> grants, ICmsProvider cms,
            TrackUpsertData trackUpsert = null, int? newUserLevel = null)
        {
            List<ItemRow> granted = null;
            await backend.Db.RunInTransactionAsync(conn =>
            {
                granted = itemDb.GrantAttachments(conn, userId, grants, cms);

                // Write the post-collect produced_count remainder + the caller's
                // produced_production_no (both bound params), mirroring the partial-fill stop model
                // SaveGetAllProducedItemsAsync uses.
                conn.Execute(
                    "UPDATE facilities SET produced_count = ?, " +
                    "produced_production_no = ? WHERE user_id = ? AND facility_id = ?",
                    newProducedCount, newProducedProductionNo, userId, facilityId);

                // GetItem 적립 track upsert — the last write in this tx (items/facilities <
                // main_quests/play_tracks lock order). null is a no-op (the SaveBuyAsync mirror).
                LocalTrackDatabase.UpsertInTransaction(conn, userId, trackUpsert);
                // Part D — users.level write-only shadow (no-op when null).
                LocalUserLevel.WriteInTransaction(conn, userId, newUserLevel);
            });
            return granted;
        }

        // getAllProducedItems (harvest-all) batch persist — grant the AGGREGATED produced output
        // items via itemDb.GrantAttachments on THIS conn (the DB→DB edge; stack-merge by item_no
        // across ALL collected facilities, unique items one row each), THEN one facilities UPDATE
        // per touched row writing produced_count + produced_production_no — all in ONE atomic tx
        // (lock order items(8) → facilities(11)). Unlike SaveGetProducedItemsAsync, the
        // produced_production_no is the caller's pre-computed value (fully collected → resync to
        // production_no; frontier-partial → keep the sticky recipe), so it is a bound param, NOT a
        // column-to-column SET. production_no / producing_start_unix_sec are NOT touched (harvest-all only
        // collects output; the recipe keeps running). The minted/merged items' POST-STATE is
        // captured in a closure var and returned so the backend mirrors it into the shared items
        // model (model == DB). A DB error throws and the backend's catch rejects with both models
        // untouched (mutate-after-commit).
        public async UniTask<List<ItemRow>> SaveGetAllProducedItemsAsync(
            long userId, IReadOnlyList<FacilityGetAllRow> rows,
            IReadOnlyDictionary<int, long> grants, ICmsProvider cms,
            TrackUpsertData trackUpsert = null, int? newUserLevel = null)
        {
            List<ItemRow> granted = null;
            await backend.Db.RunInTransactionAsync(conn =>
            {
                granted = itemDb.GrantAttachments(conn, userId, grants, cms);

                // One UPDATE per touched facility — rows are built facility_id-asc (the
                // deterministic harvest order), each writing the produced_count remainder + the
                // produced_production_no the caller computed per the partial-fill stop model.
                if (rows != null)
                {
                    foreach (FacilityGetAllRow row in rows)
                    {
                        conn.Execute(
                            "UPDATE facilities SET produced_count = ?, " +
                            "produced_production_no = ? WHERE user_id = ? AND facility_id = ?",
                            row.NewProducedCount, row.NewProducedProductionNo,
                            userId, row.FacilityId);
                    }
                }

                // GetItem 적립 track upsert — the last write in this tx (items/facilities <
                // main_quests/play_tracks lock order). null is a no-op (the SaveBuyAsync mirror).
                LocalTrackDatabase.UpsertInTransaction(conn, userId, trackUpsert);
                // Part D — users.level write-only shadow (no-op when null).
                LocalUserLevel.WriteInTransaction(conn, userId, newUserLevel);
            });
            return granted;
        }

        // assignCrew combined-tx persist (Option A) — ONE tx writing facilities THEN crews. When
        // facilityClock != null, the facilities production-clock UPDATE runs FIRST (lock order
        // facilities(11) before crews(12); GO_RULE.md § RDB Locking Order), then the crew
        // change-set via crewDb.UpdateAssignments(conn, …) on the SAME conn. The
        // facilityClock.FacilityId != 0 assert is the defensive guard against a zero-struct
        // silently clearing production_no=0 / clock=NULL on a producing facility (the core
        // invariant). A null clock with an empty change-set is a no-op (no tx opened). A DB error
        // throws and the backend's catch rejects with its models untouched (mutate-after-commit).
        public async UniTask SaveAssignCrewWithFacilityClockAsync(
            long userId, FacilityProductionClockChange facilityClock,
            IReadOnlyList<CrewAssignChange> changes)
        {
            bool hasClock = facilityClock != null;
            bool hasChanges = changes != null && changes.Count > 0;
            if (!hasClock && !hasChanges)
            {
                // No facility clock change AND no crew change — nothing to persist (the
                // crew-only no-op path, e.g. unassigning a crewless facility). Mirrors
                // UpdateAssignmentsAsync's empty-change-set short-circuit.
                return;
            }

            if (hasClock && facilityClock.FacilityId == 0)
            {
                // Defensive guard: a non-null clock MUST identify a real facility. A zero
                // FacilityId would UPDATE no row at best, or (with a zero ProductionNo /
                // null clock) silently violate the invariant — reject by throwing so the
                // backend's catch surfaces InvalidState rather than committing a bad write.
                throw new System.InvalidOperationException(
                    "FacilityProductionClockChange.FacilityId must be non-zero.");
            }

            await backend.Db.RunInTransactionAsync(conn =>
            {
                // facilities FIRST (lock order facilities(11) before crews(12)). Only the
                // ASSIGN-to-a-crewless-facility START touches the facility here.
                if (hasClock)
                {
                    conn.Execute(
                        "UPDATE facilities SET production_no = ?, producing_start_unix_sec = ? " +
                        "WHERE user_id = ? AND facility_id = ?",
                        facilityClock.ProductionNo, facilityClock.ProducingStartUnixSec,
                        userId, facilityClock.FacilityId);
                }

                if (hasChanges)
                {
                    crewDb.UpdateAssignments(conn, userId, changes);
                }
            });
        }

        // facility/status BATCH settlement persist (the go SaveFacilityStatusBatchSettlement
        // mirror, stop model). ONE atomic tx: every settled facility's MERGED material spends
        // first (lock order items(8) → facilities(11)), then one facilities UPDATE per settled
        // row. Each distinct material is deducted EXACTLY ONCE at its pass-wide folded total via
        // itemDb.DeductStack on THIS conn (the DB→DB edge), so the contested material lands as a
        // single net deduction per stack (the no-double-spend invariant the in-memory cumulative
        // `ownedByNo` accounting computed). produced_production_no is NOT in any SET — it is
        // STICKY (the SaveAddProducedCountAsync discipline), so a material-limited stop leaves it
        // pointing at the recipe the accumulated output belongs to. The crew is NOT touched. A DB
        // error throws and the backend's catch leaves both models untouched (mutate-after-commit).
        public async UniTask SaveStatusBatchSettlementAsync(
            long userId, IReadOnlyList<FacilitySettlementRow> rows,
            IReadOnlyDictionary<int, long> mergedSpends,
            int fleetIdx = 0, string newCargoJson = null, bool cargoChanged = false)
        {
            await backend.Db.RunInTransactionAsync(conn =>
            {
                // Items first (lock order) — ONE DeductStack per DISTINCT item_no over the merged
                // total, so a material contested by several facilities is deducted once at its sum.
                if (mergedSpends != null)
                {
                    foreach (KeyValuePair<int, long> kv in mergedSpends)
                    {
                        itemDb.DeductStack(conn, userId, kv.Key, kv.Value);
                    }
                }

                // Then facilities — one UPDATE per settled facility (rows are facility_id-asc,
                // matching the deterministic settlement order). producing_start_unix_sec is a long?
                // bound directly (sqlite-net binds null as SQL NULL — though the stop model never
                // nulls it here: it is advanced when time-limited, the unchanged value when
                // material-limited). produced_production_no is intentionally absent (sticky).
                if (rows != null)
                {
                    foreach (FacilitySettlementRow row in rows)
                    {
                        conn.Execute(
                            "UPDATE facilities SET produced_count = ?, production_no = ?, " +
                            "producing_start_unix_sec = ? WHERE user_id = ? AND facility_id = ?",
                            row.NewProducedCount, row.NewProductionNo,
                            row.NewProducingStartUnixSec, userId, row.FacilityId);
                    }
                }

                // 선창 (cargo) fallback — fleets LAST (lock order items → facilities → fleets).
                // ONE merged cargo UPDATE for the whole settle pass (the cumulative consumedCargo
                // accounting in the backend folded every facility's draw into one newCargoJson),
                // mirroring the go server's single appendCargoUpdate. cargoChanged == false ⇒ no write.
                if (cargoChanged)
                {
                    fleetDb.UpdateCargo(conn, userId, fleetIdx, newCargoJson);
                }
            });
        }

        // Seeds the New-Game starter facilities into the facilities table inside the CALLER's
        // RunInTransactionAsync lambda (LocalSaveDatabase's New-Game composite), so it uses
        // only synchronous conn.* calls and never opens its own tx — the whole starter state
        // commits atomically.
        //
        // Only IsOwned default-facility rows are seeded (the go server's `if !df.IsOwned
        // { continue }`). For the current CMS data every DefaultFacility row is IsOwned=0, so
        // this inserts nothing today; the loop is written so a future IsOwned=1 row is seeded
        // automatically without a code change.
        //
        // Column mapping (mirrors genv.FFacilityItem in defaults.go):
        //   - facility_id: a minted sequential instance id (MAX+1 per save, like the items
        //     minter). The DB row needs a unique instance id per save (PK is (user_id,
        //     facility_id)); the go server mints one via wfacility.GenId(), in localbackend a
        //     deterministic per-save counter suffices under the casual-cheat model.
        //   - facility_no: row.FacilityNo — the CMS facility TYPE (NOT row.No, the
        //     default-row identity). Matches the go server's `No: df.FacilityNo`.
        //   - state: Placed (the go server's cms.FacilityStatePlaced).
        //   - pos_x/pos_y: the CMS default position.
        //   - direction: 0 (the default un-flipped orientation; the go server's defaults have
        //     no direction, so a seeded facility starts un-oriented).
        //   - production_no / produced_count / assigned_crew_no: 0 (a freshly granted
        //     facility produces nothing and has no crew); producing_start_unix_sec: NULL (not
        //     producing); opt: the type's initial opt — {"level":1} for a Storage-type
        //     facility, '{}' otherwise (the go wfacility.InitialOpt mirror, same rule as
        //     the Buy path). Seeding a literal '{}' for a storage would create a level-0
        //     facility that silently grants zero capacity.
        public void SeedDefaults(SQLiteConnection conn, long userId, List<CmsDefaultFacilityRow> rows)
        {
            // Idempotency guard — mirror go giveDefaultFacilities' `CountFacilities > 0` early-return
            // (defaults.go:75-81). Structurally unreachable here (CreateNewSaveAsync always seeds a
            // brand-new AUTOINCREMENT user_id with zero rows) but mirrored for go parity (go needs it
            // because giveDefaults can re-enter for an existing account).
            if (conn.ExecuteScalar<int>("SELECT COUNT(*) FROM facilities WHERE user_id = ?", userId) > 0)
            {
                return;
            }

            long nextFacilityId = conn.ExecuteScalar<long>(
                "SELECT IFNULL(MAX(facility_id), 0) + 1 FROM facilities WHERE user_id = ?",
                userId);

            foreach (CmsDefaultFacilityRow d in rows)
            {
                if (!d.IsOwned)
                {
                    // The go server skips non-owned default facilities (defaults.go:82-84).
                    continue;
                }

                // InitialOpt mirror (go defaults.go seeds via wfacility.InitialOpt): a
                // Storage-type default seeds at level 1; everything else carries no
                // per-instance opt state. FacilityNoRow is the FK-resolved CMS facility
                // row; a null row (broken FK) falls back to "{}" like go's nil-row path.
                string opt = d.FacilityNoRow != null
                    && d.FacilityNoRow.FacilityType == EFacilityType.Storage
                    ? "{\"level\":1}"
                    : "{}";

                // direction = 0 (the default un-flipped orientation) is written explicitly
                // to match this INSERT's column-list style; the go server's defaults carry no
                // direction. (assigned_crew_no no longer exists — assignment lives on crews.)
                conn.Execute(
                    "INSERT INTO facilities " +
                    "(user_id, facility_id, facility_no, state, pos_x, pos_y, direction, " +
                    "production_no, produced_production_no, produced_count, " +
                    "producing_start_unix_sec, opt) " +
                    "VALUES (?, ?, ?, ?, ?, ?, 0, 0, 0, 0, NULL, ?)",
                    userId,
                    nextFacilityId++,
                    d.FacilityNo,
                    (int)EFacilityState.Placed,
                    d.PosX,
                    d.PosY,
                    opt);
            }
        }
    }
}
#endif
