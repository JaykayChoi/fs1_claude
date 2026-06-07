package witem

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/serr"
	"testing"
)

// storage_test.go — table-driven unit tests for the Phase 3 storage capacity
// gate. Fully DB-free: cms.Item / cms.Facility / cms.StorageLevel are exported
// mutable package maps, so the tests construct just the rows they need rather
// than loading CSV. Item No / facility No / level numbers below are arbitrary
// test fixtures (they do not have to match the real CMS).

// Test fixture CMS numbers.
const (
	tGoodsItemNo1  cms.FItemNo = 90001 // Goods-type stack item
	tGoodsItemNo2  cms.FItemNo = 90002 // another Goods-type stack item
	tMoneyItemNo   cms.FItemNo = 90003 // Money (vault) — never counted
	tExpItemNo     cms.FItemNo = 90004 // Exp (vault) — never counted
	tStorageFacNo  cms.FFacilityNo = 90010 // storage-typed facility
	tNonStorageFac cms.FFacilityNo = 90011 // non-storage facility (House)
)

// installStorageCmsFixtures registers the CMS rows used by the storage tests
// into the global cms maps and returns a cleanup that removes them so the maps
// are left as found (tests must not leak fixture rows into other tests).
func installStorageCmsFixtures(t *testing.T) {
	t.Helper()

	cms.Item[tGoodsItemNo1] = &cms.FItemRow{No: tGoodsItemNo1, ItemType: cms.ItemTypeGoods}
	cms.Item[tGoodsItemNo2] = &cms.FItemRow{No: tGoodsItemNo2, ItemType: cms.ItemTypeGoods}
	cms.Item[tMoneyItemNo] = &cms.FItemRow{No: tMoneyItemNo, ItemType: cms.ItemTypeMoney}
	cms.Item[tExpItemNo] = &cms.FItemRow{No: tExpItemNo, ItemType: cms.ItemTypeExp}

	cms.Facility[tStorageFacNo] = &cms.FFacilityRow{No: tStorageFacNo, FacilityType: cms.FacilityTypeStorage}
	cms.Facility[tNonStorageFac] = &cms.FFacilityRow{No: tNonStorageFac, FacilityType: cms.FacilityTypeHouse}

	// StorageLevel rows 1..3 with ascending capacities; lv1 Capacity=100.
	cms.StorageLevel[1] = &cms.FStorageLevelRow{No: 1, Capacity: 100}
	cms.StorageLevel[2] = &cms.FStorageLevelRow{No: 2, Capacity: 150}
	cms.StorageLevel[3] = &cms.FStorageLevelRow{No: 3, Capacity: 200}

	t.Cleanup(func() {
		delete(cms.Item, tGoodsItemNo1)
		delete(cms.Item, tGoodsItemNo2)
		delete(cms.Item, tMoneyItemNo)
		delete(cms.Item, tExpItemNo)
		delete(cms.Facility, tStorageFacNo)
		delete(cms.Facility, tNonStorageFac)
		delete(cms.StorageLevel, 1)
		delete(cms.StorageLevel, 2)
		delete(cms.StorageLevel, 3)
	})
}

// newInvenWith builds an inventory whose MapByItemNo holds one stack group per
// (itemNo, amount) pair. Item rows are taken from cms.Item (installed above).
func newInvenWith(t *testing.T, amounts map[cms.FItemNo]int) *genv.FInven {
	t.Helper()
	inven := genv.NewInventory()
	for itemNo, amount := range amounts {
		row := cms.Item[itemNo]
		if row == nil {
			t.Fatalf("test fixture missing cms.Item[%d]", itemNo)
		}
		inven.MapByItemNo[itemNo] = &genv.FStackItem{
			Id:     cms.FItemId(itemNo), // arbitrary unique id for the test
			Row:    row,
			Amount: amount,
		}
	}
	return inven
}

// newStorageStore builds a FStore with a single facility in the given state and
// storage level (level applied via SetOpt so the unexported storageLevel cache
// is set the same way the production load path does).
func newStorageStore(facNo cms.FFacilityNo, state cms.EFacilityState, level int) *genv.FStore {
	store := genv.NewStore()
	store.Facility = genv.NewFacility()
	item := &genv.FFacilityItem{
		Id:    cms.FFacilityId(1),
		No:    facNo,
		State: state,
	}
	if level > 0 {
		item.SetOpt(`{"level":` + itoa(level) + `}`)
	}
	store.Facility.Add(item)
	return store
}

// itoa is a tiny local int→string for building the opt JSON (avoids importing
// strconv just for the test fixtures).
func itoa(n int) string {
	if n == 0 {
		return "0"
	}
	neg := n < 0
	if neg {
		n = -n
	}
	var buf [20]byte
	i := len(buf)
	for n > 0 {
		i--
		buf[i] = byte('0' + n%10)
		n /= 10
	}
	if neg {
		i--
		buf[i] = '-'
	}
	return string(buf[i:])
}

// incStackDiff builds a diff containing one IncStack action per (itemNo, amount).
func incStackDiff(t *testing.T, incs map[cms.FItemNo]int) *genv.FItemDiff {
	t.Helper()
	diff := genv.NewItemDiff()
	for itemNo, amount := range incs {
		row := cms.Item[itemNo]
		if row == nil {
			t.Fatalf("test fixture missing cms.Item[%d]", itemNo)
		}
		diff.Actions = append(diff.Actions, genv.NewItemActionIncStack(row, 0, amount))
	}
	return diff
}

func TestUsedCapacity(t *testing.T) {
	installStorageCmsFixtures(t)

	tests := []struct {
		name    string
		amounts map[cms.FItemNo]int
		want    int64
	}{
		{"empty inventory", map[cms.FItemNo]int{}, 0},
		{"goods only", map[cms.FItemNo]int{tGoodsItemNo1: 30}, 30},
		{"multiple goods stacks", map[cms.FItemNo]int{tGoodsItemNo1: 30, tGoodsItemNo2: 12}, 42},
		{"mixed money/exp/goods counts goods only",
			map[cms.FItemNo]int{tGoodsItemNo1: 30, tMoneyItemNo: 999, tExpItemNo: 500}, 30},
	}

	for _, tc := range tests {
		t.Run(tc.name, func(t *testing.T) {
			inven := newInvenWith(t, tc.amounts)
			if got := UsedCapacity(inven); got != tc.want {
				t.Errorf("UsedCapacity = %d, want %d", got, tc.want)
			}
		})
	}

	// nil inventory is tolerated (returns 0).
	if got := UsedCapacity(nil); got != 0 {
		t.Errorf("UsedCapacity(nil) = %d, want 0", got)
	}
}

func TestStorageCapacity(t *testing.T) {
	installStorageCmsFixtures(t)

	tests := []struct {
		name  string
		store *genv.FStore
		want  int64
	}{
		{"no facilities -> 0", func() *genv.FStore {
			s := genv.NewStore()
			s.Facility = genv.NewFacility()
			return s
		}(), 0},
		{"nil facility store -> 0", genv.NewStore(), 0},
		{"storage in Inventory state -> 0",
			newStorageStore(tStorageFacNo, cms.FacilityStateInventory, 1), 0},
		{"storage Placed lv1 -> Capacity 100",
			newStorageStore(tStorageFacNo, cms.FacilityStatePlaced, 1), 100},
		{"storage Placed lv2 -> Capacity 150",
			newStorageStore(tStorageFacNo, cms.FacilityStatePlaced, 2), 150},
		{"storage Placed level 0 (missing row) -> 0",
			newStorageStore(tStorageFacNo, cms.FacilityStatePlaced, 0), 0},
		{"storage Placed level 31 (missing row) -> 0",
			newStorageStore(tStorageFacNo, cms.FacilityStatePlaced, 31), 0},
		{"non-storage facility placed -> 0",
			newStorageStore(tNonStorageFac, cms.FacilityStatePlaced, 1), 0},
	}

	for _, tc := range tests {
		t.Run(tc.name, func(t *testing.T) {
			if got := StorageCapacity(tc.store); got != tc.want {
				t.Errorf("StorageCapacity = %d, want %d", got, tc.want)
			}
		})
	}

	// nil store is tolerated (returns 0).
	if got := StorageCapacity(nil); got != 0 {
		t.Errorf("StorageCapacity(nil) = %d, want 0", got)
	}
}

func TestGoodsNetIncreaseOf(t *testing.T) {
	installStorageCmsFixtures(t)

	// pure Inc: +30 goods -> net 30
	t.Run("pure inc", func(t *testing.T) {
		diff := incStackDiff(t, map[cms.FItemNo]int{tGoodsItemNo1: 30})
		if got := GoodsNetIncreaseOf(diff); got != 30 {
			t.Errorf("net = %d, want 30", got)
		}
	})

	// Inc + Dec on different goods nets to (inc - dec).
	t.Run("inc plus dec nets", func(t *testing.T) {
		diff := genv.NewItemDiff()
		diff.Actions = append(diff.Actions, genv.NewItemActionIncStack(cms.Item[tGoodsItemNo1], 0, 30))
		decItem := &genv.FStackItem{Id: 1, Row: cms.Item[tGoodsItemNo2], Amount: 50}
		diff.Actions = append(diff.Actions, genv.NewItemActionDecStack(decItem, 20))
		if got := GoodsNetIncreaseOf(diff); got != 10 {
			t.Errorf("net = %d, want 10", got)
		}
	})

	// Balanced exchange: -10 goods2 / +10 goods1 -> net 0.
	t.Run("balanced exchange nets zero", func(t *testing.T) {
		diff := genv.NewItemDiff()
		diff.Actions = append(diff.Actions, genv.NewItemActionIncStack(cms.Item[tGoodsItemNo1], 0, 10))
		decItem := &genv.FStackItem{Id: 1, Row: cms.Item[tGoodsItemNo2], Amount: 50}
		diff.Actions = append(diff.Actions, genv.NewItemActionDecStack(decItem, 10))
		if got := GoodsNetIncreaseOf(diff); got != 0 {
			t.Errorf("net = %d, want 0", got)
		}
	})

	// Money/Exp Inc excluded — vaults never contribute.
	t.Run("money and exp inc excluded", func(t *testing.T) {
		diff := genv.NewItemDiff()
		diff.Actions = append(diff.Actions, genv.NewItemActionIncStack(cms.Item[tMoneyItemNo], 0, 1000))
		diff.Actions = append(diff.Actions, genv.NewItemActionIncStack(cms.Item[tExpItemNo], 0, 500))
		diff.Actions = append(diff.Actions, genv.NewItemActionIncStack(cms.Item[tGoodsItemNo1], 0, 7))
		if got := GoodsNetIncreaseOf(diff); got != 7 {
			t.Errorf("net = %d, want 7 (only goods)", got)
		}
	})

	// Net-negative: pure consume -> net <= 0.
	t.Run("net negative", func(t *testing.T) {
		diff := genv.NewItemDiff()
		decItem := &genv.FStackItem{Id: 1, Row: cms.Item[tGoodsItemNo1], Amount: 50}
		diff.Actions = append(diff.Actions, genv.NewItemActionDecStack(decItem, 25))
		if got := GoodsNetIncreaseOf(diff); got > 0 {
			t.Errorf("net = %d, want <= 0", got)
		}
	})

	// Errored Inc action is skipped (not applied -> not counted).
	t.Run("errored action skipped", func(t *testing.T) {
		diff := genv.NewItemDiff()
		bad := genv.NewItemActionIncStack(cms.Item[tGoodsItemNo1], 0, 100)
		bad.Raise(errTestErrored)
		diff.Actions = append(diff.Actions, bad)
		diff.Actions = append(diff.Actions, genv.NewItemActionIncStack(cms.Item[tGoodsItemNo2], 0, 5))
		if got := GoodsNetIncreaseOf(diff); got != 5 {
			t.Errorf("net = %d, want 5 (errored skipped)", got)
		}
	})

	// nil diff tolerated.
	if got := GoodsNetIncreaseOf(nil); got != 0 {
		t.Errorf("GoodsNetIncreaseOf(nil) = %d, want 0", got)
	}
}

// errTestErrored is a sentinel used to mark an action as failed in tests.
var errTestErrored = &testError{}

type testError struct{}

func (e *testError) Error() string { return "test errored action" }

func TestValidateOptionalDiff_CapacityGate(t *testing.T) {
	installStorageCmsFixtures(t)

	// Placed lv1 storage: capacity 100.
	store := newStorageStore(tStorageFacNo, cms.FacilityStatePlaced, 1)

	tests := []struct {
		name      string
		used      int // existing goods amount in inventory
		incAmount int // net goods increase from the diff
		wantErr   bool
	}{
		{"boundary used+net == capacity passes", 90, 10, false}, // 90+10 == 100 -> pass (<=)
		{"under capacity passes", 50, 10, false},
		{"over by 1 fails", 90, 11, true}, // 90+11 == 101 > 100 -> fail
		{"net zero passes even at capacity", 100, 0, false},
	}

	for _, tc := range tests {
		t.Run(tc.name, func(t *testing.T) {
			inven := newInvenWith(t, map[cms.FItemNo]int{tGoodsItemNo1: tc.used})
			var diff *genv.FItemDiff
			if tc.incAmount > 0 {
				diff = incStackDiff(t, map[cms.FItemNo]int{tGoodsItemNo2: tc.incAmount})
			} else {
				diff = genv.NewItemDiff()
			}

			err := CheckStorageCapacity(inven, store, diff)
			if tc.wantErr && err == nil {
				t.Errorf("expected CodeStorageCapacityExceeded, got nil")
			}
			if !tc.wantErr && err != nil {
				t.Errorf("expected pass, got error %v", err)
			}
			if tc.wantErr && err != nil && err.Code() != serr.CodeStorageCapacityExceeded {
				t.Errorf("expected CodeStorageCapacityExceeded, got code %v", err.Code())
			}
		})
	}

	// Grandfathering: already over capacity, but a net<=0 diff still passes.
	t.Run("net<=0 passes even when already over capacity", func(t *testing.T) {
		inven := newInvenWith(t, map[cms.FItemNo]int{tGoodsItemNo1: 250}) // > capacity 100
		diff := genv.NewItemDiff()
		decItem := &genv.FStackItem{Id: 1, Row: cms.Item[tGoodsItemNo1], Amount: 250}
		diff.Actions = append(diff.Actions, genv.NewItemActionDecStack(decItem, 10))
		if err := CheckStorageCapacity(inven, store, diff); err != nil {
			t.Errorf("net<=0 over-capacity should pass, got %v", err)
		}
	})
}
