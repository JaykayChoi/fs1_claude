package witem

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
)

func HandleDropToDiff(s genv.ISession, drop *co.FMonDropInfo, diff *genv.FItemDiff) {
	for _, src := range drop.Items {
		row := cms.Item[src.No]
		if row == nil {
			continue
		}
		var opt any
		if cms.IsUniqueType(row.ItemType) {
			opt = TryNewSimpleUniqueItemOpt(row)
			if opt == nil {
				continue
			}
		}
		IncItemGroupToDiff(s, &genv.FItem{
			Row:    row,
			Amount: int(src.Amount),
			Lv:     int(src.Lv),
			Opt:    opt,
		}, diff)
	}
}

// FS1: FinalizeDropToDiff 미구현

// stack item:
// src.Opt is ignored for stack item
// src.Lv is ignored for random item
// src.Lv is used if it is not 0 and creating new item
// when creating new item, if src.Lv is 0, then StartLv in cms.FItemRow is used
//
// unique item:
// src.Lv, src.Opt is used for unique item
func IncItemGroupToDiff(s genv.ISession, src *genv.FItem, diff *genv.FItemDiff) {
	incActions := prepareItemActionInc(s, src, diff)
	if len(incActions) == 0 {
		return
	}

	for _, incAction := range incActions {
		if incAction.action == nil {
			continue
		}
		if incAction.action.Err() != nil {
			continue
		}
		if finalizeItemActionInc(s, incAction.action, diff) {
			if incAction.isCreated {
				diff.OkCount++
			}
		}
	}

}
