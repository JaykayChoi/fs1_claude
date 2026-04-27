package genv

import "fs1/cms"

// FCrewItem is the in-memory representation of one row in the crews table.
type FCrewItem struct {
	No cms.FCrewNo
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
