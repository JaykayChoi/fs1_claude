package wfacility

import (
	"fs1/cms"
	"testing"
)

// TestInitialOpt verifies a storage-type facility row yields `{"level":1}` and
// every other facility type (and a nil row) yields `{}`. Uses constructed CMS
// row literals — no CSV load or id-generator init required (InitialOpt reads
// only row.FacilityType).
func TestInitialOpt(t *testing.T) {
	cases := []struct {
		name string
		row  *cms.FFacilityRow
		want string
	}{
		{"storage row", &cms.FFacilityRow{FacilityType: cms.FacilityTypeStorage}, `{"level":1}`},
		{"production row", &cms.FFacilityRow{FacilityType: cms.FacilityTypeProduction}, "{}"},
		{"house row", &cms.FFacilityRow{FacilityType: cms.FacilityTypeHouse}, "{}"},
		{"decoration row", &cms.FFacilityRow{FacilityType: cms.FacilityTypeDecoration}, "{}"},
		{"nil row", nil, "{}"},
	}

	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			if got := InitialOpt(tc.row); got != tc.want {
				t.Errorf("InitialOpt(%s) = %q, want %q", tc.name, got, tc.want)
			}
		})
	}
}
