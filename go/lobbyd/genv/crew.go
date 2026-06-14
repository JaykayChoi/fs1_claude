package genv

import "fs1/cms"

// FCrewItem is the in-memory representation of one row in the crews table.
//
// AssignedId/ShipCabinIdx are the SINGLE persisted source of truth for crew
// assignment. The entity-side views (FFacilityItem.AssignedCrewNo,
// FShipItem.AssignedCrewNos) are derived from these fields and never written
// to DB — see wfacility.DeriveAssignedCrew / wfleet.DeriveShipRosters.
type FCrewItem struct {
	No cms.FCrewNo

	// AssignedId holds the INSTANCE id of the entity this crew is assigned to:
	// a facility_id or a ship_id, discriminated by the CMS crew row's
	// crew_assign_type. 0 = unassigned. Typed cms.FUi64Id — same uint64 width
	// as FFacilityId/FShipId (distinct wrapper types; convert at comparison
	// sites). facility_id and ship_id are minted from separate sqflake
	// namespaces and could theoretically collide across tables; the
	// crew_assign_type partition is what disambiguates the namespace.
	AssignedId cms.FUi64Id

	// ShipCabinIdx is the 1-BASED cabin slot for ship-assigned crews:
	// cabin 1 = the captain's cabin (fleet/assignCrew maps crew_nos[i] →
	// ship_cabin_idx i+1). 0 = not on any ship (facility-assigned or
	// unassigned). A ship's ordered roster is reconstructed as its crews
	// sorted by ShipCabinIdx ASC.
	ShipCabinIdx int8
}

// FCrewNoMap indexes crew items by crew_no.
type FCrewNoMap map[cms.FCrewNo]*FCrewItem

// FCrew is the per-user crew collection held in the session store.
// Mirrors FFacility's role but for the crews table (PK: user_id, crew_no).
type FCrew struct {
	Map FCrewNoMap
}

// NewCrew constructs an empty crew collection.
func NewCrew() *FCrew {
	return &FCrew{
		Map: make(FCrewNoMap),
	}
}

// Add registers a crew item.
func (this *FCrew) Add(item *FCrewItem) {
	this.Map[item.No] = item
}

// Remove drops a crew item by crew_no. Safe if the no is missing.
func (this *FCrew) Remove(no cms.FCrewNo) {
	delete(this.Map, no)
}

// Count returns the number of crew items in the collection.
func (this *FCrew) Count() int {
	return len(this.Map)
}
