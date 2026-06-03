package genv

import (
	"fs1/cms"
	"time"
)

// FFacilityItem is the in-memory representation of one row of the facilities
// table. Mirrors the `facilities` DB schema field-for-field.
type FFacilityItem struct {
	Id                 cms.FFacilityId
	No                 cms.FFacilityNo
	State              cms.EFacilityState
	ProducingItemNo    cms.FItemNo
	ProducedCount      int32
	ProducingStartTime time.Time // zero value == DB NULL (facility is not producing)
	AssignedCrewNo     cms.FCrewNo
	PosX               int32
	PosY               int32
	Direction          int32 // facility orientation: 0 = default, 1 = flipped (client sprite flipX)
	Opt                string
}

// FFacilityIdMap indexes facility items by their unique instance id.
type FFacilityIdMap map[cms.FFacilityId]*FFacilityItem

// FFacilityNoMap indexes facility items by their CMS facility_no.
// Multiple facility instances can share the same facility_no (e.g. two barns),
// so the value is a slice.
type FFacilityNoMap map[cms.FFacilityNo][]*FFacilityItem

// FFacility is the per-user facility collection held in the session store.
// Mirrors FInven's role for items: it is the memory-side source of truth that
// all write APIs must keep in sync with the facilities DB table.
type FFacility struct {
	MapByFacilityId FFacilityIdMap
	MapByFacilityNo FFacilityNoMap
}

// NewFacility constructs an empty facility collection.
func NewFacility() *FFacility {
	return &FFacility{
		MapByFacilityId: make(FFacilityIdMap),
		MapByFacilityNo: make(FFacilityNoMap),
	}
}

// Add registers a facility item in both indices.
func (this *FFacility) Add(item *FFacilityItem) {
	this.MapByFacilityId[item.Id] = item
	this.MapByFacilityNo[item.No] = append(this.MapByFacilityNo[item.No], item)
}

// Remove drops a facility item from both indices. Safe if the id is missing.
func (this *FFacility) Remove(id cms.FFacilityId) {
	item, ok := this.MapByFacilityId[id]
	if !ok {
		return
	}
	delete(this.MapByFacilityId, id)
	// Filter the slice in-place.
	slice := this.MapByFacilityNo[item.No]
	filtered := slice[:0]
	for _, v := range slice {
		if v.Id != id {
			filtered = append(filtered, v)
		}
	}
	if len(filtered) == 0 {
		delete(this.MapByFacilityNo, item.No)
	} else {
		this.MapByFacilityNo[item.No] = filtered
	}
}

// Count returns the number of facility items in the collection.
func (this *FFacility) Count() int {
	return len(this.MapByFacilityId)
}
