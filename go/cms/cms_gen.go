package cms

import (
	"fmt"
)

type ICmsTable interface {
	KeyName() string
}

type FDefaultFacilityRow struct {
	No            FDefaultFacilityNo
	FacilityNo    FFacilityNo
	PosX          int32
	PosY          int32
	IsOwned       bool
	FacilityNoRow *FFacilityRow
}

func (this *FDefaultFacilityRow) IsInvalid() bool {
	return this.No == DefaultFacilityNoInvalid
}

type FDefaultFacilityTable map[FDefaultFacilityNo]*FDefaultFacilityRow

func (this FDefaultFacilityTable) KeyName() string {
	return "No"
}

type FDefaultFacilityArr []*FDefaultFacilityRow

type FDefaultItemRow struct {
	No        FDefaultItemNo
	ItemNo    FItemNo
	Amount    int32
	ItemNoRow *FItemRow
}

func (this *FDefaultItemRow) IsInvalid() bool {
	return this.No == DefaultItemNoInvalid
}

type FDefaultItemTable map[FDefaultItemNo]*FDefaultItemRow

func (this FDefaultItemTable) KeyName() string {
	return "No"
}

type FDefaultItemArr []*FDefaultItemRow

type FFacilityRow struct {
	No                  FFacilityNo
	ItemNo              FItemNo
	FacilityType        EFacilityType
	Image               string
	MaterialItemNos     []FItemNo
	MaterialItemQtys    []int32
	Width               int32
	Height              int32
	Sprite              string
	IsPassable          bool
	ItemNoRow           *FItemRow
	MaterialItemNosRows []*FItemRow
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

var DefaultFacility = make(FDefaultFacilityTable)
var DefaultFacilityArr = make(FDefaultFacilityArr, 0)
var DefaultItem = make(FDefaultItemTable)
var DefaultItemArr = make(FDefaultItemArr, 0)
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
		DefaultFacility,
		DefaultItem,
		Facility,
		Item,
		ItemBox,
	}

	gArrs = []interface{}{
		&DefaultFacilityArr,
		&DefaultItemArr,
		&FacilityArr,
		&ItemArr,
		&ItemBoxArr,
	}

	for i, t := range gTables {
		if err := loadCSV(t, gArrs[i]); err != nil {
			return err
		}
	}

	for _, row := range DefaultFacilityArr {
		{
			if dst, ok := Facility[row.FacilityNo]; ok {
				row.FacilityNoRow = dst
			} else {
				return fmt.Errorf("DefaultFacility %d has invalid FacilityNo %d", row.No, row.FacilityNo)
			}
		}
	}
	for _, row := range DefaultItemArr {
		{
			if dst, ok := Item[row.ItemNo]; ok {
				row.ItemNoRow = dst
			} else {
				return fmt.Errorf("DefaultItem %d has invalid ItemNo %d", row.No, row.ItemNo)
			}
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
		for _, target := range row.MaterialItemNos {
			if dst, ok := Item[target]; ok {
				row.MaterialItemNosRows = append(row.MaterialItemNosRows, dst)
			} else {
				return fmt.Errorf("Facility %d has invalid MaterialItemNos %d", row.No, target)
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
