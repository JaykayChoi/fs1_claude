package witem

// item_avgcost_test.go — DB-free unit tests for the average_cost (보관 원가) weighted-
// average blend injected at finalizeItemActionInc. cms.Item is a mutable package map, so
// the tests construct just the goods rows they need (no CSV load). The blend is driven
// through the REAL grant path IncItemGroupToDiff → finalizeItemActionInc and the resulting
// FItemActionIncStack.BlendedAverageCost is asserted. CMS globals are mutated, so no t.Parallel.

import (
	"fs1/cms"
	"fs1/common/sqflake"
	"fs1/lobbyd/genv"
	"testing"
)

const (
	tAvgGoodsNo cms.FItemNo = 91001 // Goods-type stack item (MaxAmount 0 → unlimited)
)

// fakeAvgSession implements only the ISession methods the blend/apply paths touch:
// Store() (finalize + apply read s.Store().Inven) and CanLogItemDiff() (apply gates its
// debug log on it). Any other call panics via the nil embedded interface, surfacing
// accidental dependencies.
type fakeAvgSession struct {
	genv.ISession
	store *genv.FStore
}

func (this *fakeAvgSession) Store() *genv.FStore  { return this.store }
func (this *fakeAvgSession) CanLogItemDiff() bool { return false }

func installAvgCostCmsFixtures(t *testing.T) {
	t.Helper()
	// GenId() (called by finalize when creating a brand-new stack) needs the package
	// sqflake generator; the server normally inits it via witem.Init. Init it once for
	// the DB-free unit tests (node 0 is fine — ids only need to be unique within a test).
	if gIdGen == nil {
		gIdGen = sqflake.NewGen(0)
	}
	cms.Item[tAvgGoodsNo] = &cms.FItemRow{No: tAvgGoodsNo, ItemType: cms.ItemTypeGoods}
	t.Cleanup(func() { delete(cms.Item, tAvgGoodsNo) })
}

// newAvgSession builds a session whose inventory optionally pre-holds one stack of
// tAvgGoodsNo with (oldAmount, oldCost). oldAmount <= 0 means "no existing stack".
func newAvgSession(oldAmount int, oldCost int32) *fakeAvgSession {
	store := genv.NewStore()
	store.Inven = genv.NewInventory()
	if oldAmount > 0 {
		store.Inven.MapByItemNo[tAvgGoodsNo] = &genv.FStackItem{
			Id:          cms.FItemId(tAvgGoodsNo),
			Row:         cms.Item[tAvgGoodsNo],
			Amount:      oldAmount,
			AverageCost: oldCost,
		}
	}
	return &fakeAvgSession{store: store}
}

// grantThroughFinalize drives one stack grant of (addAmount, incomingCost) through the
// real IncItemGroupToDiff path and returns the produced IncStack action (post-finalize).
func grantThroughFinalize(t *testing.T, s genv.ISession, addAmount int, incomingCost int32) *genv.FItemActionIncStack {
	t.Helper()
	diff := genv.NewItemDiff()
	IncItemGroupToDiff(s, &genv.FItem{
		Row:          cms.Item[tAvgGoodsNo],
		Amount:       addAmount,
		IncomingCost: incomingCost,
	}, diff)
	for _, action := range diff.Actions {
		if ia, ok := action.(*genv.FItemActionIncStack); ok {
			return ia
		}
	}
	t.Fatalf("no IncStack action produced for grant(add=%d, cost=%d)", addAmount, incomingCost)
	return nil
}

func TestFinalizeItemActionInc_AverageCostBlend(t *testing.T) {
	installAvgCostCmsFixtures(t)

	tests := []struct {
		name         string
		oldAmount    int
		oldCost      int32
		addAmount    int
		incomingCost int32 // 0 for every normal grant; cargo slot cost for unload
		wantBlended  int32
	}{
		// Brand-new stack, normal grant (incomingCost defaults 0) → cost 0 (short-circuit).
		{"new stack, cost-0 grant", 0, 0, 100, 0, 0},
		// Spec acceptance: 원가100×100 + 획득(원가0)×100 → 원가50×200.
		{"merge cost100x100 + cost0x100 -> 50", 100, 100, 100, 0, 50},
		// Unload grant carrying a nonzero cargo cost blends into an existing stack.
		{"merge cost100x100 + unload cost40x100 -> 70", 100, 100, 100, 40, 70},
		// First-ever unload of a new item type: empty stack + nonzero incoming → cost == incoming.
		{"new stack, unload cost80x10 -> 80", 0, 0, 10, 80, 80},
		// Explicit cost-0 short-circuit onto a cost-0 existing stack stays 0.
		{"merge cost0x50 + cost0x50 -> 0", 50, 0, 50, 0, 0},
		// int64 intermediates: 100000*100000 overflows int32 but the wide math is exact.
		{"large amounts no int32 overflow -> 50000", 100000, 100000, 100000, 0, 50000},
	}

	for _, tc := range tests {
		t.Run(tc.name, func(t *testing.T) {
			s := newAvgSession(tc.oldAmount, tc.oldCost)
			ia := grantThroughFinalize(t, s, tc.addAmount, tc.incomingCost)
			if ia.BlendedAverageCost != tc.wantBlended {
				t.Errorf("BlendedAverageCost = %d, want %d", ia.BlendedAverageCost, tc.wantBlended)
			}
		})
	}
}

// Div-by-zero guard: a degenerate 0-amount grant onto an empty stack must not panic and
// yields cost 0. (amount==0 bypasses the overflow check at item.go:608, reaching the guard.)
func TestFinalizeItemActionInc_DivByZeroGuard(t *testing.T) {
	installAvgCostCmsFixtures(t)
	s := newAvgSession(0, 0)
	ia := grantThroughFinalize(t, s, 0, 0)
	if ia.BlendedAverageCost != 0 {
		t.Errorf("BlendedAverageCost = %d, want 0 (div-by-zero guard)", ia.BlendedAverageCost)
	}
}

// Re-entrancy: finalizeItemActionInc may be invoked multiple times on the same action
// (re-entrancy guard ia.Id != ItemIdInvalid). The blend must be computed ONCE (first pass)
// and left unchanged on a second invocation.
func TestFinalizeItemActionInc_BlendComputedOnce(t *testing.T) {
	installAvgCostCmsFixtures(t)
	s := newAvgSession(100, 100)
	diff := genv.NewItemDiff()
	IncItemGroupToDiff(s, &genv.FItem{Row: cms.Item[tAvgGoodsNo], Amount: 100, IncomingCost: 40}, diff)

	ia := diff.Actions[0].(*genv.FItemActionIncStack)
	first := ia.BlendedAverageCost
	if first != 70 {
		t.Fatalf("first-pass blend = %d, want 70", first)
	}
	// Second finalize on the same action must no-op the blend (guard breaks before recompute).
	finalizeItemActionInc(s, ia, diff)
	if ia.BlendedAverageCost != first {
		t.Errorf("blend changed on re-finalize: %d -> %d, want stable", first, ia.BlendedAverageCost)
	}
}

// Memory mirror: applyItemActionIncStack copies BlendedAverageCost onto the in-memory stack
// (both brand-new creation and merge into an existing stack).
func TestApplyItemActionIncStack_CopiesAverageCost(t *testing.T) {
	installAvgCostCmsFixtures(t)

	t.Run("new stack creation sets AverageCost", func(t *testing.T) {
		s := newAvgSession(0, 0)
		ia := grantThroughFinalize(t, s, 10, 80) // first-ever unload → cost 80
		applyItemActionIncStack(s, ia)
		got := s.Store().Inven.MapByItemNo[tAvgGoodsNo].ToStackItem()
		if got.AverageCost != 80 || got.Amount != 10 {
			t.Errorf("new stack = {amount %d, cost %d}, want {10, 80}", got.Amount, got.AverageCost)
		}
	})

	t.Run("merge updates AverageCost on existing stack", func(t *testing.T) {
		s := newAvgSession(100, 100)
		ia := grantThroughFinalize(t, s, 100, 0) // 100x100 + 100x0 → 50
		applyItemActionIncStack(s, ia)
		got := s.Store().Inven.MapByItemNo[tAvgGoodsNo].ToStackItem()
		if got.AverageCost != 50 || got.Amount != 200 {
			t.Errorf("merged stack = {amount %d, cost %d}, want {200, 50}", got.Amount, got.AverageCost)
		}
	})
}

// Regression guard: a normal grant that never sets IncomingCost must leave existing cost
// untouched when both costs are 0 (the common production/mail/quest path).
func TestFinalizeItemActionInc_NormalGrantsStayZeroCost(t *testing.T) {
	installAvgCostCmsFixtures(t)
	s := newAvgSession(0, 0)
	for i := range 3 {
		ia := grantThroughFinalize(t, s, 25, 0)
		if ia.BlendedAverageCost != 0 {
			t.Fatalf("normal grant #%d blended cost = %d, want 0", i, ia.BlendedAverageCost)
		}
		applyItemActionIncStack(s, ia)
	}
	if got := s.Store().Inven.MapByItemNo[tAvgGoodsNo].ToStackItem(); got.AverageCost != 0 {
		t.Errorf("after 3 cost-0 grants AverageCost = %d, want 0", got.AverageCost)
	}
}
