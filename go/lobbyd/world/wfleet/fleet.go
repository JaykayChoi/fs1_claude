package wfleet

import (
	"fs1/cms"
	"fs1/common/sqflake"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
	"slices"
	"time"
)

// gShipIdGen mints unique ship_id values. Ships are owned by the fleet domain
// (a fleet is composed of ships), so the ship id generator lives here in wfleet
// rather than in a standalone ship package.
var gShipIdGen *sqflake.FGen

// Init sets up the sqflake id generator for ship_id. Must be called from
// world.Init after gconf.SqflakeNodeId is populated. Mirrors wfacility.Init.
func Init() {
	gShipIdGen = sqflake.NewGen(gconf.SqflakeNodeId)
}

// GenShipId produces a new unique ship id via sqflake, in a dedicated ship
// namespace. Mirrors wfacility.GenId() for facilities.
func GenShipId() cms.FShipId {
	return cms.FShipId(gShipIdGen.Next())
}

// ToProtoShips serializes the user's whole ship collection for the wire. The result is
// sorted by (fleet_idx, fleet_formation_idx, id) so the order is DETERMINISTIC — iterating
// the ship map alone is random per Go's map semantics, which would reshuffle the client's
// fleet grid every login. Sorting on the persisted formation position gives a stable,
// meaningful order (front slots first) that the client renders slot-by-slot.
func ToProtoShips(ship *genv.FShip) []co.FShip {
	items := make([]*genv.FShipItem, 0, ship.Count())
	for _, item := range ship.MapById {
		items = append(items, item)
	}
	slices.SortFunc(items, func(a, b *genv.FShipItem) int {
		if a.FleetIdx != b.FleetIdx {
			return int(a.FleetIdx - b.FleetIdx)
		}
		if a.FleetFormationIdx != b.FleetFormationIdx {
			return int(a.FleetFormationIdx - b.FleetFormationIdx)
		}
		// ship_id is a large sqflake value — compare directly (a subtraction could overflow int).
		if a.Id < b.Id {
			return -1
		}
		if a.Id > b.Id {
			return 1
		}
		return 0
	})
	result := make([]co.FShip, 0, len(items))
	for _, item := range items {
		result = append(result, ToProtoShip(item))
	}
	return result
}

// ToProtoShip serializes one ship. AssignedCrewNos is copied (not aliased) so
// a later in-memory derive cannot mutate a response already being encoded.
// The slice is already cabin-ordered (1-based, first = captain) by
// wfleet.DeriveShipRosters — every emission site runs it first.
func ToProtoShip(s *genv.FShipItem) co.FShip {
	return co.FShip{
		Id:                s.Id,
		No:                s.No,
		FleetIdx:          s.FleetIdx,
		FleetFormationIdx: s.FleetFormationIdx,
		AssignedCrewNos:   slices.Clone(s.AssignedCrewNos),
	}
}

// ToProtoFleets serializes the user's fleet collection for the wire. `now` is
// the clock instant supplied by the caller — the route handler reads its own
// test-overridable clock seam (fleet.SetNowFn) and threads the value in here,
// so eta computation stays controllable from tests without this package owning
// a clock of its own.
func ToProtoFleets(fleet *genv.FFleet, now time.Time) []co.FFleet {
	result := make([]co.FFleet, 0, fleet.Count())
	for _, item := range fleet.MapByIdx {
		// fleet.Ships is the shared ship collection; each ToProtoFleet derives
		// the fleet's Speed from the ships whose FleetIdx == item.Idx.
		result = append(result, ToProtoFleet(item, fleet.Ships, now))
	}
	return result
}

// ToProtoFleet serializes one fleet item for the wire. Stationary fleets
// short-circuit before any A* call (login-burst CPU spike defense per
// AC #17); moving fleets emit the leg-start position plus EtaArrivalUnix +
// WaypointCount. ToProtoFleet is READ-ONLY — it never writes to the DB or
// mutates the in-memory item.
//
// PosX/PosY carry the LEG-START (the stored item.PosX/PosY), NOT the
// elapsed-interpolated "current" position. This is deliberate and is the
// contract the client's FleetMovementCalculator depends on: the client
// reconstructs the live position itself as
//
//	currentPos = legStart + (now - MoveStartUnixSec) * speed   (walked along A*)
//
// so it MUST receive the leg-start paired with the leg-start MoveStartUnixSec.
// Sending the interpolated current position while still sending the
// leg-start MoveStartUnixSec is internally inconsistent — the client would apply
// the elapsed offset a second time and double-count the distance (the ship
// renders far ahead of its true position on any status snapshot consumed
// after a relogin / scene re-entry), and its A* from the current position
// yields a shorter waypoint list than this leg-origin WaypointCount, so the
// divergence check (ShouldFallback) false-fires every time. Emitting the
// leg-start keeps PosX, MoveStartUnixSec and EtaArrivalUnixSec all anchored to the
// same instant; the client (and the localbackend LocalFleetBackend, which
// already emits the leg-start) then derive an identical current position.
// EtaArrivalUnix and WaypointCount are themselves leg-origin quantities, so
// this also makes the whole wire snapshot self-consistent.
//
// The leg-start itself is seeded by handleTarget, which sets item.PosX/Y =
// round(ExpectedPosition(priorLeg)) — the PRIOR leg's interpolated current
// position becomes the NEW leg's fixed origin (committed to DB). So "emit the
// leg-start, never an interpolated value" is a property of this READ path;
// deriving a leg-start from interpolation at retarget time is correct and
// separate. The emitted item.PosX/Y is on-sea at every call site: handleStatus
// runs MaybeRepairStuckPosition before serializing, and the target/arrive
// paths set it to an already-snapped ExpectedPosition / arrival tile. Even a
// raw pre-snap value would be harmless — client and server both snap
// deterministically (TrySnapToNavigable, radius 20) before pathing.
//
// WaypointCount carries len(path) from the server's A* full leg result.
// Clients compare it against their local A* len(path) as a corridor-
// divergence signal — two paths with identical eta_arrival_unix_sec can still
// have different waypoint counts when the cardinal/diagonal step ratio
// differs (e.g., 100 cardinal steps vs 71 diagonal steps both produce
// ≈100 tiles of distance). Any mismatch triggers a client-side
// /fleet/path fetch for an authoritative override.
//
// `ships` is the user's whole ship collection (FFleet.Ships); the fleet's Speed
// is derived from the members whose FleetIdx == f.Idx (f.Speed needs the roster
// because the FFleetItem row carries no ship data). A stationary fleet still
// reports its Speed so the client can show it and pre-seed the next leg's ETA.
func ToProtoFleet(f *genv.FFleetItem, ships *genv.FShip, now time.Time) co.FFleet {
	// Stationary short-circuit per AC #17. WaypointCount=0 because the
	// path is empty for a stationary fleet.
	if (f.PosX == f.TargetPosX && f.PosY == f.TargetPosY) || f.MoveStartTime.IsZero() {
		return co.FFleet{
			No:                f.Idx,
			PosX:              f.PosX,
			PosY:              f.PosY,
			TargetPosX:        f.TargetPosX,
			TargetPosY:        f.TargetPosY,
			MoveStartUnixSec:  cms.FI64Id(0),
			EtaArrivalUnixSec: cms.FI64Id(0),
			Speed:             f.Speed(ships),
			WaypointCount:     0,
			Cargos:            toProtoFleetCargos(f.Cargo),
		}
	}

	tilemap := genv.GOceanTilemap
	speed := f.Speed(ships)

	etaUnixSec := genv.EtaArrivalUnix(f, now, speed, tilemap)

	// Waypoint count for the cross-validation discrimination signal.
	// GetOrComputePath returns the same A* result EtaArrivalUnix just
	// consumed — no extra A* on this read path. A nil path (unreachable
	// goal) yields waypointCount=0, which is the same value the stationary
	// short-circuit emits; the client treats 0 as "no count to compare
	// against" so the eta-only check applies.
	_, _, path := f.GetOrComputePath(tilemap)
	waypointCount := int32(len(path))

	return co.FFleet{
		No: f.Idx,
		// Leg-start, NOT the interpolated current position — see the
		// function doc. The client derives the live position from this +
		// MoveStartUnixSec + elapsed.
		PosX:              f.PosX,
		PosY:              f.PosY,
		TargetPosX:        f.TargetPosX,
		TargetPosY:        f.TargetPosY,
		MoveStartUnixSec:  cms.FI64Id(f.MoveStartTime.Unix()),
		EtaArrivalUnixSec: cms.FI64Id(etaUnixSec),
		Speed:             speed,
		WaypointCount:     waypointCount,
		Cargos:            toProtoFleetCargos(f.Cargo),
	}
}

// toProtoFleetCargos maps genv cargo slots to their wire representation.
// An empty or nil slice returns nil (the proto field is omitted rather than
// sending an empty array, keeping packet size down for cargo-free fleets).
func toProtoFleetCargos(cargo []genv.FFleetCargo) []co.FFleetCargo {
	if len(cargo) == 0 {
		return nil
	}
	result := make([]co.FFleetCargo, len(cargo))
	for i, c := range cargo {
		result[i] = co.FFleetCargo{
			ItemNo:      c.ItemNo,
			Amount:      c.Amount,
			AverageCost: c.AverageCost,
		}
	}
	return result
}
