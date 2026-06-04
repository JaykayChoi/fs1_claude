package schedule

import (
	"errors"
	"os"
	"sync"
	"sync/atomic"
	"testing"
	"time"

	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/wdb"
)

// TestMain initializes zapper so the fan-out error/panic logging paths (which
// call zapper.Error/Warn) do not nil-panic on the sqflake id generator. In
// production app.Init wires this; tests must do it explicitly.
func TestMain(m *testing.M) {
	zapper.InitForTest()
	os.Exit(m.Run())
}

func mkServer(serverId, clusterId uint32) *wdb.FServer {
	return &wdb.FServer{
		ServerId:  cms.FServerId(serverId),
		ClusterId: cms.FClusterId(clusterId),
	}
}

// testProvider returns a started provider whose snapshot is the given servers.
// The refresh interval is 1h so no refresh tick fires during a test; the refresh
// goroutine is joined on cleanup.
func testProvider(t *testing.T, servers []*wdb.FServer) *FServerListProvider {
	t.Helper()
	p := NewServerListProvider(
		func() ([]*wdb.FServer, error) { return servers, nil },
		time.Hour,
	)
	if err := p.Start(); err != nil {
		t.Fatalf("provider start: %v", err)
	}
	t.Cleanup(p.stop)
	return p
}

// AC#3 — Global job runs exactly once per fire.
func TestRunGlobal_OncePerFire(t *testing.T) {
	sched := New(testProvider(t, nil))
	var calls int
	sched.run(&fJob{name: "g", scope: scopeGlobal, global: func() error {
		calls++
		return nil
	}})
	if calls != 1 {
		t.Fatalf("global calls=%d, want 1", calls)
	}
}

// AC#4 — PerServer fans out once per server.
func TestRunPerServer_OncePerServer(t *testing.T) {
	servers := []*wdb.FServer{mkServer(1, 1), mkServer(2, 1), mkServer(3, 2)}
	sched := New(testProvider(t, servers))

	seen := map[cms.FServerId]int{}
	sched.run(&fJob{name: "ps", scope: scopePerServer, perServer: func(s *wdb.FServer) error {
		seen[s.ServerId]++
		return nil
	}})

	if len(seen) != 3 || seen[1] != 1 || seen[2] != 1 || seen[3] != 1 {
		t.Fatalf("perServer seen=%v, want each of {1,2,3} once", seen)
	}
}

// AC#5 — PerCluster fans out once per cluster_id group, with correct grouping.
func TestRunPerCluster_OncePerCluster(t *testing.T) {
	servers := []*wdb.FServer{mkServer(1, 10), mkServer(2, 10), mkServer(3, 20)}
	sched := New(testProvider(t, servers))

	groupSize := map[cms.FClusterId]int{}
	sched.run(&fJob{name: "pc", scope: scopePerCluster, perCluster: func(c cms.FClusterId, g []*wdb.FServer) error {
		groupSize[c] = len(g)
		return nil
	}})

	if len(groupSize) != 2 || groupSize[10] != 2 || groupSize[20] != 1 {
		t.Fatalf("perCluster groupSize=%v, want {10:2, 20:1}", groupSize)
	}
}

// AC#11 — a per-server handler error OR panic on one server must not abort the
// fan-out for the others.
func TestRunPerServer_ErrorAndPanicIsolated(t *testing.T) {
	servers := []*wdb.FServer{mkServer(1, 1), mkServer(2, 1), mkServer(3, 1)}
	sched := New(testProvider(t, servers))

	var count int32
	sched.run(&fJob{name: "ps", scope: scopePerServer, perServer: func(s *wdb.FServer) error {
		atomic.AddInt32(&count, 1)
		switch s.ServerId {
		case 1:
			return errors.New("error on server 1")
		case 2:
			panic("panic on server 2")
		}
		return nil
	}})

	if count != 3 {
		t.Fatalf("handler invoked %d times, want 3 (error/panic on one must not abort fan-out)", count)
	}
}

// AC#12 — fan-out over an empty server list is a clean no-op (no panic, no call).
func TestRunFanout_EmptyIsNoop(t *testing.T) {
	sched := New(testProvider(t, nil))

	called := false
	sched.run(&fJob{name: "ps", scope: scopePerServer, perServer: func(*wdb.FServer) error {
		called = true
		return nil
	}})
	if called {
		t.Fatal("per-server handler called on empty server list")
	}

	sched.run(&fJob{name: "pc", scope: scopePerCluster, perCluster: func(cms.FClusterId, []*wdb.FServer) error {
		called = true
		return nil
	}})
	if called {
		t.Fatal("per-cluster handler called on empty server list")
	}
}

// AC#8 — Stop() returns a context that completes only after the provider refresh
// goroutine has joined (and in-flight cron jobs drained).
func TestStop_DrainsAndJoinsProvider(t *testing.T) {
	p := testProvider(t, nil)
	sched := New(p)
	sched.Start()

	ctx := sched.Stop()
	select {
	case <-ctx.Done():
	case <-time.After(2 * time.Second):
		t.Fatal("Stop() context did not complete within 2s")
	}

	// The refresh goroutine must have exited by the time Stop()'s context fired.
	select {
	case <-p.doneCh:
	case <-time.After(time.Second):
		t.Fatal("provider refresh goroutine not joined after Stop")
	}
}

// AC#8 / AC#10 — Stop()'s context must NOT complete while a job is in flight, and
// must complete once it finishes. This is the silent-multi-user-corruption guard
// (cleanup must drain before wredis.Close): if Stop()'s ctx completed mid-cleanup,
// the subsequent wredis.Close would flip in-flight IsLive checks to false and wipe
// live nodes' ownership. Exercises the real Stop() composition (cron drain +
// provider join) under a running job, not an idle scheduler.
func TestStop_WaitsForInFlightJob(t *testing.T) {
	sched := New(testProvider(t, nil))

	started := make(chan struct{})
	release := make(chan struct{})
	var once sync.Once
	if err := sched.RegisterGlobal("blocker", "@every 100ms", func() error {
		once.Do(func() { close(started) })
		<-release
		return nil
	}); err != nil {
		t.Fatalf("register: %v", err)
	}
	sched.Start()

	<-started // a job is now in flight, blocked on release

	ctx := sched.Stop()
	select {
	case <-ctx.Done():
		t.Fatal("Stop() ctx completed while a job was still in flight")
	case <-time.After(150 * time.Millisecond):
		// good — the drain is waiting on the blocked job
	}

	close(release)
	select {
	case <-ctx.Done():
		// good — completes once the job returns and the provider joins
	case <-time.After(2 * time.Second):
		t.Fatal("Stop() ctx did not complete after the in-flight job was released")
	}
}
