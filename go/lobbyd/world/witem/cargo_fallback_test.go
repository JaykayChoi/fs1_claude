package witem

// DB-free unit tests for the pure cargo-fallback split arithmetic. The full
// ConsumeWithCargoFallback path (store-backed) is exercised by the route-level
// facility tests; here we pin the itemstore-first / cargo-shortfall split and its
// invPart+cargoPart==need invariant in isolation.

import (
	"fs1/cms"
	"testing"
)

func TestSplitConsume(t *testing.T) {
	tests := []struct {
		name                       string
		need, inv, cargoAvail      int64
		wantInv, wantCargo         int64
		wantOk                     bool
	}{
		{"itemstore covers all", 5, 10, 0, 5, 0, true},
		{"itemstore exact", 5, 5, 0, 5, 0, true},
		{"itemstore short, cargo covers shortfall", 5, 2, 10, 2, 3, true},
		{"itemstore empty, cargo covers all", 5, 0, 5, 0, 5, true},
		{"combined exact", 5, 2, 3, 2, 3, true},
		{"insufficient even with cargo", 5, 0, 3, 0, 0, false},
		{"insufficient, cargo not counted (not docked → cargoAvail 0)", 5, 4, 0, 0, 0, false},
		{"zero need", 0, 0, 0, 0, 0, true},
	}
	for _, tc := range tests {
		t.Run(tc.name, func(t *testing.T) {
			invPart, cargoPart, ok := splitConsume(tc.need, tc.inv, tc.cargoAvail)
			if ok != tc.wantOk {
				t.Fatalf("ok = %v, want %v", ok, tc.wantOk)
			}
			if !ok {
				return
			}
			if invPart != tc.wantInv || cargoPart != tc.wantCargo {
				t.Fatalf("split = (inv %d, cargo %d), want (inv %d, cargo %d)",
					invPart, cargoPart, tc.wantInv, tc.wantCargo)
			}
			// The core invariant the whole feature rests on.
			if invPart+cargoPart != tc.need {
				t.Fatalf("invariant broken: invPart(%d)+cargoPart(%d) != need(%d)",
					invPart, cargoPart, tc.need)
			}
			// Itemstore is always drained first: invPart == min(need, inv).
			if invPart != min(tc.need, tc.inv) {
				t.Fatalf("invPart = %d, want min(need,inv) = %d", invPart, min(tc.need, tc.inv))
			}
		})
	}
}

func TestFoldMaterialNeeds(t *testing.T) {
	const (
		noA cms.FItemNo = 80001
		noB cms.FItemNo = 80002
	)
	// Duplicate ItemNo sums; a short amounts array defaults the missing entry to 1.
	got := FoldMaterialNeeds([]cms.FItemNo{noA, noB, noA}, []int32{2, 3})
	if got[noA] != 3 {
		t.Errorf("need[A] = %d, want 3 (2 + default 1)", got[noA])
	}
	if got[noB] != 3 {
		t.Errorf("need[B] = %d, want 3", got[noB])
	}
	if len(got) != 2 {
		t.Errorf("len = %d, want 2 distinct ItemNos", len(got))
	}
}
