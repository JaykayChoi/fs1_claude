package cms

import (
	"fmt"
	"testing"
)

// TestItemTypeRouting_DisjointExhaustive asserts that every EItemType value
// maps to exactly one storage route (vaults | facilities | items).
// Principle #5 from RALPLAN-DR: disjoint+exhaustive ItemType routing invariant.
func TestItemTypeRouting_DisjointExhaustive(t *testing.T) {
	for i := EItemType(0); i < ItemTypeMax; i++ {
		vault := IsVaultType(i)
		facility := IsFacilityType(i)
		crewType := IsCrewType(i)
		def := IsDefaultType(i)

		trueCount := 0
		if vault {
			trueCount++
		}
		if facility {
			trueCount++
		}
		if crewType {
			trueCount++
		}
		if def {
			trueCount++
		}

		if trueCount != 1 {
			t.Errorf("EItemType(%d) [%s]: expected exactly 1 true predicate, got %d (vault=%v, facility=%v, crew=%v, default=%v)",
				i, fmt.Sprintf("%v", i), trueCount, vault, facility, crewType, def)
		}
	}
}
