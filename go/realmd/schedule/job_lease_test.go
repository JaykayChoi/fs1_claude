package schedule

// Tests for the per-fire job-lease double-run guard in run (job.go): two scheduler
// instances (= two realmd processes) firing the same job must never both execute it,
// while a no-Redis environment fails OPEN (dev/tests keep working). Uses miniredis so
// the real SET NX / compare-token-DEL path is exercised, and drives run directly
// (the cron chain around it is covered by fire_test.go).

import (
	"testing"

	"fs1/common/wredis"

	"github.com/alicebob/miniredis/v2"
)

// TestJobLease_SecondSchedulerSkipsWhileFirstRuns — while scheduler A's fire is in
// flight, scheduler B's fire of the SAME job must skip (lease held); after A finishes
// (lease released), B's next fire runs. This is the double-deploy / rolling-restart
// overlap the lease exists for — SkipIfStillRunning only serializes one process.
func TestJobLease_SecondSchedulerSkipsWhileFirstRuns(t *testing.T) {
	mr, err := miniredis.Run()
	if err != nil {
		t.Fatalf("miniredis.Run: %v", err)
	}
	defer mr.Close()
	if err := wredis.Init(&wredis.FConfig{Addr: mr.Addr()}); err != nil {
		t.Fatalf("wredis.Init(miniredis): %v", err)
	}
	defer wredis.Close()

	schedA := New(nil)
	schedB := New(nil)
	if schedA.leaseToken == schedB.leaseToken {
		t.Fatal("two scheduler instances share a lease token — release could free the other's lease")
	}

	const jobName = "lease_guard_test"
	aEntered := make(chan struct{})
	aRelease := make(chan struct{})
	aRuns, bRuns := 0, 0
	jobA := &fJob{name: jobName, scope: scopeGlobal, global: func() error {
		aRuns++
		close(aEntered)
		<-aRelease
		return nil
	}}
	jobB := &fJob{name: jobName, scope: scopeGlobal, global: func() error {
		bRuns++
		return nil
	}}

	aDone := make(chan struct{})
	go func() {
		defer close(aDone)
		schedA.run(jobA)
	}()
	<-aEntered

	// B fires while A holds the lease: must skip without running the handler.
	schedB.run(jobB)
	if bRuns != 0 {
		t.Fatalf("B ran while A held the lease: bRuns=%d, want 0 (double-run!)", bRuns)
	}

	close(aRelease)
	<-aDone

	// A released at fire end, so B's next fire acquires and runs.
	schedB.run(jobB)
	if aRuns != 1 || bRuns != 1 {
		t.Fatalf("after A finished: aRuns=%d bRuns=%d, want 1/1", aRuns, bRuns)
	}
	// And B released too — the key must be gone (no lingering lease between fires).
	if mr.Exists("realmd:jobLease:" + jobName) {
		t.Fatal("lease key still present after fire end — release did not run")
	}
}

// TestJobLease_FailOpenWithoutRedis — with no wredis client the lease layer must not
// block jobs: dev/local/test runs (and a production Redis outage, where the jobs' own
// Redis writes fail anyway) keep the schedule running.
func TestJobLease_FailOpenWithoutRedis(t *testing.T) {
	if wredis.Client() != nil {
		t.Skip("a real wredis client is installed — the no-client fail-open path is not reachable")
	}
	sched := New(nil)
	runs := 0
	j := &fJob{name: "lease_fail_open_test", scope: scopeGlobal, global: func() error {
		runs++
		return nil
	}}
	sched.run(j)
	if runs != 1 {
		t.Fatalf("fail-open run: runs=%d, want 1", runs)
	}
}
