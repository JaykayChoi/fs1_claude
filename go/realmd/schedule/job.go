// Job definitions and the scope-aware, fault-isolated fan-out executor.
package schedule

import (
	"fmt"

	"fs1/cms"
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

// run dispatches a job by scope. Invoked from the cron goroutine (already
// wrapped by cron's Recover + SkipIfStillRunning chain — see scheduler.go).
func (this *FScheduler) run(j *fJob) {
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
