package wredis

import (
	"context"
	"fmt"
	"strconv"
	"sync"

	"github.com/redis/go-redis/v9"
)

// Redis hash (HGET/HSET/HMSET) helpers. These live in common/wredis (an
// external-shared module any lobbyd layer may import) so genv (L1) can read the
// trade 시세 hash directly without pulling redis.UniversalClient into the domain
// layer. The trade seam (genv.FTradeWorldStore) is the first consumer; phase-2's 시세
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

// HGetAll reads every field of a Redis hash in one round-trip (field → value). It is
// FAIL-SAFE like HGet: an uninitialized client returns an EMPTY map + nil error (not
// ErrNoClient), so a reader that batch-loads a per-port hash (e.g. the trade-event store)
// degrades to "no entries" rather than aborting — the same treat-absent-as-empty contract
// the trade seam relies on. A genuinely absent key also returns an empty (non-nil) map.
func HGetAll(ctx context.Context, key string) (map[string]string, error) {
	if be := hashBackend(); be != nil {
		return be.hgetall(key), nil
	}
	client := Client()
	if client == nil {
		// Uninitialized client → behave like an empty hash so the caller's
		// "no entries" path applies (mirrors HGet's redis.Nil → default).
		return map[string]string{}, nil
	}
	return client.HGetAll(ctx, key).Result()
}

// HDel removes one field from a Redis hash. Returns ErrNoClient when Init was not called
// (a write cannot happen without a client — same contract as HSet). Deleting an absent
// field is a no-op (nil error).
func HDel(ctx context.Context, key, field string) error {
	if be := hashBackend(); be != nil {
		be.hdel(key, field)
		return nil
	}
	client := Client()
	if client == nil {
		return ErrNoClient
	}
	return client.HDel(ctx, key, field).Err()
}

// accumClampScript is the ATOMIC read-modify-write the trade-impact (phase 4) writer
// uses on the 시세 hash. lobbyd becomes the SECOND writer of tradePricePercents (the
// realmd hourly mean-reversion cron is the first), so a plain HGET→add→HSET from
// lobbyd could lose a concurrent cron write between its read and its write. This Lua
// runs server-side as ONE atomic step: read the field (or a caller-supplied default
// when absent), add the caller-computed signed delta, clamp to the per-goods band
// [lo, hi], write it back, and return the new value.
//
// The DELTA is computed in Go (the float64 impact pipeline) and passed in; the script
// only does the atomic accumulate+clamp, so the impact formula lives in exactly ONE
// place (genv) and is never re-implemented in Lua. KEYS[1]=hash key, ARGV: [1]=field,
// [2]=delta, [3]=lo, [4]=hi, [5]=default-when-absent. A corrupt (non-numeric) stored
// value also falls back to the default rather than erroring (mirrors GetPercentRaw's
// parse-fail default). string.format('%.17g', v) writes 17 significant digits — NOT the
// shortest form, but the fixed precision guaranteed to round-trip a float64 exactly. (The
// wire path rounds to int anyway, so a coarser format would also be harmless; %.17g keeps
// storage exact + uniform. The in-memory test backend formats with Go's shortest 'f'/-1 —
// a different STRING but the same float64 on ParseFloat, so values never diverge.)
var accumClampScript = redis.NewScript(`
local cur = redis.call('HGET', KEYS[1], ARGV[1])
local v = tonumber(cur)
if v == nil then v = tonumber(ARGV[5]) end
v = v + tonumber(ARGV[2])
local lo = tonumber(ARGV[3])
local hi = tonumber(ARGV[4])
if v < lo then v = lo end
if v > hi then v = hi end
redis.call('HSET', KEYS[1], ARGV[1], string.format('%.17g', v))
return string.format('%.17g', v)
`)

// HAccumulateClampFloat atomically adds delta to one hash field (defaulting an absent
// field to def), clamps the result to [lo, hi], writes it back, and returns the new
// value — the phase-4 trade-impact 시세 writer. Atomic via a Lua script so it cannot
// race the realmd mean-reversion cron (the other writer of the same hash). Returns
// ErrNoClient when Init was not called and no test backend is installed (a write
// genuinely cannot happen without a client). ctx is the caller's request-scoped context.
func HAccumulateClampFloat(ctx context.Context, key, field string, delta, lo, hi, def float64) (float64, error) {
	if be := hashBackend(); be != nil {
		return be.accumulateClamp(key, field, delta, lo, hi, def), nil
	}
	client := Client()
	if client == nil {
		return 0, ErrNoClient
	}
	// ARGV order MUST match accumClampScript: [1]=field, [2]=delta, [3]=lo, [4]=hi, [5]=def.
	res, err := accumClampScript.Run(ctx, client, []string{key},
		field,
		strconv.FormatFloat(delta, 'f', -1, 64),
		strconv.FormatFloat(lo, 'f', -1, 64),
		strconv.FormatFloat(hi, 'f', -1, 64),
		strconv.FormatFloat(def, 'f', -1, 64),
	).Result()
	if err != nil {
		return 0, err
	}
	s, ok := res.(string)
	if !ok {
		return 0, fmt.Errorf("wredis: HAccumulateClampFloat unexpected result type %T", res)
	}
	v, perr := strconv.ParseFloat(s, 64)
	if perr != nil {
		return 0, fmt.Errorf("wredis: HAccumulateClampFloat parse %q: %w", s, perr)
	}
	return v, nil
}

// FAccumClampItem is one hash field's additive-clamp request for the BATCHED writer — the
// realmd mean-reversion cron's per-port writeback (each goods is one item). Delta is the
// signed move computed in Go (next − cur, AdvanceTick unchanged); Lo/Hi are that goods' own
// band. The cron applies a whole port's items in ONE atomic Lua step so it composes with
// concurrent lobbyd impact writes instead of clobbering them (it is now ADDITIVE, not an
// absolute overwrite).
type FAccumClampItem struct {
	Field string  // goodsNo as a decimal string
	Delta float64 // signed move to add (next − cur)
	Lo    float64 // per-goods band lower
	Hi    float64 // per-goods band upper
}

// accumClampBatchScript is the ATOMIC batched read-add-clamp-write over one port's hash —
// the mean-reversion cron's writeback. It is the multi-field sibling of accumClampScript:
// it applies per-goods DELTAS additively in one atomic step so the cron composes with
// concurrent lobbyd impact writes instead of clobbering them. (An absolute overwrite would
// discard an impact write that lands between the cron's read and its write — which is why the
// cron writes deltas, not absolute values.) Both writers are additive over the live value ⇒
// no lost updates, and AdvanceTick stays in Go (no formula duplication into Lua).
//
// KEYS[1]=port hash key. ARGV[1]=default-when-absent. ARGV[2..]=repeating quads
// (field, delta, lo, hi). PARSE-FIRST then write: a malformed numeric arg (or a nil default)
// returns an error BEFORE any HSET, so the script can never leave a partial apply (Redis is
// atomic but not rollback-transactional). A corrupt stored value falls back to the default
// (as the single script does).
var accumClampBatchScript = redis.NewScript(`
local def = tonumber(ARGV[1])
if def == nil then
  return redis.error_reply('accumClampBatch: bad default arg')
end
local n = #ARGV
local i = 2
while i + 3 <= n do
  if tonumber(ARGV[i+1]) == nil or tonumber(ARGV[i+2]) == nil or tonumber(ARGV[i+3]) == nil then
    return redis.error_reply('accumClampBatch: bad numeric arg')
  end
  i = i + 4
end
i = 2
while i + 3 <= n do
  local field = ARGV[i]
  local delta = tonumber(ARGV[i+1])
  local lo = tonumber(ARGV[i+2])
  local hi = tonumber(ARGV[i+3])
  local cur = redis.call('HGET', KEYS[1], field)
  local v = tonumber(cur)
  if v == nil then v = def end
  v = v + delta
  if v < lo then v = lo end
  if v > hi then v = hi end
  redis.call('HSET', KEYS[1], field, string.format('%.17g', v))
  i = i + 4
end
return 'OK'
`)

// HAccumulateClampFloatBatch atomically applies a whole port's additive-clamp items in ONE
// Lua step (the mean-reversion cron's writeback). Each item adds its Delta to the live field
// (defaulting an absent/corrupt field to def), clamps to its own [Lo, Hi], and writes back.
// Because it re-reads the live value inside the atomic block and ADDS, it composes with a
// concurrent lobbyd impact write instead of clobbering it. An empty items slice is a no-op.
// Returns ErrNoClient when Init was not called and no test backend is installed.
func HAccumulateClampFloatBatch(ctx context.Context, key string, items []FAccumClampItem, def float64) error {
	if len(items) == 0 {
		return nil
	}
	if be := hashBackend(); be != nil {
		be.accumulateClampBatch(key, items, def)
		return nil
	}
	client := Client()
	if client == nil {
		return ErrNoClient
	}
	argv := make([]any, 0, 1+len(items)*4)
	argv = append(argv, strconv.FormatFloat(def, 'f', -1, 64))
	for _, it := range items {
		argv = append(argv,
			it.Field,
			strconv.FormatFloat(it.Delta, 'f', -1, 64),
			strconv.FormatFloat(it.Lo, 'f', -1, 64),
			strconv.FormatFloat(it.Hi, 'f', -1, 64),
		)
	}
	return accumClampBatchScript.Run(ctx, client, []string{key}, argv...).Err()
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

// hgetall returns a COPY of the key's field→value map (empty map when absent), so a
// caller iterating the result cannot race a concurrent hset/hdel mutating the backing map.
func (this *fInMemoryHash) hgetall(key string) map[string]string {
	this.mu.Lock()
	defer this.mu.Unlock()
	out := map[string]string{}
	if h, ok := this.data[key]; ok {
		for f, v := range h {
			out[f] = v
		}
	}
	return out
}

func (this *fInMemoryHash) hdel(key, field string) {
	this.mu.Lock()
	defer this.mu.Unlock()
	if h, ok := this.data[key]; ok {
		delete(h, field)
	}
}

// accumulateClamp is the in-memory mirror of accumClampScript — the SAME read-or-default
// → add → clamp → write the Lua does, so tests exercise the real HAccumulateClampFloat
// code path without a live Redis. The whole op is under the mutex (the Lua's atomicity).
func (this *fInMemoryHash) accumulateClamp(key, field string, delta, lo, hi, def float64) float64 {
	this.mu.Lock()
	defer this.mu.Unlock()
	v := def
	if h, ok := this.data[key]; ok {
		if cur, ok := h[field]; ok {
			if parsed, err := strconv.ParseFloat(cur, 64); err == nil {
				v = parsed
			}
		}
	}
	v += delta
	if v < lo {
		v = lo
	}
	if v > hi {
		v = hi
	}
	h := this.data[key]
	if h == nil {
		h = map[string]string{}
		this.data[key] = h
	}
	h[field] = strconv.FormatFloat(v, 'f', -1, 64)
	return v
}

// accumulateClampBatch is the in-memory mirror of accumClampBatchScript — it applies ALL
// items under ONE mutex acquisition (the Lua's single atomic step), so a test sees the same
// all-or-nothing atomicity the real batched script gives. Each item adds its Delta to the
// live field (defaulting absent/corrupt to def) and clamps to its own [Lo, Hi].
func (this *fInMemoryHash) accumulateClampBatch(key string, items []FAccumClampItem, def float64) {
	this.mu.Lock()
	defer this.mu.Unlock()
	h := this.data[key]
	if h == nil {
		h = map[string]string{}
		this.data[key] = h
	}
	for _, it := range items {
		v := def
		if cur, ok := h[it.Field]; ok {
			if parsed, err := strconv.ParseFloat(cur, 64); err == nil {
				v = parsed
			}
		}
		v += it.Delta
		if v < it.Lo {
			v = it.Lo
		}
		if v > it.Hi {
			v = it.Hi
		}
		h[it.Field] = strconv.FormatFloat(v, 'f', -1, 64)
	}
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
