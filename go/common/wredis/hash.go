package wredis

import (
	"context"
	"fmt"
	"sync"

	"github.com/redis/go-redis/v9"
)

// Redis hash (HGET/HSET/HMSET) helpers. These live in common/wredis (an
// external-shared module any lobbyd layer may import) so genv (L1) can read the
// trade 시세 hash directly without pulling redis.UniversalClient into the domain
// layer. The trade seam (genv.FTradeStore) is the first consumer; phase-2's 시세
// the 시세 mean reversion will reuse HSet/HMSet (and add HINCRBY/DEL) against the SAME hash shape.
//
// NIL-CLIENT SAFETY — every helper here is safe to call when Init was never
// called (Client() == nil) AND no test backend is installed: HGet returns
// ("", redis.Nil) so the caller treats a missing/uninit client identically to an
// absent field (e.g. the trade seam defaults the percent to 100); the writers
// return an error rather than panic. This lets unit tests and localbackend-style
// runs exercise the readers without a live Redis.

// ErrNoClient is returned by the write helpers (HSet/HMSet) when Init was not
// called and no test backend is installed. HGet does NOT return this — it returns
// redis.Nil so the caller's absent-field path (the common case) also covers the
// uninit-client case.
var ErrNoClient = fmt.Errorf("wredis: Init not called")

// gHashBackend, when non-nil, replaces the real Redis client for hash ops. It
// exists ONLY for tests (installed via UseInMemoryHashBackendForTest) so the
// trade seam's write-then-read round-trip can exercise the REAL HGet/HSet code
// paths without a live Redis. Production never sets it (nil ⇒ the helpers use the
// real Client()).
var (
	gHashBackend   *fInMemoryHash
	gHashBackendMu sync.RWMutex
)

func hashBackend() *fInMemoryHash {
	gHashBackendMu.RLock()
	defer gHashBackendMu.RUnlock()
	return gHashBackend
}

// HGet reads one field from a Redis hash. The returned error is redis.Nil when
// EITHER the client is uninitialized OR the field is absent, so callers can treat
// both as "no value" with a single `errors.Is(err, redis.Nil)` check. ctx is the
// caller's request-scoped context (do not pass context.Background() on a hot
// path).
func HGet(ctx context.Context, key, field string) (string, error) {
	if be := hashBackend(); be != nil {
		return be.hget(key, field)
	}
	client := Client()
	if client == nil {
		// Uninitialized client → behave exactly like an absent field so the
		// caller's missing-value default applies (no panic, no special-casing).
		return "", redis.Nil
	}
	return client.HGet(ctx, key, field).Result()
}

// HSet writes one field into a Redis hash. Returns ErrNoClient when Init was not
// called (a write genuinely cannot happen without a client — unlike a read, there
// is no sensible "absent" fallback).
func HSet(ctx context.Context, key, field, value string) error {
	if be := hashBackend(); be != nil {
		be.hset(key, field, value)
		return nil
	}
	client := Client()
	if client == nil {
		return ErrNoClient
	}
	return client.HSet(ctx, key, field, value).Err()
}

// HMSet writes multiple fields into a Redis hash in one round-trip. fields maps
// field → value. Returns ErrNoClient when Init was not called. A nil/empty map is
// a no-op (nil error) so callers need not guard the empty case.
func HMSet(ctx context.Context, key string, fields map[string]string) error {
	if len(fields) == 0 {
		return nil
	}
	if be := hashBackend(); be != nil {
		for f, v := range fields {
			be.hset(key, f, v)
		}
		return nil
	}
	client := Client()
	if client == nil {
		return ErrNoClient
	}
	// go-redis HSet accepts a variadic of field/value pairs; pass the map's
	// flattened pairs so all fields commit in one HSET call.
	pairs := make([]any, 0, len(fields)*2)
	for f, v := range fields {
		pairs = append(pairs, f, v)
	}
	return client.HSet(ctx, key, pairs...).Err()
}

// fInMemoryHash is a minimal map-backed hash store used only by tests (installed
// via UseInMemoryHashBackendForTest). It implements exactly the HGET/HSET
// semantics the trade seam relies on — nothing else.
type fInMemoryHash struct {
	mu   sync.Mutex
	data map[string]map[string]string // key → field → value
}

func (this *fInMemoryHash) hget(key, field string) (string, error) {
	this.mu.Lock()
	defer this.mu.Unlock()
	if h, ok := this.data[key]; ok {
		if v, ok := h[field]; ok {
			return v, nil
		}
	}
	return "", redis.Nil // absent field — same sentinel the real client returns
}

func (this *fInMemoryHash) hset(key, field, value string) {
	this.mu.Lock()
	defer this.mu.Unlock()
	h := this.data[key]
	if h == nil {
		h = map[string]string{}
		this.data[key] = h
	}
	h[field] = value
}

// UseInMemoryHashBackendForTest installs an in-memory hash store as the backend
// for HGet/HSet/HMSet and returns a restore function (call it in a defer). It lets
// tests exercise the REAL hash code paths (round-trip a written field through
// HGet) without a live Redis. TEST-ONLY — production never calls this.
func UseInMemoryHashBackendForTest() (restore func()) {
	gHashBackendMu.Lock()
	prev := gHashBackend
	gHashBackend = &fInMemoryHash{data: map[string]map[string]string{}}
	gHashBackendMu.Unlock()
	return func() {
		gHashBackendMu.Lock()
		gHashBackend = prev
		gHashBackendMu.Unlock()
	}
}
