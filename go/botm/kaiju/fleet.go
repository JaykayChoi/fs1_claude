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

func (this *FKaiju) GetFleet() *genv.FFleet {
	return this.store.Fleet
}

func (this *FKaiju) ReqFleetStatus() {
	this.request("/secure/fleet/status", &c2l.FFleetStatus{}, this.onFleetStatus)
}

func (this *FKaiju) ReqFleetTarget(fleetIdx cms.FDefaultFleetNo,
	posX, posY, targetPosX, targetPosY int32) {
	packet := &c2l.FFleetTarget{
		FleetIdx:   fleetIdx,
		PosX:       posX,
		PosY:       posY,
		TargetPosX: targetPosX,
		TargetPosY: targetPosY,
	}
	this.request("/secure/fleet/target", packet, this.onFleetTarget)
}

func (this *FKaiju) onFleetTarget() (l2c.IPacket, error) {
	packet := &l2c.FFleetTarget{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if item, ok := this.store.Fleet.MapByIdx[packet.Fleet.No]; ok {
		applyFleetProto(item, packet.Fleet)
	}

	return packet, nil
}

func (this *FKaiju) ReqFleetArrive(fleetIdx cms.FDefaultFleetNo) {
	packet := &c2l.FFleetArrive{
		FleetIdx: fleetIdx,
	}
	this.request("/secure/fleet/arrive", packet, this.onFleetArrive)
}

func (this *FKaiju) onFleetArrive() (l2c.IPacket, error) {
	packet := &l2c.FFleetArrive{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if item, ok := this.store.Fleet.MapByIdx[packet.Fleet.No]; ok {
		applyFleetProto(item, packet.Fleet)
	}

	return packet, nil
}

func applyFleetProto(dst *genv.FFleetItem, src co.FFleet) {
	dst.PosX = src.PosX
	dst.PosY = src.PosY
	dst.TargetPosX = src.TargetPosX
	dst.TargetPosY = src.TargetPosY
	if src.MoveStartUs != 0 {
		dst.MoveStartTime = time.Unix(int64(src.MoveStartUs), 0)
	} else {
		dst.MoveStartTime = time.Time{}
	}
}

func (this *FKaiju) onFleetStatus() (l2c.IPacket, error) {
	packet := &l2c.FFleetStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	fleet := genv.NewFleet()
	for _, src := range packet.Fleets {
		fleet.Add(fleetFromProto(src))
	}
	this.store.Fleet = fleet

	return packet, nil
}

func fleetFromProto(src co.FFleet) *genv.FFleetItem {
	item := &genv.FFleetItem{
		Idx:        src.No,
		PosX:       src.PosX,
		PosY:       src.PosY,
		TargetPosX: src.TargetPosX,
		TargetPosY: src.TargetPosY,
	}
	if src.MoveStartUs != 0 {
		item.MoveStartTime = time.Unix(int64(src.MoveStartUs), 0)
	}
	return item
}
