package genv

import (
	"fs1/cms"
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
