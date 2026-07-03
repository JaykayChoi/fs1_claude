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

// FTierCut is one threshold of a value→tier mapping for the tiered int ops below
// (HAddClampIntTier / HDecayPermilleTier): a value v maps to the HIGHEST Tier whose
// MinValue it meets or exceeds (falling back to the caller's default tier when no cut
// matches). Order of the slice does not matter — the scripts scan all cuts.
type FTierCut struct {
	Tier     int64 // the tier this cut grants (e.g. a commerce level)
	MinValue int64 // minimum value (inclusive) required for this tier
}

// addClampIntTierScript is the ATOMIC add-clamp for an INT hash field that carries a
// derived tier in a SIBLING field (e.g. the town commerce hash: "exp" + "level"). The
// commerce hash has concurrent writers that never coordinate — per-request invest calls
// from MANY users (the per-session mutex only serializes ONE user) plus the realmd decay
// cron — so a plain HGET→add→HSET loses updates between the read and the write. This Lua
// runs the whole mutate as ONE atomic step AND derives the tier from the caller-supplied
// cuts inside that step, so the stored tier can never disagree with the stored value.
//
// Value semantics: absent/corrupt(NaN) stored value falls back to lo (the floor), and a
// valid-but-below-lo stored value (e.g. a hand-edited negative) is floored to lo BEFORE
// the add — mirroring the read seam's defensive floor. All math is integral (ints stored
// as decimal strings; Lua doubles are exact for the int32-scale values the callers pass —
// callers must pre-clamp `add` into int32 scale, see HAddClampIntTier).
//
// KEYS[1]=hash key. ARGV: [1]=value field, [2]=tier field, [3]=add, [4]=lo, [5]=hi,
// [6]=default tier, [7..]=repeating pairs (tier, minValue). Returns {tier, value} as
// integers.
var addClampIntTierScript = redis.NewScript(`
local v = tonumber(redis.call('HGET', KEYS[1], ARGV[1]))
local lo = tonumber(ARGV[4])
local hi = tonumber(ARGV[5])
if v == nil or v < lo then v = lo end
v = v + tonumber(ARGV[3])
if v < lo then v = lo end
if v > hi then v = hi end
local tier = tonumber(ARGV[6])
local i = 7
while i + 1 <= #ARGV do
  local t = tonumber(ARGV[i])
  local m = tonumber(ARGV[i+1])
  if t ~= nil and m ~= nil and v >= m and t > tier then tier = t end
  i = i + 2
end
redis.call('HSET', KEYS[1], ARGV[1], string.format('%d', v))
redis.call('HSET', KEYS[1], ARGV[2], string.format('%d', tier))
return {tier, v}
`)

// HAddClampIntTier atomically adds `add` to an int hash field (absent/corrupt/below-lo
// values floor to lo first), clamps the result to [lo, hi], derives the tier from `tiers`
// (highest Tier whose MinValue the new value meets; defTier when none), writes value and
// tier together, and returns both. One atomic Lua step, so concurrent uncoordinated
// writers (cross-user requests, cron jobs) compose additively instead of losing updates.
//
// PRECISION CONTRACT: Redis Lua numbers are float64 — exact only below 2^53. Callers must
// keep add/lo/hi/MinValue within int32-ish scale (the tiered-value use case); this helper
// does not defend beyond that. Returns ErrNoClient when Init was not called and no test
// backend is installed.
func HAddClampIntTier(ctx context.Context, key, valueField, tierField string, add, lo, hi, defTier int64, tiers []FTierCut) (tier, value int64, err error) {
	if be := hashBackend(); be != nil {
		tier, value = be.addClampIntTier(key, valueField, tierField, add, lo, hi, defTier, tiers)
		return tier, value, nil
	}
	client := Client()
	if client == nil {
		return 0, 0, ErrNoClient
	}
	argv := make([]any, 0, 6+len(tiers)*2)
	argv = append(argv, valueField, tierField,
		strconv.FormatInt(add, 10),
		strconv.FormatInt(lo, 10),
		strconv.FormatInt(hi, 10),
		strconv.FormatInt(defTier, 10),
	)
	for _, tc := range tiers {
		argv = append(argv, strconv.FormatInt(tc.Tier, 10), strconv.FormatInt(tc.MinValue, 10))
	}
	res, err := addClampIntTierScript.Run(ctx, client, []string{key}, argv...).Result()
	if err != nil {
		return 0, 0, err
	}
	return parseTierValueReply("HAddClampIntTier", res)
}

// decayPermilleTierScript is the ATOMIC permille-decay sibling of addClampIntTierScript —
// the realmd decay cron's per-port commerce write. The decay amount depends on the LIVE
// value (dec = ceil(v × permille / 1000)), so it must be computed inside the atomic block:
// computing it in Go from a prior read would re-open the read-modify-write race against
// concurrent invest adds.
//
// A value <= 0 (or absent/corrupt) is a NO-OP that writes nothing — an unwritten port hash
// stays unmaterialized (the fan-out loop touches every port; only developed ports may
// write). exp > 0 always decays at least 1 (the +999 ceil), so decay never stalls just
// under a tier cut. Floor is 0.
//
// KEYS[1]=hash key. ARGV: [1]=value field, [2]=tier field, [3]=permille, [4]=default tier,
// [5..]=repeating pairs (tier, minValue). Returns {tier, value, decayed(0|1)} as integers.
var decayPermilleTierScript = redis.NewScript(`
local v = tonumber(redis.call('HGET', KEYS[1], ARGV[1]))
if v == nil or v <= 0 then
  return {tonumber(ARGV[4]), 0, 0}
end
local dec = math.floor((v * tonumber(ARGV[3]) + 999) / 1000)
v = v - dec
if v < 0 then v = 0 end
local tier = tonumber(ARGV[4])
local i = 5
while i + 1 <= #ARGV do
  local t = tonumber(ARGV[i])
  local m = tonumber(ARGV[i+1])
  if t ~= nil and m ~= nil and v >= m and t > tier then tier = t end
  i = i + 2
end
redis.call('HSET', KEYS[1], ARGV[1], string.format('%d', v))
redis.call('HSET', KEYS[1], ARGV[2], string.format('%d', tier))
return {tier, v, 1}
`)

// HDecayPermilleTier atomically applies one permille decay tick to an int hash field
// (dec = ceil(value × permille / 1000), floored at 0), re-derives the tier, and writes
// value + tier together. A value <= 0 / absent field is a no-op (decayed=false, nothing
// written) so untouched hashes are never materialized. Same precision contract and
// ErrNoClient behavior as HAddClampIntTier.
func HDecayPermilleTier(ctx context.Context, key, valueField, tierField string, permille, defTier int64, tiers []FTierCut) (tier, value int64, decayed bool, err error) {
	if be := hashBackend(); be != nil {
		tier, value, decayed = be.decayPermilleTier(key, valueField, tierField, permille, defTier, tiers)
		return tier, value, decayed, nil
	}
	client := Client()
	if client == nil {
		return 0, 0, false, ErrNoClient
	}
	argv := make([]any, 0, 4+len(tiers)*2)
	argv = append(argv, valueField, tierField,
		strconv.FormatInt(permille, 10),
		strconv.FormatInt(defTier, 10),
	)
	for _, tc := range tiers {
		argv = append(argv, strconv.FormatInt(tc.Tier, 10), strconv.FormatInt(tc.MinValue, 10))
	}
	res, err := decayPermilleTierScript.Run(ctx, client, []string{key}, argv...).Result()
	if err != nil {
		return 0, 0, false, err
	}
	arr, ok := res.([]any)
	if !ok || len(arr) != 3 {
		return 0, 0, false, fmt.Errorf("wredis: HDecayPermilleTier unexpected result %T", res)
	}
	t, terr := replyInt64(arr[0])
	v, verr := replyInt64(arr[1])
	d, derr := replyInt64(arr[2])
	if terr != nil || verr != nil || derr != nil {
		return 0, 0, false, fmt.Errorf("wredis: HDecayPermilleTier non-integer reply %v", arr)
	}
	return t, v, d != 0, nil
}

// parseTierValueReply decodes a script's {tier, value} integer array reply.
func parseTierValueReply(op string, res any) (tier, value int64, err error) {
	arr, ok := res.([]any)
	if !ok || len(arr) != 2 {
		return 0, 0, fmt.Errorf("wredis: %s unexpected result %T", op, res)
	}
	t, terr := replyInt64(arr[0])
	v, verr := replyInt64(arr[1])
	if terr != nil || verr != nil {
		return 0, 0, fmt.Errorf("wredis: %s non-integer reply %v", op, arr)
	}
	return t, v, nil
}

// replyInt64 normalizes a go-redis Lua reply element (int64 in practice; string kept as
// a defensive fallback) to int64.
func replyInt64(v any) (int64, error) {
	switch x := v.(type) {
	case int64:
		return x, nil
	case string:
		return strconv.ParseInt(x, 10, 64)
	default:
		return 0, fmt.Errorf("unsupported reply element %T", v)
	}
}

// tierFor derives the tier for a value from the cuts (shared by the in-memory mirrors —
// the same highest-Tier-whose-MinValue-is-met rule the Lua scripts apply).
func tierFor(value, defTier int64, tiers []FTierCut) int64 {
	tier := defTier
	for _, tc := range tiers {
		if value >= tc.MinValue && tc.Tier > tier {
			tier = tc.Tier
		}
	}
	return tier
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

// addClampIntTier is the in-memory mirror of addClampIntTierScript — the same
// floor-or-default → add → clamp → derive-tier → write-both under ONE mutex acquisition
// (the Lua's atomicity), so concurrency tests over the seam observe real compose-not-lose
// behavior without a live Redis.
func (this *fInMemoryHash) addClampIntTier(key, valueField, tierField string, add, lo, hi, defTier int64, tiers []FTierCut) (tier, value int64) {
	this.mu.Lock()
	defer this.mu.Unlock()
	v := lo
	if h, ok := this.data[key]; ok {
		if cur, ok := h[valueField]; ok {
			if parsed, err := strconv.ParseInt(cur, 10, 64); err == nil && parsed > lo {
				v = parsed
			}
		}
	}
	v += add
	if v < lo {
		v = lo
	}
	if v > hi {
		v = hi
	}
	tier = tierFor(v, defTier, tiers)
	h := this.data[key]
	if h == nil {
		h = map[string]string{}
		this.data[key] = h
	}
	h[valueField] = strconv.FormatInt(v, 10)
	h[tierField] = strconv.FormatInt(tier, 10)
	return tier, v
}

// decayPermilleTier is the in-memory mirror of decayPermilleTierScript — value <= 0 /
// absent is a no-op that writes nothing; otherwise ceil-permille decay, floor 0, tier
// re-derived and written with the value, all under one mutex acquisition.
func (this *fInMemoryHash) decayPermilleTier(key, valueField, tierField string, permille, defTier int64, tiers []FTierCut) (tier, value int64, decayed bool) {
	this.mu.Lock()
	defer this.mu.Unlock()
	var v int64
	if h, ok := this.data[key]; ok {
		if cur, ok := h[valueField]; ok {
			if parsed, err := strconv.ParseInt(cur, 10, 64); err == nil {
				v = parsed
			}
		}
	}
	if v <= 0 {
		return defTier, 0, false
	}
	dec := (v*permille + 999) / 1000
	v -= dec
	if v < 0 {
		v = 0
	}
	tier = tierFor(v, defTier, tiers)
	h := this.data[key]
	if h == nil {
		h = map[string]string{}
		this.data[key] = h
	}
	h[valueField] = strconv.FormatInt(v, 10)
	h[tierField] = strconv.FormatInt(tier, 10)
	return tier, v, true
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
