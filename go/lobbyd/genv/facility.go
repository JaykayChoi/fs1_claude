package genv

import (
	"encoding/json"
	"fs1/cms"
	"fs1/common/zapper"
	"time"
)

// FFacilityItem is the in-memory representation of one row of the facilities
// table. Mirrors the `facilities` DB schema field-for-field.
type FFacilityItem struct {
	Id           cms.FFacilityId
	No           cms.FFacilityNo
	State        cms.EFacilityState
	ProductionNo cms.FProductionNo
	// ProducedProductionNo is the recipe (a production_no value, NOT an item_no) that
	// the accumulated ProducedCount output belongs to. It is STICKY: it survives
	// ProductionNo → 0 (material-exhaust stop, Keep) so getProducedItems can still
	// grant the right products after the active recipe has stopped. Set together
	// with ProductionNo on changeProduction; resynced to ProductionNo (or cleared to
	// 0) on getProducedItems; cleared to 0 on Keep.
	ProducedProductionNo cms.FProductionNo
	ProducedCount        int32
	ProducingStartTime   time.Time // zero value == DB NULL (facility is not producing)
	AssignedCrewNo       cms.FCrewNo
	PosX                 int32
	PosY                 int32
	Direction            int32 // facility orientation: 0 = default, 1 = flipped (client sprite flipX)

	// Opt is the JSON blob persisted in the facilities.opt column and is the
	// source of truth for all per-instance facility opt state. Assign it ONLY
	// through SetOpt so the derived caches below stay consistent.
	Opt string

	// storageLevel is the parsed `level` field from Opt, cached so reads do not
	// re-parse JSON on every access. Valid only for storage-type facilities; 0
	// for non-storage facilities or any blank/malformed/missing-key Opt. Kept in
	// sync by SetOpt — never set it directly.
	storageLevel int
}

// SetOpt assigns the facility's opt JSON and refreshes the derived caches.
// Every site that assigns or loads Opt (DB load, buy, future level-up / cheat)
// MUST go through this setter so a parsed cache like storageLevel can never
// drift from the Opt source of truth. Malformed or empty JSON is tolerated: the
// cache simply falls back to 0 rather than panicking.
func (this *FFacilityItem) SetOpt(opt string) {
	this.Opt = opt

	// Parse defensively. A blank string, malformed JSON, or an object missing
	// the "level" key all leave parsed.Level at its zero value (0), which is the
	// intended "not a leveled storage" result. A bad blob must never crash a
	// load or a write path — but a NON-EMPTY malformed blob is logged: for a
	// storage facility it silently becomes level 0 (capacity 0, every Goods
	// grant blocked) with no other diagnostic, so the warn is the only
	// breadcrumb ops gets. A blank string stays silent ("unset" semantics; it
	// cannot occur from the DB, whose opt column is NOT NULL DEFAULT '{}').
	var parsed struct {
		Level int `json:"level"`
	}
	if err := json.Unmarshal([]byte(opt), &parsed); err != nil {
		if opt != "" {
			zapper.Warn("Malformed facility opt JSON — storage level falls back to 0",
				"FacilityId", int64(this.Id), "FacilityNo", int(this.No), "Opt", opt)
		}
		this.storageLevel = 0
		return
	}
	this.storageLevel = parsed.Level
}

// StorageLevel returns the cached storage upgrade level parsed from Opt.
// Returns 0 for non-storage facilities or any blank/malformed/missing-key Opt.
func (this *FFacilityItem) StorageLevel() int {
	return this.storageLevel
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
