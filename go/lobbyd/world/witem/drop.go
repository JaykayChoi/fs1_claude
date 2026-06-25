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
//
// ★ MANDATORY RULE — facility/crew item grants go through THIS shared pipeline, IDENTICAL on go and
//   localbackend, with NO EXCEPTIONS. EVERY facility-type / crew-type item grant at EVERY site
//   (cheat/item, mail attachment, crew hire/inn, New-Game seed, quest reward, trade, and any future
//   grant site) MUST route through this diff pipeline (IncItemGroupToDiff → finalizeFacilityOrCrewActionInc)
//   on the go side and its localbackend twin (LocalItemDatabase.GrantAttachments ITEMTYPE router).
//   NEVER bypass it with a direct facilities/crews INSERT or a direct store mutation — a shortcut that
//   "reaches the same end state" is STILL a violation: it skips type-routing, per-item caps, GetItem
//   accumulation, diff/response shape, and the facility/crew side-effect fan-out. go and localbackend
//   routing MUST stay equivalent with no per-side variation — change one side, change the other in the
//   SAME task.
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
