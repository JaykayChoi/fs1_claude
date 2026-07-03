package wredis

import (
	"context"
	"time"

	"github.com/redis/go-redis/v9"
)

// Redis lease (single-holder lock with TTL) helpers — the realmd scheduler's
// per-fire double-run guard is the first consumer. A lease is `SET key token NX
// PX ttl`: exactly one caller acquires it, everyone else is told "held". The
// token identifies the HOLDER, so release can refuse to delete a lease that
// expired and was re-acquired by someone else (the classic delete-someone-
// else's-lock hazard) — release compares the stored token before DEL, atomically
// in Lua.
//
// This is a single-Redis lease, not Redlock: it guards against ACCIDENTAL
// concurrent holders (double-deployed daemons, rolling-restart overlap), which
// is the realmd threat model — not against Redis-cluster split-brain.

// releaseLeaseScript deletes the lease ONLY when the stored token matches —
// one atomic compare-and-delete, so a holder whose lease already expired (and
// was re-acquired by another process) cannot delete the new holder's lease.
var releaseLeaseScript = redis.NewScript(`
if redis.call('GET', KEYS[1]) == ARGV[1] then
  return redis.call('DEL', KEYS[1])
end
return 0
`)

// TryAcquireLease attempts to acquire the lease `key` for `token`, expiring
// after ttl. Returns (true, nil) when this caller became the holder, (false,
// nil) when someone else holds it. Returns ErrNoClient when Init was not called
// — the CALLER decides whether that means fail-open (run anyway; e.g. a
// single-instance dev/test run with no Redis) or fail-closed.
func TryAcquireLease(ctx context.Context, key, token string, ttl time.Duration) (bool, error) {
	client := Client()
	if client == nil {
		return false, ErrNoClient
	}
	return client.SetNX(ctx, key, token, ttl).Result()
}

// ReleaseLease releases the lease `key` if (and only if) it is still held by
// `token` — releasing an expired/re-acquired lease is a safe no-op. Errors are
// non-fatal for callers: an unreleased lease self-heals via its TTL.
func ReleaseLease(ctx context.Context, key, token string) error {
	client := Client()
	if client == nil {
		return ErrNoClient
	}
	return releaseLeaseScript.Run(ctx, client, []string{key}, token).Err()
}
