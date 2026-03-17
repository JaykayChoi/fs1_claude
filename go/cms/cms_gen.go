package cms

import (
	"fmt"
	"time"
)

type ICmsTable interface {
	KeyName() string
}

type FItemRow struct {
	No                FItemNo
	ItemType          EItemType
	UiInfoType        EUiInfoType
	InventoryCategory EInventoryCategory
	ItemGrade         EItemGrade
	Name              string
	MaxAmount         int64
	Image             string
	ImageSub          string
	Broadcasting      bool
	HideOnRewardPopup bool
	UseNotDropInfo    bool
	DropPrefabName    string
	DropPrefabSkin    string
	ItemBoxNo         FItemBoxNo
	ItemBoxNoRow      *FItemBoxRow
}

func (this *FItemRow) IsInvalid() bool {
	return this.No == ItemNoInvalid
}

type FItemTable map[FItemNo]*FItemRow

func (this FItemTable) KeyName() string {
	return "No"
}

type FItemArr []*FItemRow

type FItemBoxRow struct {
	No                 FItemBoxNo
	ExchangeRatio      int32
	ExchangeItemNo     []FItemNo
	ItemNo             []FItemNo
	ExchangeItemNoRows []*FItemRow
	ItemNoRows         []*FItemRow
}

func (this *FItemBoxRow) IsInvalid() bool {
	return this.No == ItemBoxNoInvalid
}

type FItemBoxTable map[FItemBoxNo]*FItemBoxRow

func (this FItemBoxTable) KeyName() string {
	return "No"
}

type FItemBoxArr []*FItemBoxRow

// G prefix is omitted for cms tables
// because exporting cms tables is major objective of this package

var Item = make(FItemTable)
var ItemArr = make(FItemArr, 0)
var ItemBox = make(FItemBoxTable)
var ItemBoxArr = make(FItemBoxArr, 0)

var gTables []ICmsTable
var gArrs []interface{}

func loadCms() error {
	gTables = []ICmsTable{
		Item,
		ItemBox,
	}

	gArrs = []interface{}{
		&ItemArr,
		&ItemBoxArr,
	}

	for i, t := range gTables {
		if err := loadCSV(t, gArrs[i]); err != nil {
			return err
		}
	}

	for _, row := range ItemArr {
		if row.ItemBoxNo == 0 {
			row.ItemBoxNoRow = nil
		} else {
			if dst, ok := ItemBox[row.ItemBoxNo]; ok {
				row.ItemBoxNoRow = dst
				dst.ItemNo = append(dst.ItemNo, row.No)
				dst.ItemNoRows = append(dst.ItemNoRows, row)
			} else {
				return fmt.Errorf("Item %d has invalid ItemBoxNo %d", row.No, row.ItemBoxNo)
			}
		}
	}
	for _, row := range ItemBoxArr {
		for _, target := range row.ExchangeItemNo {
			if dst, ok := Item[target]; ok {
				row.ExchangeItemNoRows = append(row.ExchangeItemNoRows, dst)
			} else {
				return fmt.Errorf("ItemBox %d has invalid ExchangeItemNo %d", row.No, target)
			}
		}
	}

	return nil
}
