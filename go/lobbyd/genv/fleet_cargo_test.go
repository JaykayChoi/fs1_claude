package genv

// DB-free unit tests for the shared cargo helpers (CargoTotal / MergeCargo) that both
// route/trade and route/item depend on. The blend here is the LOAD path's mirror of the
// itemstore average_cost blend, so its truncation behaviour is pinned the same way.

import (
	"fs1/cms"
	"testing"
)

const (
	tCargoNoA cms.FItemNo = 70001
	tCargoNoB cms.FItemNo = 70002
)

func TestCargoTotal(t *testing.T) {
	tests := []struct {
		name  string
		cargo []FFleetCargo
		want  int64
	}{
		{"nil", nil, 0},
		{"empty", []FFleetCargo{}, 0},
		{"one slot", []FFleetCargo{{ItemNo: tCargoNoA, Amount: 30}}, 30},
		{"two slots sum", []FFleetCargo{
			{ItemNo: tCargoNoA, Amount: 30}, {ItemNo: tCargoNoB, Amount: 12}}, 42},
		{"at cap", []FFleetCargo{{ItemNo: tCargoNoA, Amount: FleetCargoMax}}, FleetCargoMax},
	}
	for _, tc := range tests {
		t.Run(tc.name, func(t *testing.T) {
			if got := CargoTotal(tc.cargo); got != tc.want {
				t.Errorf("CargoTotal = %d, want %d", got, tc.want)
			}
		})
	}
}

func TestMergeCargo_NewSlotTakesUnitPrice(t *testing.T) {
	// Merging into an empty cargo appends a fresh slot whose AverageCost is the unit price.
	out := MergeCargo(nil, tCargoNoA, 10, 80)
	if len(out) != 1 {
		t.Fatalf("want 1 slot, got %d", len(out))
	}
	if out[0].ItemNo != tCargoNoA || out[0].Amount != 10 || out[0].AverageCost != 80 {
		t.Fatalf("new slot = %+v, want {%d, 10, 80}", out[0], tCargoNoA)
	}
}

func TestMergeCargo_BlendsExistingSlot(t *testing.T) {
	// Existing 100 @ cost100 + 100 @ cost0 -> 200 @ cost50 (the spec acceptance, load side).
	in := []FFleetCargo{{ItemNo: tCargoNoA, Amount: 100, AverageCost: 100}}
	out := MergeCargo(in, tCargoNoA, 100, 0)
	if len(out) != 1 {
		t.Fatalf("merge should not append, got %d slots", len(out))
	}
	if out[0].Amount != 200 || out[0].AverageCost != 50 {
		t.Fatalf("blended slot = {amount %d, cost %d}, want {200, 50}", out[0].Amount, out[0].AverageCost)
	}
	// Input slice must not be mutated (handler builds on a copy before the tx commits).
	if in[0].Amount != 100 || in[0].AverageCost != 100 {
		t.Fatalf("input slice mutated: %+v", in[0])
	}
}

func TestMergeCargo_TruncatesWide(t *testing.T) {
	// int64 intermediates: 100000@100000 + 100000@0 -> 50000 (overflows int32 mid-calc if naive).
	in := []FFleetCargo{{ItemNo: tCargoNoA, Amount: 100000, AverageCost: 100000}}
	out := MergeCargo(in, tCargoNoA, 100000, 0)
	if out[0].AverageCost != 50000 || out[0].Amount != 200000 {
		t.Fatalf("wide blend = {amount %d, cost %d}, want {200000, 50000}", out[0].Amount, out[0].AverageCost)
	}
}

func TestMergeCargo_OtherSlotsUntouched(t *testing.T) {
	in := []FFleetCargo{
		{ItemNo: tCargoNoA, Amount: 50, AverageCost: 10},
		{ItemNo: tCargoNoB, Amount: 20, AverageCost: 5},
	}
	out := MergeCargo(in, tCargoNoB, 20, 15)
	// Slot A unchanged; slot B blended (20@5 + 20@15)/40 = 10.
	if out[0].ItemNo != tCargoNoA || out[0].Amount != 50 || out[0].AverageCost != 10 {
		t.Fatalf("slot A changed: %+v", out[0])
	}
	if out[1].Amount != 40 || out[1].AverageCost != 10 {
		t.Fatalf("slot B = {amount %d, cost %d}, want {40, 10}", out[1].Amount, out[1].AverageCost)
	}
}

func TestCargoAmountByNo(t *testing.T) {
	cargo := []FFleetCargo{
		{ItemNo: tCargoNoA, Amount: 30, AverageCost: 7},
		{ItemNo: tCargoNoB, Amount: 5, AverageCost: 2},
	}
	if got := CargoAmountByNo(cargo, tCargoNoA); got != 30 {
		t.Errorf("CargoAmountByNo(A) = %d, want 30", got)
	}
	if got := CargoAmountByNo(cargo, tCargoNoB); got != 5 {
		t.Errorf("CargoAmountByNo(B) = %d, want 5", got)
	}
	// Absent item → 0 (the cargo-fallback availability treats it as "carries none").
	if got := CargoAmountByNo(cargo, 99999); got != 0 {
		t.Errorf("CargoAmountByNo(absent) = %d, want 0", got)
	}
	if got := CargoAmountByNo(nil, tCargoNoA); got != 0 {
		t.Errorf("CargoAmountByNo(nil) = %d, want 0", got)
	}
}

func TestDecrementCargo_PartialPreservesAverageCost(t *testing.T) {
	in := []FFleetCargo{{ItemNo: tCargoNoA, Amount: 30, AverageCost: 7}}
	out, changed := DecrementCargo(in, tCargoNoA, 10)
	if !changed {
		t.Fatal("changed = false, want true")
	}
	if len(out) != 1 || out[0].Amount != 20 || out[0].AverageCost != 7 {
		t.Fatalf("out = %+v, want one slot {20, cost 7}", out)
	}
	// AverageCost is PRESERVED on decrement (never reblended).
	if in[0].Amount != 30 {
		t.Fatalf("input slice mutated: %+v", in[0])
	}
}

func TestDecrementCargo_ExactToZeroDropsSlot(t *testing.T) {
	in := []FFleetCargo{
		{ItemNo: tCargoNoA, Amount: 10, AverageCost: 7},
		{ItemNo: tCargoNoB, Amount: 5, AverageCost: 2},
	}
	out, changed := DecrementCargo(in, tCargoNoA, 10)
	if !changed {
		t.Fatal("changed = false, want true")
	}
	// Slot A drained to 0 is dropped entirely (emptied cargo → SQL NULL via MarshalCargo).
	if len(out) != 1 || out[0].ItemNo != tCargoNoB || out[0].Amount != 5 {
		t.Fatalf("out = %+v, want only slot B {5}", out)
	}
	// Draining the last slot yields an empty slice that marshals to NULL.
	emptied, _ := DecrementCargo([]FFleetCargo{{ItemNo: tCargoNoA, Amount: 4}}, tCargoNoA, 4)
	if len(emptied) != 0 {
		t.Fatalf("emptied = %+v, want empty slice", emptied)
	}
	if v, _ := MarshalCargo(emptied); v != nil {
		t.Fatalf("MarshalCargo(emptied) = %v, want nil (SQL NULL)", v)
	}
}

func TestDecrementCargo_AbsentAndOverdrawAreNoOps(t *testing.T) {
	in := []FFleetCargo{{ItemNo: tCargoNoA, Amount: 10, AverageCost: 7}}
	// Absent item → unchanged.
	if out, changed := DecrementCargo(in, tCargoNoB, 3); changed || len(out) != 1 {
		t.Fatalf("absent decrement changed cargo: changed=%v out=%+v", changed, out)
	}
	// Over-draw (amount > slot) is a fail-safe no-op (never partial-consumes past the slot).
	if out, changed := DecrementCargo(in, tCargoNoA, 11); changed || out[0].Amount != 10 {
		t.Fatalf("over-draw mutated cargo: changed=%v out=%+v", changed, out)
	}
	// Non-positive amount → no-op.
	if _, changed := DecrementCargo(in, tCargoNoA, 0); changed {
		t.Fatal("zero-amount decrement reported changed")
	}
}
