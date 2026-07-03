// FScheduler — a scope-aware scheduled-job framework for realmd, built on
// robfig/cron/v3.
//
// Design notes (see .omc/plans/realmd-schedule-framework.md):
//   - One realmd process owns the schedule for ALL servers, so jobs fan out
//     per-server / per-cluster (job.go) rather than relying on multi-instance
//     leader election. Single-instance is a DEPLOYMENT intent, not something the
//     code can assume: a double deploy / rolling-restart overlap runs two
//     realmds, and the jobs are not idempotent across instances (both read the
//     same last-advanced stamp before either writes it, so each applies the full
//     cycle count — double mean reversion / decay, doubled event dice). A
//     per-fire Redis lease in run (job.go) lets exactly one instance run each
//     fire; the loser skips.
//   - cron v3 fires every tick on a NEW goroutine with no overlap guard and no
//     default panic recovery. We restore both via WithChain (see New).
//   - Stop() returns a context (non-blocking) so the caller can bound the drain
//     by a shutdown timeout — critical for realmd's "cleanup drains before
//     wredis.Close" invariant.
package schedule

import (
	"context"
	"crypto/rand"
	"encoding/hex"
	"fmt"
	"strconv"
	"time"

	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/wdb"

	"github.com/robfig/cron/v3"
)

// FScheduler wraps a cron.Cron and the server-list provider that feeds
// PerServer / PerCluster fan-out.
type FScheduler struct {
	cron       *cron.Cron
	provider   *FServerListProvider
	leaseToken string // this process's job-lease holder identity (see run in job.go)
}

// New builds a scheduler.
//
// Chain wrappers (order matters): WithChain(SkipIfStillRunning, Recover)
// composes to SkipIfStillRunning(Recover(job)), i.e. Recover is the INNER
// wrapper. That ordering is required — Recover must catch a panic BEFORE
// SkipIfStillRunning's done-channel release runs; if the order were flipped a
// panicking job would never release the skip-channel and would be permanently
// skipped thereafter.
//
//   - SkipIfStillRunning restores sequential drop-tick semantics (a slow cycle
//     no longer overlaps the next tick).
//   - Recover keeps a panicking job from crashing the process.
//
// WithLocation(time.Local) honors the server-local timezone (Asia/Seoul; the
// wdb DSN uses loc=Local), matching the 5-field cron specs.
func New(provider *FServerListProvider) *FScheduler {
	logger := fCronLogger{}
	c := cron.New(
		cron.WithLocation(time.Local),
		cron.WithChain(
			cron.SkipIfStillRunning(logger),
			cron.Recover(logger),
		),
	)
	return &FScheduler{cron: c, provider: provider, leaseToken: newLeaseToken()}
}

// newLeaseToken returns a process-unique job-lease holder token (16 random
// bytes, hex). What matters is that two realmd PROCESSES never share a token
// (so the compare-token release cannot delete the other's lease), not
// unpredictability — the nanotime fallback on a crypto/rand failure is fine.
func newLeaseToken() string {
	b := make([]byte, 16)
	if _, err := rand.Read(b); err != nil {
		return strconv.FormatInt(time.Now().UnixNano(), 10)
	}
	return hex.EncodeToString(b)
}

// RegisterGlobal schedules a job whose handler runs once per fire.
func (this *FScheduler) RegisterGlobal(name, spec string, handler func() error) error {
	return this.add(&fJob{name: name, spec: spec, scope: scopeGlobal, global: handler})
}

// RegisterPerServer schedules a job whose handler runs once per server, fanned
// out over the cached server snapshot.
func (this *FScheduler) RegisterPerServer(
	name, spec string,
	handler func(*wdb.FServer) error,
) error {
	return this.add(&fJob{name: name, spec: spec, scope: scopePerServer, perServer: handler})
}

// RegisterPerCluster schedules a job whose handler runs once per cluster_id
// group of the cached server snapshot.
func (this *FScheduler) RegisterPerCluster(
	name, spec string,
	handler func(cms.FClusterId, []*wdb.FServer) error,
) error {
	return this.add(&fJob{name: name, spec: spec, scope: scopePerCluster, perCluster: handler})
}

// Start begins firing scheduled jobs. The server-list provider must already be
// started (see realmd main wiring).
func (this *FScheduler) Start() {
	this.cron.Start()
}

// Stop returns a context that completes when BOTH (a) cron's in-flight jobs
// drain and (b) the server-list provider's refresh goroutine has joined. It
// does NOT block — returning a context lets the caller bound the wait against a
// shutdown timeout so a stalled job / provider query cannot hang shutdown.
func (this *FScheduler) Stop() context.Context {
	cronCtx := this.cron.Stop() // done when in-flight cron jobs finish

	ctx, cancel := context.WithCancel(context.Background())
	go func() {
		<-cronCtx.Done()
		this.provider.stop() // signals + joins the refresh goroutine
		cancel()
	}()
	return ctx
}

func (this *FScheduler) add(j *fJob) error {
	if _, err := this.cron.AddFunc(j.spec, func() { this.run(j) }); err != nil {
		return fmt.Errorf("schedule register %q (%q): %w", j.name, j.spec, err)
	}
	return nil
}

// fCronLogger adapts the package-level zapper to cron.Logger, required by the
// SkipIfStillRunning / Recover wrappers.
type fCronLogger struct{}

func (fCronLogger) Info(msg string, keysAndValues ...any) {
	zapper.Info(msg, keysAndValues...)
}

func (fCronLogger) Error(err error, msg string, keysAndValues ...any) {
	zapper.Error(msg, append([]any{"Error", err}, keysAndValues...)...)
}
