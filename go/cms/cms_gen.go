package cms

import (
	"fmt"
	"time"
)

type ICmsTable interface {
	KeyName() string
}

type FFacilityRow struct {
	No           FFacilityNo
	ItemNo       FItemNo
	FacilityType EFacilityType
	Image        string
	ItemNoRow    *FItemRow
}

func (this *FFacilityRow) IsInvalid() bool {
	return this.No == FacilityNoInvalid
}

type FFacilityTable map[FFacilityNo]*FFacilityRow

func (this FFacilityTable) KeyName() string {
	return "No"
}

type FFacilityArr []*FFacilityRow

type FItemRow struct {
	No                     FItemNo
	Name                   string
	ItemType               EItemType
	InventoryCategory      EInventoryCategory
	ItemGrade              EItemGrade
	MaxAmount              int64
	Image                  string
	DescriptionText        string
	TooltipNameText        string
	TooltipDescriptionText string
	ItemBoxNo              FItemBoxNo
	Broadcasting           bool
	BroadcastingText       string
	ItemBoxNoRow           *FItemBoxRow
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

var Facility = make(FFacilityTable)
var FacilityArr = make(FFacilityArr, 0)
var Item = make(FItemTable)
var ItemArr = make(FItemArr, 0)
var ItemBox = make(FItemBoxTable)
var ItemBoxArr = make(FItemBoxArr, 0)

var gTables []ICmsTable
var gArrs []interface{}

func loadCms() error {
	gTables = []ICmsTable{
		Facility,
		Item,
		ItemBox,
	}

	gArrs = []interface{}{
		&FacilityArr,
		&ItemArr,
		&ItemBoxArr,
	}

	for i, t := range gTables {
		if err := loadCSV(t, gArrs[i]); err != nil {
			return err
		}
	}

	for _, row := range FacilityArr {
		{
			if dst, ok := Item[row.ItemNo]; ok {
				row.ItemNoRow = dst
			} else {
				return fmt.Errorf("Facility %d has invalid ItemNo %d", row.No, row.ItemNo)
			}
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
