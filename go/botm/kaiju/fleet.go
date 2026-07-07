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

// ReqFleetChangeFleet drives /secure/fleet/changeFleet — moves a ship between the
// dock (fleetIdx 0) and a fleet (fleetIdx>=1). Joining a fleet assigns crewNos as the
// ship's roster (>=1 required); moving to the dock clears the roster (crewNos ignored).
// The response carries the moved ship + every crew whose assignment changed.
func (this *FKaiju) ReqFleetChangeFleet(
	fleetIdx cms.FDefaultFleetNo, formationIdx int32, shipId cms.FShipId, crewNos []cms.FCrewNo) {
	packet := &c2l.FFleetChangeFleet{
		FleetIdx:          fleetIdx,
		FleetFormationIdx: formationIdx,
		ShipId:            shipId,
		CrewNos:           crewNos,
	}
	this.request("/secure/fleet/changeFleet", packet, this.onFleetChangeFleet)
}

func (this *FKaiju) onFleetChangeFleet() (l2c.IPacket, error) {
	packet := &l2c.FFleetChangeFleet{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	// Mirror the moved ship (fleet_idx updated) + every affected crew. Ships ride the
	// fleet store; ensure the sub-stores exist (a changeFleet can precede fleet/status).
	if this.store.Fleet == nil {
		this.store.Fleet = genv.NewFleet()
	}
	if this.store.Fleet.Ships == nil {
		this.store.Fleet.Ships = genv.NewShip()
	}
	this.store.Fleet.Ships.Add(shipFromProto(packet.Ship))
	this.applyCrewProtos(packet.Crews)

	return packet, nil
}

func (this *FKaiju) ReqFleetStatus() {
	this.request("/secure/fleet/status", &c2l.FFleetStatus{}, this.onFleetStatus)
}

func (this *FKaiju) GetShipyard() *genv.FShipyard {
	if this.store == nil {
		return nil
	}
	return this.store.Shipyard
}

// ReqFleetBuildShip drives /secure/fleet/buildShip — starts one ship build for
// shipNo, consuming the ship's materials and stamping the shipyard build slot.
// The parsed l2c.FFleetBuildShip is exposed via LastL2cPacket(); a reject leaves
// GetLastErr()/GetLastSerr() set (see the reject-skips-handler note below).
func (this *FKaiju) ReqFleetBuildShip(shipNo cms.FShipNo) {
	packet := &c2l.FFleetBuildShip{ShipNo: shipNo}
	this.request("/secure/fleet/buildShip", packet, this.onFleetBuildShip)
}

func (this *FKaiju) onFleetBuildShip() (l2c.IPacket, error) {
	packet := &l2c.FFleetBuildShip{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	// Mirror the authoritative shipyard state (build slot + start time) the server
	// just committed. request() only invokes this handler on a genuine success —
	// a reject is a 400/499 that sets lastRes.err and skips the handler — so this
	// never sees an error-shaped body.
	this.store.Shipyard = shipyardFromProto(packet.Shipyard)
	return packet, nil
}

// ReqFleetGetShip drives /secure/fleet/getShip — collects a finished build,
// minting the ship (fleet_idx 0) and advancing the shipyard exp/level.
func (this *FKaiju) ReqFleetGetShip() {
	this.request("/secure/fleet/getShip", &c2l.FFleetGetShip{}, this.onFleetGetShip)
}

func (this *FKaiju) onFleetGetShip() (l2c.IPacket, error) {
	packet := &l2c.FFleetGetShip{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	// Mirror the advanced shipyard and add the freshly-minted ship to the fleet's
	// ship store (creating the sub-stores if a prior fleet/status never ran).
	this.store.Shipyard = shipyardFromProto(packet.Shipyard)
	if this.store.Fleet == nil {
		this.store.Fleet = genv.NewFleet()
	}
	if this.store.Fleet.Ships == nil {
		this.store.Fleet.Ships = genv.NewShip()
	}
	this.store.Fleet.Ships.Add(shipFromProto(packet.Ship))
	return packet, nil
}

// shipyardFromProto mirrors a co.FShipyard into the bot's in-memory shipyard.
// BuildingStartTime is gated on the wire's unix stamp (0 == idle/no start).
func shipyardFromProto(src co.FShipyard) *genv.FShipyard {
	sy := &genv.FShipyard{
		Level:          src.Level,
		Exp:            src.Exp,
		BuildingShipNo: src.BuildingShipNo,
	}
	if src.BuildingStartUnixSec != 0 {
		sy.BuildingStartTime = time.Unix(int64(src.BuildingStartUnixSec), 0)
	}
	return sy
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
		Id:                src.Id,
		No:                src.No,
		FleetIdx:          src.FleetIdx,
		FleetFormationIdx: src.FleetFormationIdx,
		AssignedCrewNos:   append([]cms.FCrewNo(nil), src.AssignedCrewNos...),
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
