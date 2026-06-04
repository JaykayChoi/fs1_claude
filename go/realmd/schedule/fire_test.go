package schedule

import (
	"sync/atomic"
	"testing"
	"time"

	"fs1/cms"
	"fs1/lobbyd/wdb"
)

// fireJob synchronously fires the registered job at entryIdx through its full
// cron chain (SkipIfStillRunning + Recover) — with no wall-clock dependence.
//
// This is the key to unit-testing scheduled jobs: robfig/cron sets each entry's
// WrappedJob to chain.Then(job) at registration (cron.go:165), so invoking
// WrappedJob.Run() exercises the real registered -> chain -> run() -> fan-out
// path exactly as a timed fire would, but deterministically and instantly.
func fireJob(t *testing.T, sched *FScheduler, entryIdx int) {
	t.Helper()
	entries := sched.cron.Entries()
	if entryIdx >= len(entries) {
		t.Fatalf("no cron entry at index %d (have %d)", entryIdx, len(entries))
	}
	entries[entryIdx].WrappedJob.Run()
}

// A registered PerServer job, fired through the real cron chain, fans out over
// the snapshot — proving RegisterPerServer actually wires run() into cron (not
// just that run() works when called directly).
func TestCronFire_PerServerFansOut(t *testing.T) {
	servers := []*wdb.FServer{mkServer(1, 1), mkServer(2, 1), mkServer(3, 1)}
	sched := New(testProvider(t, servers))

	var n int32
	if err := sched.RegisterPerServer("ps", "@every 1h", func(*wdb.FServer) error {
		atomic.AddInt32(&n, 1)
		return nil
	}); err != nil {
		t.Fatal(err)
	}

	fireJob(t, sched, 0)
	if n != 3 {
		t.Fatalf("fan-out invocations=%d, want 3", n)
	}
}

// A registered Global job runs exactly once when fired through the chain.
func TestCronFire_GlobalRunsOnce(t *testing.T) {
	sched := New(testProvider(t, nil))

	var n int32
	if err := sched.RegisterGlobal("g", "@every 1h", func() error {
		atomic.AddInt32(&n, 1)
		return nil
	}); err != nil {
		t.Fatal(err)
	}

	fireJob(t, sched, 0)
	if n != 1 {
		t.Fatalf("global runs=%d, want 1", n)
	}
}

// A handler panic fired through the chain must be contained (safeCall + the
// cron.Recover backstop) and must NOT propagate out of WrappedJob.Run() — if it
// escaped, this test goroutine would crash.
func TestCronFire_PanicContained(t *testing.T) {
	sched := New(testProvider(t, []*wdb.FServer{mkServer(1, 1)}))

	if err := sched.RegisterPerServer("ps", "@every 1h", func(*wdb.FServer) error {
		panic("boom")
	}); err != nil {
		t.Fatal(err)
	}

	fireJob(t, sched, 0) // must return normally
}

// AC#13 — SkipIfStillRunning: while one run is in flight, an overlapping fire is
// skipped (the body is not re-entered). Deterministic via channels, no timers.
func TestChain_SkipIfStillRunning(t *testing.T) {
	sched := New(testProvider(t, nil))

	entered := make(chan struct{}, 1)
	release := make(chan struct{})
	var runs int32
	if err := sched.RegisterGlobal("g", "@every 1h", func() error {
		atomic.AddInt32(&runs, 1)
		entered <- struct{}{}
		<-release
		return nil
	}); err != nil {
		t.Fatal(err)
	}
	wrapped := sched.cron.Entries()[0].WrappedJob

	firstDone := make(chan struct{})
	go func() {
		wrapped.Run()
		close(firstDone)
	}()
	<-entered // first run is inside the handler, holding the skip token

	overlapDone := make(chan struct{})
	go func() {
		wrapped.Run()
		close(overlapDone)
	}()
	select {
	case <-overlapDone:
	case <-time.After(2 * time.Second):
		t.Fatal("overlapping Run blocked; SkipIfStillRunning did not skip")
	}
	if got := atomic.LoadInt32(&runs); got != 1 {
		t.Fatalf("handler body ran %d times during overlap, want 1 (second must skip)", got)
	}

	close(release)
	<-firstDone
	if got := atomic.LoadInt32(&runs); got != 1 {
		t.Fatalf("handler body ran %d times total, want 1", got)
	}
}

// An invalid cron spec must fail registration (surface the error, not panic at
// fire time).
func TestRegister_InvalidCronSpecErrors(t *testing.T) {
	sched := New(testProvider(t, nil))
	if err := sched.RegisterGlobal("bad", "not a cron spec", func() error { return nil }); err == nil {
		t.Fatal("RegisterGlobal should return an error for an invalid cron spec")
	}
}

// Jobs of different scopes register as distinct entries and each fires its own
// handler with its own fan-out.
func TestRegister_MultipleJobsFireIndependently(t *testing.T) {
	servers := []*wdb.FServer{mkServer(1, 7), mkServer(2, 7)}
	sched := New(testProvider(t, servers))

	var global, perServer, perCluster int32
	if err := sched.RegisterGlobal("g", "@every 1h", func() error {
		atomic.AddInt32(&global, 1)
		return nil
	}); err != nil {
		t.Fatal(err)
	}
	if err := sched.RegisterPerServer("ps", "@every 1h", func(*wdb.FServer) error {
		atomic.AddInt32(&perServer, 1)
		return nil
	}); err != nil {
		t.Fatal(err)
	}
	if err := sched.RegisterPerCluster("pc", "@every 1h", func(cms.FClusterId, []*wdb.FServer) error {
		atomic.AddInt32(&perCluster, 1)
		return nil
	}); err != nil {
		t.Fatal(err)
	}

	if got := len(sched.cron.Entries()); got != 3 {
		t.Fatalf("registered entries=%d, want 3", got)
	}
	for i := range 3 {
		fireJob(t, sched, i)
	}
	if global != 1 || perServer != 2 || perCluster != 1 {
		t.Fatalf("global=%d perServer=%d perCluster=%d, want 1/2/1", global, perServer, perCluster)
	}
}
