package schedule

import (
	"errors"
	"slices"
	"strings"
	"sync"
	"sync/atomic"
	"testing"
	"time"

	"fs1/cms"
	"fs1/lobbyd/wdb"
)

// serverIds extracts and sorts the server ids of a group, for order-independent
// membership assertions.
func serverIds(servers []*wdb.FServer) []uint32 {
	out := make([]uint32, len(servers))
	for i, s := range servers {
		out[i] = uint32(s.ServerId)
	}
	slices.Sort(out)
	return out
}

func TestSafeCall_RecoversPanic(t *testing.T) {
	err := safeCall(func() error { panic("kaboom") })
	if err == nil || !strings.Contains(err.Error(), "panic") {
		t.Fatalf("safeCall(panic) = %v, want an error mentioning 'panic'", err)
	}
}

func TestSafeCall_PassesThroughError(t *testing.T) {
	sentinel := errors.New("boom")
	if got := safeCall(func() error { return sentinel }); got != sentinel {
		t.Fatalf("safeCall(err) = %v, want the sentinel error", got)
	}
}

func TestSafeCall_NilOnSuccess(t *testing.T) {
	if got := safeCall(func() error { return nil }); got != nil {
		t.Fatalf("safeCall(success) = %v, want nil", got)
	}
}

func TestGroupByCluster_GroupsByClusterId(t *testing.T) {
	servers := []*wdb.FServer{mkServer(1, 10), mkServer(2, 20), mkServer(3, 10), mkServer(4, 30)}
	groups := groupByCluster(servers)

	if len(groups) != 3 {
		t.Fatalf("group count=%d, want 3", len(groups))
	}
	if want := []uint32{1, 3}; !slices.Equal(serverIds(groups[10]), want) {
		t.Fatalf("cluster 10 = %v, want %v", serverIds(groups[10]), want)
	}
	if want := []uint32{2}; !slices.Equal(serverIds(groups[20]), want) {
		t.Fatalf("cluster 20 = %v, want %v", serverIds(groups[20]), want)
	}
	if want := []uint32{4}; !slices.Equal(serverIds(groups[30]), want) {
		t.Fatalf("cluster 30 = %v, want %v", serverIds(groups[30]), want)
	}
}

func TestGroupByCluster_Empty(t *testing.T) {
	if groups := groupByCluster(nil); len(groups) != 0 {
		t.Fatalf("group count=%d, want 0 for empty input", len(groups))
	}
}

// PerCluster delivers the correct set of servers to each cluster group — not
// just the right counts.
func TestRunPerCluster_GroupMembership(t *testing.T) {
	servers := []*wdb.FServer{mkServer(1, 10), mkServer(2, 20), mkServer(3, 10)}
	sched := New(testProvider(t, servers))

	// runPerCluster invokes handlers sequentially in one goroutine, so a plain
	// map is safe here.
	got := map[cms.FClusterId][]uint32{}
	sched.run(&fJob{name: "pc", scope: scopePerCluster, perCluster: func(c cms.FClusterId, group []*wdb.FServer) error {
		got[c] = serverIds(group)
		return nil
	}})

	if want := []uint32{1, 3}; !slices.Equal(got[10], want) {
		t.Fatalf("cluster 10 got %v, want %v", got[10], want)
	}
	if want := []uint32{2}; !slices.Equal(got[20], want) {
		t.Fatalf("cluster 20 got %v, want %v", got[20], want)
	}
}

// Concurrent fan-out reads while the provider refreshes (swaps the snapshot
// under the RWMutex). Run with -race: the test passes iff there is no data race
// on the snapshot and no panic mid-swap.
func TestProvider_ConcurrentFanoutDuringRefresh(t *testing.T) {
	var gen int32
	getServers := func() ([]*wdb.FServer, error) {
		n := atomic.AddInt32(&gen, 1)
		return []*wdb.FServer{mkServer(uint32(n), 1), mkServer(uint32(n)+1000, 2)}, nil
	}

	p := NewServerListProvider(getServers, time.Millisecond) // refreshes hard
	if err := p.Start(); err != nil {
		t.Fatal(err)
	}
	t.Cleanup(p.stop)
	sched := New(p)

	var wg sync.WaitGroup
	for range 64 {
		wg.Go(func() {
			for range 20 {
				sched.run(&fJob{scope: scopePerServer, perServer: func(*wdb.FServer) error { return nil }})
				sched.run(&fJob{scope: scopePerCluster, perCluster: func(cms.FClusterId, []*wdb.FServer) error { return nil }})
				_ = p.Snapshot()
			}
		})
	}
	wg.Wait()
}
