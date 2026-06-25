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

// ReqFacilityMove drives /secure/facility/move — the route that performs both
// placement (Inventory -> Placed) and repositioning/rotation of a Placed
// facility. There is no separate /facility/place route; an Inventory facility is
// placed by moving it onto a tile.
func (this *FKaiju) ReqFacilityMove(facilityId cms.FFacilityId, posX, posY, direction int32) {
	packet := &c2l.FFacilityMove{
		FacilityId: facilityId,
		PosX:       posX,
		PosY:       posY,
		Direction:  direction,
	}
	this.request("/secure/facility/move", packet, this.onFacilityMove)
}

func (this *FKaiju) onFacilityMove() (l2c.IPacket, error) {
	packet := &l2c.FFacilityMove{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if item, ok := this.store.Facility.MapByFacilityId[packet.Facility.Id]; ok {
		applyFacilityProto(item, packet.Facility)
	}

	return packet, nil
}

// ReqFacilityAssignCrew drives /secure/facility/assignCrew — declarative
// last-write-wins (crewNo 0 = unassign the facility's current crew).
func (this *FKaiju) ReqFacilityAssignCrew(facilityId cms.FFacilityId, crewNo cms.FCrewNo) {
	packet := &c2l.FFacilityAssignCrew{
		FacilityId: facilityId,
		CrewNo:     crewNo,
	}
	this.request("/secure/facility/assignCrew", packet, this.onFacilityAssignCrew)
}

func (this *FKaiju) onFacilityAssignCrew() (l2c.IPacket, error) {
	packet := &l2c.FFacilityAssignCrew{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	// Upsert every affected facility's derived assigned_crew_no + every crew.
	for _, src := range packet.Facilities {
		if item, ok := this.store.Facility.MapByFacilityId[src.Id]; ok {
			applyFacilityProto(item, src)
		} else {
			this.store.Facility.Add(facilityFromProto(src))
		}
	}
	this.applyCrewProtos(packet.Crews)

	return packet, nil
}

// ReqFacilityLevelUpStorage drives /secure/facility/levelUpStorage. On success it
// applies the spent-material ItemDiff to the bot inventory mirror and refreshes
// the facility's opt (so StorageLevel() reflects the new level).
func (this *FKaiju) ReqFacilityLevelUpStorage(facilityId cms.FFacilityId) {
	packet := &c2l.FFacilityLevelUpStorage{FacilityId: facilityId}
	this.request("/secure/facility/levelUpStorage", packet, this.onFacilityLevelUpStorage)
}

func (this *FKaiju) onFacilityLevelUpStorage() (l2c.IPacket, error) {
	packet := &l2c.FFacilityLevelUpStorage{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	// Spent materials are negative deltas in ItemDiff.
	this.facilityApplyItemDiff(packet.ItemDiff)

	// Refresh the facility's opt blob (carries {"level":N}) through SetOpt so the
	// parsed StorageLevel() cache stays consistent on the bot mirror.
	if item, ok := this.store.Facility.MapByFacilityId[packet.Facility.Id]; ok {
		item.SetOpt(packet.Facility.Opt)
		applyFacilityProto(item, packet.Facility)
	}

	return packet, nil
}

// ReqCheatStorageLevel drives /secure/cheat/storageLevel — a dev cheat that
// force-sets the user's storage facility to the given level with no cost.
func (this *FKaiju) ReqCheatStorageLevel(level int32) {
	packet := &c2l.FCheatStorageLevel{Level: level}
	this.request("/secure/cheat/storageLevel", packet, this.onCheatStorageLevel)
}

func (this *FKaiju) onCheatStorageLevel() (l2c.IPacket, error) {
	packet := &l2c.FCheatStorageLevel{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if item, ok := this.store.Facility.MapByFacilityId[packet.Facility.Id]; ok {
		item.SetOpt(packet.Facility.Opt)
		applyFacilityProto(item, packet.Facility)
	}

	return packet, nil
}

// ReqFacilityChangeProduction drives /secure/facility/changeProduction — set the
// recipe (production_no) on a placed facility. On success the response Facility
// carries the new recipe and, when a crew is assigned, a started producing clock.
func (this *FKaiju) ReqFacilityChangeProduction(facilityId cms.FFacilityId, productionNo cms.FProductionNo) {
	packet := &c2l.FFacilityChangeProduction{
		FacilityId:   facilityId,
		ProductionNo: productionNo,
	}
	this.request("/secure/facility/changeProduction", packet, this.onFacilityChangeProduction)
}

func (this *FKaiju) onFacilityChangeProduction() (l2c.IPacket, error) {
	packet := &l2c.FFacilityChangeProduction{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if item, ok := this.store.Facility.MapByFacilityId[packet.Facility.Id]; ok {
		applyFacilityProto(item, packet.Facility)
	}

	return packet, nil
}

// ReqFacilityAddProducedCount drives /secure/facility/addProducedCount — settle
// elapsed production into produced_count, consuming materials. The response
// carries the updated Facility (produced_count / clock / recipe — production_no is
// 0 on the material-exhaust stop) and the consumed-material ItemDiff (negative
// deltas), applied to the bot mirror. No crew change (the crew is never unassigned).
func (this *FKaiju) ReqFacilityAddProducedCount(facilityId cms.FFacilityId) {
	packet := &c2l.FFacilityAddProducedCount{FacilityId: facilityId}
	this.request("/secure/facility/addProducedCount", packet, this.onFacilityAddProducedCount)
}

func (this *FKaiju) onFacilityAddProducedCount() (l2c.IPacket, error) {
	packet := &l2c.FFacilityAddProducedCount{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	// Consumed materials are negative deltas in ItemDiff — apply to the mirror.
	this.facilityApplyItemDiff(packet.ItemDiff)

	if item, ok := this.store.Facility.MapByFacilityId[packet.Facility.Id]; ok {
		applyFacilityProto(item, packet.Facility)
	}

	return packet, nil
}

// ReqFacilityGetProducedItems drives /secure/facility/getProducedItems — collect
// the settled output: grants product_amounts[i]*produced_count, zeroes
// produced_count, preserves recipe + clock. The response carries the updated
// Facility and the granted-item ItemDiff (positive deltas), applied to the mirror.
func (this *FKaiju) ReqFacilityGetProducedItems(facilityId cms.FFacilityId) {
	packet := &c2l.FFacilityGetProducedItems{FacilityId: facilityId}
	this.request("/secure/facility/getProducedItems", packet, this.onFacilityGetProducedItems)
}

func (this *FKaiju) onFacilityGetProducedItems() (l2c.IPacket, error) {
	packet := &l2c.FFacilityGetProducedItems{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	// Granted products are positive deltas in ItemDiff — apply to the mirror.
	this.facilityApplyItemDiff(packet.ItemDiff)

	if item, ok := this.store.Facility.MapByFacilityId[packet.Facility.Id]; ok {
		applyFacilityProto(item, packet.Facility)
	}

	return packet, nil
}

// ReqFacilityGetAllProducedItems drives /secure/facility/getAllProducedItems — the
// "모두 획득" (harvest-all) batch collect. The field-less request harvests every
// eligible placed facility (produced_count>0, valid sticky recipe) in one call. The
// response carries the harvested Facilities (plural) and the aggregated granted-item
// ItemDiff (positive deltas), both applied to the bot mirror.
func (this *FKaiju) ReqFacilityGetAllProducedItems() {
	packet := &c2l.FFacilityGetAllProducedItems{}
	this.request("/secure/facility/getAllProducedItems", packet, this.onFacilityGetAllProducedItems)
}

func (this *FKaiju) onFacilityGetAllProducedItems() (l2c.IPacket, error) {
	packet := &l2c.FFacilityGetAllProducedItems{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	// Aggregated granted products are positive deltas in ItemDiff — apply to the mirror.
	this.facilityApplyItemDiff(packet.ItemDiff)

	// Each harvested facility's updated state (new produced_count + resynced recipe).
	for _, proto := range packet.Facilities {
		if item, ok := this.store.Facility.MapByFacilityId[proto.Id]; ok {
			applyFacilityProto(item, proto)
		}
	}

	return packet, nil
}

// ReqCheatFacilityProducingStart drives /secure/cheat/facilityProducingStart — a
// dev cheat that backdates a producing facility's clock by elapsedSec seconds
// (simulating that much elapsed production time). The response carries the updated
// Facility with the backdated producing clock.
func (this *FKaiju) ReqCheatFacilityProducingStart(facilityId cms.FFacilityId, elapsedSec int32) {
	packet := &c2l.FCheatFacilityProducingStart{
		FacilityId: facilityId,
		ElapsedSec: elapsedSec,
	}
	this.request("/secure/cheat/facilityProducingStart", packet, this.onCheatFacilityProducingStart)
}

func (this *FKaiju) onCheatFacilityProducingStart() (l2c.IPacket, error) {
	packet := &l2c.FCheatFacilityProducingStart{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if item, ok := this.store.Facility.MapByFacilityId[packet.Facility.Id]; ok {
		applyFacilityProto(item, packet.Facility)
	}

	return packet, nil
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
		Id:                   src.Id,
		No:                   src.No,
		State:                src.State,
		ProductionNo:         src.ProductionNo,
		ProducedProductionNo: src.ProducedProductionNo,
		ProducedCount:        src.ProducedCount,
		AssignedCrewNo:       src.AssignedCrewNo,
		PosX:                 src.PosX,
		PosY:                 src.PosY,
		Direction:            src.Direction,
		Opt:                  "{}",
	}
	if src.ProducingStartUnixSec != 0 {
		item.ProducingStartTime = time.Unix(int64(src.ProducingStartUnixSec), 0)
	}
	return item
}

func applyFacilityProto(dst *genv.FFacilityItem, src co.FFacility) {
	dst.State = src.State
	dst.PosX = src.PosX
	dst.PosY = src.PosY
	dst.Direction = src.Direction
	dst.ProductionNo = src.ProductionNo
	dst.ProducedProductionNo = src.ProducedProductionNo
	dst.AssignedCrewNo = src.AssignedCrewNo
	// Production-settlement fields — the production tests assert these on the bot
	// mirror after changeProduction / addProducedCount / getProducedItems /
	// cheatFacilityProducingStart. ProducingStartUnixSec == 0 ⇒ NULL clock ⇒ zero time.
	dst.ProducedCount = src.ProducedCount
	if src.ProducingStartUnixSec != 0 {
		dst.ProducingStartTime = time.Unix(int64(src.ProducingStartUnixSec), 0)
	} else {
		dst.ProducingStartTime = time.Time{}
	}
}
