package genv

import (
	"database/sql"
	"encoding/json"
	"fs1/cms"
	"time"
)

// FFleetCargo represents one cargo slot held by a fleet.
//
// JSON tag convention: snake_case, matching the DB column naming style used
// elsewhere in the project. This defines the on-disk persistence format for the
// `fleets.cargo` JSON column — do not change tag names without a migration.
//
// Fields:
//   - item_no:      CMS item type number (which kind of item)
//   - amount:       stack size, always positive
//   - average_cost: weighted-average acquisition cost in the smallest currency
//     unit; int32 is sufficient for any single-item price in the current economy
type FFleetCargo struct {
	ItemNo      cms.FItemNo `json:"item_no"`
	Amount      int64       `json:"amount"`
	AverageCost int32       `json:"average_cost"`
}

// UnmarshalCargo converts a nullable DB string into a cargo slice.
//
// NULL or empty string → non-nil empty slice (mirrors the column's NULL default
// meaning "no cargo"). Unknown JSON keys are silently ignored by the standard
// library decoder — future schema extensions will not break older server builds.
// A malformed JSON blob returns an error; the caller should treat that as a load
// failure rather than silently discarding cargo.
func UnmarshalCargo(ns sql.NullString) ([]FFleetCargo, error) {
	if !ns.Valid || ns.String == "" {
		return []FFleetCargo{}, nil
	}
	var cargo []FFleetCargo
	if err := json.Unmarshal([]byte(ns.String), &cargo); err != nil {
		return nil, err
	}
	return cargo, nil
}

// MarshalCargo serialises a cargo slice for DB storage.
//
// An empty (or nil) slice marshals to SQL NULL, mirroring the column's NULL
// default and keeping rows compact when a fleet carries nothing.
func MarshalCargo(cargo []FFleetCargo) (any, error) {
	if len(cargo) == 0 {
		return nil, nil
	}
	b, err := json.Marshal(cargo)
	if err != nil {
		return nil, err
	}
	return string(b), nil
}

// CargoTotal sums the amounts across all cargo slots (int64, matching the column).
func CargoTotal(cargo []FFleetCargo) int64 {
	var total int64
	for _, slot := range cargo {
		total += slot.Amount
	}
	return total
}

// MergeCargo returns a NEW cargo slice with `addAmount` units of `itemNo`
// (acquired at `unitPrice`) folded in. An existing slot for the item gets its
// amount increased and its AverageCost re-blended (amount-weighted, wide int64
// math truncated to the int32 column — identical to the itemstore average_cost
// blend); otherwise a fresh slot is appended. The input slice is not mutated.
// Callers MUST guarantee addAmount > 0 so newAmount (the divisor) is never zero.
func MergeCargo(cargo []FFleetCargo, itemNo cms.FItemNo, addAmount int64,
	unitPrice int32) []FFleetCargo {
	out := make([]FFleetCargo, len(cargo))
	copy(out, cargo)

	for i := range out {
		if out[i].ItemNo != itemNo {
			continue
		}
		oldAmount := out[i].Amount
		newAmount := oldAmount + addAmount
		blended := (oldAmount*int64(out[i].AverageCost) + addAmount*int64(unitPrice)) / newAmount
		out[i].Amount = newAmount
		out[i].AverageCost = int32(blended)
		return out
	}

	return append(out, FFleetCargo{
		ItemNo:      itemNo,
		Amount:      addAmount,
		AverageCost: unitPrice,
	})
}

// CargoAmountByNo returns the Amount held in the cargo slot for itemNo, or 0 when
// the fleet carries none of that item. Cargo holds at most one slot per ItemNo
// (MergeCargo dedups on acquisition), so this is a single-slot lookup, not a sum.
func CargoAmountByNo(cargo []FFleetCargo, itemNo cms.FItemNo) int64 {
	for _, slot := range cargo {
		if slot.ItemNo == itemNo {
			return slot.Amount
		}
	}
	return 0
}

// DecrementCargo returns a NEW cargo slice with `amount` units of `itemNo` removed
// from its slot, plus a `changed` flag. The input slice is never mutated.
//
//   - AverageCost is PRESERVED: a consume never reblends cost — the remaining units
//     keep their acquisition basis (only acquisition via MergeCargo reblends).
//   - A slot reduced to exactly 0 is dropped entirely, so an emptied cargo marshals
//     to SQL NULL via MarshalCargo (matching the column's NULL default).
//
// Callers must pass 0 < amount <= the slot's Amount; the combined-availability check
// upstream (cargoPart = need - invPart, bounded by CargoAmountByNo) guarantees this.
// A non-positive amount, a missing slot, or an over-draw leaves cargo untouched and
// returns changed=false (fail-safe: never partial-consume past what the slot holds).
func DecrementCargo(cargo []FFleetCargo, itemNo cms.FItemNo, amount int64) ([]FFleetCargo, bool) {
	if amount <= 0 {
		return cargo, false
	}
	for i := range cargo {
		if cargo[i].ItemNo != itemNo {
			continue
		}
		if amount > cargo[i].Amount {
			return cargo, false
		}
		out := make([]FFleetCargo, 0, len(cargo))
		out = append(out, cargo[:i]...)
		if remaining := cargo[i].Amount - amount; remaining > 0 {
			slot := cargo[i] // value copy — AverageCost preserved, input untouched
			slot.Amount = remaining
			out = append(out, slot)
		}
		out = append(out, cargo[i+1:]...)
		return out, true
	}
	return cargo, false
}

// FFleetItem mirrors one row of the `fleets` table. Fleets are keyed by
// (user_id, fleet_idx) — there is no per-row instance id like facility_id.
//
// cachedPath is an in-memory cache of the A* result for the current
// (PosX, PosY → TargetPosX, TargetPosY) leg. It is NOT persisted to DB
// (LoadFleet creates fresh FFleetItem with cachedPath == nil). MUST be
// invalidated via InvalidatePathCache() before any write that changes
// PosX/PosY or TargetPosX/PosY — otherwise the next reader sees a stale
// path matching the OLD leg, not the new one. Each FStore is single-
// goroutine per user (gin handler holds session lock) so no atomic /
// mutex is required.
//
// A nil cachedPath means "not yet computed" — the cache miss path runs
// FindPath and stores the result. An empty slice means "computed and
// start == goal" (FindPath returns []). A failed FindPath (nil result,
// e.g. unreachable goal or budget exhausted) is intentionally NOT
// cached so the rare retry case still gets a fresh attempt.
type FFleetItem struct {
	Idx           cms.FDefaultFleetNo
	PosX          int32
	PosY          int32
	TargetPosX    int32
	TargetPosY    int32
	MoveStartTime time.Time     // zero == DB NULL (fleet is not moving)
	Cargo         []FFleetCargo // nil and [] are both treated as "no cargo"; persisted as NULL when empty
	cachedPath    []FVec2       // in-memory only; see InvalidatePathCache
}

// InvalidatePathCache clears the cached A* result. Callers MUST invoke
// this before (or atomically with) any write that changes PosX/PosY or
// TargetPosX/PosY. The cache is keyed implicitly by the (pos, target)
// tuple — leaving stale entries would make ExpectedPosition, EtaArrival,
// and toProtoFleet's WaypointCount read paths return values for the
// PRIOR leg, silently breaking the anti-hack derivation.
func (this *FFleetItem) InvalidatePathCache() {
	this.cachedPath = nil
}

// GetOrComputePath returns the defensively-snapped leg start (matching
// the client's FleetMovementCalculator stale-land-start snap) and the
// cached or freshly-computed A* waypoint list to the fleet's target.
//
// Behaviour:
//   - Snap is always recomputed (TrySnapToNavigable is deterministic and
//     cheap on sea starts; caching it isn't worth the extra invalidation
//     surface).
//   - On cache hit, returns the stored waypoints with zero A* cost.
//   - On cache miss, runs FindPath once and stores the result.
//   - Failed FindPath (nil) is NOT stored — keeps the rare retry case
//     producing a fresh attempt rather than memoising the failure.
//   - The empty-path case (start == goal after snap, FindPath returns []) IS
//     stored to short-circuit subsequent calls.
//
// Cache invalidation is the caller's responsibility on every write.
func (this *FFleetItem) GetOrComputePath(tilemap *FOceanTilemap) (snappedStartX, snappedStartY int32, path []FVec2) {
	snappedStartX, snappedStartY = this.PosX, this.PosY
	if sx, sy, ok := OceanPathfinder.TrySnapToNavigable(snappedStartX, snappedStartY, NavigableTileSnapToOceanSearchRadius, tilemap); ok {
		snappedStartX, snappedStartY = sx, sy
	}
	if this.cachedPath != nil {
		return snappedStartX, snappedStartY, this.cachedPath
	}
	path = OceanPathfinder.FindPath(snappedStartX, snappedStartY, this.TargetPosX, this.TargetPosY, tilemap, NavigableTileSnapToOceanSearchRadius)
	if path != nil {
		this.cachedPath = path
	}
	return snappedStartX, snappedStartY, path
}

// Speed returns the fleet's movement speed in tiles/second, derived from the
// ships that COMPOSE this fleet (see FShip.FleetSpeed). It takes the ship
// collection because speed is a pure function of the fleet's ship roster, and
// the FFleetItem row itself carries no ship data — ships are owned by
// FFleet.Ships and bound to this fleet by FShipItem.FleetIdx == this.Idx. An
// empty fleet (no member ships) returns 0.0: a shipless fleet cannot move (it
// is NOT a fallback to any nominal speed). Callers thread the store's
// FFleet.Ships, which is loaded before any speed read (fleet/status populates
// it, and mutation handlers are gated by ValidateStoreComplete); the method is
// nil-safe regardless.
func (this *FFleetItem) Speed(ships *FShip) float64 { return ships.FleetSpeed(int32(this.Idx)) }

// FFleetIdxMap indexes fleet items by their fleet_idx (== CMS DefaultFleet no).
type FFleetIdxMap map[cms.FDefaultFleetNo]*FFleetItem

// FFleet is the per-user fleet collection held in the session store.
// Mirrors FFacility's role for facilities.
//
// Ships ride the fleet domain (a fleet is composed of ships), so the ship
// collection is OWNED here rather than as a peer FStore.Ship field. Ships is
// left nil by NewFleet and lazy-loaded on first fleet/assignCrew access — nil
// is the "ships not loaded this session" sentinel (an empty *FShip means the
// user genuinely owns no ships).
type FFleet struct {
	MapByIdx FFleetIdxMap
	Ships    *FShip
}

func NewFleet() *FFleet {
	return &FFleet{MapByIdx: make(FFleetIdxMap)}
}

func (this *FFleet) Add(item *FFleetItem) {
	this.MapByIdx[item.Idx] = item
}

func (this *FFleet) Remove(idx cms.FDefaultFleetNo) {
	delete(this.MapByIdx, idx)
}

func (this *FFleet) Count() int {
	return len(this.MapByIdx)
}

// Ships are owned by the fleet domain (a fleet is composed of ships), so the
// ship in-memory types live alongside the fleet types here rather than in a
// standalone ship file.

// FShipItem is the in-memory representation of one row in the ships table.
type FShipItem struct {
	Id       cms.FShipId
	No       cms.FShipNo
	FleetIdx int32

	// FleetFormationIdx is the ship's slot position within its fleet. VALUE MEANING:
	// 0 = dock (not in any fleet — dock ships keep 0); 1..10 = the fleet slot NUMBER,
	// where the FRONT slot is 1 (NOT 0 — 0 is reserved for the dock). Front slots fill
	// contiguously (only the lowest empty slot is composable). Persisted in
	// ships.fleet_formation_idx; the fleet grid renders each ship into slot == FleetFormationIdx.
	FleetFormationIdx int32

	// AssignedCrewNos is the ship's ordered roster — DERIVED, memory-only,
	// never persisted. Rebuilt from the crews map (crews whose AssignedId ==
	// this ship's Id, sorted by ShipCabinIdx ASC; cabins are 1-based, so the
	// first element is the captain in cabin 1). Populate ONLY through
	// wfleet.DeriveShipRosters — never hand-roll a rebuild loop.
	AssignedCrewNos []cms.FCrewNo
}

// FShipIdMap indexes ship items by their unique instance id.
type FShipIdMap map[cms.FShipId]*FShipItem

// FShip is the per-user ship collection held in the session store.
// Mirrors FFacility's role for the ships table (PK: user_id, ship_id).
type FShip struct {
	MapById FShipIdMap
}

// NewShip constructs an empty ship collection.
func NewShip() *FShip {
	return &FShip{
		MapById: make(FShipIdMap),
	}
}

// Add registers a ship item.
func (this *FShip) Add(item *FShipItem) {
	this.MapById[item.Id] = item
}

// Count returns the number of ship items in the collection.
func (this *FShip) Count() int {
	return len(this.MapById)
}

// The per-fleet CMS-derived aggregates below (cargo capacity Σ, speed avg×factor)
// are the LOCKED formula shared with the localbackend twin LocalFleetModel.cs
// (FleetSpeed / FleetCargoCapacity); both sides must move together (empty-fleet=0
// invariant, div-by-zero guard, missing-CMS-row=0 fail-safe). This is the genv↔Model
// tier, INTENTIONALLY un-anchored by the SERVER-PARITY contract (LOCALBACKEND.md) — the
// paired change rides the already-anchored route/world twins (LocalCargoBackend↔load_cargo,
// LocalTradeBackend↔buy, LocalFleetBackend↔route/fleet).
//
// FleetCargoCapacity returns the total cargo capacity of the fleet identified by
// fleetIdx: the sum of the CMS CargoCapacity of every member ship (a ship whose
// FleetIdx == fleetIdx). Dock ships (FleetIdx 0) are excluded — only ships
// actually composing the sailing fleet carry its goods. The unit matches
// FFleetCargo.Amount / CargoTotal, so the trade/buy and item/load capacity gates
// compare the running cargo total against this on the same scale.
//
// An empty fleet (no member ships) sums to 0 — a shipless fleet can hold nothing.
// nil-safe: FFleet.Ships is lazy (nil == "ships not loaded this session"), which
// also yields 0; gate sites hold a loaded Ships (status sweep ran) so 0 there
// means a genuinely shipless fleet, not an unloaded store.
func (this *FShip) FleetCargoCapacity(fleetIdx int32) int64 {
	if this == nil {
		return 0
	}
	var total int64
	for _, item := range this.MapById {
		if item.FleetIdx != fleetIdx {
			continue
		}
		// A member ship whose ship_no is absent from CMS contributes 0 capacity
		// (defensive against stale/rogue rows); a well-formed roster never hits this.
		if row := cms.Ship[item.No]; row != nil {
			total += int64(row.CargoCapacity)
		}
	}
	return total
}

// FleetSpeed returns the movement speed, in TILES PER SECOND, of the fleet
// identified by fleetIdx: the AVERAGE Knot of its member ships (FleetIdx ==
// fleetIdx) multiplied by the CMS FleetSpeedPerKnot factor (0.01875 tiles/sec
// per knot). Dock ships (FleetIdx 0) are excluded.
//
// Empty fleet (no member ships) → 0.0: a shipless fleet cannot move. This is an
// invariant, NOT a fallback — there is deliberately no nominal default speed.
// The count==0 early return also guards the average's division by zero. An
// all-Knot-0 roster likewise yields 0.0 (avg 0 × factor).
//
// nil-safe for the same lazy-Ships reason as FleetCargoCapacity.
func (this *FShip) FleetSpeed(fleetIdx int32) float64 {
	if this == nil {
		return 0
	}
	var sumKnot int64
	var count int64
	for _, item := range this.MapById {
		if item.FleetIdx != fleetIdx {
			continue
		}
		// Every member counts toward the average; a ship with a missing CMS row
		// contributes Knot 0 (see FleetCargoCapacity's same guard).
		if row := cms.Ship[item.No]; row != nil {
			sumKnot += int64(row.Knot)
		}
		count++
	}
	if count == 0 {
		return 0
	}
	avgKnot := float64(sumKnot) / float64(count)
	return avgKnot * float64(cms.FleetSpeedPerKnot)
}
