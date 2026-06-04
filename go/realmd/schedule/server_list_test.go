package schedule

import (
	"errors"
	"sync/atomic"
	"testing"
	"time"

	"fs1/lobbyd/wdb"
)

// AC#6 — the provider eager-loads once on Start and refreshes on its (injected,
// small) interval. Deterministic via a tiny interval + bounded poll, no fixed
// long sleep.
func TestProvider_EagerLoadsThenRefreshes(t *testing.T) {
	var calls int32
	data := []*wdb.FServer{mkServer(1, 1)}
	getServers := func() ([]*wdb.FServer, error) {
		atomic.AddInt32(&calls, 1)
		return data, nil
	}

	p := NewServerListProvider(getServers, 20*time.Millisecond)
	if err := p.Start(); err != nil {
		t.Fatalf("start: %v", err)
	}
	t.Cleanup(p.stop)

	// Eager load == exactly one call, snapshot populated.
	if c := atomic.LoadInt32(&calls); c != 1 {
		t.Fatalf("after Start calls=%d, want 1 (eager load)", c)
	}
	if len(p.Snapshot()) != 1 {
		t.Fatalf("snapshot len=%d, want 1", len(p.Snapshot()))
	}

	// At least one refresh tick must fire (bounded wait, not a fixed sleep).
	deadline := time.Now().Add(time.Second)
	for atomic.LoadInt32(&calls) < 2 && time.Now().Before(deadline) {
		time.Sleep(5 * time.Millisecond)
	}
	if c := atomic.LoadInt32(&calls); c < 2 {
		t.Fatalf("expected a refresh call (calls>=2), got %d", c)
	}
}

// AC#6 (error path) — a transient refresh failure keeps the last good snapshot
// rather than blanking the server set.
func TestProvider_RefreshErrorKeepsLastSnapshot(t *testing.T) {
	good := []*wdb.FServer{mkServer(7, 1)}
	var calls int32
	getServers := func() ([]*wdb.FServer, error) {
		if atomic.AddInt32(&calls, 1) == 1 {
			return good, nil // eager load succeeds
		}
		return nil, errors.New("db blip") // every refresh fails
	}

	p := NewServerListProvider(getServers, 10*time.Millisecond)
	if err := p.Start(); err != nil {
		t.Fatalf("start: %v", err)
	}
	t.Cleanup(p.stop)

	// Let a few refresh ticks fail (bounded).
	deadline := time.Now().Add(time.Second)
	for atomic.LoadInt32(&calls) < 3 && time.Now().Before(deadline) {
		time.Sleep(5 * time.Millisecond)
	}

	snap := p.Snapshot()
	if len(snap) != 1 || snap[0].ServerId != 7 {
		t.Fatalf("snapshot=%v, want last-good [serverId 7] despite refresh errors", snap)
	}
}

// Eager-load failure must fail Start (fail fast at boot).
func TestProvider_EagerLoadErrorFailsStart(t *testing.T) {
	p := NewServerListProvider(
		func() ([]*wdb.FServer, error) { return nil, errors.New("db down") },
		time.Hour,
	)
	if err := p.Start(); err == nil {
		t.Fatal("Start() should return an error when the eager load fails")
	}
}

// stop() is idempotent — calling it twice must not panic (double close) or block
// (second join on an already-closed done channel).
func TestProvider_StopIsIdempotent(t *testing.T) {
	p := NewServerListProvider(func() ([]*wdb.FServer, error) { return nil, nil }, time.Hour)
	if err := p.Start(); err != nil {
		t.Fatal(err)
	}
	p.stop()
	p.stop()
}

// Snapshot() reflects the most recent successful refresh (latest wins).
func TestProvider_SnapshotReflectsLatestRefresh(t *testing.T) {
	var gen int32
	getServers := func() ([]*wdb.FServer, error) {
		n := atomic.AddInt32(&gen, 1)
		return []*wdb.FServer{mkServer(uint32(n), 1)}, nil
	}

	p := NewServerListProvider(getServers, 10*time.Millisecond)
	if err := p.Start(); err != nil {
		t.Fatal(err)
	}
	t.Cleanup(p.stop)

	if id := uint32(p.Snapshot()[0].ServerId); id != 1 {
		t.Fatalf("initial snapshot serverId=%d, want 1 (eager load)", id)
	}

	// Refreshes bump the generation; the snapshot must advance to the latest.
	deadline := time.Now().Add(time.Second)
	for uint32(p.Snapshot()[0].ServerId) < 3 && time.Now().Before(deadline) {
		time.Sleep(5 * time.Millisecond)
	}
	if id := uint32(p.Snapshot()[0].ServerId); id < 3 {
		t.Fatalf("snapshot did not advance with refreshes: serverId=%d, want >= 3", id)
	}
}
