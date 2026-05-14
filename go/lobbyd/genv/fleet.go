package genv

import (
	"fs1/cms"
	"time"
)

// FFleetItem mirrors one row of the `fleets` table. Fleets are keyed by
// (user_id, fleet_idx) — there is no per-row instance id like facility_id.
type FFleetItem struct {
	Idx            cms.FDefaultFleetNo
	PosX           int32
	PosY           int32
	TargetPosX     int32
	TargetPosY     int32
	MoveStartTime  time.Time // zero == DB NULL (fleet is not moving)
}

// FFleetIdxMap indexes fleet items by their fleet_idx (== CMS DefaultFleet no).
type FFleetIdxMap map[cms.FDefaultFleetNo]*FFleetItem

// FFleet is the per-user fleet collection held in the session store.
// Mirrors FFacility's role for facilities.
type FFleet struct {
	MapByIdx FFleetIdxMap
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
