package main

import (
	"fmt"
	"fs1/cms"
	"fs1/common/color"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfacility"
	"fs1/lobbyd/world/wfleet"
	"fs1/proto/l2c"
	"fs1/serr"
	"slices"
	"testing"

	"fs1/botm/kaiju"
)

// Crew-assignment re-homing test matrix (plan ship-crew-assign-impl Phase 5.1).
//
// crews.assigned_id (+ ship_cabin_idx) is the single persisted source of truth;
// facility/ship assignment views are derived. ship_cabin_idx is 1-BASED — cabin 1
// is the CAPTAIN's cabin (crew_nos[i] → i+1).
//
// CMS data constraints (current Crew.csv: crew 1 = Ship-type, crew 2 =
// Facility-type; one DefaultShip): cases needing a second facility-type crew
// (occupied-target displacement) or a 4+ crew roster (MaxAssignableCrew=3
// overflow) cannot be exercised against this data and are skipped with a note —
// extend when CMS data grows. (A facility-type crew may work any facility.)

// findCrewByAssignType returns the first CMS crew of the given assign type, or
// nil when the data has none.
func findCrewByAssignType(t cms.ECrewAssignType) *cms.FCrewRow {
	for _, row := range cms.CrewArr {
		if row.CrewAssignType == t {
			return row
		}
	}
	return nil
}

// grantCrew ensures the bot owns the crew. The default-item seed already grants
// the starter crews (a crew-type DEFAULT item routes into the crews table), so a
// fresh account usually owns both CMS crews already — cheating again would trip
// the item MaxAmount cap (ItemLimitExceeded). Only cheat when missing. NOTE: a
// cheated crew lands in DB only (the item pipeline does not mirror into the
// session's in-memory crew store) — callers re-login (clone) before assigning.
func grantCrew(k *kaiju.FKaiju, row *cms.FCrewRow) error {
	if crew := k.GetCrew(); crew != nil {
		if _, ok := crew.Map[row.No]; ok {
			return nil // already owned via the default-item seed
		}
	}
	k.CheatItem(row.ItemNo, 1)
	if k.GetLastErr() != nil {
		return fmt.Errorf("cheat crew item %d failed: %v", row.ItemNo, k.GetLastErr())
	}
	return nil
}

// newRawDevClone logs a FRESH session into the existing bot's account WITHOUT
// running the status sequence — the call-order tests drive the status calls
// themselves (in the new crew → facility → fleet order) to regression-lock that
// facility/fleet derive their views from the already-loaded crew store.
func newRawDevClone(exist *kaiju.FKaiju) (*kaiju.FKaiju, error) {
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.DevLogin(exist.DevAccount(), exist.DevPassword())
	if k.GetLastErr() != nil {
		return nil, fmt.Errorf("clone login failed: %v", k.GetLastErr())
	}
	return k, nil
}

// buyFreeMaterialFacility buys the first CMS facility whose per-type cap allows
// one more, cheating its materials first. Returns the new facility id.
func buyFacilityForAssign(t *testing.T, k *kaiju.FKaiju, skipNos []cms.FFacilityNo) cms.FFacilityId {
	t.Helper()

	var targetRow *cms.FFacilityRow
	for _, row := range cms.FacilityArr {
		if row.ItemNoRow == nil || slices.Contains(skipNos, row.No) {
			continue
		}
		currentCount := len(k.GetFacility().MapByFacilityNo[row.No])
		maxAmount := cms.GetItemMaxAmount(row.ItemNoRow)
		if err := cms.CanIncItemAmount(currentCount, 1, maxAmount); err == nil {
			targetRow = row
			break
		}
	}
	if targetRow == nil {
		t.Skip("no buyable facility found in CMS")
	}

	// Cheat materials (amount defaults to 1 when MaterialItemAmounts is shorter
	// — the buy.go rule).
	for i, matItemNo := range targetRow.MaterialItemNos {
		amount := 1
		if i < len(targetRow.MaterialItemAmounts) {
			amount = int(targetRow.MaterialItemAmounts[i])
		}
		if amount <= 0 {
			continue
		}
		k.CheatItem(matItemNo, amount)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("cheat material %d failed: %v"), matItemNo, k.GetLastErr())
		}
	}

	k.ReqFacilityBuy(targetRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/buy %d failed: %v"), targetRow.No, k.GetLastErr())
	}
	buyPacket, ok := k.LastL2cPacket().(*l2c.FFacilityBuy)
	if !ok {
		t.Fatal(color.Red("last packet is not FFacilityBuy"))
	}
	return buyPacket.Facility.Id
}

// loadCrewRow reads one crews row straight from DB — the persistence assert
// (relog-equivalent: what any future session will reconstruct from).
func loadCrewRow(t *testing.T, userId cms.FUserId, no cms.FCrewNo) *genv.FCrewItem {
	t.Helper()
	crew, err := wdb.LoadCrew(userId)
	if err != nil {
		t.Fatalf(color.Red("LoadCrew failed: %v"), err)
	}
	item, ok := crew.Map[no]
	if !ok {
		t.Fatalf(color.Red("crew %d not found in DB"), no)
	}
	return item
}

func TestGiveDefaultShips(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	ships := k.GetShips()
	if ships == nil {
		t.Fatal(color.Red("ship store is nil after fleet/status"))
	}
	if ships.Count() != len(cms.DefaultShipArr) {
		t.Fatalf(color.Red("ship count mismatch: got %d, want %d"),
			ships.Count(), len(cms.DefaultShipArr))
	}

	// Every seeded ship mirrors a CMS DefaultShip row (ship_no + fleet_idx) with
	// a minted non-zero ship_id and an EMPTY roster (no crew assignment at
	// signup — default_ship.assigned_crew_nos was deliberately removed).
	for _, item := range ships.MapById {
		if item.Id == 0 {
			t.Fatal(color.Red("seeded ship has zero ship_id"))
		}
		// Each seeded ship mirrors a DefaultShip row, keyed by (ship_no, fleet_idx,
		// fleet_formation_idx). Its derived roster must match that row's assigned_crew_no
		// (0 = crew-less; non-zero = exactly that crew at cabin 1, placed by giveDefaultShips).
		var ds *cms.FDefaultShipRow
		for _, d := range cms.DefaultShipArr {
			if d.ShipNo == item.No && d.FleetIdx == item.FleetIdx &&
				d.FleetFormationIdx == item.FleetFormationIdx {
				ds = d
				break
			}
		}
		if ds == nil {
			t.Fatalf(color.Red("ship (no=%d fleet_idx=%d formation=%d) matches no DefaultShip row"),
				item.No, item.FleetIdx, item.FleetFormationIdx)
		}
		if ds.AssignedCrewNo == 0 {
			if len(item.AssignedCrewNos) != 0 {
				t.Fatalf(color.Red("ship %d has no assigned_crew_no but roster is %v"),
					item.Id, item.AssignedCrewNos)
			}
		} else if len(item.AssignedCrewNos) != 1 || item.AssignedCrewNos[0] != ds.AssignedCrewNo {
			t.Fatalf(color.Red("ship %d roster must be [%d] (DefaultShip.assigned_crew_no), got %v"),
				item.Id, ds.AssignedCrewNo, item.AssignedCrewNos)
		}
	}

	// Idempotency: a re-login on the SAME account must not re-seed (the
	// bIsUserCreated gate + the CountShips>0 guard).
	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if k2.GetShips().Count() != len(cms.DefaultShipArr) {
		t.Fatalf(color.Red("relogin duplicated ships: got %d, want %d"),
			k2.GetShips().Count(), len(cms.DefaultShipArr))
	}

	count, err := wdb.CountShips(k.UserId())
	if err != nil {
		t.Fatalf(color.Red("CountShips failed: %v"), err)
	}
	if count != len(cms.DefaultShipArr) {
		t.Fatalf(color.Red("DB ship rows: got %d, want %d"), count, len(cms.DefaultShipArr))
	}
}

func TestFacilityAssignCrew(t *testing.T) {
	shipCrew := findCrewByAssignType(cms.CrewAssignTypeShip)
	facilityCrew := findCrewByAssignType(cms.CrewAssignTypeFacility)
	if facilityCrew == nil {
		t.Skip("no facility-type crew in CMS")
	}

	k0, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k0)
	}

	// Grant the crews, then CLONE — the item pipeline writes the crews row to DB
	// only, so a fresh session is needed for the crew store to contain it.
	if err := grantCrew(k0, facilityCrew); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if shipCrew != nil {
		if err := grantCrew(k0, shipCrew); err != nil {
			t.Fatalf(color.Red("%v"), err)
		}
	}
	k, err := prepareDevCloneToPlay(k0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	// Two facilities so the auto-move (A → B) case carries BOTH in the response.
	facilityA := buyFacilityForAssign(t, k, nil)
	rowANo := k.GetFacility().MapByFacilityId[facilityA].No
	facilityB := buyFacilityForAssign(t, k, []cms.FFacilityNo{rowANo})

	crewNo := facilityCrew.No

	// (1) Happy path — a facility-type crew may be assigned to any facility.
	k.ReqFacilityAssignCrew(facilityA, crewNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/assignCrew failed: %v"), k.GetLastErr())
	}
	packet, ok := k.LastL2cPacket().(*l2c.FFacilityAssignCrew)
	if !ok {
		t.Fatal(color.Red("last packet is not FFacilityAssignCrew"))
	}
	if len(packet.Crews) != 1 || packet.Crews[0].No != crewNo ||
		cms.FFacilityId(packet.Crews[0].AssignedId) != facilityA {
		t.Fatalf(color.Red("assign response crews wrong: %+v"), packet.Crews)
	}
	foundA := false
	for _, f := range packet.Facilities {
		if f.Id == facilityA && f.AssignedCrewNo == crewNo {
			foundA = true
		}
	}
	if !foundA {
		t.Fatalf(color.Red("response facilities missing target with derived crew: %+v"),
			packet.Facilities)
	}
	// Persistence: assigned_id == facility_id, ship_cabin_idx stays 0 for a
	// facility assignment.
	dbCrew := loadCrewRow(t, k.UserId(), crewNo)
	if cms.FFacilityId(dbCrew.AssignedId) != facilityA || dbCrew.ShipCabinIdx != 0 {
		t.Fatalf(color.Red("DB crew row wrong after assign: assigned_id=%d cabin=%d"),
			dbCrew.AssignedId, dbCrew.ShipCabinIdx)
	}

	// (2) Auto-move A → B: declarative last-write-wins pulls the crew off A;
	// the response carries BOTH facilities (B with the crew, A cleared).
	k.ReqFacilityAssignCrew(facilityB, crewNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/assignCrew move failed: %v"), k.GetLastErr())
	}
	packet = k.LastL2cPacket().(*l2c.FFacilityAssignCrew)
	if len(packet.Facilities) != 2 {
		t.Fatalf(color.Red("auto-move response must carry both facilities, got %d"),
			len(packet.Facilities))
	}
	var gotA, gotB bool
	for _, f := range packet.Facilities {
		switch f.Id {
		case facilityA:
			gotA = true
			if f.AssignedCrewNo != 0 {
				t.Fatalf(color.Red("facility A should be cleared, got crew %d"), f.AssignedCrewNo)
			}
		case facilityB:
			gotB = true
			if f.AssignedCrewNo != crewNo {
				t.Fatalf(color.Red("facility B should hold crew %d, got %d"), crewNo, f.AssignedCrewNo)
			}
		}
	}
	if !gotA || !gotB {
		t.Fatal(color.Red("auto-move response missing A or B"))
	}

	// (3) Unassign via crew_no = 0.
	k.ReqFacilityAssignCrew(facilityB, 0)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/assignCrew unassign failed: %v"), k.GetLastErr())
	}
	dbCrew = loadCrewRow(t, k.UserId(), crewNo)
	if dbCrew.AssignedId != 0 || dbCrew.ShipCabinIdx != 0 {
		t.Fatalf(color.Red("crew not unassigned in DB: assigned_id=%d cabin=%d"),
			dbCrew.AssignedId, dbCrew.ShipCabinIdx)
	}

	// (4) Rejects — same codes as the localbackend mirror asserts. An InvalidParam
	// reject CLOSES the session server-side (serr.ShouldClose →
	// LockedLogout(LogoutReasonHandler) in safeAuthRequired), so every reject
	// case runs on its own fresh clone session.
	expectAssignCrewReject(t, k, "unknown crew", func(kr *kaiju.FKaiju) {
		kr.ReqFacilityAssignCrew(facilityA, cms.FCrewNo(99999))
	})
	if shipCrew != nil { // CrewAssignType mismatch (ship crew on facility API)
		expectAssignCrewReject(t, k, "type mismatch", func(kr *kaiju.FKaiju) {
			kr.ReqFacilityAssignCrew(facilityA, shipCrew.No)
		})
	}
	expectAssignCrewReject(t, k, "unknown facility", func(kr *kaiju.FKaiju) {
		kr.ReqFacilityAssignCrew(cms.FFacilityId(123456789), crewNo)
	})
}

// expectAssignCrewReject runs one reject case on a FRESH clone session and
// asserts the server answered CodeInvalidParam. Needed because an InvalidParam
// error closes the session (serr.ShouldClose → LockedLogout), so chaining two
// reject cases on one session turns the second into a 401.
func expectAssignCrewReject(
	t *testing.T, base *kaiju.FKaiju, name string, send func(*kaiju.FKaiju)) {
	t.Helper()
	kr, err := prepareDevCloneToPlay(base)
	if err != nil {
		t.Fatalf(color.Red("%s: clone failed: %v"), name, err)
	}
	send(kr)
	if kr.GetLastSerr() != serr.CodeInvalidParam {
		t.Fatalf(color.Red("%s: want InvalidParam, got %v (err=%v)"),
			name, kr.GetLastSerr(), kr.GetLastErr())
	}
}

func TestFleetAssignCrew(t *testing.T) {
	shipCrew := findCrewByAssignType(cms.CrewAssignTypeShip)
	facilityCrew := findCrewByAssignType(cms.CrewAssignTypeFacility)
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
	if facilityCrew != nil {
		if err := grantCrew(k0, facilityCrew); err != nil {
			t.Fatalf(color.Red("%v"), err)
		}
	}

	// A SECOND ship row (CMS DefaultShip seeds only one) for the
	// pull-from-other-ship case. Direct DB insert alone is invisible to the
	// session: giveDefaultShips populated s.Store().Ship at signup, and the
	// per-account store cache (gCache.GetStore) hands a relogin that same
	// store back — so kick the live session AND drop its cached store, forcing
	// the next login to lazy-load ships from DB.
	secondShip := &genv.FShipItem{
		Id:       wfleet.GenShipId(),
		No:       cms.DefaultShipArr[0].ShipNo,
		FleetIdx: cms.DefaultShipArr[0].FleetIdx,
	}
	if err := wdb.SaveShips(k0.UserId(), []*genv.FShipItem{secondShip}); err != nil {
		t.Fatalf(color.Red("SaveShips failed: %v"), err)
	}
	if n, err := wdb.CountShips(k0.UserId()); err != nil || n != 2 {
		t.Fatalf(color.Red("DB should hold 2 ships after direct insert: n=%d err=%v"), n, err)
	}
	session.Kickout(k0.AccountId(), session.LogoutReasonDuplicate)
	session.RemoveCache(k0.AccountId())

	k, err := prepareDevCloneToPlay(k0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if k.GetShips().Count() != 2 {
		t.Fatalf(color.Red("want 2 ships after direct insert, got %d"), k.GetShips().Count())
	}
	var shipA, shipB cms.FShipId
	for id := range k.GetShips().MapById {
		if id == secondShip.Id {
			shipB = id
		} else {
			shipA = id
		}
	}

	crewNo := shipCrew.No

	// (1) Happy path: crew_nos[0] → CABIN 1 (1-BASED; cabin 1 = captain).
	k.ReqFleetAssignCrew(shipA, []cms.FCrewNo{crewNo})
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/assignCrew failed: %v"), k.GetLastErr())
	}
	packet, ok := k.LastL2cPacket().(*l2c.FFleetAssignCrew)
	if !ok {
		t.Fatal(color.Red("last packet is not FFleetAssignCrew"))
	}
	if len(packet.Crews) != 1 || cms.FShipId(packet.Crews[0].AssignedId) != shipA {
		t.Fatalf(color.Red("assign response crews wrong: %+v"), packet.Crews)
	}
	dbCrew := loadCrewRow(t, k.UserId(), crewNo)
	if cms.FShipId(dbCrew.AssignedId) != shipA {
		t.Fatalf(color.Red("DB assigned_id: got %d, want ship %d"), dbCrew.AssignedId, shipA)
	}
	if dbCrew.ShipCabinIdx != 1 {
		t.Fatalf(color.Red("crew_nos[0] must persist ship_cabin_idx 1 (1-BASED captain cabin), got %d"),
			dbCrew.ShipCabinIdx)
	}

	// (2) Pull-from-other-ship: assigning the same crew to ship B pulls it off
	// A; the response carries BOTH ships with their new rosters.
	k.ReqFleetAssignCrew(shipB, []cms.FCrewNo{crewNo})
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/assignCrew pull failed: %v"), k.GetLastErr())
	}
	packet = k.LastL2cPacket().(*l2c.FFleetAssignCrew)
	if len(packet.Ships) != 2 {
		t.Fatalf(color.Red("pull response must carry both ships, got %d"), len(packet.Ships))
	}
	for _, s := range packet.Ships {
		switch s.Id {
		case shipA:
			if len(s.AssignedCrewNos) != 0 {
				t.Fatalf(color.Red("ship A roster should be empty, got %v"), s.AssignedCrewNos)
			}
		case shipB:
			if len(s.AssignedCrewNos) != 1 || s.AssignedCrewNos[0] != crewNo {
				t.Fatalf(color.Red("ship B roster wrong: %v"), s.AssignedCrewNos)
			}
		}
	}

	// (3) Roster-order survival across a relog: reconstruct from the PERSISTED
	// rows into a brand-new store (a relogin through HTTP would get the SAME
	// in-memory store back from the session cache — gCache.GetStore — and mask
	// staleness, so go straight at what any future session rebuilds from: ships
	// rows + crews rows ordered by the 1-based ship_cabin_idx).
	freshStore := &genv.FStore{}
	loadedShips, err := wdb.LoadShips(k.UserId())
	if err != nil {
		t.Fatalf(color.Red("LoadShips failed: %v"), err)
	}
	freshStore.Fleet = genv.NewFleet()
	freshStore.Fleet.Ships = loadedShips
	// Crew loads BEFORE fleet in the new sweep; reconstruct that order here, then
	// derive the ship rosters from the loaded crew (the login sweep's fleet/status step).
	freshStore.Crew, err = wdb.LoadCrew(k.UserId())
	if err != nil {
		t.Fatalf(color.Red("LoadCrew failed: %v"), err)
	}
	wfleet.DeriveShipRosters(freshStore.Fleet, freshStore.Crew)
	reloaded := freshStore.Fleet.Ships.MapById[shipB]
	if reloaded == nil || len(reloaded.AssignedCrewNos) != 1 ||
		reloaded.AssignedCrewNos[0] != crewNo {
		t.Fatalf(color.Red("roster did not survive DB reconstruction: %+v"), reloaded)
	}

	// (4) Empty array clears the whole roster (declarative full replace).
	k.ReqFleetAssignCrew(shipB, []cms.FCrewNo{})
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/assignCrew clear failed: %v"), k.GetLastErr())
	}
	dbCrew = loadCrewRow(t, k.UserId(), crewNo)
	if dbCrew.AssignedId != 0 || dbCrew.ShipCabinIdx != 0 {
		t.Fatalf(color.Red("clear left crew assigned: assigned_id=%d cabin=%d"),
			dbCrew.AssignedId, dbCrew.ShipCabinIdx)
	}

	// (5) Rejects — each on a fresh clone (an InvalidParam closes the session;
	// see expectAssignCrewReject).
	expectAssignCrewReject(t, k, "duplicate crew_no", func(kr *kaiju.FKaiju) {
		kr.ReqFleetAssignCrew(shipA, []cms.FCrewNo{crewNo, crewNo})
	})
	expectAssignCrewReject(t, k, "unknown crew", func(kr *kaiju.FKaiju) {
		kr.ReqFleetAssignCrew(shipA, []cms.FCrewNo{99999})
	})
	if facilityCrew != nil { // CrewAssignType mismatch (facility crew on fleet API)
		expectAssignCrewReject(t, k, "type mismatch", func(kr *kaiju.FKaiju) {
			kr.ReqFleetAssignCrew(shipA, []cms.FCrewNo{facilityCrew.No})
		})
	}
	expectAssignCrewReject(t, k, "unknown ship", func(kr *kaiju.FKaiju) {
		kr.ReqFleetAssignCrew(cms.FShipId(123456789), []cms.FCrewNo{crewNo})
	})
	// NOTE: the len(crew_nos) > MaxAssignableCrew reject (cap 3 on ship_no 1)
	// needs 4 valid ship-type crews — untestable with current CMS data (one
	// ship-type crew); the duplicate check above covers the array validation
	// path. Add when more ship crews land in Crew.csv.
}

// TestAssignCrewCallOrder regression-locks the derived-field load-order
// contract: crew/status runs FIRST in the sweep (crew → facility → fleet), and
// facility/status / fleet/status each derive their own assignment view
// (facility AssignedCrewNo / ship roster) from that already-loaded crew store.
func TestAssignCrewCallOrder(t *testing.T) {
	shipCrew := findCrewByAssignType(cms.CrewAssignTypeShip)
	facilityCrew := findCrewByAssignType(cms.CrewAssignTypeFacility)
	if shipCrew == nil || facilityCrew == nil {
		t.Skip("needs one ship-type and one facility-type crew in CMS")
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
	if err := grantCrew(k0, facilityCrew); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	k, err := prepareDevCloneToPlay(k0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	// Establish assignments: facility crew → a bought facility; ship crew →
	// the default ship's cabin 1.
	facilityId := buyFacilityForAssign(t, k, nil)
	k.ReqFacilityAssignCrew(facilityId, facilityCrew.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("assign facility crew failed: %v"), k.GetLastErr())
	}
	var shipId cms.FShipId
	for id := range k.GetShips().MapById {
		shipId = id
		break
	}
	k.ReqFleetAssignCrew(shipId, []cms.FCrewNo{shipCrew.No})
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("assign ship crew failed: %v"), k.GetLastErr())
	}

	// Fresh session #1: crew/status THEN facility/status (the new sweep order).
	// facility/status derives AssignedCrewNo from the crew store loaded first.
	rawA, err := newRawDevClone(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	rawA.ReqCrewStatus()
	if rawA.GetLastErr() != nil {
		t.Fatalf(color.Red("crew/status failed: %v"), rawA.GetLastErr())
	}
	rawA.ReqFacilityStatus()
	if rawA.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/status failed: %v"), rawA.GetLastErr())
	}
	item, ok := rawA.GetFacility().MapByFacilityId[facilityId]
	if !ok || item.AssignedCrewNo != facilityCrew.No {
		t.Fatalf(color.Red("derived assigned_crew_no missing after crew→facility status: %+v"), item)
	}

	// Fresh session #2: crew/status THEN fleet/status.
	rawB, err := newRawDevClone(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	rawB.ReqCrewStatus()
	if rawB.GetLastErr() != nil {
		t.Fatalf(color.Red("crew/status failed: %v"), rawB.GetLastErr())
	}
	rawB.ReqFleetStatus()
	if rawB.GetLastErr() != nil {
		t.Fatalf(color.Red("fleet/status failed: %v"), rawB.GetLastErr())
	}
	ship := rawB.GetShips().MapById[shipId]
	if ship == nil || len(ship.AssignedCrewNos) != 1 || ship.AssignedCrewNos[0] != shipCrew.No {
		t.Fatalf(color.Red("derived assigned_crew_nos missing after crew→fleet status: %+v"), ship)
	}

	// The HTTP probes above can be satisfied by the per-account session-store
	// cache (gCache.GetStore hands a relogin its previous in-memory store) — so
	// ALSO regression-lock the derive split directly against what a future
	// session reconstructs from DB: crew loaded FIRST, then each domain derives
	// its own view from that crew store.
	facStore := &genv.FStore{}
	loadedFacility, err := wdb.LoadFacility(k.UserId())
	if err != nil {
		t.Fatalf(color.Red("LoadFacility failed: %v"), err)
	}
	facStore.Facility = loadedFacility
	facStore.Crew, err = wdb.LoadCrew(k.UserId())
	if err != nil {
		t.Fatalf(color.Red("LoadCrew failed: %v"), err)
	}
	wfacility.DeriveAssignedCrew(facStore.Facility, facStore.Crew)
	facItem, ok := facStore.Facility.MapByFacilityId[facilityId]
	if !ok || facItem.AssignedCrewNo != facilityCrew.No {
		t.Fatalf(color.Red("fresh-store facility derived field wrong: %+v"), facItem)
	}

	shipStore := &genv.FStore{}
	loadedShips, err := wdb.LoadShips(k.UserId())
	if err != nil {
		t.Fatalf(color.Red("LoadShips failed: %v"), err)
	}
	shipStore.Fleet = genv.NewFleet()
	shipStore.Fleet.Ships = loadedShips
	shipStore.Crew, err = wdb.LoadCrew(k.UserId())
	if err != nil {
		t.Fatalf(color.Red("LoadCrew failed: %v"), err)
	}
	wfleet.DeriveShipRosters(shipStore.Fleet, shipStore.Crew)
	shipItem := shipStore.Fleet.Ships.MapById[shipId]
	if shipItem == nil || len(shipItem.AssignedCrewNos) != 1 ||
		shipItem.AssignedCrewNos[0] != shipCrew.No {
		t.Fatalf(color.Red("fresh-store ship roster wrong: %+v"), shipItem)
	}
}

// TestFacilityKeepWhileAssigned locks the keep-interaction (architect F1): keep
// clears the kept facility's crew assignment ATOMICALLY (same DB batch), so no
// dangling crews.assigned_id survives — even though /crew/status never populated
// the session's crew store before the keep (the forced-rebuild contract).
func TestFacilityKeepWhileAssigned(t *testing.T) {
	facilityCrew := findCrewByAssignType(cms.CrewAssignTypeFacility)
	if facilityCrew == nil {
		t.Skip("no facility-type crew in CMS")
	}

	k0, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k0)
	}
	if err := grantCrew(k0, facilityCrew); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	k, err := prepareDevCloneToPlay(k0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	// Buy a keepable + movable facility (keep gates on IsKeepable + Placed),
	// cheating its materials first. A candidate whose material is a GOODS item
	// trips the storage-capacity gate on a storage-less fresh account
	// (StorageCapacityExceeded) — e.g. the Storage facility itself — so iterate
	// candidates and fall through to the next on a cheat reject. The cheat
	// reject closes the session (serr.ShouldClose), so re-clone per candidate.
	var facilityId cms.FFacilityId
	for _, row := range cms.FacilityArr {
		if !row.IsKeepable || !row.IsMovable || row.ItemNoRow == nil {
			continue
		}
		materialsOk := true
		for i, matItemNo := range row.MaterialItemNos {
			amount := 1
			if i < len(row.MaterialItemAmounts) {
				amount = int(row.MaterialItemAmounts[i])
			}
			if amount <= 0 {
				continue
			}
			k.CheatItem(matItemNo, amount)
			if k.GetLastErr() != nil {
				materialsOk = false
				break
			}
		}
		if !materialsOk {
			// The failed cheat closed the session — fresh clone for the next try.
			k, err = prepareDevCloneToPlay(k0)
			if err != nil {
				t.Fatalf(color.Red("re-clone failed: %v"), err)
			}
			continue
		}
		k.ReqFacilityBuy(row.No)
		if k.GetLastErr() != nil {
			k, err = prepareDevCloneToPlay(k0)
			if err != nil {
				t.Fatalf(color.Red("re-clone failed: %v"), err)
			}
			continue
		}
		facilityId = k.LastL2cPacket().(*l2c.FFacilityBuy).Facility.Id
		break
	}
	if facilityId == 0 {
		t.Skip("no keepable+movable facility buyable with cheatable materials in CMS")
	}

	k.ReqFacilityMove(facilityId, 5, 5, 0) // Inventory → Placed
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("place failed: %v"), k.GetLastErr())
	}
	k.ReqFacilityAssignCrew(facilityId, facilityCrew.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("assign failed: %v"), k.GetLastErr())
	}

	// Keep from a FRESH session, running the sweep in its new order
	// (crew → facility): crew/status loads the crew store, facility/status then
	// derives AssignedCrewNo, and keep clears the assignment atomically.
	rawK, err := newRawDevClone(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	rawK.ReqCrewStatus() // load crew first so facility/status can derive AssignedCrewNo
	if rawK.GetLastErr() != nil {
		t.Fatalf(color.Red("crew/status failed: %v"), rawK.GetLastErr())
	}
	rawK.ReqFacilityStatus() // keep requires the facility store (InvalidState otherwise)
	if rawK.GetLastErr() != nil {
		t.Fatalf(color.Red("facility/status failed: %v"), rawK.GetLastErr())
	}
	rawK.ReqFacilityKeep(facilityId)
	if rawK.GetLastErr() != nil {
		t.Fatalf(color.Red("keep failed: %v"), rawK.GetLastErr())
	}

	// The crews row must be fully cleared (0/0) — no dangling assigned_id that a
	// later facility-consume (item Dec DELETE) would orphan.
	dbCrew := loadCrewRow(t, k.UserId(), facilityCrew.No)
	if dbCrew.AssignedId != 0 || dbCrew.ShipCabinIdx != 0 {
		t.Fatalf(color.Red("keep left dangling assignment: assigned_id=%d cabin=%d"),
			dbCrew.AssignedId, dbCrew.ShipCabinIdx)
	}

	// The kept facility's derived view is cleared on the next status read.
	rawK.ReqFacilityStatus()
	item := rawK.GetFacility().MapByFacilityId[facilityId]
	if item == nil || item.AssignedCrewNo != 0 {
		t.Fatalf(color.Red("kept facility still shows a crew: %+v"), item)
	}
}
