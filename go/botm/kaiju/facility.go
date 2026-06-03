package kaiju

import (
	"encoding/json"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"time"
)

// facilityApplyItemDiff applies item deltas from a facility/buy response.
// Positive amount = gained, negative = consumed. Facility-type items are skipped
// (the new facility is added via this.store.Facility.Add separately).
func (this *FKaiju) facilityApplyItemDiff(items []co.FItem) {
	for i := range items {
		src := &items[i]
		row := cms.Item[src.No]
		if row == nil || cms.IsFacilityType(row.ItemType) {
			continue
		}
		ig := this.store.Inven.MapByItemNo[src.No]
		if ig == nil {
			continue
		}
		if sg := ig.ToStackItem(); sg != nil {
			sg.Amount += int(src.Amount)
		}
	}
}

func (this *FKaiju) GetFacility() *genv.FFacility {
	return this.store.Facility
}

func (this *FKaiju) ReqFacilityStatus() {
	this.request("/secure/facility/status", &c2l.FFacilityStatus{}, this.onFacilityStatus)
}

func (this *FKaiju) ReqFacilityPlace(facilityId cms.FFacilityId, posX, posY int32) {
	packet := &c2l.FFacilityPlace{
		FacilityId: facilityId,
		PosX:       posX,
		PosY:       posY,
	}
	this.request("/secure/facility/place", packet, this.onFacilityPlace)
}

func (this *FKaiju) ReqFacilityKeep(facilityId cms.FFacilityId) {
	this.request("/secure/facility/keep", &c2l.FFacilityKeep{FacilityId: facilityId}, this.onFacilityKeep)
}

func (this *FKaiju) ReqFacilityBuy(facilityNo cms.FFacilityNo) {
	this.request("/secure/facility/buy", &c2l.FFacilityBuy{FacilityNo: facilityNo}, this.onFacilityBuy)
}

func (this *FKaiju) onFacilityStatus() (l2c.IPacket, error) {
	packet := &l2c.FFacilityStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	facility := genv.NewFacility()
	for _, src := range packet.Facilities {
		facility.Add(facilityFromProto(src))
	}
	this.store.Facility = facility

	return packet, nil
}

func (this *FKaiju) onFacilityPlace() (l2c.IPacket, error) {
	packet := &l2c.FFacilityPlace{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if item, ok := this.store.Facility.MapByFacilityId[packet.Facility.Id]; ok {
		applyFacilityProto(item, packet.Facility)
	}

	return packet, nil
}

func (this *FKaiju) onFacilityKeep() (l2c.IPacket, error) {
	packet := &l2c.FFacilityKeep{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if item, ok := this.store.Facility.MapByFacilityId[packet.Facility.Id]; ok {
		applyFacilityProto(item, packet.Facility)
	}

	return packet, nil
}

func (this *FKaiju) onFacilityBuy() (l2c.IPacket, error) {
	packet := &l2c.FFacilityBuy{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.facilityApplyItemDiff(packet.ItemDiff)

	this.store.Facility.Add(facilityFromProto(packet.Facility))

	return packet, nil
}

func facilityFromProto(src co.FFacility) *genv.FFacilityItem {
	item := &genv.FFacilityItem{
		Id:              src.Id,
		No:              src.No,
		State:           src.State,
		ProducingItemNo: src.ProducingItemNo,
		ProducedCount:   src.ProducedCount,
		AssignedCrewNo:  src.AssignedCrewNo,
		PosX:            src.PosX,
		PosY:            src.PosY,
		Direction:       src.Direction,
		Opt:             "{}",
	}
	if src.ProducingStartUs != 0 {
		item.ProducingStartTime = time.Unix(int64(src.ProducingStartUs), 0)
	}
	return item
}

func applyFacilityProto(dst *genv.FFacilityItem, src co.FFacility) {
	dst.State = src.State
	dst.PosX = src.PosX
	dst.PosY = src.PosY
	dst.Direction = src.Direction
	dst.ProducingItemNo = src.ProducingItemNo
	dst.AssignedCrewNo = src.AssignedCrewNo
}
