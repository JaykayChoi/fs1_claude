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
	default:
		warnInvalidUniqueItem("Unmarshaling unknown unique", row)
		return nil, gErrNotUniqueItem
	}
}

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

// opt json string is set here
func finalizeUniqueItemOpt(action *genv.FItemActionIncUnique, rng *random.FGen) {
	itemRow := action.Row()

	// time contract should be adjusted
	durationSec := cms.GetTimeContractDurationSec(itemRow.ItemType)
	if durationSec != 0 {
		finalizeUniqueItemOptTc(action, durationSec)
		return
	}

	for _, entry := range action.Entries {
		entry.OptStr = mustMarshalUniqueItemOpt(entry.OptObj)
	}
}

func finalizeUniqueItemOptTc(action *genv.FItemActionIncUnique, durationSec int64) {
	nextStartUnixSec := findTimeContractNextStartUnixSec(action.AppliedGroup())

	for _, entry := range action.Entries {
		tc := entry.OptObj.(*co.FUniqueItemOptTc)
		tc.StartUnixSec = cms.FI64Id(nextStartUnixSec)
		nextStartUnixSec += durationSec
		tc.EndUnixSec = cms.FI64Id(nextStartUnixSec)
		entry.OptStr = mustMarshalUniqueItemOpt(tc)
	}
}

func findTimeContractNextStartUnixSec(ig genv.IItemGroup) int64 {
	nowUnixSec := time.Now().Unix()
	if ig == nil {
		return nowUnixSec
	}

	ug := ig.ToUniqueGroup()
	candiUnixSec := nowUnixSec

	for _, item := range ug.Items {
		// CMS ItemType drift (a non-time-contract OptObj living under a contract
		// type) must not panic the request — mirror HasContract's defensive skip.
		tc, ok := item.OptObj.(*co.FUniqueItemOptTc)
		if !ok {
			warnInvalidUniqueItem("Non time-contract opt in time-contract group", ug.Row)
			continue
		}
		candiUnixSec = num.Max(int64(tc.EndUnixSec), candiUnixSec)
	}

	return candiUnixSec
}

func hasEffectiveTimeContract(ug *genv.FUniqueItemGroup) bool {
	now := time.Now().Unix()

	for _, item := range ug.Items {
		tc, ok := item.OptObj.(*co.FUniqueItemOptTc)
		if !ok {
			warnInvalidUniqueItem("Non time-contract opt in time-contract group", ug.Row)
			continue
		}
		if isEffectiveTimeContractObj(tc, now) {
			return true
		}
	}

	return false
}

func isEffectiveTimeContractObj(tc *co.FUniqueItemOptTc, now int64) bool {
	if now < int64(tc.StartUnixSec) {
		return false
	}
	if now > int64(tc.EndUnixSec) {
		return false
	}
	return true
}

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
