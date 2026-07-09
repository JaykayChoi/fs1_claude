package wauction

// Sale-price stats (시세) — the uwo AUCTION_QUERY_SALE_PRICES port (redis_script/auction/
// registerSalePrice.lua + querySalePrices.lua, packetHandler/common/auctionQuerySalePrices.ts).
// Buy records the PER-UNIT transaction price (ceil(price/count), uwo auctionBuy.ts) into a
// per-day Redis bucket; querySalePrices aggregates the trailing window into a daily-average
// series plus overall min/avg/max.
//
// Keys ({serverId}-scoped like every trade key — uwo's per-world Redis made the world scope
// implicit; FS1's shared Redis must carry it explicitly):
//
//	auction:salePrices:{serverId}:{category}:{productNo}:{day}   HASH {count, sum, min, max}
//
// day = unixSec/86400 (uwo's SECONDS_PER_DAY bucketing — UTC-fixed on purpose: a server-local
// bucket would shift history across a timezone change).
//
// Field delta vs uwo (surfaced in the plan ADR): uwo kept an incrementally-updated float
// `avg`; FS1 stores an integer `sum` and derives avg = ceil(sum/count) — integer-exact
// across any number of increments. Wire shape is unaffected.
//
// Recording is BEST-EFFORT post-commit, the same posture as the browse-index writes: a Redis
// hiccup drops one data point of DISPLAY-ONLY stats, never a transaction. Retention:
// EXPIRE (SalePricesChartMaxDisplayDays+2) days, stamped on a bucket's first write
// (uwo auctionBuy.ts expiration argument).
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalAuctionWorld.cs#BuildSalePriceStats — change both sides

import (
	"context"
	"fmt"
	"fs1/cms"
	"fs1/common/wredis"
	"fs1/lobbyd/genv"
	"strconv"
	"time"

	"github.com/redis/go-redis/v9"
)

// FSalePriceStats is one product's aggregated sale-price window. All prices are PER-UNIT.
// A window with no sales at all has Count 0, nil DailyAvgs and zero min/avg/max — the
// client renders that as "no price history".
type FSalePriceStats struct {
	// DailyAvgs is the per-day average series, oldest → today. A day without sales repeats
	// the previous day's value (uwo querySalePrices.lua gap-fill); LEADING empty days are
	// omitted, so the series starts at the window's first sale.
	DailyAvgs []int64
	Min       int64
	Avg       int64 // count-weighted across the window, ceil
	Max       int64
	Count     int32
}

// salePriceRecordScript updates one day bucket with one sale: increments count/sum, folds
// min/max, and stamps the retention EXPIRE on the bucket's first write.
// KEYS: [1]=day bucket hash. ARGV: [1]=unit price, [2]=expire seconds.
var salePriceRecordScript = redis.NewScript(`
local count = redis.call('HINCRBY', KEYS[1], 'count', 1)
redis.call('HINCRBY', KEYS[1], 'sum', ARGV[1])
local price = tonumber(ARGV[1])
local mn = redis.call('HGET', KEYS[1], 'min')
if not mn or price < tonumber(mn) then
  redis.call('HSET', KEYS[1], 'min', ARGV[1])
end
local mx = redis.call('HGET', KEYS[1], 'max')
if not mx or price > tonumber(mx) then
  redis.call('HSET', KEYS[1], 'max', ARGV[1])
end
if count == 1 then
  redis.call('EXPIRE', KEYS[1], ARGV[2])
end
return count
`)

func salePriceKey(serverId cms.FServerId, category cms.EAuctionCategory,
	productNo cms.FItemNo, day int64) string {
	return fmt.Sprintf("auction:salePrices:%d:%d:%d:%d",
		uint32(serverId), uint8(category), int32(productNo), day)
}

// SalePriceDayOf maps a time to its day-bucket index (unix days).
func SalePriceDayOf(t time.Time) int64 {
	return t.Unix() / 86400
}

// SalePriceUnit is the recorded per-unit price of a listing: ceil(price/count)
// (uwo auctionBuy.ts "판매 가격").
func SalePriceUnit(p *genv.FAuctionProduct) int64 {
	return ceilDiv(p.Price, int64(max(p.Count, 1)))
}

// RecordSalePrice folds one completed sale into t's day bucket. t is a parameter (not
// time.Now) so tests can seed synthetic past days and the caller's clock seam (route nowFn)
// stays authoritative.
func RecordSalePrice(ctx context.Context, p *genv.FAuctionProduct, t time.Time) error {
	key := salePriceKey(p.ServerId, p.ProductCategory, p.ProductNo, SalePriceDayOf(t))
	expireSec := (SalePricesChartMaxDisplayDays + 2) * 86400
	return salePriceRecordScript.Run(ctx, wredis.Client(),
		[]string{key}, SalePriceUnit(p), expireSec).Err()
}

// QuerySalePrices aggregates the [today-N .. today] buckets (N = SalePricesChartMaxDisplayDays;
// N+1 buckets, uwo-faithful inclusive range) for one product. now is a parameter for the
// same seam reason as RecordSalePrice.
func QuerySalePrices(ctx context.Context, serverId cms.FServerId,
	category cms.EAuctionCategory, productNo cms.FItemNo, now time.Time) (*FSalePriceStats, error) {

	today := SalePriceDayOf(now)
	startDay := today - SalePricesChartMaxDisplayDays

	// One pipelined HGETALL per day bucket — bounded (N+1) round-trip batch.
	pipe := wredis.Client().Pipeline()
	cmds := make([]*redis.MapStringStringCmd, 0, SalePricesChartMaxDisplayDays+1)
	for day := startDay; day <= today; day++ {
		cmds = append(cmds, pipe.HGetAll(ctx, salePriceKey(serverId, category, productNo, day)))
	}
	if _, err := pipe.Exec(ctx); err != nil {
		return nil, err
	}

	stats := &FSalePriceStats{}
	var windowSum, windowCount int64
	for _, cmd := range cmds {
		bucket, err := cmd.Result()
		if err != nil {
			return nil, err
		}
		if len(bucket) == 0 {
			// No sales that day — repeat the previous value; leading gaps are omitted
			// (uwo querySalePrices.lua).
			if n := len(stats.DailyAvgs); n > 0 {
				stats.DailyAvgs = append(stats.DailyAvgs, stats.DailyAvgs[n-1])
			}
			continue
		}

		count, err := salePriceField(bucket, "count")
		if err != nil {
			return nil, err
		}
		sum, err := salePriceField(bucket, "sum")
		if err != nil {
			return nil, err
		}
		mn, err := salePriceField(bucket, "min")
		if err != nil {
			return nil, err
		}
		mx, err := salePriceField(bucket, "max")
		if err != nil {
			return nil, err
		}
		if count <= 0 {
			continue // defensively skip a malformed bucket rather than divide by zero
		}

		stats.DailyAvgs = append(stats.DailyAvgs, ceilDiv(sum, count))
		windowSum += sum
		windowCount += count
		if stats.Min == 0 || mn < stats.Min {
			stats.Min = mn
		}
		if mx > stats.Max {
			stats.Max = mx
		}
	}

	if windowCount > 0 {
		stats.Avg = ceilDiv(windowSum, windowCount)
		stats.Count = int32(windowCount)
	}
	return stats, nil
}

// salePriceField parses one integer hash field of a day bucket.
func salePriceField(bucket map[string]string, field string) (int64, error) {
	raw, ok := bucket[field]
	if !ok {
		return 0, fmt.Errorf("sale price bucket missing field %s", field)
	}
	v, err := strconv.ParseInt(raw, 10, 64)
	if err != nil {
		return 0, fmt.Errorf("cannot parse sale price field %s: %w", field, err)
	}
	return v, nil
}
