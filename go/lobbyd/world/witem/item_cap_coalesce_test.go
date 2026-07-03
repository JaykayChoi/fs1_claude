package witem

// item_cap_coalesce_test.go — DB-free unit tests for the same-itemNo coalesce cap re-check
// in prepareItemActionIncSingle. finalize validates the per-item MaxAmount only ONCE (its Id
// re-entrancy guard skips a re-run), so a second grant folding into the finalized action —
// e.g. two facilities producing the same product in one getAllProducedItems batch — must be
// re-validated at the fold, or the folded total silently exceeds the cap. Driven through the
// REAL grant path (IncItemGroupToDiff ×2 into one diff). cms.Item is mutated (fixture rows,
// no CSV load), so no t.Parallel — same style as item_avgcost_test.go.

import (
	"fs1/cms"
	"fs1/common/sqflake"
	"fs1/lobbyd/genv"
	"testing"
)

const tCapGoodsNo cms.FItemNo = 91002 // Goods-type stack item with a FINITE MaxAmount (100)

func installCapCmsFixtures(t *testing.T) {
	t.Helper()
	if gIdGen == nil {
		gIdGen = sqflake.NewGen(0)
	}
	cms.Item[tCapGoodsNo] = &cms.FItemRow{No: tCapGoodsNo, ItemType: cms.ItemTypeGoods, MaxAmount: 100}
	t.Cleanup(func() { delete(cms.Item, tCapGoodsNo) })
}

// newCapSession builds a session optionally pre-holding `owned` of the capped goods.
func newCapSession(owned int) *fakeAvgSession {
	store := genv.NewStore()
	store.Inven = genv.NewInventory()
	if owned > 0 {
		store.Inven.MapByItemNo[tCapGoodsNo] = &genv.FStackItem{
			Id:     cms.FItemId(tCapGoodsNo),
			Row:    cms.Item[tCapGoodsNo],
			Amount: owned,
		}
	}
	return &fakeAvgSession{store: store}
}

// grantCapped drives one grant of the capped goods into diff through the real path.
func grantCapped(s genv.ISession, amount int, diff *genv.FItemDiff) {
	IncItemGroupToDiff(s, &genv.FItem{Row: cms.Item[tCapGoodsNo], Amount: amount}, diff)
}

func capAction(t *testing.T, diff *genv.FItemDiff) *genv.FItemActionIncStack {
	t.Helper()
	for _, action := range diff.Actions {
		if ia, ok := action.(*genv.FItemActionIncStack); ok && ia.No() == tCapGoodsNo {
			return ia
		}
	}
	t.Fatal("no IncStack action for the capped goods")
	return nil
}

func TestCoalesceCapRecheck(t *testing.T) {
	installCapCmsFixtures(t)

	t.Run("fold within cap stays healthy", func(t *testing.T) {
		s := newCapSession(0)
		diff := genv.NewItemDiff()
		grantCapped(s, 60, diff)
		grantCapped(s, 30, diff) // folded 90 <= 100
		ia := capAction(t, diff)
		if ia.Err() != nil || len(diff.OverflowItems) != 0 {
			t.Fatalf("in-cap fold must stay healthy: err=%v overflow=%v", ia.Err(), diff.OverflowItems)
		}
		if ia.GetAmount() != 90 {
			t.Fatalf("folded amount = %d, want 90", ia.GetAmount())
		}
	})

	t.Run("fold past cap dies and records overflow", func(t *testing.T) {
		s := newCapSession(0)
		diff := genv.NewItemDiff()
		grantCapped(s, 60, diff) // finalized OK (60 <= 100)
		grantCapped(s, 50, diff) // folded 110 > 100 — the finalize re-entrancy gap
		ia := capAction(t, diff)
		if ia.Err() == nil {
			t.Fatal("over-cap fold must kill the action (silent cap violation otherwise)")
		}
		if len(diff.OverflowItems) != 1 || diff.OverflowItems[0] != tCapGoodsNo {
			t.Fatalf("OverflowItems = %v, want [%d]", diff.OverflowItems, tCapGoodsNo)
		}
	})

	t.Run("owned amount counts toward the folded cap", func(t *testing.T) {
		s := newCapSession(20)
		diff := genv.NewItemDiff()
		grantCapped(s, 60, diff) // 20+60 OK
		grantCapped(s, 30, diff) // 20+90 = 110 > 100
		if ia := capAction(t, diff); ia.Err() == nil {
			t.Fatal("owned+folded over cap must overflow")
		}
	})

	t.Run("fold onto an already-dead action stays dead without duplicate records", func(t *testing.T) {
		s := newCapSession(0)
		diff := genv.NewItemDiff()
		grantCapped(s, 150, diff) // finalize itself overflows (150 > 100)
		grantCapped(s, 10, diff)  // rides the dead action — must not panic or re-record
		ia := capAction(t, diff)
		if ia.Err() == nil {
			t.Fatal("dead action must stay dead")
		}
		if len(diff.OverflowItems) != 1 {
			t.Fatalf("OverflowItems recorded %d times, want 1", len(diff.OverflowItems))
		}
	})
}
