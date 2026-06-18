package item

// DB-free unit tests for the cargo handler's pure slice helpers. These guard the
// decrement-and-drop-at-zero invariant (an emptied slot must disappear so the fleet
// marshals to SQL NULL) and the slot lookup the sufficiency gate relies on.

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"testing"
)

const (
	tHelperNoA cms.FItemNo = 71001
	tHelperNoB cms.FItemNo = 71002
)

func TestDecrementCargoSlot(t *testing.T) {
	base := []genv.FFleetCargo{
		{ItemNo: tHelperNoA, Amount: 10, AverageCost: 7},
		{ItemNo: tHelperNoB, Amount: 5, AverageCost: 3},
	}

	t.Run("partial decrement keeps slot and AverageCost", func(t *testing.T) {
		out := decrementCargoSlot(base, tHelperNoA, 4)
		if len(out) != 2 {
			t.Fatalf("want 2 slots, got %d", len(out))
		}
		if out[0].ItemNo != tHelperNoA || out[0].Amount != 6 || out[0].AverageCost != 7 {
			t.Fatalf("slot A = %+v, want {amount 6, cost 7}", out[0])
		}
		// Input slice not mutated.
		if base[0].Amount != 10 {
			t.Fatalf("input mutated: %+v", base[0])
		}
	})

	t.Run("decrement to zero drops the slot", func(t *testing.T) {
		out := decrementCargoSlot(base, tHelperNoB, 5)
		if len(out) != 1 {
			t.Fatalf("want emptied slot dropped (1 left), got %d", len(out))
		}
		if out[0].ItemNo != tHelperNoA {
			t.Fatalf("wrong slot survived: %+v", out[0])
		}
	})

	t.Run("decrement all slots yields empty slice (marshals NULL)", func(t *testing.T) {
		out := decrementCargoSlot([]genv.FFleetCargo{{ItemNo: tHelperNoA, Amount: 3}}, tHelperNoA, 3)
		if len(out) != 0 {
			t.Fatalf("want 0 slots, got %d", len(out))
		}
		val, err := genv.MarshalCargo(out)
		if err != nil {
			t.Fatalf("marshal failed: %v", err)
		}
		if val != nil {
			t.Fatalf("empty cargo should marshal to NULL (nil), got %v", val)
		}
	})
}

func TestFindCargoSlot(t *testing.T) {
	cargo := []genv.FFleetCargo{
		{ItemNo: tHelperNoA, Amount: 10, AverageCost: 7},
		{ItemNo: tHelperNoB, Amount: 5, AverageCost: 3},
	}
	if slot := findCargoSlot(cargo, tHelperNoB); slot == nil || slot.Amount != 5 || slot.AverageCost != 3 {
		t.Fatalf("findCargoSlot(B) = %+v, want {amount 5, cost 3}", slot)
	}
	if slot := findCargoSlot(cargo, cms.FItemNo(99999)); slot != nil {
		t.Fatalf("findCargoSlot(absent) = %+v, want nil", slot)
	}
	if slot := findCargoSlot(nil, tHelperNoA); slot != nil {
		t.Fatalf("findCargoSlot(nil cargo) = %+v, want nil", slot)
	}
}
