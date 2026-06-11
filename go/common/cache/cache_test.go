package cache

import (
	"fs1/common/zapper"
	"os"
	"testing"
	"time"
)

func TestMain(m *testing.M) {
	// NewManager logs via zapper, which needs its globals initialized.
	zapper.InitForTest()
	os.Exit(m.Run())
}

// fTestStore is a minimal IStore for exercising the manager.
type fTestStore struct {
	shouldNotCache bool
	cached         bool
	tag            int
}

func (s *fTestStore) ShouldNotCache() bool     { return s.shouldNotCache }
func (s *fTestStore) SetShouldNotCache(b bool) { s.shouldNotCache = b }
func (s *fTestStore) Cached() bool             { return s.cached }
func (s *fTestStore) SetCached(b bool)         { s.cached = b }

func newTestManager(maxEntries int) *FManager[int, *fTestStore] {
	return NewManager[int]("Test", true, time.Hour, maxEntries,
		func() *fTestStore { return &fTestStore{} })
}

// TestExpireByTimer_OnlyDeletesMatchingEntry verifies the core of T-12: a stale
// timer (one captured for an entry that has since been checked out and re-put)
// must NOT evict the fresh entry. expireByTimer deletes only when the stored
// entry is the exact pointer the timer was created for.
func TestExpireByTimer_OnlyDeletesMatchingEntry(t *testing.T) {
	m := newTestManager(10)
	m.PutStore(1, &fTestStore{tag: 1})

	stored, ok := m.entries.Get(1)
	if !ok {
		t.Fatal("expected entry present after put")
	}

	// A stale timer for a different entry pointer must be a no-op.
	other := &FCacheEntry[*fTestStore]{store: &fTestStore{tag: 99}}
	if m.expireByTimer(1, other) {
		t.Fatal("stale timer for a different entry must not delete the fresh entry")
	}
	if _, ok := m.entries.Get(1); !ok {
		t.Fatal("fresh entry was wrongly evicted by a stale timer")
	}

	// The matching entry's own timer does delete it.
	if !m.expireByTimer(1, stored) {
		t.Fatal("matching entry should be evicted")
	}
	if _, ok := m.entries.Get(1); ok {
		t.Fatal("entry should be gone after matching expire")
	}
}

// TestReputAfterCheckoutSurvivesOldTimer simulates the real race outcome: key is
// put, checked out (GetStore stops + detaches it), then re-put. The original
// entry's timer firing afterward must not remove the new entry.
func TestReputAfterCheckoutSurvivesOldTimer(t *testing.T) {
	m := newTestManager(10)
	m.PutStore(1, &fTestStore{tag: 1})
	oldEntry, _ := m.entries.Get(1)

	got := m.GetStore(1) // checkout: deletes + stops the old timer
	if got.tag != 1 {
		t.Fatalf("expected checked-out store tag 1, got %d", got.tag)
	}

	m.PutStore(1, &fTestStore{tag: 2}) // fresh entry + fresh timer

	// Old timer fires late -> must NOT evict the fresh entry.
	if m.expireByTimer(1, oldEntry) {
		t.Fatal("old timer must not evict the re-put fresh entry")
	}
	cur, ok := m.entries.Get(1)
	if !ok || cur.store.tag != 2 {
		t.Fatal("fresh re-put entry must survive a stale timer firing")
	}
}

// TestCapacityEvictStopsTimer verifies T-12: when a put evicts the front entry to
// stay within capacity, that evicted entry's timer is stopped (previously leaked).
func TestCapacityEvictStopsTimer(t *testing.T) {
	m := newTestManager(1)
	m.PutStore(1, &fTestStore{tag: 1})
	front, _ := m.entries.Get(1)

	m.PutStore(2, &fTestStore{tag: 2}) // evicts key 1

	// Stop() returns false if the timer was already stopped/expired. After the
	// capacity evict stopped it, a second Stop() must report false.
	if front.expireTimer.Stop() {
		t.Fatal("evicted entry's timer should already be stopped (was leaked before the fix)")
	}
	if _, ok := m.entries.Get(1); ok {
		t.Fatal("key 1 should have been evicted")
	}
}

// TestOverwriteStopsOldTimer verifies an overwrite-in-PutStore stops the prior
// entry's timer.
func TestOverwriteStopsOldTimer(t *testing.T) {
	m := newTestManager(10)
	m.PutStore(1, &fTestStore{tag: 1})
	old, _ := m.entries.Get(1)

	m.PutStore(1, &fTestStore{tag: 2}) // overwrite same key

	if old.expireTimer.Stop() {
		t.Fatal("overwritten entry's old timer should already be stopped")
	}
	cur, _ := m.entries.Get(1)
	if cur.store.tag != 2 {
		t.Fatalf("expected overwriting store tag 2, got %d", cur.store.tag)
	}
}
