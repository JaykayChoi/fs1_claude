package witem

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
)

// UserLevelDeltaFromDiff is the CENTRALIZED users.level change detector (Part D — the
// write-only users.level shadow). It computes the user's level BEFORE and AFTER an item
// diff is applied, from cumulative Exp = the Exp vault item's total amount
// (cms.ExpItemNo) folded into the diff. Returns (newLevel, true) only when the level
// actually changes across the delta; (0, false) otherwise.
//
// Exp only ever enters through folding cms.ExpItemNo into an item-diff (the same
// primitive every grant uses), so a single detector at this diff layer covers every
// Exp-granting route (facility settlement, cheat, and any future site) by construction.
//
// ORDERING — the caller MUST invoke this BEFORE witem.ApplyToInventory: it reads the OLD
// Exp total from the in-memory inventory, so applying the diff first would make
// old == new and the delta compute to zero. The caller threads the returned newLevel
// into its tx-owning Save* so the users.level UPDATE commits in the SAME transaction as
// the grant.
//
// changed=false when there is no Exp item (cms.ExpItemNo invalid), no Exp delta in the
// diff, or the level is unchanged.
func UserLevelDeltaFromDiff(inven *genv.FInven, diff *genv.FItemDiff) (int32, bool) {
	if cms.ExpItemNo.IsInvalid() {
		return 0, false
	}

	// Net signed Exp amount folded into the diff. Exp is granted via IncStack (Dec is
	// handled defensively though Exp is never spent).
	netExpDelta := 0
	for _, action := range diff.Actions {
		if action.Err() != nil || action.No() != cms.ExpItemNo {
			continue
		}
		switch action.Type() {
		case genv.ItemActionTypeIncStack:
			netExpDelta += action.(*genv.FItemActionIncStack).Amount
		case genv.ItemActionTypeDecStack:
			netExpDelta -= action.(*genv.FItemActionDecStack).Amount
		}
	}
	if netExpDelta == 0 {
		return 0, false
	}

	// Old total from the live inventory (same source MeetsUserLevel reads).
	oldTotal := int64(0)
	if expGroup, ok := inven.MapByItemNo[cms.ExpItemNo]; ok {
		oldTotal = int64(expGroup.GetAmount())
	}
	newTotal := oldTotal + int64(netExpDelta)

	oldLevel := cms.UserLevelFromExp(oldTotal)
	newLevel := cms.UserLevelFromExp(newTotal)
	if oldLevel == newLevel {
		return 0, false
	}
	return newLevel, true
}
