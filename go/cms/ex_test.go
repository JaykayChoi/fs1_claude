package cms

import (
	"math"
	"testing"
)

// TestUserLevelFromExp exercises the binary-search level resolution over a
// controlled set of thresholds. It is a white-box test (package cms) so it can
// inject gUserLevelThresholds directly instead of depending on real CMS data —
// the logic under test is the threshold walk, not the CSV contents.
//
// Thresholds model UserLevel rows: level 1 starts at 0 total Exp, level 2 at
// 100, level 3 at 300. The deliberately large level-4 threshold (> math.MaxInt32)
// guards against int32 truncation in the lookup.
func TestUserLevelFromExp(t *testing.T) {
	// Save and restore the package global so this test does not leak state into
	// any later test in the package that relies on real loaded data.
	saved := gUserLevelThresholds
	defer func() { gUserLevelThresholds = saved }()

	const aboveInt32 = int64(math.MaxInt32) + 1000 // 2_147_484_647
	gUserLevelThresholds = []fUserLevelThreshold{
		{requiredTotalExp: 0, level: 1},
		{requiredTotalExp: 100, level: 2},
		{requiredTotalExp: 300, level: 3},
		{requiredTotalExp: aboveInt32, level: 4},
	}

	cases := []struct {
		name     string
		totalExp int64
		want     int32
	}{
		{"zero exp → first level", 0, 1},
		{"below second threshold → first level", 99, 1},
		{"exactly at second threshold → second level", 100, 2},
		{"between second and third → second level", 299, 2},
		{"exactly at third threshold → third level", 300, 3},
		{"just below the >MaxInt32 threshold → third level", math.MaxInt32, 3},
		{"exactly at the >MaxInt32 threshold → top level (no truncation)", aboveInt32, 4},
		{"far beyond top threshold → top level", aboveInt32 * 2, 4},
	}

	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			got := UserLevelFromExp(tc.totalExp)
			if got != tc.want {
				t.Errorf("UserLevelFromExp(%d) = %d, want %d", tc.totalExp, got, tc.want)
			}
		})
	}
}

// TestShipyardLevelFromExp exercises the shipyard-level binary search over a
// controlled set of thresholds — the shipyard twin of TestUserLevelFromExp. White-box
// (package cms) so it injects gShipyardLevelThresholds directly instead of depending on
// real CMS data; the logic under test is the threshold walk, not the CSV contents.
func TestShipyardLevelFromExp(t *testing.T) {
	saved := gShipyardLevelThresholds
	defer func() { gShipyardLevelThresholds = saved }()

	gShipyardLevelThresholds = []fShipyardLevelThreshold{
		{requiredTotalExp: 0, level: 1},
		{requiredTotalExp: 50, level: 2},
		{requiredTotalExp: 150, level: 3},
	}

	cases := []struct {
		name     string
		totalExp int64
		want     int32
	}{
		{"zero exp → first level", 0, 1},
		{"below second threshold → first level", 49, 1},
		{"exactly at second threshold → second level", 50, 2},
		{"between second and third → second level", 149, 2},
		{"exactly at top threshold → top level", 150, 3},
		{"far beyond top threshold → top level", 10000, 3},
	}

	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			if got := ShipyardLevelFromExp(tc.totalExp); got != tc.want {
				t.Errorf("ShipyardLevelFromExp(%d) = %d, want %d", tc.totalExp, got, tc.want)
			}
		})
	}
}

// TestShipyardLevelFromExpEmpty verifies the empty-data guard: no ShipyardLevel rows
// means the function returns 0 rather than panicking on an empty slice.
func TestShipyardLevelFromExpEmpty(t *testing.T) {
	saved := gShipyardLevelThresholds
	defer func() { gShipyardLevelThresholds = saved }()

	gShipyardLevelThresholds = nil
	if got := ShipyardLevelFromExp(123); got != 0 {
		t.Errorf("ShipyardLevelFromExp on empty thresholds = %d, want 0", got)
	}
}

// TestUserLevelFromExpBelowFirstThreshold verifies that when the lowest level
// does not start at 0 (RequiredTotalExp > 0), a total below it still clamps up
// to that lowest level rather than returning 0.
func TestUserLevelFromExpBelowFirstThreshold(t *testing.T) {
	saved := gUserLevelThresholds
	defer func() { gUserLevelThresholds = saved }()

	gUserLevelThresholds = []fUserLevelThreshold{
		{requiredTotalExp: 50, level: 1},
		{requiredTotalExp: 200, level: 2},
	}

	if got := UserLevelFromExp(0); got != 1 {
		t.Errorf("UserLevelFromExp(0) = %d, want 1 (clamp to lowest level)", got)
	}
	if got := UserLevelFromExp(49); got != 1 {
		t.Errorf("UserLevelFromExp(49) = %d, want 1 (clamp to lowest level)", got)
	}
}

// TestUserLevelFromExpEmpty verifies the empty-data guard: no UserLevel rows
// means the function returns 0 rather than panicking on an empty slice.
func TestUserLevelFromExpEmpty(t *testing.T) {
	saved := gUserLevelThresholds
	defer func() { gUserLevelThresholds = saved }()

	gUserLevelThresholds = nil
	if got := UserLevelFromExp(123); got != 0 {
		t.Errorf("UserLevelFromExp on empty thresholds = %d, want 0", got)
	}
}

// TestLoadExpItemNo exercises the Exp-item resolution over controlled ItemArr
// contents: exactly one Exp item resolves to its No; no Exp item leaves
// ItemNoInvalid; more than one Exp item is a data-integrity error.
func TestLoadExpItemNo(t *testing.T) {
	savedArr := ItemArr
	savedNo := ExpItemNo
	defer func() {
		ItemArr = savedArr
		ExpItemNo = savedNo
	}()

	t.Run("single Exp item resolves", func(t *testing.T) {
		ItemArr = FItemArr{
			{No: 1, ItemType: ItemTypeMoney},
			{No: 7, ItemType: ItemTypeExp},
			{No: 9, ItemType: ItemTypeMoney},
		}
		ExpItemNo = ItemNoInvalid
		if err := loadExpItemNo(); err != nil {
			t.Fatalf("loadExpItemNo returned error: %v", err)
		}
		if ExpItemNo != FItemNo(7) {
			t.Errorf("ExpItemNo = %d, want 7", ExpItemNo)
		}
	})

	t.Run("no Exp item leaves ItemNoInvalid", func(t *testing.T) {
		ItemArr = FItemArr{{No: 1, ItemType: ItemTypeMoney}}
		ExpItemNo = FItemNo(99) // ensure it gets reset
		if err := loadExpItemNo(); err != nil {
			t.Fatalf("loadExpItemNo returned error: %v", err)
		}
		if !ExpItemNo.IsInvalid() {
			t.Errorf("ExpItemNo = %d, want ItemNoInvalid (0)", ExpItemNo)
		}
	})

	t.Run("multiple Exp items is an error", func(t *testing.T) {
		ItemArr = FItemArr{
			{No: 7, ItemType: ItemTypeExp},
			{No: 8, ItemType: ItemTypeExp},
		}
		ExpItemNo = ItemNoInvalid
		if err := loadExpItemNo(); err == nil {
			t.Error("loadExpItemNo expected an error for duplicate Exp items, got nil")
		}
	})
}
