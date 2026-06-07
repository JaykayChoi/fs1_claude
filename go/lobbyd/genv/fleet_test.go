package genv

import (
	"database/sql"
	"encoding/json"
	"fs1/cms"
	"math"
	"testing"
)

func TestFleetAdd(t *testing.T) {
	f := NewFleet()
	if f.Count() != 0 {
		t.Fatalf("new fleet should be empty, got %d", f.Count())
	}

	item := &FFleetItem{Idx: cms.FDefaultFleetNo(1), PosX: 10, PosY: 20}
	f.Add(item)

	if f.Count() != 1 {
		t.Fatalf("expected count=1 after Add, got %d", f.Count())
	}
	got, ok := f.MapByIdx[cms.FDefaultFleetNo(1)]
	if !ok {
		t.Fatal("item not found by idx after Add")
	}
	if got.PosX != 10 || got.PosY != 20 {
		t.Fatalf("position mismatch: got (%d,%d), want (10,20)", got.PosX, got.PosY)
	}
}

func TestFleetAddMultiple(t *testing.T) {
	f := NewFleet()
	items := []*FFleetItem{
		{Idx: cms.FDefaultFleetNo(1), PosX: 1, PosY: 1},
		{Idx: cms.FDefaultFleetNo(2), PosX: 2, PosY: 2},
		{Idx: cms.FDefaultFleetNo(3), PosX: 3, PosY: 3},
	}
	for _, it := range items {
		f.Add(it)
	}

	if f.Count() != 3 {
		t.Fatalf("expected count=3, got %d", f.Count())
	}
	for _, it := range items {
		got, ok := f.MapByIdx[it.Idx]
		if !ok {
			t.Fatalf("idx %d missing", it.Idx)
		}
		if got != it {
			t.Fatalf("pointer mismatch for idx %d", it.Idx)
		}
	}
}

func TestFleetAddOverwrite(t *testing.T) {
	f := NewFleet()
	f.Add(&FFleetItem{Idx: cms.FDefaultFleetNo(1), PosX: 1, PosY: 1})
	f.Add(&FFleetItem{Idx: cms.FDefaultFleetNo(1), PosX: 9, PosY: 9})

	if f.Count() != 1 {
		t.Fatalf("expected count=1 (overwrite), got %d", f.Count())
	}
	got := f.MapByIdx[cms.FDefaultFleetNo(1)]
	if got.PosX != 9 || got.PosY != 9 {
		t.Fatalf("expected overwrite to (9,9), got (%d,%d)", got.PosX, got.PosY)
	}
}

func TestFleetRemove(t *testing.T) {
	f := NewFleet()
	f.Add(&FFleetItem{Idx: cms.FDefaultFleetNo(1)})
	f.Add(&FFleetItem{Idx: cms.FDefaultFleetNo(2)})

	f.Remove(cms.FDefaultFleetNo(1))
	if f.Count() != 1 {
		t.Fatalf("expected count=1 after remove, got %d", f.Count())
	}
	if _, ok := f.MapByIdx[cms.FDefaultFleetNo(1)]; ok {
		t.Fatal("idx 1 should be gone")
	}
	if _, ok := f.MapByIdx[cms.FDefaultFleetNo(2)]; !ok {
		t.Fatal("idx 2 should remain")
	}
}

func TestFleetRemoveMissing(t *testing.T) {
	f := NewFleet()
	f.Add(&FFleetItem{Idx: cms.FDefaultFleetNo(1)})

	// removing a missing idx must be a no-op (no panic)
	f.Remove(cms.FDefaultFleetNo(999))
	if f.Count() != 1 {
		t.Fatalf("count should remain 1, got %d", f.Count())
	}
}

// TestFleetCargoJson exercises the round-trip, NULL/empty→empty-slice, unknown
// key, and AverageCost int32 bounds contracts for fleet cargo serialization.
func TestFleetCargoJson(t *testing.T) {
	t.Run("round_trip", func(t *testing.T) {
		orig := []FFleetCargo{
			{ItemNo: cms.FItemNo(10), Amount: 500, AverageCost: 1234},
			{ItemNo: cms.FItemNo(20), Amount: 1, AverageCost: 0},
		}
		val, err := MarshalCargo(orig)
		if err != nil {
			t.Fatalf("MarshalCargo: %v", err)
		}
		if val == nil {
			t.Fatal("MarshalCargo: expected non-nil for non-empty cargo")
		}
		ns := sql.NullString{String: val.(string), Valid: true}
		got, err := UnmarshalCargo(ns)
		if err != nil {
			t.Fatalf("UnmarshalCargo: %v", err)
		}
		if len(got) != len(orig) {
			t.Fatalf("length mismatch: got %d, want %d", len(got), len(orig))
		}
		for i, c := range orig {
			if got[i] != c {
				t.Fatalf("cargo[%d]: got %+v, want %+v", i, got[i], c)
			}
		}
	})

	t.Run("null_db_value_returns_empty_slice", func(t *testing.T) {
		got, err := UnmarshalCargo(sql.NullString{Valid: false})
		if err != nil {
			t.Fatalf("unexpected error: %v", err)
		}
		if got == nil {
			t.Fatal("expected non-nil empty slice for NULL, got nil")
		}
		if len(got) != 0 {
			t.Fatalf("expected empty slice, got len=%d", len(got))
		}
	})

	t.Run("empty_string_returns_empty_slice", func(t *testing.T) {
		got, err := UnmarshalCargo(sql.NullString{String: "", Valid: true})
		if err != nil {
			t.Fatalf("unexpected error: %v", err)
		}
		if got == nil {
			t.Fatal("expected non-nil empty slice for empty string, got nil")
		}
		if len(got) != 0 {
			t.Fatalf("expected empty slice, got len=%d", len(got))
		}
	})

	t.Run("empty_cargo_marshals_to_null", func(t *testing.T) {
		val, err := MarshalCargo([]FFleetCargo{})
		if err != nil {
			t.Fatalf("MarshalCargo: %v", err)
		}
		if val != nil {
			t.Fatalf("expected nil for empty cargo, got %v", val)
		}
		val2, err := MarshalCargo(nil)
		if err != nil {
			t.Fatalf("MarshalCargo(nil): %v", err)
		}
		if val2 != nil {
			t.Fatalf("expected nil for nil cargo, got %v", val2)
		}
	})

	t.Run("unknown_extra_key_ignored", func(t *testing.T) {
		// A JSON object with a key unknown to FFleetCargo must not error.
		// This ensures forward compatibility when new fields are added to the
		// schema before older server builds are retired.
		// item_no is marshaled as a quoted string by cms.FItemNo.MarshalJSON.
		// amount and average_cost use standard Go JSON (bare numbers).
		raw := `[{"item_no":"7","amount":3,"average_cost":100,"future_field":"x"}]`
		ns := sql.NullString{String: raw, Valid: true}
		got, err := UnmarshalCargo(ns)
		if err != nil {
			t.Fatalf("unexpected error on unknown key: %v", err)
		}
		if len(got) != 1 {
			t.Fatalf("expected 1 cargo item, got %d", len(got))
		}
		if int(got[0].ItemNo) != 7 || got[0].Amount != 3 || got[0].AverageCost != 100 {
			t.Fatalf("unexpected cargo values: %+v", got[0])
		}
	})

	t.Run("average_cost_int32_bounds", func(t *testing.T) {
		// AverageCost is int32; verify max and min values survive the
		// marshal→unmarshal round-trip without overflow or sign loss.
		cases := []int32{0, 1, math.MaxInt32, math.MinInt32}
		for _, v := range cases {
			orig := []FFleetCargo{{ItemNo: cms.FItemNo(1), Amount: 1, AverageCost: v}}
			b, err := json.Marshal(orig)
			if err != nil {
				t.Fatalf("json.Marshal(%d): %v", v, err)
			}
			ns := sql.NullString{String: string(b), Valid: true}
			got, err := UnmarshalCargo(ns)
			if err != nil {
				t.Fatalf("UnmarshalCargo(%d): %v", v, err)
			}
			if got[0].AverageCost != v {
				t.Fatalf("AverageCost round-trip: got %d, want %d", got[0].AverageCost, v)
			}
		}
	})
}
