package genv

import (
	"fmt"
	"fs1/cms"
)

type EItemActionType uint8

const (
	ItemActionTypeIncStack EItemActionType = iota
	ItemActionTypeIncUnique
	ItemActionTypeDecStack
	ItemActionTypeDecUnique
	ItemActionTypeLvStack
	ItemActionTypeLvUnique
	ItemActionTypeOptUnique
	MaxItemActionType
)

type IItemAction interface {
	Type() EItemActionType
	No() cms.FItemNo
	Row() *cms.FItemRow
	AppliedGroup() IItemGroup
	Err() error

	SetApplied(group IItemGroup)
	Raise(err error)
}

type FItemAction struct {
	typ          EItemActionType
	no           cms.FItemNo
	row          *cms.FItemRow
	appliedGroup IItemGroup
	err          error
}

type FItemActionIncStack struct {
	FItemAction
	Amount int
	Lv     int
	Id     cms.FItemId
	// IncomingCost is copied from the granting FItem.IncomingCost (0 for all normal
	// grants; the cargo slot's AverageCost for unload). Read once by the blend.
	IncomingCost int32
	// BlendedAverageCost is the weighted-average acquisition cost computed ONCE in the
	// first pass of finalizeItemActionInc. saveItemsBatch and applyItemActionIncStack
	// only COPY this value — they never recompute it.
	BlendedAverageCost int32
}

type FItemActionDecStack struct {
	FItemAction
	Amount int
	Id     cms.FItemId
}

type FItemActionLvStack struct {
	FItemAction
	Lv int
	Id cms.FItemId
}

type FItemActionIncUnique struct {
	FItemAction
	Entries []*FIncUniqueItemEntry
}

type FItemActionDecUnique struct {
	FItemAction
	Entries []*FDecUniqueItemEntry
}

type FItemActionLvUnique struct {
	FItemAction
	Lv      int
	Id      cms.FItemId
	Applied *FUniqueItem
}

type FItemActionOptUnique struct {
	FItemAction
	OptStr  string
	OptObj  any
	Id      cms.FItemId
	Applied *FUniqueItem
}

type FIncUniqueItemEntry struct {
	Id      cms.FItemId
	Lv      int
	OptStr  string
	OptObj  any
	Applied *FUniqueItem
}

type FDecUniqueItemEntry struct {
	Id      cms.FItemId
	Applied *FUniqueItem
}

var gStrsItemAction = [...]string{
	"IncStack",
	"IncUnique",
	"DecStack",
	"DecUnique",
	"LvStack",
	"LvUnique",
	"OptUnique",
}

func NewItemActionIncStack(row *cms.FItemRow, lv, amount int) *FItemActionIncStack {

	return &FItemActionIncStack{
		FItemAction: FItemAction{
			typ: ItemActionTypeIncStack,
			no:  row.No,
			row: row,
		},
		Amount: amount,
		Lv:     lv,
	}
}

func NewItemActionIncUnique(row *cms.FItemRow, lv int, optObj any) *FItemActionIncUnique {
	entry := &FIncUniqueItemEntry{Lv: lv, OptObj: optObj}

	return &FItemActionIncUnique{
		FItemAction: FItemAction{
			typ: ItemActionTypeIncUnique,
			no:  row.No,
			row: row,
		},
		Entries: []*FIncUniqueItemEntry{entry},
	}
}

func NewItemActionDecStack(item *FStackItem, amount int) *FItemActionDecStack {
	return &FItemActionDecStack{
		FItemAction: FItemAction{
			typ:          ItemActionTypeDecStack,
			no:           item.GetRow().No,
			row:          item.GetRow(),
			appliedGroup: item,
		},
		Amount: amount,
		Id:     item.Id,
	}
}

func NewItemActionDecUnique(item *FUniqueItem) *FItemActionDecUnique {
	return &FItemActionDecUnique{
		FItemAction: FItemAction{
			typ:          ItemActionTypeDecUnique,
			no:           item.GetRow().No,
			row:          item.GetRow(),
			appliedGroup: item.Group,
		},
		Entries: []*FDecUniqueItemEntry{{Id: item.Id}},
	}
}

func NewItemActionLvStack(item *FStackItem, lv int) *FItemActionLvStack {
	return &FItemActionLvStack{
		FItemAction: FItemAction{
			typ:          ItemActionTypeLvStack,
			no:           item.GetRow().No,
			row:          item.GetRow(),
			appliedGroup: item,
		},
		Lv: lv,
		Id: item.Id,
	}
}

func NewItemActionLvUnique(item *FUniqueItem, lv int) *FItemActionLvUnique {
	return &FItemActionLvUnique{
		FItemAction: FItemAction{
			typ:          ItemActionTypeLvUnique,
			no:           item.GetRow().No,
			row:          item.GetRow(),
			appliedGroup: item.Group,
		},
		Lv: lv,
		Id: item.Id,
	}
}

func NewItemActionOptUnique(item *FUniqueItem, optObj any) *FItemActionOptUnique {
	return &FItemActionOptUnique{
		FItemAction: FItemAction{
			typ:          ItemActionTypeOptUnique,
			no:           item.GetRow().No,
			row:          item.GetRow(),
			appliedGroup: item.Group,
		},
		OptObj: optObj,
		Id:     item.Id,
	}
}

func (this EItemActionType) String() string {
	if this < MaxItemActionType {
		return gStrsItemAction[this]
	}

	return fmt.Sprintf("EItemActionType(%d)", this)
}

func (this *FItemAction) Type() EItemActionType {
	return this.typ
}

func (this *FItemAction) No() cms.FItemNo {
	return this.no
}

func (this *FItemAction) Row() *cms.FItemRow {
	return this.row
}

func (this *FItemAction) AppliedGroup() IItemGroup {
	return this.appliedGroup
}

func (this *FItemAction) Err() error {
	return this.err
}

func (this *FItemAction) SetApplied(group IItemGroup) {
	this.appliedGroup = group
}

func (this *FItemAction) Raise(err error) {
	if err != nil {
		this.err = err
	}
}

func (this *FItemActionIncStack) GetAmount() int {
	return this.Amount
}

func (this *FItemActionDecStack) GetAmount() int {
	return this.Amount
}

func (this *FItemActionIncUnique) GetAmount() int {
	return len(this.Entries)
}

func (this *FItemActionDecUnique) GetAmount() int {
	return len(this.Entries)
}
