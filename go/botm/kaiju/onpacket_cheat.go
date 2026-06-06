package kaiju

// FS1: onCheatItem/onCheatNewUniqueItem/onCheatDelUniqueItem 최소 구현.
// onpacket.go의 원본 함수들이 주석 처리된 FStore.Track, Hero.LvRow 등에 의존하므로
// 여기서 필요한 부분만 간소화하여 구현.

import (
	"encoding/json"
	"fmt"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/world/witem"
	"fs1/proto/co"
	"fs1/proto/l2c"
)

func (this *FKaiju) onCheatItem() (l2c.IPacket, error) {
	packet := &l2c.FCheatItem{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	// FS1: fromProtoTrackDiff 생략 — fs1 의 l2c.cheat_item 응답에는 track_diff 필드가
	// 없다 (proto desc 에서 주석 상태). 봇의 track 상태는 track/status 재호출로 갱신.
	// FS1: Hero.LvRow 업데이트 생략 (FHero.LvRow 미구현)

	if err := this.cheatApplyItemStatus(packet.ItemStatus); err != nil {
		return nil, err
	}

	return packet, nil
}

func (this *FKaiju) onCheatNewUniqueItem() (l2c.IPacket, error) {
	packet := &l2c.FCheatNewUniqueItem{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, this.cheatApplyItemStatus(packet.ItemStatus)
}

func (this *FKaiju) onCheatDelUniqueItem() (l2c.IPacket, error) {
	packet := &l2c.FCheatDelUniqueItem{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	return packet, this.cheatApplyItemStatus(packet.ItemStatus)
}

// cheatApplyItemStatus: applyItemStatus의 간소화 버전.
// FInven에 현재 존재하는 MapByItemId, MapByItemNo만 사용.
func (this *FKaiju) cheatApplyItemStatus(items []co.FItem) error {
	if len(items) == 0 {
		return nil
	}

	// 봇의 Inven이 없으면 지연 초기화 (status 미호출 시)
	if this.store.Inven == nil {
		this.store.Inven = genv.NewInventory()
	}

	for i := range items {
		src := &items[i]
		if src.Id == cms.ItemIdInvalid {
			return fmt.Errorf("invalid item id: no %d", src.No)
		}

		row := cms.Item[src.No]
		if cms.IsUniqueType(row.ItemType) {
			if err := this.cheatApplyUniqueItem(src, row); err != nil {
				return err
			}
		} else {
			this.cheatApplyStackItem(src, row)
		}
	}
	return nil
}

func (this *FKaiju) cheatApplyStackItem(src *co.FItem, row *cms.FItemRow) {
	ig := this.GetInven().MapByItemNo[src.No]
	if ig == nil {
		this.cheatCreateStackItem(src, row)
	} else {
		sg := ig.ToStackItem()
		sg.Amount = int(src.Amount)
		sg.SetLv(int(src.Lv))
	}
}

func (this *FKaiju) cheatApplyUniqueItem(src *co.FItem, row *cms.FItemRow) error {
	if src.Amount == 0 {
		this.cheatRemoveUniqueItem(src)
		return nil
	}
	if src.Amount == 1 {
		item := this.GetInven().MapByItemId[src.Id]
		if item == nil {
			this.cheatCreateUniqueItem(src, row)
		} else {
			uitem := item.ToUniqueItem()
			uitem.Lv = int(src.Lv)
			uitem.Opt = src.Opt
			obj, _ := witem.UnmarshalUniqueItemOpt(src.Opt, row)
			uitem.OptObj = obj
		}
		return nil
	}

	return fmt.Errorf("unique item amount must be 1 or 0: no %d", src.No)
}

func (this *FKaiju) cheatCreateStackItem(src *co.FItem, row *cms.FItemRow) {
	sg := &genv.FStackItem{
		Id:     src.Id,
		Row:    row,
		Amount: int(src.Amount),
		Lv:     int(src.Lv),
	}
	this.GetInven().MapByItemId[sg.Id] = sg
	this.GetInven().MapByItemNo[sg.Row.No] = sg
	// FS1: MapByEquipNo, MapBySkillItemNo, MapByMateSkillNo, MapByMateNo, MapByMonToFindNo 미구현
}

func (this *FKaiju) cheatRemoveUniqueItem(src *co.FItem) {
	item := this.GetInven().MapByItemId[src.Id]
	if item == nil {
		zapper.Error("Unique item not found", "UserId", this.UserId(), "ItemId", src.Id)
		return
	}

	ui := item.ToUniqueItem()
	ug := ui.Group

	delete(ug.Items, src.Id)
	delete(this.GetInven().MapByItemId, src.Id)
}

func (this *FKaiju) cheatCreateUniqueItem(src *co.FItem, row *cms.FItemRow) {
	var ug *genv.FUniqueItemGroup
	ig := this.GetInven().MapByItemNo[src.No]

	if ig == nil {
		ug = &genv.FUniqueItemGroup{
			Row:   row,
			Items: make(map[cms.FItemId]*genv.FUniqueItem),
		}
		this.GetInven().MapByItemNo[row.No] = ug
	} else {
		ug = ig.ToUniqueGroup()
	}

	ui := &genv.FUniqueItem{
		Id:    src.Id,
		Lv:    int(src.Lv),
		Opt:   src.Opt,
		Group: ug,
	}

	obj, _ := witem.UnmarshalUniqueItemOpt(src.Opt, row)
	ui.OptObj = obj

	ug.Items[src.Id] = ui
	this.GetInven().MapByItemId[src.Id] = ui
}
