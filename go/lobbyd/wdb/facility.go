package wdb

import (
	"database/sql"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/world/wfacility"
	"time"
)

// LoadFacility reads every facility row owned by the user from DB and builds
// a populated *genv.FFacility collection. sql.ErrNoRows returns an empty
// collection (not nil), mirroring witem.LoadInventory's behavior.
func LoadFacility(userId cms.FUserId) (*genv.FFacility, error) {
	const query string = `
	SELECT facility_id, facility_no, state, production_no, produced_production_no, produced_count, producing_start_dt, pos_x, pos_y, direction, opt
	FROM facilities WHERE user_id = ? ORDER BY facility_id
	`

	ret := genv.NewFacility()
	rows, err := gDbe.Query(query, userId)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return ret, nil
		}
		return nil, err
	}
	defer rows.Close()

	for rows.Next() {
		item := &genv.FFacilityItem{}
		var producingStartDt sql.NullTime
		// Scan opt into a local then route through SetOpt so the derived
		// storageLevel cache is populated on load (scanning into &item.Opt
		// directly would bypass the setter and leave the cache at 0).
		var opt string
		// item.AssignedCrewNo is NOT scanned — the column was dropped from the
		// facilities table. It is a derived memory-only view rebuilt from the
		// crews map (see DeriveFacilityAssignedCrew).
		if err := rows.Scan(&item.Id, &item.No, &item.State, &item.ProductionNo,
			&item.ProducedProductionNo, &item.ProducedCount, &producingStartDt, &item.PosX, &item.PosY, &item.Direction, &opt); err != nil {
			return nil, err
		}
		item.SetOpt(opt)
		item.ProducingStartTime = dbe.ToTime(&producingStartDt)
		ret.Add(item)
	}

	return ret, rows.Err()
}

// CountFacilities returns the number of facility rows the user owns.
// Used by GiveDefaultFacilities for idempotency.
func CountFacilities(userId cms.FUserId) (int, error) {
	const query string = `SELECT COUNT(*) FROM facilities WHERE user_id = ?`
	var n int
	if err := gDbe.QueryRow(query, userId).Scan(&n); err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return 0, nil
		}
		return 0, err
	}
	return n, nil
}

// SaveFacilities persists a batch of facility items for seeding
// (DefaultFacility IsOwned=true) via direct batch INSERT.
func SaveFacilities(userId cms.FUserId, items []*genv.FFacilityItem) error {
	if len(items) == 0 {
		return nil
	}

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	builder := dbe.NewInsUpdBuilder("facilities", []string{
		"user_id", "facility_id", "facility_no", "state",
		"production_no", "produced_production_no", "produced_count", "producing_start_dt",
		"pos_x", "pos_y", "direction", "opt", "updated_dt",
	})

	curTime := timeop.UnixSecNow()

	for _, f := range items {
		opt := f.Opt
		if opt == "" {
			opt = "{}"
		}
		var producingStartDt interface{}
		if !f.ProducingStartTime.IsZero() {
			producingStartDt = f.ProducingStartTime
		} else {
			producingStartDt = nil
		}
		builder.AddValues(userId, f.Id, f.No, f.State,
			f.ProductionNo, f.ProducedProductionNo, f.ProducedCount, producingStartDt,
			f.PosX, f.PosY, f.Direction, opt, curTime)
	}

	builder.AddUpdate("updated_dt = VALUES(updated_dt)")

	if builder.RowCount() == 0 {
		return nil
	}

	query, vals := builder.Build()
	batch.ModifyN(builder.RowCount(), query, vals...)

	return batch.End()
}

// PlaceFacility changes a facility's state from inventory to placed and sets its position and orientation.
func PlaceFacility(userId cms.FUserId, facilityId cms.FFacilityId, posX, posY, direction int32) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}
	batch.ModifySingle(
		`UPDATE facilities SET state = ?, pos_x = ?, pos_y = ?, direction = ?, updated_dt = CURRENT_TIMESTAMP()
		 WHERE user_id = ? AND facility_id = ? AND state = ?`,
		cms.FacilityStatePlaced, posX, posY, direction, userId, facilityId, cms.FacilityStateInventory,
	)
	return batch.End()
}

// KeepFacility changes a facility's state from placed back to inventory and
// clears its fields. assignedCrewNo is the crew currently assigned to this
// facility (derived view — the caller must have run DeriveFacilityAssignedCrew
// first, or it cannot know which crew to clear); 0 = no crew, skip the clear.
//
// The crew-clear MUST share this batch with the facilities UPDATE (lock order
// facilities(11) → crews(12)). Two separate transactions would open a crash
// window leaving an Inventory facility whose former crew still points at it —
// and a kept facility can later be DELETEd via the item Dec pipeline, leaving
// crews.assigned_id dangling at a nonexistent facility_id.
func KeepFacility(userId cms.FUserId, facilityId cms.FFacilityId, assignedCrewNo cms.FCrewNo) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}
	batch.ModifySingle(
		`UPDATE facilities SET state = ?, pos_x = 0, pos_y = 0, production_no = 0, produced_production_no = 0, updated_dt = CURRENT_TIMESTAMP()
		 WHERE user_id = ? AND facility_id = ? AND state = ?`,
		cms.FacilityStateInventory, userId, facilityId, cms.FacilityStatePlaced,
	)
	if assignedCrewNo != 0 {
		batch.ModifySingle(
			`UPDATE crews SET assigned_id = 0, ship_cabin_idx = 0, updated_dt = CURRENT_TIMESTAMP()
			 WHERE user_id = ? AND crew_no = ?`,
			userId, assignedCrewNo,
		)
	}
	return batch.End()
}

// MoveFacility updates a facility's position and orientation in place.
func MoveFacility(userId cms.FUserId, facilityId cms.FFacilityId, posX, posY, direction int32) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}
	batch.ModifySingle(
		`UPDATE facilities SET pos_x = ?, pos_y = ?, direction = ?, updated_dt = CURRENT_TIMESTAMP()
		 WHERE user_id = ? AND facility_id = ?`,
		posX, posY, direction, userId, facilityId,
	)
	return batch.End()
}

// appendCargoUpdate is the shared cargo-write tail for the four facility consume
// saves: when a consume drew materials from the FirstFleet's 선창 (cargo fallback),
// it persists the fleet's new cargo. It is a no-op when cargoChanged is false, so the
// not-docked / itemstore-covered path is byte-identical to the pre-cargo behavior.
//
// It MUST be appended in the canonical lock slot: AFTER the facilities write and
// BEFORE main_quests (saveTrackDiffBatch) — order items(8) → facilities(11) →
// fleets(15) → main_quests(16) (GO_RULE.md). The write is a single-row UPDATE of just
// the `cargo` JSON column keyed on (user_id, fleet_idx) — pos/target/move_start are
// untouched (a consume does not move the fleet). newCargo is the fully-decremented
// post-consume slice; an empty slice marshals to SQL NULL (cargo cleared), matching
// the column default. Mirrors SaveTradeBuy's fleets write (the partial template that
// skips facilities), reused here so the four bespoke facility saves stay bespoke while
// sharing only the cargo SQL.
func appendCargoUpdate(batch dbe.IBatch, userId cms.FUserId, fleetIdx cms.FDefaultFleetNo,
	newCargo []genv.FFleetCargo, cargoChanged bool) error {
	if !cargoChanged {
		return nil
	}
	cargoVal, err := genv.MarshalCargo(newCargo)
	if err != nil {
		return err
	}
	batch.ModifySingle(
		`UPDATE fleets SET cargo = ?, updated_dt = ? WHERE user_id = ? AND fleet_idx = ?`,
		cargoVal, timeop.UnixSecNow(), userId, fleetIdx,
	)
	return nil
}

// SaveFacilityBuy atomically applies a facility purchase in ONE transaction: the
// material deductions AND the new facility row both ride itemDiff. The facility is
// NO LONGER inserted by a dedicated builder here — itemDiff carries a facility-type
// IncStack action (added by handleBuy via witem.IncItemGroupToDiff) whose minted
// FacilityIds + chosen FacilityNo + InitialOpt are consumed by saveFacilitiesBatch
// (inside saveInventoryBatch). This unifies facility creation with the common item
// pipeline so the DB row, memory store, and response all reference the same
// facility_id (minted once in finalizeItemActionInc).
//
// trackDiff is the GetItem accumulation that rides this same transaction (nil-safe —
// non-acquisition callers pass nil); saveTrackDiffBatch is appended LAST so the
// main_quests write follows the domain writes, honouring the lock order
// items(8) < facilities(11) < fleets(15) < main_quests(16).
//
// fleetIdx/newCargo/cargoChanged carry the 선창 cargo-fallback tail: when the material
// consume drew a shortfall from the FirstFleet's cargo, the fleets UPDATE rides this
// same transaction in the canonical slot (after facilities, before main_quests).
// cargoChanged=false ⇒ byte-identical to the pre-cargo behavior.
//
// DB lock order: items+facilities+crews (via saveInventoryBatch) → fleets → main_quests.
// saveInventoryBatch writes items(8) then facilities(11) then crews(12); the cargo
// UPDATE touches fleets(15); saveTrackDiffBatch touches main_quests(16) — strictly
// ascending, no opposite-order acquisition.
func SaveFacilityBuy(userId cms.FUserId,
	itemDiff *genv.FItemDiff, trackDiff *genv.FTrackDiff,
	fleetIdx cms.FDefaultFleetNo, newCargo []genv.FFleetCargo, cargoChanged bool) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// items + facilities (+ crews) — saveFacilitiesBatch inside here creates the new
	// facility row from the facility-type IncStack action in itemDiff.
	saveInventoryBatch(userId, itemDiff, batch)

	// fleets next (lock order) — cargo-fallback tail, no-op unless cargo changed.
	if err := appendCargoUpdate(batch, userId, fleetIdx, newCargo, cargoChanged); err != nil {
		return err
	}

	// main_quests last (lock order). Nil-safe no-op for non-acquisition callers.
	saveTrackDiffBatch(userId, trackDiff, batch)

	return batch.End()
}

// SaveStorageLevelUp atomically consumes the upgrade material items and bumps a
// single storage facility's opt JSON to the next level, in one transaction.
//
// DB lock order: items (via saveInventoryBatch) FIRST, then facilities — matches
// the defined order accounts → … → items(8) → facilities(11). The facilities
// write is a ModifySingle opt UPDATE keyed on (user_id, facility_id), expecting
// exactly one matched row.
func SaveStorageLevelUp(userId cms.FUserId, facilityId cms.FFacilityId, newOpt string,
	itemDiff *genv.FItemDiff,
	fleetIdx cms.FDefaultFleetNo, newCargo []genv.FFleetCargo, cargoChanged bool) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// items first (lock order)
	saveInventoryBatch(userId, itemDiff, batch)

	// then facilities: update only this instance's opt blob.
	batch.ModifySingle(
		`UPDATE facilities SET opt = ?, updated_dt = CURRENT_TIMESTAMP()
		 WHERE user_id = ? AND facility_id = ?`,
		newOpt, userId, facilityId,
	)

	// then fleets (lock order) — cargo-fallback tail, no-op unless cargo changed.
	if err := appendCargoUpdate(batch, userId, fleetIdx, newCargo, cargoChanged); err != nil {
		return err
	}

	return batch.End()
}

// SaveFacilityOpt updates a single facility instance's opt JSON with no other
// side effects. Used by the storageLevel cheat, which sets a level directly with
// no material consumption. ModifySingle expects exactly one matched row.
func SaveFacilityOpt(userId cms.FUserId, facilityId cms.FFacilityId, newOpt string) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}
	batch.ModifySingle(
		`UPDATE facilities SET opt = ?, updated_dt = CURRENT_TIMESTAMP()
		 WHERE user_id = ? AND facility_id = ?`,
		newOpt, userId, facilityId,
	)
	return batch.End()
}

// producingStartDtArg converts a Go in-memory producing-start time into the
// value bound to the `producing_start_dt` DATETIME column. The column is
// NULL-able and NULL means "facility is not producing"; the established zero==NULL
// pattern (see GO_RULE.md §Time and SaveFacilities above) maps a zero time.Time
// to a SQL NULL via an interface{} carrying nil. A non-zero time binds directly.
func producingStartDtArg(t time.Time) interface{} {
	if !t.IsZero() {
		return t
	}
	return nil
}

// SaveFacilityChangeProduction persists a changeProduction settlement: a single
// facilities UPDATE setting production_no + produced_production_no +
// producing_start_dt for one instance. No item diff (changeProduction consumes no
// materials, plan AC-CP3).
//
// producedProductionNo is the recipe the accumulated produced_count belongs to.
// On a true recipe change handleChangeProduction passes the SAME value as
// productionNo (the new recipe). The clock cheat (handleFacilityProducingStart)
// passes the facility's CURRENT produced_production_no so a pure clock backdate
// leaves it untouched.
//
// producingStartTime is the new clock: a non-zero time when a crew is assigned
// (production has started), or the zero time when crewless (column → NULL). The
// caller (handleChangeProduction) decides which per AC-CP4.
//
// Single-table write (facilities only) — no cross-table lock-order concern.
// ModifySingle expects exactly one matched (user_id, facility_id) row.
func SaveFacilityChangeProduction(userId cms.FUserId, facilityId cms.FFacilityId,
	productionNo cms.FProductionNo, producedProductionNo cms.FProductionNo, producingStartTime time.Time) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}
	batch.ModifySingle(
		`UPDATE facilities SET production_no = ?, produced_production_no = ?, producing_start_dt = ?, updated_dt = CURRENT_TIMESTAMP()
		 WHERE user_id = ? AND facility_id = ?`,
		productionNo, producedProductionNo, producingStartDtArg(producingStartTime), userId, facilityId,
	)
	return batch.End()
}

// SaveFacilityAddProducedCount persists an addProducedCount settlement: it
// deducts the consumed materials (itemDiff) and writes the facility's new
// produced_count / production_no / producing_start_dt, in ONE batch.
//
// DB lock order: items (via saveInventoryBatch) FIRST, then facilities —
// matches the defined order …→ items(8) → facilities(11).
//
// Stop model: the caller passes the post-settlement production_no — the CURRENT
// recipe on the time-limited branch (materials cover all elapsed cycles), or 0 on
// the material-limited branch (materials exhausted: production stops). The crew is
// NEVER touched here (the material-exhaust stop is signalled by production_no = 0,
// NOT by unassigning the crew). produced_production_no is NOT written here — it is
// sticky and survives production_no → 0 so getProducedItems can still grant the
// right products after the stop. producing_start_dt is the caller's value: advanced
// (time-limited) or the unchanged current value (material-limited).
func SaveFacilityAddProducedCount(userId cms.FUserId, facilityId cms.FFacilityId,
	newProducedCount int32, productionNo cms.FProductionNo, producingStartTime time.Time,
	itemDiff *genv.FItemDiff,
	fleetIdx cms.FDefaultFleetNo, newCargo []genv.FFleetCargo, cargoChanged bool) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// items first (lock order)
	saveInventoryBatch(userId, itemDiff, batch)

	// then facilities: settle the produced count; production_no is the post-settlement
	// recipe (current on time-limited, 0 on material-limited). produced_production_no
	// is intentionally NOT in the SET list — it must survive production_no → 0.
	batch.ModifySingle(
		`UPDATE facilities SET produced_count = ?, production_no = ?, producing_start_dt = ?, updated_dt = CURRENT_TIMESTAMP()
		 WHERE user_id = ? AND facility_id = ?`,
		newProducedCount, productionNo, producingStartDtArg(producingStartTime), userId, facilityId,
	)

	// then fleets (lock order) — cargo-fallback tail, no-op unless cargo changed.
	if err := appendCargoUpdate(batch, userId, fleetIdx, newCargo, cargoChanged); err != nil {
		return err
	}

	return batch.End()
}

// FFacilitySettlementRow is one settled facility's persisted fields — the per-UPDATE payload
// for SaveFacilityStatusBatchSettlement. NewProductionNo is the post-settlement recipe (current
// on the time-limited branch, 0 on the material-limited stop); NewProducingStart is advanced
// (time-limited) or the unchanged current value (material-limited). produced_production_no is
// intentionally absent — it is sticky and must survive production_no → 0.
type FFacilitySettlementRow struct {
	FacilityId        cms.FFacilityId
	NewProducedCount  int32
	NewProductionNo   cms.FProductionNo
	NewProducingStart time.Time
}

// SaveFacilityStatusBatchSettlement persists a whole facility/status batch settlement in ONE
// batch: the MERGED material decrements (every settled facility's consumption folded into one
// itemDiff) FIRST, then one facilities UPDATE per settled facility. All-or-nothing — a partial
// settlement would desync produced_count from the consumed materials.
//
// DB lock order: items (via saveInventoryBatch over the merged diff) FIRST, then facilities —
// matches the global …→ items(8) → facilities(11) order, same as SaveFacilityAddProducedCount.
// produced_production_no is NOT in any SET clause (sticky). The facility UPDATEs are issued as a
// loop of ModifySingle (each targets one distinct facility_id row) — the established idiom for
// "facility UPDATE(s) + other rows in one batch" (cf. SaveCrewAssignmentsWithFacilityClock).
//
// The caller must skip invoking this entirely when there is nothing to persist (empty settlements
// AND empty diff) — gDbe.End() warns on an empty batch.
func SaveFacilityStatusBatchSettlement(userId cms.FUserId,
	settlements []FFacilitySettlementRow, mergedDiff *genv.FItemDiff,
	fleetIdx cms.FDefaultFleetNo, newCargo []genv.FFleetCargo, cargoChanged bool) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// items first (lock order) — ONE saveInventoryBatch over the merged consume diff, so
	// the contested-material decrement lands as a single net deduction per item stack.
	saveInventoryBatch(userId, mergedDiff, batch)

	// then facilities — one UPDATE per settled facility (caller iterates facility_id ascending).
	for _, st := range settlements {
		batch.ModifySingle(
			`UPDATE facilities SET produced_count = ?, production_no = ?, producing_start_dt = ?, updated_dt = CURRENT_TIMESTAMP()
			 WHERE user_id = ? AND facility_id = ?`,
			st.NewProducedCount, st.NewProductionNo, producingStartDtArg(st.NewProducingStart), userId, st.FacilityId,
		)
	}

	// then fleets (lock order) — ONE merged cargo delta from the batch's cargo draws,
	// no-op unless cargo changed. The settle batch accumulates all facilities' cargo
	// consumption into a single newCargo (see settleAllFacilities consumedCargo).
	if err := appendCargoUpdate(batch, userId, fleetIdx, newCargo, cargoChanged); err != nil {
		return err
	}

	return batch.End()
}

// SaveFacilityGetProducedItems persists a getProducedItems collection: it grants
// the produced items (itemDiff, Inc actions), writes the facility's post-collect
// produced_count, and resyncs produced_production_no — in ONE batch.
//
// DB lock order: items (via saveInventoryBatch) FIRST, then facilities. The
// facilities UPDATE sets produced_count to newProducedCount (0 when the whole output
// fit, the integer whole-cycle leftover on a storage-clamped partial fill) and
// produced_production_no to the caller's resync value: it keeps the sticky recipe
// while a partial leftover remains (newProducedCount > 0), resyncs to the active
// recipe when fully collected (caller passes the current production_no, 0 when
// stopped). production_no and producing_start_dt are left untouched (AC-GP3) so a
// facility that is still crewed keeps producing the same recipe after the collect.
//
// userLevel is the nil-safe Part-D users.level write (from witem.UserLevelDeltaFromDiff):
// nil unless this collect's Exp fold crosses a level threshold. Appended FIRST (users
// rank 5, before items(8)) so it commits in the same tx as the grant.
func SaveFacilityGetProducedItems(userId cms.FUserId, facilityId cms.FFacilityId,
	newProducedCount int32, producedProductionNo cms.FProductionNo,
	itemDiff *genv.FItemDiff, trackDiff *genv.FTrackDiff, userLevel *int32) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// users(5) first (lock order) — Part-D level shadow. Nil-safe no-op otherwise.
	appendUserLevelUpdate(batch, userId, userLevel)

	// items first (lock order) — grant the produced output.
	saveInventoryBatch(userId, itemDiff, batch)

	// then facilities: produced_count is set to the post-collect remainder and
	// produced_production_no resynced (or kept sticky while a leftover remains); recipe
	// + clock are preserved.
	batch.ModifySingle(
		`UPDATE facilities SET produced_count = ?, produced_production_no = ?, updated_dt = CURRENT_TIMESTAMP()
		 WHERE user_id = ? AND facility_id = ?`,
		newProducedCount, producedProductionNo, userId, facilityId,
	)

	// main_quests last (lock order). trackDiff is the GetItem accumulation riding this
	// same tx; nil-safe no-op for non-acquisition callers.
	saveTrackDiffBatch(userId, trackDiff, batch)

	return batch.End()
}

// FFacilityGetAllRow is one harvested facility's persisted fields for the batch
// getAllProducedItems collect. Unlike FFacilitySettlementRow (which leaves
// produced_production_no sticky), this DOES write produced_production_no — a
// fully-collected facility resyncs it to its active recipe (NewProducedCount == 0,
// NewProducedProductionNo = current production_no), while a partially-collected
// frontier facility keeps its sticky recipe (NewProducedCount > 0, unchanged
// produced_production_no), exactly mirroring the single-facility
// SaveFacilityGetProducedItems semantics.
type FFacilityGetAllRow struct {
	FacilityId              cms.FFacilityId
	NewProducedCount        int32
	NewProducedProductionNo cms.FProductionNo
}

// SaveFacilityGetAllProducedItems persists a whole "모두 획득" (harvest-all) collect
// in ONE batch: the aggregated produced-item grant (itemDiff, Inc actions) FIRST,
// then one facilities UPDATE per harvested facility setting produced_count +
// produced_production_no. This is the combined-clamp single-transaction variant —
// it deviates BY DESIGN from mail_receive_all.go's per-unit independent tx because
// harvest-all WANTS one storage clamp across the aggregate rather than N
// all-or-nothing units (the headroom clamp is computed by the handler before this).
//
// DB lock order: items (via saveInventoryBatch over the granted diff) FIRST, then
// facilities — matches the global …→ items(8) → facilities(11) order, same as
// SaveFacilityGetProducedItems / SaveFacilityStatusBatchSettlement. The facility
// UPDATEs are issued as a loop of ModifySingle (each targets one distinct
// facility_id row). The caller must skip invoking this entirely when there is
// nothing to persist (gDbe.End() warns on an empty batch).
//
// userLevel is the nil-safe Part-D users.level write (from witem.UserLevelDeltaFromDiff):
// nil unless this harvest-all's aggregated Exp fold crosses a level threshold. Appended
// FIRST (users rank 5, before items(8)) so it commits in the same tx as the grant.
func SaveFacilityGetAllProducedItems(userId cms.FUserId, rows []FFacilityGetAllRow,
	itemDiff *genv.FItemDiff, trackDiff *genv.FTrackDiff, userLevel *int32) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// users(5) first (lock order) — Part-D level shadow. Nil-safe no-op otherwise.
	appendUserLevelUpdate(batch, userId, userLevel)

	// items first (lock order) — grant the aggregated produced output.
	saveInventoryBatch(userId, itemDiff, batch)

	// then facilities — one UPDATE per harvested facility (caller iterates facility_id
	// ascending). produced_production_no IS written here (unlike the status-settlement
	// batch): fully-collected facilities resync it, partially-collected ones keep it.
	for _, r := range rows {
		batch.ModifySingle(
			`UPDATE facilities SET produced_count = ?, produced_production_no = ?, updated_dt = CURRENT_TIMESTAMP()
			 WHERE user_id = ? AND facility_id = ?`,
			r.NewProducedCount, r.NewProducedProductionNo, userId, r.FacilityId,
		)
	}

	// main_quests last (lock order). trackDiff is the aggregated GetItem accumulation
	// over all harvested products riding this same tx; nil-safe for non-acquisition callers.
	saveTrackDiffBatch(userId, trackDiff, batch)

	return batch.End()
}

// FFacilityProductionClockChange describes the facility-side clock mutation that
// rides the assignCrew transaction (Option A — combined facilities+crews batch).
// It is passed as a *pointer*; a nil pointer means "no facility change" and the
// combined primitive degrades to a crews-only write identical to today's
// SaveCrewAssignments.
//
// FacilityId MUST be non-zero when the pointer is non-nil — a zero-value struct
// passed by value would otherwise silently UPDATE production_no = 0,
// producing_start_dt = NULL on a producing facility, violating the core invariant
// (production_no stays non-zero while produced_count > 0). The primitive asserts
// this defensively.
type FFacilityProductionClockChange struct {
	FacilityId         cms.FFacilityId
	ProductionNo       cms.FProductionNo
	ProducingStartTime time.Time // zero == DB NULL (not producing)
}

// SaveCrewAssignmentsWithFacilityClock persists, in ONE transaction, an optional
// facility production-clock UPDATE followed by the crew assignment UPDATEs. This is
// the Option-A combined primitive for assignCrew: assigning a crew onto a crewless
// facility that already has a recipe STARTS its clock (producing_start_dt = now), and
// that single facility write must commit atomically with the crew row. Removing a crew
// does NOT touch the facility (the recipe stays selected — the "생산 대기" model), so the
// only facility change is the at-most-one START; hence a single optional pointer.
//
// Lock order: facilities(11) BEFORE crews(12). The facilities UPDATE is issued first in
// the batch by construction (mirrors the KeepFacility precedent). A torn write between
// the two tables would leave the clock state inconsistent with the crew assignment —
// exactly the dual-write divergence Option A exists to prevent.
//
// facilityChange == nil ⇒ behaviour identical to SaveCrewAssignments (crews only).
// facilityChange != nil with FacilityId == 0 ⇒ error (defensive invariant guard: a zero
// FacilityId would match no row at best, or — worse, with a zero-value struct — silently
// clear a producing facility's recipe/clock).
func SaveCrewAssignmentsWithFacilityClock(userId cms.FUserId,
	facilityChange *FFacilityProductionClockChange, changes []FCrewAssignChange) error {
	// Nothing to do at all — preserve SaveCrewAssignments' empty-changes no-op.
	if facilityChange == nil && len(changes) == 0 {
		return nil
	}

	if facilityChange != nil && facilityChange.FacilityId == 0 {
		return fmt.Errorf("facility clock change with zero facility_id (invariant guard)")
	}

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// facilities FIRST (lock order facilities(11) → crews(12)).
	if facilityChange != nil {
		batch.ModifySingle(
			`UPDATE facilities SET production_no = ?, producing_start_dt = ?, updated_dt = CURRENT_TIMESTAMP()
			 WHERE user_id = ? AND facility_id = ?`,
			facilityChange.ProductionNo, producingStartDtArg(facilityChange.ProducingStartTime),
			userId, facilityChange.FacilityId,
		)
	}

	// then crews — same per-change UPDATE body as SaveCrewAssignments.
	for _, ch := range changes {
		batch.ModifySingle(
			`UPDATE crews SET assigned_id = ?, ship_cabin_idx = ?, updated_dt = CURRENT_TIMESTAMP()
			 WHERE user_id = ? AND crew_no = ?`,
			ch.AssignedId, ch.ShipCabinIdx, userId, ch.No,
		)
	}

	return batch.End()
}

// saveFacilitiesBatch handles ItemType=Facility actions from an ItemDiff.
// Each stacked/unique entry becomes one row with a freshly generated facility_id.
// state=Inventory until the user places the facility on a tile.
//
// Mirrors saveVaultsBatch in structure but uses positive filter (IsFacilityType).
//
// RDB access order: this runs AFTER vaults and items in saveInventoryBatch
// because the table lock order is defined in .claude/rules/GO_RULE.md
// §RDB Locking Order (accounts → … → vaults → items → facilities). DO NOT
// reorder these calls without updating that order list.
func saveFacilitiesBatch(userId cms.FUserId, itemDiff *genv.FItemDiff, batch dbe.IBatch) int {
	builder := dbe.NewInsUpdBuilder("facilities", []string{
		"user_id", "facility_id", "facility_no", "state",
		"production_no", "produced_production_no", "produced_count", "producing_start_dt",
		"pos_x", "pos_y", "direction", "opt", "updated_dt",
	})

	curTime := timeop.UnixSecNow()
	deleteCount := 0

	for _, action := range itemDiff.Actions {
		if action.Err() != nil {
			continue
		}
		row := action.Row()
		if !cms.IsFacilityType(row.ItemType) {
			continue
		}

		// A Facility-type FItemRow maps to one or more CMS facility definitions via
		// FacilityNo[]. Prefer the CHOSEN no carried on the action (facility/buy sets it
		// from the player's pick); fall back to FacilityNo[0] for mail/cheat. warn+skip
		// if neither is available (empty slice and unset action no).
		facilityNo := cms.FFacilityNo(0)
		if ia, ok := action.(*genv.FItemActionIncStack); ok && ia.FacilityNo != 0 {
			facilityNo = ia.FacilityNo
		} else if len(row.FacilityNo) > 0 {
			facilityNo = row.FacilityNo[0]
		}
		if facilityNo == 0 {
			zapper.Warn("Facility item has no FacilityNo mapping",
				"UserId", int(userId), "ItemNo", row.No)
			continue
		}

		// A freshly created facility starts with its CMS InitialOpt (storage → level 1)
		// so the level is not lost across a relog; non-storage facilities get "{}".
		initialOpt := wfacility.InitialOpt(cms.Facility[facilityNo])

		switch action.Type() {
		case genv.ItemActionTypeIncStack:
			ia := action.(*genv.FItemActionIncStack)
			// Placement the row is born with — Inventory/origin for every grant EXCEPT a
			// facility/buy with State=Placed (which sets PlaceState/PlacePos*/PlaceDirection
			// on the action so the INSERT is already Placed at (x,y,dir) in the buy tx, B2).
			// The zero value = Inventory/0/0/0 keeps every other grant byte-identical.
			// Consume the facility_ids minted ONCE in finalizeItemActionInc — the single
			// id source so DB row, memory store, and response all reference the same ids
			// (no self-mint here). One row per id.
			for _, facilityId := range ia.FacilityIds {
				builder.AddValues(userId, facilityId, facilityNo,
					ia.PlaceState, cms.FProductionNo(0), cms.FProductionNo(0), int32(0),
					nil, ia.PlacePosX, ia.PlacePosY, ia.PlaceDirection, initialOpt, curTime)
			}
		case genv.ItemActionTypeIncUnique:
			ia := action.(*genv.FItemActionIncUnique)
			// Defensive: facility items are stack-typed, so a facility IncUnique should
			// never occur and carries no minted FacilityIds. Self-mint here to keep the
			// branch correct if it ever does.
			// TODO(facility-incunique): these self-minted ids never reach memory or the
			// response — applyFacilityInc and FacilitiesFromDiff both run for IncStack only.
			// If facility items ever become unique-typed, mint the ids in
			// finalizeFacilityOrCrewActionInc (like the IncStack FacilityIds) and consume
			// them here, so DB row, in-memory store, and response share one id source.
			for range ia.Entries {
				facilityId := wfacility.GenId()
				builder.AddValues(userId, facilityId, facilityNo,
					cms.FacilityStateInventory, cms.FProductionNo(0), cms.FProductionNo(0), int32(0),
					nil, int32(0), int32(0), int32(0), initialOpt, curTime)
			}
		case genv.ItemActionTypeDecStack:
			ia := action.(*genv.FItemActionDecStack)
			batch.ModifySingle("DELETE FROM facilities WHERE user_id = ? AND facility_id = ?",
				userId, ia.Id)
			deleteCount++
		case genv.ItemActionTypeDecUnique:
			ia := action.(*genv.FItemActionDecUnique)
			for _, entry := range ia.Entries {
				batch.ModifySingle("DELETE FROM facilities WHERE user_id = ? AND facility_id = ?",
					userId, entry.Id)
				deleteCount++
			}
		default:
			zapper.Warn("Unsupported facility action type",
				"UserId", int(userId), "ItemNo", action.No(), "ActionType", action.Type())
		}
	}

	builder.AddUpdate("updated_dt = VALUES(updated_dt)")

	if builder.RowCount() > 0 {
		query, vals := builder.Build()
		batch.ModifyN(builder.RowCount(), query, vals...)
	}

	return deleteCount + builder.RowCount()
}
