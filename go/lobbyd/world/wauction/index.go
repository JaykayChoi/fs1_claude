package wauction

// Redis browse index — SOFT and rebuildable; MySQL (`auctions`) is the source of truth.
//
// Keys (the score ZSETs are `{serverId}`-scoped like every trade key — the marketplace is a
// PER-SERVER board; the product hash is keyed by the globally-unique listing id alone):
//
//	auction:products:{id}                         HASH — listing snapshot (see registerScript fields)
//	auction:scores:{serverId}:{category}:recent   ZSET — id → activation unix sec (recent = ZREVRANGE)
//	auction:scores:{serverId}:{category}:price    ZSET — id → unit price (price_low = ZRANGE, price_high = ZREVRANGE)
//
// The three client sort policies map onto TWO physical ZSETs: price_low/price_high are the
// same score walked in opposite directions, so storing them twice would only duplicate data.
//
// Consistency model (ported from the reference redis_script/auction/*.lua):
//   - Updated BEST-EFFORT after the MySQL commit, never inside the tx. A failed index write
//     only makes the listing invisible (register) or leaves a stale entry (remove).
//   - A stale entry is self-healing: buying it fails the conditional UPDATE guard and the
//     route purges it; queryProducts lazily DELs expired listings and drops orphan ZSET
//     members whose hash is gone.
//   - A MISSING entry (failed register write) is NOT self-healing while the category ZSET
//     stays non-empty — the rebuild below fires only on ZCARD 0, so the listing stays off
//     the browse board until the seller reregisters (re-runs the index write) or cancels
//     (recovers the escrow). MySQL remains the source of truth throughout; no value is at
//     risk, only visibility.
//   - When the queried ZSET is empty (ZCARD 0) the index is rebuilt from MySQL's
//     non-expired LISTED rows (ranking-cache convention). Concurrent rebuilds are
//     idempotent (HSET/ZADD overwrite).
//   - Product keys are computed inside the scripts from a prefix ARGV, so the scripts are
//     NOT Redis-Cluster-safe — fine on the single UniversalClient this project runs
//     (the reference had the same shape).
//
// SERVER-PARITY (INTENTIONAL DIVERGENCE): the localbackend has no Redis — LocalAuctionBackend
// serves browse queries directly from its SQLite auctions table with ORDER BY/paging in SQL;
// only the ordering + lazy-expiry SEMANTICS are mirrored, not the storage. Recorded in
// LOCALBACKEND_NO_COUNTERPART.md (의도적 분기).

import (
	"context"
	"encoding/json"
	"fmt"
	"fs1/cms"
	"fs1/common/wredis"
	"fs1/lobbyd/genv"
	"sync"
	"time"

	"github.com/redis/go-redis/v9"
)

const gProductKeyPrefix = "auction:products:"

// registerScript upserts the listing hash and both sort ZSETs.
// KEYS: [1]=product hash, [2]=recent zset, [3]=price zset.
// ARGV: [1]=id, [2]=serverId, [3]=sellerUserId, [4]=productCategory, [5]=productNo,
// [6]=price, [7]=count, [8]=extra, [9]=createTimeUnixSec, [10]=expirationTimeUnixSec,
// [11]=recentScore, [12]=priceScore, [13]=sellerName (appended last so the earlier ARGV
// numbering stayed stable when the field was introduced).
var registerScript = redis.NewScript(`
redis.call('HSET', KEYS[1],
  'id', ARGV[1],
  'serverId', ARGV[2],
  'sellerUserId', ARGV[3],
  'sellerName', ARGV[13],
  'productCategory', ARGV[4],
  'productNo', ARGV[5],
  'price', ARGV[6],
  'count', ARGV[7],
  'extra', ARGV[8],
  'createTimeUnixSec', ARGV[9],
  'expirationTimeUnixSec', ARGV[10])
redis.call('ZADD', KEYS[2], ARGV[11], ARGV[1])
redis.call('ZADD', KEYS[3], ARGV[12], ARGV[1])
return 1
`)

// removeScript deletes the listing hash and drops it from both sort ZSETs.
// KEYS: [1]=product hash, [2]=recent zset, [3]=price zset. ARGV: [1]=id.
var removeScript = redis.NewScript(`
redis.call('DEL', KEYS[1])
redis.call('ZREM', KEYS[2], ARGV[1])
redis.call('ZREM', KEYS[3], ARGV[1])
return 1
`)

// queryScript walks the chosen ZSET in the requested direction and returns every ACTIVE
// listing as a cjson array. Inline maintenance while walking (ported from the reference
// queryProducts.lua): an expired listing is deleted (hash + both zsets); a listing whose
// activation time has not arrived is skipped but kept; an orphan ZSET member (hash gone,
// e.g. a best-effort remove that only half-landed) is dropped from both zsets.
// KEYS: [1]=walked zset, [2]=recent zset, [3]=price zset.
// ARGV: [1]=direction 'asc'|'desc', [2]=now unix sec, [3]=product key prefix.
var queryScript = redis.NewScript(`
local ids
if ARGV[1] == 'desc' then
  ids = redis.call('ZREVRANGE', KEYS[1], 0, -1)
else
  ids = redis.call('ZRANGE', KEYS[1], 0, -1)
end
local now = tonumber(ARGV[2])
local prefix = ARGV[3]
local ret = {}
for i = 1, #ids do
  local id = ids[i]
  local rows = redis.call('HGETALL', prefix .. id)
  if rows and #rows > 0 then
    local p = {}
    for j = 1, #rows, 2 do
      local f = rows[j]
      -- 'id' MUST stay a string: it is a sqflake value (~2^58) and Redis Lua 5.1 numbers
      -- are doubles (exact only to 2^53) — tonumber would silently round it and the
      -- client could never buy what it browsed. Every other numeric field is < 2^53.
      -- 'sellerName' (like 'extra') is TEXT — tonumber would nil it out.
      if f == 'extra' or f == 'id' or f == 'sellerName' then
        p[f] = rows[j + 1]
      else
        p[f] = tonumber(rows[j + 1])
      end
    end
    if p.expirationTimeUnixSec < now then
      redis.call('DEL', prefix .. id)
      redis.call('ZREM', KEYS[2], id)
      redis.call('ZREM', KEYS[3], id)
    elseif p.createTimeUnixSec <= now then
      ret[#ret + 1] = p
    end
  else
    redis.call('ZREM', KEYS[2], id)
    redis.call('ZREM', KEYS[3], id)
  end
end
return cjson.encode(ret)
`)

// fProductHash mirrors the Lua-encoded product hash (field names = registerScript fields).
// Id is string-encoded through the Lua boundary (see queryScript) — decode with ",string".
type fProductHash struct {
	Id                    uint64 `json:"id,string"`
	ServerId              uint32 `json:"serverId"`
	SellerUserId          uint32 `json:"sellerUserId"`
	SellerName            string `json:"sellerName"` // absent on pre-column hashes → ""
	ProductCategory       uint8  `json:"productCategory"`
	ProductNo             int32  `json:"productNo"`
	Price                 int64  `json:"price"`
	Count                 int32  `json:"count"`
	Extra                 string `json:"extra"`
	CreateTimeUnixSec     int64  `json:"createTimeUnixSec"`
	ExpirationTimeUnixSec int64  `json:"expirationTimeUnixSec"`
}

func productKey(id cms.FAuctionProductId) string {
	return fmt.Sprintf("%s%d", gProductKeyPrefix, uint64(id))
}

func recentKey(serverId cms.FServerId, category cms.EAuctionCategory) string {
	return fmt.Sprintf("auction:scores:%d:%d:recent", uint32(serverId), uint8(category))
}

func priceKey(serverId cms.FServerId, category cms.EAuctionCategory) string {
	return fmt.Sprintf("auction:scores:%d:%d:price", uint32(serverId), uint8(category))
}

// unitPriceScore is the price-ZSET score: the PER-UNIT price, so a 100-stack at 1000 Gold
// sorts below a single item at 500 Gold (the reference ITEM category sorted by unit price).
func unitPriceScore(p *genv.FAuctionProduct) float64 {
	return float64(p.Price) / float64(max(p.Count, 1))
}

// IndexRegister upserts one LISTED listing into the browse index. Call AFTER the MySQL
// commit; callers treat an error as best-effort (log + continue), never as a tx failure.
func IndexRegister(ctx context.Context, p *genv.FAuctionProduct) error {
	keys := []string{
		productKey(p.Id),
		recentKey(p.ServerId, p.ProductCategory),
		priceKey(p.ServerId, p.ProductCategory),
	}
	return registerScript.Run(ctx, wredis.Client(), keys,
		uint64(p.Id),
		uint32(p.ServerId),
		uint32(p.SellerUserId),
		uint8(p.ProductCategory),
		int32(p.ProductNo),
		p.Price,
		p.Count,
		p.Extra,
		p.CreateTime.Unix(),
		p.ExpirationTime.Unix(),
		float64(p.CreateTime.Unix()),
		unitPriceScore(p),
		p.SellerName,
	).Err()
}

// IndexRemove drops one listing from the browse index (buy/cancel/purge). Best-effort —
// a leftover entry self-heals via the buy guard or the query's lazy maintenance.
func IndexRemove(ctx context.Context, id cms.FAuctionProductId, serverId cms.FServerId,
	category cms.EAuctionCategory) error {
	keys := []string{productKey(id), recentKey(serverId, category), priceKey(serverId, category)}
	return removeScript.Run(ctx, wredis.Client(), keys, uint64(id)).Err()
}

// QueryProducts returns the server's ACTIVE (activated, unexpired) listings of the category,
// ordered by the sort policy. When the walked ZSET is empty it rebuilds the server's index
// from MySQL's non-expired LISTED rows once and re-queries. loadListed is the MySQL source
// (wdb.LoadListedAuctions for the same serverId), injected as a parameter to keep the wdb
// dependency at the call site explicit.
func QueryProducts(ctx context.Context, serverId cms.FServerId, category cms.EAuctionCategory,
	policy cms.EAuctionSortPolicy,
	loadListed func() ([]*genv.FAuctionProduct, error)) ([]*genv.FAuctionProduct, error) {

	zsetKey, direction := sortTarget(serverId, category, policy)

	n, err := wredis.Client().ZCard(ctx, zsetKey).Result()
	if err != nil {
		return nil, err
	}
	if n == 0 {
		// Empty index — rebuild from the source of truth (also the cold-start path). A
		// genuinely empty market rebuilds to nothing and simply returns empty below.
		// The rebuild is THROTTLED per (server, category): an empty category would
		// otherwise hit MySQL on EVERY browse (the v1 goods-only gate keeps the `unique`
		// category permanently empty), which is the read-amplification the reference's
		// 5-second query cache absorbed.
		if !allowRebuild(serverId, category) {
			return nil, nil
		}
		listed, err := loadListed()
		if err != nil {
			return nil, err
		}
		for _, p := range listed {
			if err := IndexRegister(ctx, p); err != nil {
				return nil, err
			}
		}
	}

	res, err := queryScript.Run(ctx, wredis.Client(),
		[]string{zsetKey, recentKey(serverId, category), priceKey(serverId, category)},
		direction, time.Now().Unix(), gProductKeyPrefix,
	).Text()
	if err != nil {
		return nil, err
	}
	// cjson encodes an empty Lua table as '{}' (object), not '[]'.
	if res == "" || res == "{}" || res == "[]" {
		return nil, nil
	}

	var hashes []fProductHash
	if err := json.Unmarshal([]byte(res), &hashes); err != nil {
		return nil, fmt.Errorf("cannot decode auction query result: %w", err)
	}

	out := make([]*genv.FAuctionProduct, 0, len(hashes))
	for _, h := range hashes {
		out = append(out, &genv.FAuctionProduct{
			Id:              cms.FAuctionProductId(h.Id),
			ServerId:        cms.FServerId(h.ServerId),
			State:           cms.AuctionStateListed, // only LISTED rows are indexed
			SellerUserId:    cms.FUserId(h.SellerUserId),
			SellerName:      h.SellerName,
			ProductCategory: cms.EAuctionCategory(h.ProductCategory),
			ProductNo:       cms.FItemNo(h.ProductNo),
			Price:           h.Price,
			Count:           h.Count,
			Extra:           h.Extra,
			CreateTime:      time.Unix(h.CreateTimeUnixSec, 0),
			ExpirationTime:  time.Unix(h.ExpirationTimeUnixSec, 0),
		})
	}
	return out, nil
}

// gRebuildThrottle rate-limits the empty-ZSET → MySQL rebuild per (server, category). The
// window mirrors the reference's 5-second query cache. Guarded by a mutex — QueryProducts
// runs on concurrent sessions.
var gRebuildThrottle = struct {
	sync.Mutex
	last map[string]time.Time
}{last: map[string]time.Time{}}

const gRebuildThrottleWindow = 5 * time.Second

// allowRebuild reports whether this (server, category) may run a MySQL index rebuild now,
// and stamps the attempt when allowed (so a burst of empty-category browses runs at most
// one rebuild per window).
func allowRebuild(serverId cms.FServerId, category cms.EAuctionCategory) bool {
	key := recentKey(serverId, category) // canonical per-(server,category) identity
	now := time.Now()

	gRebuildThrottle.Lock()
	defer gRebuildThrottle.Unlock()
	if last, ok := gRebuildThrottle.last[key]; ok && now.Sub(last) < gRebuildThrottleWindow {
		return false
	}
	gRebuildThrottle.last[key] = now
	return true
}

// sortTarget maps the client sort policy onto (physical ZSET, walk direction).
func sortTarget(serverId cms.FServerId, category cms.EAuctionCategory,
	policy cms.EAuctionSortPolicy) (string, string) {
	switch policy {
	case cms.AuctionSortPolicyPriceLow:
		return priceKey(serverId, category), "asc"
	case cms.AuctionSortPolicyPriceHigh:
		return priceKey(serverId, category), "desc"
	default: // recent — newest activation first
		return recentKey(serverId, category), "desc"
	}
}
