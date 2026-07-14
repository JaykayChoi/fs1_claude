package genv

// DB-free unit tests for the per-fleet CMS-derived aggregates FShip.FleetCargoCapacity
// and FShip.FleetSpeed. These pin the LOCKED formulas:
//   - cargo capacity = Σ member CargoCapacity (empty fleet → 0)
//   - speed (tiles/sec) = avg(member Knot) × cms.FleetSpeedPerKnot (empty / all-zero → 0)
// "member" == ships whose FleetIdx == the fleet idx; dock ships (FleetIdx 0) excluded.
//
// cms.Ship is empty in the genv unit-test binary (TestMain does not load CMS), so the
// rows the aggregates read are injected directly and removed on cleanup — no DB, no CSV.

import (
	"fs1/cms"
	"math"
	"testing"
)

// tShipNo* are CMS ship_no keys injected into cms.Ship for these tests only.
const (
	tShipNoA cms.FShipNo = 90001 // Knot 10, CargoCapacity 100
	tShipNoB cms.FShipNo = 90002 // Knot 20, CargoCapacity 250
	tShipNoZ cms.FShipNo = 90003 // Knot 0,  CargoCapacity 0 (all-zero roster case)
)

// installTestShipRows injects the ship CMS rows the aggregate tests read and returns a
// cleanup that removes them, so the package-global cms.Ship is left as found.
func installTestShipRows(t *testing.T) {
	t.Helper()
	cms.Ship[tShipNoA] = &cms.FShipRow{No: tShipNoA, Knot: 10, CargoCapacity: 100}
	cms.Ship[tShipNoB] = &cms.FShipRow{No: tShipNoB, Knot: 20, CargoCapacity: 250}
	cms.Ship[tShipNoZ] = &cms.FShipRow{No: tShipNoZ, Knot: 0, CargoCapacity: 0}
	t.Cleanup(func() {
		delete(cms.Ship, tShipNoA)
		delete(cms.Ship, tShipNoB)
		delete(cms.Ship, tShipNoZ)
	})
}

// shipWith builds an FShip populated with the given (ship_no, fleet_idx) members.
func shipWith(members ...struct {
	No       cms.FShipNo
	FleetIdx int32
}) *FShip {
	s := NewShip()
	var id cms.FShipId = 1
	for _, m := range members {
		s.Add(&FShipItem{Id: id, No: m.No, FleetIdx: m.FleetIdx})
		id++
	}
	return s
}

type tShipMember = struct {
	No       cms.FShipNo
	FleetIdx int32
}

func TestFleetCargoCapacity(t *testing.T) {
	installTestShipRows(t)

	ships := shipWith(
		tShipMember{tShipNoA, 1}, // fleet 1: 100
		tShipMember{tShipNoB, 1}, // fleet 1: 250  → fleet 1 total 350
		tShipMember{tShipNoA, 2}, // fleet 2: 100
		tShipMember{tShipNoA, 0}, // dock (fleet 0) — excluded from every fleet
	)

	if got := ships.FleetCargoCapacity(1); got != 350 {
		t.Errorf("fleet 1 cargo capacity = %d, want 350 (100+250)", got)
	}
	if got := ships.FleetCargoCapacity(2); got != 100 {
		t.Errorf("fleet 2 cargo capacity = %d, want 100", got)
	}
	// Empty fleet (no members with this idx) → 0, NOT a fallback.
	if got := ships.FleetCargoCapacity(3); got != 0 {
		t.Errorf("empty fleet cargo capacity = %d, want 0", got)
	}
	// nil receiver (Ships not loaded) → 0, no panic.
	var nilShips *FShip
	if got := nilShips.FleetCargoCapacity(1); got != 0 {
		t.Errorf("nil ships cargo capacity = %d, want 0", got)
	}
}

func TestFleetSpeed(t *testing.T) {
	installTestShipRows(t)

	const perKnot = float64(cms.FleetSpeedPerKnot) // 0.01875

	ships := shipWith(
		tShipMember{tShipNoA, 1}, // Knot 10
		tShipMember{tShipNoB, 1}, // Knot 20  → fleet 1 avg 15
		tShipMember{tShipNoA, 2}, // Knot 10  → fleet 2 avg 10
		tShipMember{tShipNoZ, 4}, // Knot 0   → fleet 4 avg 0
		tShipMember{tShipNoB, 0}, // dock — excluded
	)

	// avg(10,20)=15 × 0.01875 = 0.28125
	if got, want := ships.FleetSpeed(1), 15*perKnot; math.Abs(got-want) > 1e-9 {
		t.Errorf("fleet 1 speed = %v, want %v (avg 15 × %v)", got, want, perKnot)
	}
	// Single ship Knot 10 → 0.1875 (matches the default starter fleet's ship_no 1).
	if got, want := ships.FleetSpeed(2), 10*perKnot; math.Abs(got-want) > 1e-9 {
		t.Errorf("fleet 2 speed = %v, want %v", got, want)
	}
	// All-zero-Knot roster → 0.0 (avg 0 × factor), a member fleet that still cannot move.
	if got := ships.FleetSpeed(4); got != 0 {
		t.Errorf("all-zero-Knot fleet speed = %v, want 0", got)
	}
	// Empty fleet (no members) → 0.0, div-by-zero guarded.
	if got := ships.FleetSpeed(3); got != 0 {
		t.Errorf("empty fleet speed = %v, want 0", got)
	}
	// nil receiver → 0, no panic.
	var nilShips *FShip
	if got := nilShips.FleetSpeed(1); got != 0 {
		t.Errorf("nil ships speed = %v, want 0", got)
	}
}

// TestFFleetItemSpeedThreadsShips verifies FFleetItem.Speed delegates to the fleet's
// member ships (identified by Idx), so an empty fleet reports 0 and a stocked one
// reports the roster-derived speed.
func TestFFleetItemSpeedThreadsShips(t *testing.T) {
	installTestShipRows(t)

	ships := shipWith(tShipMember{tShipNoA, 1}) // fleet 1: Knot 10

	moving := &FFleetItem{Idx: 1}
	if got, want := moving.Speed(ships), 10*float64(cms.FleetSpeedPerKnot); math.Abs(got-want) > 1e-9 {
		t.Errorf("fleet 1 item speed = %v, want %v", got, want)
	}
	empty := &FFleetItem{Idx: 9}
	if got := empty.Speed(ships); got != 0 {
		t.Errorf("shipless fleet item speed = %v, want 0", got)
	}
}
