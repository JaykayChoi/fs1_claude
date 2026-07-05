package witem

import (
	"testing"

	"fs1/cms"
	"fs1/lobbyd/genv"
)

// TestUserLevelDeltaFromDiffGuards exercises the detector's own logic that does NOT
// depend on the CMS UserLevel threshold table (which is package-private to cms and
// covered by cms.TestUserLevelFromExp): the no-Exp-item guard, the no-Exp-delta guard,
// and correct filtering of non-Exp actions. The threshold-crossing (changed=true) path
// is validated end-to-end by the integration flow with real CMS data.
func TestUserLevelDeltaFromDiffGuards(t *testing.T) {
	saved := cms.ExpItemNo
	defer func() { cms.ExpItemNo = saved }()

	t.Run("no Exp item defined → no change", func(t *testing.T) {
		cms.ExpItemNo = cms.ItemNoInvalid
		diff := genv.NewItemDiff()
		diff.Actions = append(diff.Actions,
			genv.NewItemActionIncStack(&cms.FItemRow{No: 7, ItemType: cms.ItemTypeExp}, 0, 100))
		if _, changed := UserLevelDeltaFromDiff(genv.NewInventory(), diff); changed {
			t.Error("expected changed=false when ExpItemNo is invalid")
		}
	})

	t.Run("no Exp delta in diff → no change", func(t *testing.T) {
		cms.ExpItemNo = cms.FItemNo(7)
		diff := genv.NewItemDiff() // empty — no Exp action folded.
		if _, changed := UserLevelDeltaFromDiff(genv.NewInventory(), diff); changed {
			t.Error("expected changed=false when the diff folds no Exp amount")
		}
	})

	t.Run("only non-Exp actions → no change", func(t *testing.T) {
		cms.ExpItemNo = cms.FItemNo(7)
		diff := genv.NewItemDiff()
		// A grant of a DIFFERENT item (No 3) must not be counted as an Exp delta.
		diff.Actions = append(diff.Actions,
			genv.NewItemActionIncStack(&cms.FItemRow{No: 3, ItemType: cms.ItemTypeMoney}, 0, 500))
		if _, changed := UserLevelDeltaFromDiff(genv.NewInventory(), diff); changed {
			t.Error("expected changed=false when only non-Exp items are granted")
		}
	})
}
