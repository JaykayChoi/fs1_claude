// Job definitions and the scope-aware, fault-isolated fan-out executor.
package schedule

import (
	"context"
	"errors"
	"fmt"
	"time"

	"fs1/cms"
	"fs1/common/wredis"
	"fs1/common/zapper"
	"fs1/lobbyd/wdb"
)

// eJobScope discriminates how a registered job fans out on each cron fire.
type eJobScope int

const (
	// scopeGlobal — handler runs once per fire (e.g. account deletion, cleanup).
	scopeGlobal eJobScope = iota
	// scopePerServer — handler runs once per server (e.g. trade price update).
	scopePerServer
	// scopePerCluster — handler runs once per cluster_id group.
	scopePerCluster
)

// fJob is one registered job. Exactly one handler field is set, selected by
// scope. Kept as separate typed handlers (rather than one interface{} handler)
// so the fan-out stays type-safe without generics.
type fJob struct {
	name       string
	spec       string
	scope      eJobScope
	global     func() error
	perServer  func(*wdb.FServer) error
	perCluster func(cms.FClusterId, []*wdb.FServer) error
}

// jobLeaseTtl bounds how long a CRASHED holder blocks a job on other instances
// (a normal fire releases at its end). 10 minutes covers every current job's
// worst-case fire (including the capped downtime catch-up loops) with margin;
// after a crash the job pauses at most one TTL, then the next fire's stamp
// catch-up recovers the missed cycles.
const jobLeaseTtl = 10 * time.Minute

// run dispatches a job by scope. Invoked from the cron goroutine (already
// wrapped by cron's Recover + SkipIfStillRunning chain — see scheduler.go).
//
// Per-fire double-run guard: SkipIfStillRunning serializes only THIS process;
// a second realmd (double deploy, rolling-restart overlap) fires the same jobs
// on the same schedule, and the jobs are not idempotent across instances (both
// read the last-advanced stamp before either writes it, so each applies the
// full cycle count). A per-job Redis lease lets exactly one instance run each
// fire; the loser skips, and the winner's stamp advance means the skipped fire
// needs no replay. FAIL-OPEN on lease errors: with no Redis (dev/tests,
// ErrNoClient) or a Redis outage, the fire runs anyway — during an outage the
// jobs' own Redis writes fail regardless, so a double-run cannot corrupt state
// it could not write, while failing closed would silently stop the schedule.
//
// Residual window (accepted): a fire that outlives jobLeaseTtl lets the other
// instance's next fire overlap its tail (double-apply for that window). The TTL
// is sized well above worst-case fire duration; runs that long are already
// pathological and SkipIfStillRunning covers the same-instance case.
func (this *FScheduler) run(j *fJob) {
	leaseKey := "realmd:jobLease:" + j.name // FS1-CLEANUP: integration cleanupRedis pattern list
	acquired, err := wredis.TryAcquireLease(context.Background(), leaseKey, this.leaseToken, jobLeaseTtl)
	switch {
	case err != nil:
		if !errors.Is(err, wredis.ErrNoClient) {
			zapper.Warn("Job lease acquire failed — running fail-open",
				"Job", j.name, "Error", err)
		}
	case !acquired:
		zapper.Info("Job lease held by another realmd — skipping fire", "Job", j.name)
		return
	default:
		// Release at fire end so the next scheduled fire never waits out our own
		// stale lease; the compare-token release makes this a no-op if the lease
		// already expired and another instance re-acquired it.
		defer func() {
			if rerr := wredis.ReleaseLease(context.Background(), leaseKey, this.leaseToken); rerr != nil && !errors.Is(rerr, wredis.ErrNoClient) {
				zapper.Warn("Job lease release failed (TTL self-heals)",
					"Job", j.name, "Error", rerr)
			}
		}()
	}

	switch j.scope {
	case scopeGlobal:
		this.runGlobal(j)
	case scopePerServer:
		this.runPerServer(j)
	case scopePerCluster:
		this.runPerCluster(j)
	}
}

func (this *FScheduler) runGlobal(j *fJob) {
	if err := safeCall(j.global); err != nil {
		zapper.Error("Scheduled job failed",
			"Job", j.name, "Scope", "global", "Error", err)
	}
}

// runPerServer fans out over the cached server snapshot. Each server's handler
// is isolated: an error or panic on one ServerId is logged and the fan-out
// continues to the next (mirrors the cleanup discipline in cleanup.go). An
// empty snapshot is a clean no-op.
func (this *FScheduler) runPerServer(j *fJob) {
	for _, s := range this.provider.Snapshot() {
		if err := safeCall(func() error { return j.perServer(s) }); err != nil {
			zapper.Error("Per-server scheduled job failed",
				"Job", j.name, "ServerId", s.ServerId, "Error", err)
		}
	}
}

// runPerCluster groups the snapshot by ClusterId and fans out once per cluster,
// with the same per-key error/panic isolation as runPerServer.
func (this *FScheduler) runPerCluster(j *fJob) {
	for clusterId, group := range groupByCluster(this.provider.Snapshot()) {
		if err := safeCall(func() error { return j.perCluster(clusterId, group) }); err != nil {
			zapper.Error("Per-cluster scheduled job failed",
				"Job", j.name, "ClusterId", clusterId, "Error", err)
		}
	}
}

// safeCall runs fn, converting a panic into an error so one fan-out key's panic
// cannot abort the remaining keys.
func safeCall(fn func() error) (err error) {
	defer func() {
		if r := recover(); r != nil {
			err = fmt.Errorf("panic: %v", r)
		}
	}()
	return fn()
}

func groupByCluster(servers []*wdb.FServer) map[cms.FClusterId][]*wdb.FServer {
	byCluster := make(map[cms.FClusterId][]*wdb.FServer)
	for _, s := range servers {
		byCluster[s.ClusterId] = append(byCluster[s.ClusterId], s)
	}
	return byCluster
}
