package main

import (
	"fs1/cms"
	"fs1/common/color"
	"fs1/lobbyd/wdb"
	"fs1/proto/l2c"
	"fs1/serr"
	"testing"

	"fs1/botm/kaiju"
)

// TestFleetChangeFleet exercises /secure/fleet/changeFleet — the atomic ship
// dock<->fleet move that also assigns/clears the ship's crew roster in ONE
// transaction. Mirrors the go handler (route/fleet/change_fleet.go) and its
// localbackend twin (LocalFleetBackend.ChangeFleetAsync).
//
// Reuses the crew_assign_test helpers (same package): findCrewByAssignType,
// grantCrew, loadCrewRow, expectAssignCrewReject.
func TestFleetChangeFleet(t *testing.T) {
	shipCrew := findCrewByAssignType(cms.CrewAssignTypeShip)
	if shipCrew == nil {
		t.Skip("no ship-type crew in CMS")
	}

	k0, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k0)
	}
	if err := grantCrew(k0, shipCrew); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	k, err := prepareDevCloneToPlay(k0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	// Clean slate: move EVERY seeded ship to the dock (fleet_idx 0) so fleet 1 is
	// empty and the first join lands in the always-open slot 1 (a level-1 account
	// only has slot 1 unlocked; slots 2..10 need level 5/10/…). Moving a dock ship
	// to the dock is a tolerated no-op. Snapshot the ids first (the request mutates
	// the ship map).
	var ids []cms.FShipId
	for id := range k.GetShips().MapById {
		ids = append(ids, id)
	}
	if len(ids) == 0 {
		t.Fatal(color.Red("no seeded ship to test with"))
	}
	for _, id := range ids {
		k.ReqFleetChangeFleet(0, 0, id, []cms.FCrewNo{})
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("changeFleet ship %d -> dock failed: %v"), id, k.GetLastErr())
		}
	}
	shipA := ids[0]
	crewNo := shipCrew.No

	// (1) dock -> fleet WITH a crew at formation slot 1 (the lowest empty slot; formation is
	// 1-based, slot 1 = formation 1): sets fleet_idx=1 + fleet_formation_idx=1 AND assigns the
	// roster atomically. The response carries the moved ship (fleet_idx 1, formation 1,
	// roster=[crew]) and the affected crew.
	k.ReqFleetChangeFleet(1, 1, shipA, []cms.FCrewNo{crewNo})
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("changeFleet dock->fleet failed: %v"), k.GetLastErr())
	}
	packet, ok := k.LastL2cPacket().(*l2c.FFleetChangeFleet)
	if !ok {
		t.Fatal(color.Red("last packet is not FFleetChangeFleet"))
	}
	if packet.Ship.Id != shipA || packet.Ship.FleetIdx != 1 || packet.Ship.FleetFormationIdx != 1 {
		t.Fatalf(color.Red("response ship wrong: id=%d fleet_idx=%d formation=%d (want %d/1/1)"),
			packet.Ship.Id, packet.Ship.FleetIdx, packet.Ship.FleetFormationIdx, shipA)
	}
	if len(packet.Ship.AssignedCrewNos) != 1 || packet.Ship.AssignedCrewNos[0] != crewNo {
		t.Fatalf(color.Red("response ship roster wrong: %v"), packet.Ship.AssignedCrewNos)
	}
	if len(packet.Crews) != 1 || packet.Crews[0].No != crewNo ||
		cms.FShipId(packet.Crews[0].AssignedId) != shipA {
		t.Fatalf(color.Red("response crews wrong: %+v"), packet.Crews)
	}
	// Atomicity: BOTH tables reflect the move (reconstructed straight from DB — what
	// any future session rebuilds): ships.fleet_idx = 1 AND crews.assigned_id =
	// shipA at the 1-based captain cabin.
	assertShip(t, k.UserId(), shipA, 1, 1)
	dbCrew := loadCrewRow(t, k.UserId(), crewNo)
	if cms.FShipId(dbCrew.AssignedId) != shipA || dbCrew.ShipCabinIdx != 1 {
		t.Fatalf(color.Red("DB crew not on ship cabin 1: assigned_id=%d cabin=%d"),
			dbCrew.AssignedId, dbCrew.ShipCabinIdx)
	}

	// (2) fleet -> dock: fleet_idx=0 clears the crew (no crew required). fleet_idx
	// AND the roster clear atomically.
	k.ReqFleetChangeFleet(0, 0, shipA, []cms.FCrewNo{})
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("changeFleet fleet->dock failed: %v"), k.GetLastErr())
	}
	packet = k.LastL2cPacket().(*l2c.FFleetChangeFleet)
	if packet.Ship.FleetIdx != 0 || packet.Ship.FleetFormationIdx != 0 ||
		len(packet.Ship.AssignedCrewNos) != 0 {
		t.Fatalf(color.Red("fleet->dock response ship wrong: fleet_idx=%d formation=%d roster=%v"),
			packet.Ship.FleetIdx, packet.Ship.FleetFormationIdx, packet.Ship.AssignedCrewNos)
	}
	assertShip(t, k.UserId(), shipA, 0, 0)
	dbCrew = loadCrewRow(t, k.UserId(), crewNo)
	if dbCrew.AssignedId != 0 || dbCrew.ShipCabinIdx != 0 {
		t.Fatalf(color.Red("fleet->dock left crew assigned: assigned_id=%d cabin=%d"),
			dbCrew.AssignedId, dbCrew.ShipCabinIdx)
	}

	// (3) Reject — a locked formation slot (a fresh account has only slot 0 unlocked, so
	// formation_idx 5 is beyond the unlocked slots). FleetSlotLocked is handle:toast (does
	// NOT close the session), so this runs inline on the same session.
	k.ReqFleetChangeFleet(1, 5, shipA, []cms.FCrewNo{crewNo})
	if k.GetLastSerr() != serr.CodeFleetSlotLocked {
		t.Fatalf(color.Red("locked formation slot: want FleetSlotLocked, got %v (err=%v)"),
			k.GetLastSerr(), k.GetLastErr())
	}

	// (4) Reject — joining a fleet with an EMPTY roster (fleet_idx>=1 needs >=1 crew).
	// Each reject runs on a fresh clone (an InvalidParam closes the session).
	expectAssignCrewReject(t, k, "empty crew join", func(kr *kaiju.FKaiju) {
		kr.ReqFleetChangeFleet(1, 1, shipA, []cms.FCrewNo{})
	})

	// (5) Reject — unknown ship id.
	expectAssignCrewReject(t, k, "unknown ship", func(kr *kaiju.FKaiju) {
		kr.ReqFleetChangeFleet(1, 1, cms.FShipId(123456789), []cms.FCrewNo{crewNo})
	})
}

// assertShip reconstructs the ships rows from DB and asserts the ship's persisted
// fleet_idx + fleet_formation_idx — the relog-equivalent atomicity check.
func assertShip(t *testing.T, userId cms.FUserId, shipId cms.FShipId, wantFleetIdx, wantFormationIdx int32) {
	t.Helper()
	ships, err := wdb.LoadShips(userId)
	if err != nil {
		t.Fatalf(color.Red("LoadShips failed: %v"), err)
	}
	s := ships.MapById[shipId]
	if s == nil {
		t.Fatalf(color.Red("ship %d not found in DB"), shipId)
	}
	if s.FleetIdx != wantFleetIdx || s.FleetFormationIdx != wantFormationIdx {
		t.Fatalf(color.Red("DB ship: fleet_idx=%d formation=%d, want %d/%d"),
			s.FleetIdx, s.FleetFormationIdx, wantFleetIdx, wantFormationIdx)
	}
}
