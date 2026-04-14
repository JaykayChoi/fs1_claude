package witem

import (
	"encoding/json"
	"errors"
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/random"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
	"sync"
	"time"
)

var gErrNotUniqueItem = errors.New("not unique item")
var gErrBadUniqueItemOpt = errors.New("bad unique item option")
var gUniqueItemOptEmpty = &genv.FUniqueItemOptEmpty{}

var gWarnedItems sync.Map // map[cms.FItemNo]bool

// call this function only when you are sure that the item is unique type
func GetUniqueGroup(inven *genv.FInven, itemNo cms.FItemNo) *genv.FUniqueItemGroup {
	item, ok := inven.MapByItemNo[itemNo]
	if !ok {
		return nil
	}

	return item.ToUniqueGroup()
}

func GetNonEmptyUniqueGroup(myInven *genv.FInven, itemNo cms.FItemNo) *genv.FUniqueItemGroup {
	ug := GetUniqueGroup(myInven, itemNo)
	if ug == nil {
		return nil
	}
	if len(ug.Items) == 0 {
		return nil
	}

	return ug
}

func UnmarshalUniqueItemOpt(opt string, row *cms.FItemRow) (any, error) {
	switch row.ItemType {
	case cms.ItemTypeMaseki:
		obj := co.FUniqueItemOptMs{}
		if err := json.Unmarshal([]byte(opt), &obj); err != nil {
			return nil, err
		}
		return &obj, nil
	case cms.ItemTypePermContract:
		if len(opt) != 0 && opt != "{}" {
			return nil, gErrBadUniqueItemOpt
		}
		return gUniqueItemOptEmpty, nil
	case cms.ItemTypeDailyContract:
		fallthrough
	case cms.ItemTypeWeeklyContract:
		fallthrough
	case cms.ItemTypeMonthlyContract:
		obj := co.FUniqueItemOptTc{}
		if err := json.Unmarshal([]byte(opt), &obj); err != nil {
			return nil, err
		}
		return &obj, nil
	// FS1: co.FUniqueItemOptSp 미구현으로 주석 유지
	/*
	case cms.ItemTypeSeasonPass:
		obj := co.FUniqueItemOptSp{}
		if err := json.Unmarshal([]byte(opt), &obj); err != nil {
			return nil, err
		}
		return &obj, nil
	*/
	default:
		warnInvalidUniqueItem("Unmarshaling unknown unique", row)
		return nil, gErrNotUniqueItem
	}
}

// FS1: FShopRow, FPassPackRow 미구현으로 주석 유지
/*
func CanBuyUniqueItemMore(myInven *genv.FInven, shopRow *cms.FShopRow) bool {
	for _, row := range shopRow.ShopGoodsPackNoRow.ShopGoodsNoRows {
		itemType := row.ItemNoRow.ItemType
		if itemType == cms.ItemTypePermContract {
			ig := myInven.MapByItemNo[row.ItemNo]
			if ig != nil {
				return false
			}
		}
		if itemType == cms.ItemTypeSeasonPass {
			ig := myInven.MapByItemNo[row.ItemNo]
			if ig == nil {
				continue
			}
			if hasEffectiveSeasonPass(shopRow.PassGroupNoRow.PassPackNoRow, ig.ToUniqueGroup()) {
				return false
			}
		}
	}

	return true
}

func HasSeasonPass(myInven *genv.FInven, packRow *cms.FPassPackRow, itemNo cms.FItemNo) bool {
	ug := GetNonEmptyUniqueGroup(myInven, itemNo)
	if ug == nil {
		return false
	}

	itemType := ug.Row.ItemType
	if itemType == cms.ItemTypePermContract {
		return true
	}

	if itemType == cms.ItemTypeSeasonPass {
		return hasEffectiveSeasonPass(packRow, ug)
	}

	warnInvalidUniqueItem("Invalid season pass", ug.Row)

	return false
}
*/

func HasContract(myInven *genv.FInven, itemNo cms.FItemNo) bool {
	ug := GetNonEmptyUniqueGroup(myInven, itemNo)
	if ug == nil {
		return false
	}

	itemType := ug.Row.ItemType

	switch itemType {
	case cms.ItemTypePermContract:
		return true
	case cms.ItemTypeDailyContract:
		fallthrough
	case cms.ItemTypeWeeklyContract:
		fallthrough
	case cms.ItemTypeMonthlyContract:
		return hasEffectiveTimeContract(ug)
	default:
		warnInvalidUniqueItem("Invalid contract", ug.Row)
		return false
	}
}

// FS1: FShopRow 미구현으로 주석 유지
/*
func ShopIncItemGroupToDiff(s genv.ISession, shopRow *cms.FShopRow, src *genv.FItem,
	diff *genv.FItemDiff) {

	if cms.IsUniqueType(src.Row.ItemType) {
		src.Opt = newCompleteUniqueItemOpt(src.Row, shopRow)
	}

	IncItemGroupToDiff(s, src, diff)
}
*/

func TryNewSimpleUniqueItemOpt(itemRow *cms.FItemRow) any {
	switch itemRow.ItemType {
	case cms.ItemTypeMaseki:
		return &co.FUniqueItemOptMs{}
	case cms.ItemTypePermContract:
		return gUniqueItemOptEmpty
	case cms.ItemTypeDailyContract:
		fallthrough
	case cms.ItemTypeWeeklyContract:
		fallthrough
	case cms.ItemTypeMonthlyContract:
		// setting the fields is done in finalizeItemActionInc()
		return &co.FUniqueItemOptTc{}
	default:
		warnInvalidUniqueItem("Cannot create unique item simply", itemRow)
		return nil
	}
}

// FS1: FPassPackRow 미구현으로 주석 유지
/*
func TryNewSeasonPassUniqueItemOpt(itemRow *cms.FItemRow, passPackRow *cms.FPassPackRow) any {
	if itemRow.ItemType == cms.ItemTypeSeasonPass {
		return newSeasonPassUniqueItemOpt(passPackRow.No)
	}
	if itemRow.ItemType == cms.ItemTypePermContract {
		return gUniqueItemOptEmpty
	}

	warnInvalidUniqueItem("Cannot create season pass", itemRow)

	return nil
}

func newCompleteUniqueItemOpt(itemRow *cms.FItemRow, shopRow *cms.FShopRow) any {
	// special unique item needs more info to create
	if itemRow.ItemType == cms.ItemTypeSeasonPass {
		return newSeasonPassUniqueItemOpt(shopRow.PassGroupNoRow.PassPackNoRow.No)
	}

	opt := TryNewSimpleUniqueItemOpt(itemRow)
	if opt == nil {
		return gUniqueItemOptEmpty
	}

	return opt
}
*/

// opt json string is set here
func finalizeUniqueItemOpt(action *genv.FItemActionIncUnique, rng *random.FGen) {
	itemRow := action.Row()

	// time contract should be adjusted
	durationSec := cms.GetTimeContractDurationSec(itemRow.ItemType)
	if durationSec != 0 {
		finalizeUniqueItemOptTc(action, durationSec)
		return
	}

	// FS1: Maseki attr pack 미구현으로 finalizeUniqueItemOptMs 생략
	// if itemRow.ItemType == cms.ItemTypeMaseki {
	// 	finalizeUniqueItemOptMs(action, rng)
	// 	return
	// }

	for _, entry := range action.Entries {
		entry.OptStr = mustMarshalUniqueItemOpt(entry.OptObj)
	}
}

func finalizeUniqueItemOptTc(action *genv.FItemActionIncUnique, durationSec int64) {
	nextStartUs := findTimeContractNextStartUs(action.AppliedGroup())

	for _, entry := range action.Entries {
		tc := entry.OptObj.(*co.FUniqueItemOptTc)
		tc.StartUs = cms.FI64Id(nextStartUs)
		nextStartUs += durationSec
		tc.EndUs = cms.FI64Id(nextStartUs)
		entry.OptStr = mustMarshalUniqueItemOpt(tc)
	}
}

func findTimeContractNextStartUs(ig genv.IItemGroup) int64 {
	nowUs := time.Now().Unix()
	if ig == nil {
		return nowUs
	}

	ug := ig.ToUniqueGroup()
	candiUs := nowUs

	for _, item := range ug.Items {
		tc := item.OptObj.(*co.FUniqueItemOptTc)
		candiUs = num.Max(int64(tc.EndUs), candiUs)
	}

	return candiUs
}

func hasEffectiveTimeContract(ug *genv.FUniqueItemGroup) bool {
	now := time.Now().Unix()

	for _, item := range ug.Items {
		tc := item.OptObj.(*co.FUniqueItemOptTc)
		if isEffectiveTimeContractObj(tc, now) {
			return true
		}
	}

	return false
}

// FS1: FPassPackRow 미구현으로 주석 유지
/*
func hasEffectiveSeasonPass(packRow *cms.FPassPackRow, ug *genv.FUniqueItemGroup) bool {
	for _, item := range ug.Items {
		sp := item.OptObj.(*co.FUniqueItemOptSp)
		if isEffectiveSeasonPassObj(packRow, sp) {
			return true
		}
	}

	return false
}
*/

func isEffectiveTimeContractObj(tc *co.FUniqueItemOptTc, now int64) bool {
	if now < int64(tc.StartUs) {
		return false
	}
	if now > int64(tc.EndUs) {
		return false
	}
	return true
}

// FS1: FPassPackRow, IsPassExpiredAt 미구현으로 주석 유지
/*
func isEffectiveSeasonPassObj(packRow *cms.FPassPackRow, sp *co.FUniqueItemOptSp) bool {
	if packRow.No != sp.No {
		return false
	}

	return !cms.IsPassExpiredAt(packRow, time.Unix(int64(sp.StartUs), 0))
}

func newSeasonPassUniqueItemOpt(packNo cms.FPassPackNo) *co.FUniqueItemOptSp {
	return &co.FUniqueItemOptSp{
		No:      packNo,
		StartUs: cms.FI64Id(time.Now().Unix()),
	}
}
*/

func mustMarshalUniqueItemOpt(opt any) string {
	if opt == nil {
		return "{}"
	}

	data, err := json.Marshal(opt)
	if err != nil {
		panic(err)
	}
	return string(data)
}

func warnInvalidUniqueItem(msg string, row *cms.FItemRow) {
	_, isWarned := gWarnedItems.Load(row.No)
	if isWarned {
		return
	}

	gWarnedItems.Store(row.No, true)
	zapper.Warn(msg, "ItemNo", row.No, "ItemType", row.ItemType.String(), "Name", row.Name)
}
