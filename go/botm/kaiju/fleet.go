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

func (this *FKaiju) GetShips() *genv.FShip {
	if this.store.Fleet == nil {
		return nil
	}
	return this.store.Fleet.Ships
}

// ReqFleetAssignCrew drives /secure/fleet/assignCrew — crewNos is the ship's
// NEW FULL ROSTER, order preserved ([0] = captain → ship_cabin_idx 1).
func (this *FKaiju) ReqFleetAssignCrew(shipId cms.FShipId, crewNos []cms.FCrewNo) {
	packet := &c2l.FFleetAssignCrew{
		ShipId:  shipId,
		CrewNos: crewNos,
	}
	this.request("/secure/fleet/assignCrew", packet, this.onFleetAssignCrew)
}

func (this *FKaiju) onFleetAssignCrew() (l2c.IPacket, error) {
	packet := &l2c.FFleetAssignCrew{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	// Upsert every affected ship (target + roster losers) and crew. Ships live
	// under the fleet store (store.Fleet.Ships), so ensure the fleet exists.
	if this.store.Fleet == nil {
		this.store.Fleet = genv.NewFleet()
	}
	if this.store.Fleet.Ships == nil {
		this.store.Fleet.Ships = genv.NewShip()
	}
	for _, src := range packet.Ships {
		this.store.Fleet.Ships.Add(shipFromProto(src))
	}
	this.applyCrewProtos(packet.Crews)

	return packet, nil
}

func (this *FKaiju) ReqFleetStatus() {
	this.request("/secure/fleet/status", &c2l.FFleetStatus{}, this.onFleetStatus)
}

func (this *FKaiju) ReqFleetTarget(fleetIdx cms.FDefaultFleetNo,
	targetPosX, targetPosY int32) {
	packet := &c2l.FFleetTarget{
		FleetIdx:   fleetIdx,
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

func (this *FKaiju) ReqFleetPath(fleetIdx cms.FDefaultFleetNo) {
	packet := &c2l.FFleetPath{
		FleetIdx: fleetIdx,
	}
	this.request("/secure/fleet/path", packet, this.onFleetPath)
}

func (this *FKaiju) onFleetPath() (l2c.IPacket, error) {
	packet := &l2c.FFleetPath{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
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
	if src.MoveStartUnixSec != 0 {
		dst.MoveStartTime = time.Unix(int64(src.MoveStartUnixSec), 0)
	} else {
		dst.MoveStartTime = time.Time{}
	}
	// Pos/Target fields just shifted to the server's reported values.
	// genv.FFleetItem carries an A* cache field that callers may inspect
	// via GetOrComputePath; invalidating here keeps the bot's mirror
	// type-safe against any future test that runs path math on it.
	dst.InvalidatePathCache()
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

	// Ships ride the fleet status surface (top-level array, full replace) and
	// live under the fleet store (set just above).
	ship := genv.NewShip()
	for _, src := range packet.Ships {
		ship.Add(shipFromProto(src))
	}
	this.store.Fleet.Ships = ship

	return packet, nil
}

// shipFromProto mirrors a co.FShip into the bot store. AssignedCrewNos arrives
// already cabin-ordered (1-based on the server; [0] = captain).
func shipFromProto(src co.FShip) *genv.FShipItem {
	return &genv.FShipItem{
		Id:              src.Id,
		No:              src.No,
		FleetIdx:        src.FleetIdx,
		AssignedCrewNos: append([]cms.FCrewNo(nil), src.AssignedCrewNos...),
	}
}

func fleetFromProto(src co.FFleet) *genv.FFleetItem {
	item := &genv.FFleetItem{
		Idx:        src.No,
		PosX:       src.PosX,
		PosY:       src.PosY,
		TargetPosX: src.TargetPosX,
		TargetPosY: src.TargetPosY,
	}
	if src.MoveStartUnixSec != 0 {
		item.MoveStartTime = time.Unix(int64(src.MoveStartUnixSec), 0)
	}
	return item
}
