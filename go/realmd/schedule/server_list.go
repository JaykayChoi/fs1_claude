// Server-list provider for the realmd scheduler.
//
// FS1 runs ONE realmd process that owns the scheduled logic for ALL servers
// (UWO's "world" == FS1's "server"). PerServer / PerCluster jobs therefore fan
// out over the live server set inside this single process. The authoritative
// source is the `servers` table via wdb.GetServers() — a tiny, complete table
// (one row per server) carrying cluster_id and population. It is polled and
// cached here so a cron fire reads an in-memory snapshot instead of hitting the
// DB inline.
package schedule

import (
	"fmt"
	"sync"
	"time"

	"fs1/common/zapper"
	"fs1/lobbyd/wdb"
)

// FServerListProvider caches the server list and refreshes it on an injected
// interval. The getServers func and the refresh interval are both injected (not
// read from gconf here) so unit tests drive refresh deterministically with a
// small interval + bounded wait.
//
// Concurrency: Snapshot() is called from cron-fire goroutines while the refresh
// goroutine replaces the cached slice; an RWMutex guards the pointer swap. The
// cached slice itself is treated as immutable — Snapshot() returns it directly
// and callers MUST NOT mutate it.
type FServerListProvider struct {
	getServers      func() ([]*wdb.FServer, error)
	refreshInterval time.Duration

	mu       sync.RWMutex
	snapshot []*wdb.FServer

	started  bool
	stopOnce sync.Once
	stopCh   chan struct{}
	doneCh   chan struct{}
}

// NewServerListProvider wires the provider. getServers is the data source
// (wdb.GetServers in production, a stub in tests); refreshInterval is how often
// the cache is refreshed.
func NewServerListProvider(
	getServers func() ([]*wdb.FServer, error),
	refreshInterval time.Duration,
) *FServerListProvider {
	return &FServerListProvider{
		getServers:      getServers,
		refreshInterval: refreshInterval,
		stopCh:          make(chan struct{}),
		doneCh:          make(chan struct{}),
	}
}

// Start eager-loads the server list once — failing fast at boot if the DB is
// unreachable — then launches the background refresh goroutine. Returns an
// error only on the eager load; subsequent refresh failures keep the last good
// snapshot (availability over freshness).
func (this *FServerListProvider) Start() error {
	servers, err := this.getServers()
	if err != nil {
		return fmt.Errorf("server list eager load: %w", err)
	}
	this.set(servers)
	this.started = true
	go this.refreshLoop()
	return nil
}

// Snapshot returns the cached server list. The returned slice is shared and
// MUST NOT be mutated by the caller.
func (this *FServerListProvider) Snapshot() []*wdb.FServer {
	this.mu.RLock()
	defer this.mu.RUnlock()
	return this.snapshot
}

// stop signals the refresh goroutine and waits for it to exit, so an in-flight
// getServers query cannot race a closing sql.DB at wdb.Cleanup(). Idempotent;
// a no-op join if Start() never launched the goroutine.
func (this *FServerListProvider) stop() {
	this.stopOnce.Do(func() {
		close(this.stopCh)
	})
	if this.started {
		<-this.doneCh
	}
}

func (this *FServerListProvider) refreshLoop() {
	defer close(this.doneCh)

	t := time.NewTicker(this.refreshInterval)
	defer t.Stop()

	for {
		select {
		case <-this.stopCh:
			return
		case <-t.C:
			servers, err := this.getServers()
			if err != nil {
				// Keep the last good snapshot — a transient DB blip must not
				// blank the server set out from under PerServer jobs.
				zapper.Warn("Server list refresh failed; keeping last snapshot",
					"Error", err)
				continue
			}
			this.set(servers)
		}
	}
}

func (this *FServerListProvider) set(servers []*wdb.FServer) {
	this.mu.Lock()
	this.snapshot = servers
	this.mu.Unlock()
}
