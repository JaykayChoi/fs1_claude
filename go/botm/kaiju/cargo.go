package kaiju

import (
	"encoding/json"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
)

// cargo.go — bot client for the item/loadCargo · unloadCargo · unloadAllCargo APIs.
// On success each handler mirrors the response into the bot's store (itemstore delta
// + fleet cargo) so tests can assert post-move state via CountItem / GetFleet.

// ReqItemLoadCargo drives /secure/item/loadCargo — itemstore goods → FirstFleet cargo.
func (this *FKaiju) ReqItemLoadCargo(fleetIdx cms.FDefaultFleetNo, itemNo cms.FItemNo, count int32) {
	packet := &c2l.FItemLoadCargo{FleetIdx: fleetIdx, ItemNo: itemNo, Count: count}
	this.request("/secure/item/loadCargo", packet, this.onItemLoadCargo)
}

func (this *FKaiju) onItemLoadCargo() (l2c.IPacket, error) {
	packet := &l2c.FItemLoadCargo{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	this.applyItemDiffDelta(packet.ItemDiff)
	this.applyFleetCargo(packet.Fleet)
	return packet, nil
}

// ReqItemUnloadCargo drives /secure/item/unloadCargo — FirstFleet cargo → itemstore (single).
func (this *FKaiju) ReqItemUnloadCargo(fleetIdx cms.FDefaultFleetNo, itemNo cms.FItemNo, count int32) {
	packet := &c2l.FItemUnloadCargo{FleetIdx: fleetIdx, ItemNo: itemNo, Count: count}
	this.request("/secure/item/unloadCargo", packet, this.onItemUnloadCargo)
}

func (this *FKaiju) onItemUnloadCargo() (l2c.IPacket, error) {
	packet := &l2c.FItemUnloadCargo{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	this.applyItemDiffDelta(packet.ItemDiff)
	this.applyFleetCargo(packet.Fleet)
	return packet, nil
}

// ReqItemUnloadAllCargo drives /secure/item/unloadAllCargo — entire cargo → itemstore (batch).
func (this *FKaiju) ReqItemUnloadAllCargo(fleetIdx cms.FDefaultFleetNo) {
	packet := &c2l.FItemUnloadAllCargo{FleetIdx: fleetIdx}
	this.request("/secure/item/unloadAllCargo", packet, this.onItemUnloadAllCargo)
}

func (this *FKaiju) onItemUnloadAllCargo() (l2c.IPacket, error) {
	packet := &l2c.FItemUnloadAllCargo{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	this.applyItemDiffDelta(packet.ItemDiff)
	this.applyFleetCargo(packet.Fleet)
	return packet, nil
}

// applyItemDiffDelta mirrors a cargo response ItemDiff (co.FItem.Amount is a signed
// DELTA: positive grant / negative consume) onto the bot inventory, creating a new
// stack when the grant is for an item the bot does not yet hold.
func (this *FKaiju) applyItemDiffDelta(itemDiff []co.FItem) {
	if len(itemDiff) == 0 {
		return
	}
	if this.store.Inven == nil {
		this.store.Inven = genv.NewInventory()
	}
	for i := range itemDiff {
		src := &itemDiff[i]
		ig := this.store.Inven.MapByItemNo[src.No]
		if ig == nil {
			row := cms.Item[src.No]
			if row == nil {
				continue
			}
			sg := &genv.FStackItem{Id: src.Id, Row: row, Amount: int(src.Amount), Lv: int(src.Lv)}
			this.store.Inven.MapByItemId[sg.Id] = sg
			this.store.Inven.MapByItemNo[sg.Row.No] = sg
			continue
		}
		if sg := ig.ToStackItem(); sg != nil {
			sg.Amount += int(src.Amount)
		}
	}
}

// applyFleetCargo mirrors the response fleet's cargo (and pos/target) onto the bot's
// matching fleet so cargo assertions see the post-move state.
func (this *FKaiju) applyFleetCargo(fleet co.FFleet) {
	if this.store.Fleet == nil {
		return
	}
	if item, ok := this.store.Fleet.MapByIdx[fleet.No]; ok {
		applyFleetProto(item, fleet)
		item.Cargo = cargoFromProto(fleet.Cargos)
	}
}
