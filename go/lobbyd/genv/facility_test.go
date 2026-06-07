package genv

import (
	"fs1/common/zapper"
	"os"
	"testing"
)

// TestMain installs the no-op test logger: SetOpt warns through zapper on a
// non-empty malformed opt, and the genv unit tests run without the app's
// logger init (zapper.Warn on an uninitialized logger nil-panics). Idempotent;
// one TestMain per package, so every genv test file shares this.
func TestMain(m *testing.M) {
	zapper.InitForTest()
	os.Exit(m.Run())
}

// TestFacilityOptStorageLevel verifies SetOpt parses the storage `level` field
// into the cached StorageLevel(), tolerates bad input by returning 0 (no panic),
// and refreshes the cache when Opt is reassigned.
func TestFacilityOptStorageLevel(t *testing.T) {
	cases := []struct {
		name string
		opt  string
		want int
	}{
		{"valid level 3", `{"level":3}`, 3},
		{"valid level 1", `{"level":1}`, 1},
		{"empty object", "{}", 0},
		{"blank string", "", 0},
		{"malformed json", `{"level":`, 0},
		{"missing level key", `{"foo":5}`, 0},
		{"not an object", `42`, 0},
		{"null", `null`, 0},
	}

	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			f := &FFacilityItem{}
			f.SetOpt(tc.opt)
			if got := f.StorageLevel(); got != tc.want {
				t.Errorf("SetOpt(%q): StorageLevel() = %d, want %d", tc.opt, got, tc.want)
			}
			if f.Opt != tc.opt {
				t.Errorf("SetOpt(%q): Opt = %q, want %q (Opt is source of truth)", tc.opt, f.Opt, tc.opt)
			}
		})
	}
}

// TestFacilityOptCacheRefresh verifies the storageLevel cache is recomputed on
// every Opt reassignment — a stale cache from a prior value must not leak.
func TestFacilityOptCacheRefresh(t *testing.T) {
	f := &FFacilityItem{}

	f.SetOpt(`{"level":3}`)
	if got := f.StorageLevel(); got != 3 {
		t.Fatalf("after SetOpt level 3: StorageLevel() = %d, want 3", got)
	}

	// Reassign to a higher level: cache must refresh upward.
	f.SetOpt(`{"level":7}`)
	if got := f.StorageLevel(); got != 7 {
		t.Fatalf("after SetOpt level 7: StorageLevel() = %d, want 7", got)
	}

	// Reassign to an empty opt: cache must refresh back to 0, not retain 7.
	f.SetOpt("{}")
	if got := f.StorageLevel(); got != 0 {
		t.Fatalf("after SetOpt {}: StorageLevel() = %d, want 0 (stale cache)", got)
	}
}
