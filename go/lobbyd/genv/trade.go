package genv

import (
	"context"
	"fmt"
	"math"
	"strconv"

	"fs1/cms"
	"fs1/common/wredis"
)

// FTradeWorldStore is the go server's authority for 교역품 시세 (per-(port, goods) price).
// It is the single seam every trade handler reads buy/sell prices and the 시세
// percent through, so the price math lives in exactly one place and both runtimes
// can be proven numerically identical (see genv/trade_parity_test.go).
//
// SHAPE — stateless + Redis-backed. The struct holds no state; the per-(port,
// goods) 시세 percent lives in persistent Redis and is read per request. A single
// package-level value (`TradeWorldStore`) is exported (not a constructor): the handlers
// need a stable, dependency-free seam at L1 (genv) importable by route/trade and
// any future world code without an import cycle. wredis lives in common/ (an
// external-shared module) so genv may import it without inverting the layer order.
//
// FROZEN ENCODING CONTRACT (do NOT reshape):
//   - Redis hash KEY   = "tradePricePercents:{serverId}:{portNo}"
//   - hash FIELD       = the goodsNo as a DECIMAL string ("12", not hex/padded)
//   - hash VALUE       = the percent as a DECIMAL FLOAT string ("130", "130.37")
//
// The stored percent is a float64 (NOT rounded): the mean reversion (and phase-4 trade
// impact) accumulate sub-1%p moves into it so small movements never truncate away. The
// WIRE/price path stays integer — GetPercent rounds the stored float to int32 so the
// client and the buy/sell price math remain integer (Go↔C# price parity). The mean
// reversion reads/writes the raw float via GetPercentRaw / SetPortPercents. Old integer
// values ("130") parse as 130.0, so no storage migration is needed.
//
// SERVER-PARITY (INTENTIONAL DIVERGENCE): the localbackend twin
// (FS1/Assets/Scripts/Backend/Local/LocalBackendTradeEconomy.cs) mirrors this
// price MATH (ceil/floor, clamp-then-buyback, long intermediates) but NOT the
// storage path — it keeps an in-memory Secure* 시세 model backed by a SQLite
// redis(key,value) JSON table instead of Redis. The 시세 VALUES never match across
// runtimes (independent worlds); only the formula is mirrored. See STEAM_BUILD_MODE.md.
type FTradeWorldStore struct{}

// defaultPricePercent is the 시세 percent pivot — 100 means "no change from
// BasePrice". It is the fallback whenever the percent is absent, the Redis client
// is uninitialized, or the stored value fails to parse, so a missing 시세 never
// silently mis-prices a goods (it just prices at BasePrice × modifiers).
const defaultPricePercent int32 = 100

// defaultTaxPermille is the trade-tax fallback — 0 means "no tax". A port whose
// 총독 has not set a tariff (absent Redis field, uninitialized client, or a value
// that fails to parse) is untaxed, so buy/sell price exactly as without tax.
const defaultTaxPermille int32 = 0

// MaxTaxPermille is the WRITE-TIME upper clamp for the 총독 trade tax (SetTaxPermille).
// Reads only clamp NEGATIVES (a discount/bonus is the dangerous direction); the writer
// must also bound the TOP so the customs/buyTotal int64 math cannot overflow at an
// absurd permille. 1_000_000 (= 100,000%) is an intentionally generous ceiling — its
// job is overflow safety, NOT a gameplay limit (a future 총독 UI should impose its own
// sane range). With (1000 + tax) <= ~1.001e6 and realistic preTax << 9.2e12, buyTotal
// stays well inside int64. The localbackend twin mirrors this exact cap.
const MaxTaxPermille int32 = 1_000_000

// TradeWorldStore is the package-level trade economy accessor (stateless; reads Redis).
var TradeWorldStore = &FTradeWorldStore{}

// tradePricePercentsKey builds the frozen Redis hash key for one (server, port).
func tradePricePercentsKey(serverId cms.FServerId, portNo cms.FPortNo) string {
	return fmt.Sprintf("tradePricePercents:%d:%d", int(serverId), int(portNo))
}

// GetPercent returns the per-(port, goods) 시세 percent (100 == baseline). It reads
// the frozen Redis hash field (key=tradePricePercents:{serverId}:{portNo},
// field=<goodsNo decimal>, value=<percent decimal>). ANY of: nil Redis client
// (wredis.Init not called), absent field, or a value that fails to parse ⇒ the
// 100 default — a missing 시세 must never panic or mis-price. ctx is the caller's
// request-scoped context (the hot path must not use context.Background()).
//
// The client never re-derives a percent: computePortGoods sends the percent for BOTH a
// port's market goods AND the player's cargo goods (their union), so the client always
// has the real 시세 for anything it can buy or sell. This default-100 is therefore just
// the "no 시세 written yet" baseline (phase 1: every goods), NOT a value the client
// silently assumes — so a future 시세 mean reversion may move ANY (port, goods) 시세 freely,
// market or not, with no client divergence.
func (this *FTradeWorldStore) GetPercent(ctx context.Context, serverId cms.FServerId, portNo cms.FPortNo, goodsNo cms.FGoodsNo) int32 {
	// Round the raw stored float to the integer the wire + price math use. math.Round is
	// half-away-from-zero; the rounding happens ONCE on the authority (the client never
	// re-derives it), so it sets the integer percent the price formula consumes.
	return int32(math.Round(this.GetPercentRaw(ctx, serverId, portNo, goodsNo)))
}

// GetPercentRaw returns the UNROUNDED per-(port, goods) 시세 percent as a float64 — the raw
// stored value the mean reversion (and phase-4 trade impact) read/accumulate so sub-1%p
// moves are not truncated away. Reads the frozen Redis hash field. ANY of: nil Redis
// client, absent field, or a parse failure ⇒ the 100.0 default. Callers that price for the
// wire use GetPercent (the rounded int32) instead.
func (this *FTradeWorldStore) GetPercentRaw(ctx context.Context, serverId cms.FServerId, portNo cms.FPortNo, goodsNo cms.FGoodsNo) float64 {
	key := tradePricePercentsKey(serverId, portNo)
	field := strconv.Itoa(int(goodsNo))
	raw, err := wredis.HGet(ctx, key, field)
	if err != nil {
		// redis.Nil (absent field OR uninit client, normalized by wredis.HGet) and any
		// transport error both fall back to the baseline — a missing 시세 is "no change".
		return float64(defaultPricePercent)
	}
	v, perr := strconv.ParseFloat(raw, 64)
	if perr != nil {
		return float64(defaultPricePercent)
	}
	return v
}

// SetPortPercents writes one port's 시세 percents back to the frozen Redis hash
// (key=tradePricePercents:{serverId}:{portNo}, field=<goodsNo decimal>, value=<percent
// decimal>) in ONE HMSET round-trip, writing ABSOLUTE values. A nil/empty map is a no-op.
//
// Use this only where there is NO concurrent writer: test seeding and single-writer/admin
// absolute overwrites. The mean-reversion cron does NOT use it — it writes per-goods DELTAS
// atomically via AccumulatePortPercents (below) so it composes with, instead of clobbering,
// lobbyd's concurrent phase-4 trade-impact writes (an absolute overwrite would discard an
// impact write landing between the cron's read and its write).
func (this *FTradeWorldStore) SetPortPercents(ctx context.Context, serverId cms.FServerId, portNo cms.FPortNo, updates map[cms.FGoodsNo]float64) error {
	if len(updates) == 0 {
		return nil
	}
	fields := make(map[string]string, len(updates))
	for goodsNo, percent := range updates {
		// FormatFloat 'f'/-1: shortest decimal that round-trips ("130", "130.37") — keeps
		// the value's fractional precision in storage. ParseFloat reads it back exactly.
		fields[strconv.Itoa(int(goodsNo))] = strconv.FormatFloat(percent, 'f', -1, 64)
	}
	return wredis.HMSet(ctx, tradePricePercentsKey(serverId, portNo), fields)
}

// AccumulatePortPercents applies one port's mean-reversion moves as additive per-goods DELTAS
// in ONE atomic Lua step (the realmd cron's writeback). It is the concurrency-safe replacement
// for SetPortPercents on the cron path: lobbyd's phase-4 trade impact is a second concurrent
// writer of this hash, so the cron can no longer read→compute→absolute-HMSET (that window
// clobbers an impact write that lands between the read and the write). Instead the cron computes
// delta = next − cur per goods (AdvanceTick unchanged) and this re-reads the live value INSIDE
// the atomic block and adds the delta, so a concurrent impact write is composed with, never
// lost. Each item carries its own goods band; an absent/corrupt field defaults to 100. A nil/
// empty slice is a no-op.
func (this *FTradeWorldStore) AccumulatePortPercents(ctx context.Context, serverId cms.FServerId, portNo cms.FPortNo, items []wredis.FAccumClampItem) error {
	if len(items) == 0 {
		return nil
	}
	return wredis.HAccumulateClampFloatBatch(ctx, tradePricePercentsKey(serverId, portNo), items, float64(defaultPricePercent))
}

// tradePricePercentLastAdvancedKey is the frozen Redis hash holding each server's
// mean-reversion "last advanced" stamp (unix seconds). It is ONE hash keyed per SERVER via the
// FIELD — realmd's recompute cron fans out per server and each server's 시세 advances
// independently, so a newly added server anchors its OWN stamp instead of inheriting a global
// one. The realmd recompute job reads/writes it to run the cycles MISSED while realmd was down
// (robfig/cron never replays missed fires on its own). FROZEN ENCODING (do NOT reshape):
//   - key   = "tradePricePercentLastAdvanced"
//   - field = the serverId as a DECIMAL string
//   - value = the unix-seconds stamp as a DECIMAL string
//
// SERVER-PARITY (INTENTIONAL DIVERGENCE): the localbackend twin keeps the same "last advanced"
// concept but stamps it in its SQLite save (LocalTradePricePercentCatchup) by WALL-CLOCK, not in
// Redis by cron-scheduled fires — single-player has no realmd/cron. Both catch up missed time;
// only the clock + the store differ.
const tradePricePercentLastAdvancedKey = "tradePricePercentLastAdvanced"

// GetTradePricePercentLastAdvanced returns the unix-seconds stamp of the last mean-reversion
// cycle applied for this server, or 0 when absent / unparsable / Redis uninitialized — the
// realmd recompute job treats 0 as "first run: anchor to now, run one cycle".
func (this *FTradeWorldStore) GetTradePricePercentLastAdvanced(ctx context.Context, serverId cms.FServerId) int64 {
	raw, err := wredis.HGet(ctx, tradePricePercentLastAdvancedKey, strconv.Itoa(int(serverId)))
	if err != nil {
		return 0
	}
	v, perr := strconv.ParseInt(raw, 10, 64)
	if perr != nil {
		return 0
	}
	return v
}

// SetTradePricePercentLastAdvanced writes this server's last-advanced stamp (unix seconds) to the
// frozen Redis hash. The recompute job writes it AFTER applying the cycle(s), so a crash
// mid-catch-up just re-runs the un-stamped cycles on the next fire (at worst a few extra reverting
// steps — the percent mean-reverts to 100, so the over-application is self-correcting).
func (this *FTradeWorldStore) SetTradePricePercentLastAdvanced(ctx context.Context, serverId cms.FServerId, unixSec int64) error {
	return wredis.HSet(ctx, tradePricePercentLastAdvancedKey, strconv.Itoa(int(serverId)), strconv.FormatInt(unixSec, 10))
}

// tradeTaxPermilleKey builds the frozen Redis hash key for a server's per-port trade
// tax. Trade tax is a per-PORT scalar (the 총독 sets ONE tariff for the whole port),
// so — unlike the per-(port,goods) 시세 hash which is keyed per port — this is ONE hash
// per server with the portNo as the field. FROZEN ENCODING (do NOT reshape):
//   - key   = "tradeTaxPermille:{serverId}"
//   - field = the portNo as a DECIMAL string
//   - value = the tax rate in 천분율 (permille) as a DECIMAL string ("100" == 10%)
func tradeTaxPermilleKey(serverId cms.FServerId) string {
	return fmt.Sprintf("tradeTaxPermille:%d", int(serverId))
}

// GetTaxPermille returns the port's trade tax rate in 천분율 (permille; 100 == 10%),
// set by the port's 총독. It reads the frozen Redis hash (tradeTaxPermilleKey). ANY of:
// nil Redis client, absent field, or a parse failure ⇒ 0 (NO TAX) — a port with no
// 총독-set tariff is untaxed, so buy/sell price exactly as without tax. ctx is the
// caller's request-scoped context.
//
// Caller note: the WRITER is SetTaxPermille (below, with its write-time clamp). There is no
// in-game CALLER yet — no 총독 UI/route sets a per-port tax — so the tax is effectively 0 in
// play. The read path + default-0 + the writer all ship, so GetBuyTotal/GetSellTotal honor a
// tariff the moment a future 총독 setter stores one, with no later reshaping.
func (this *FTradeWorldStore) GetTaxPermille(ctx context.Context, serverId cms.FServerId, portNo cms.FPortNo) int32 {
	raw, err := wredis.HGet(ctx, tradeTaxPermilleKey(serverId), strconv.Itoa(int(portNo)))
	if err != nil {
		return defaultTaxPermille
	}
	v, perr := strconv.Atoi(raw)
	if perr != nil {
		return defaultTaxPermille
	}
	// Defensive: a negative tax (malformed Redis data) would discount buys / bonus sells,
	// so clamp it to the untaxed default. An upper-bound clamp against overflow is deferred
	// to the phase-2 총독 tax writer, which validates the value at write time.
	if v < 0 {
		return defaultTaxPermille
	}
	return int32(v)
}

// GetBuyPrice returns the PRE-TAX authoritative per-unit BUY price for one goods at
// one port: ceil(BasePrice × percent × Market.BuyPricePercent / 10000). This is the
// DISPLAY / parity unit helper — it is what the UI shows the player (the per-port
// 총독 trade tax is NOT applied here; tax lives ONLY in the request TOTAL, see
// GetBuyTotal). count=1 of GetBuyTotal with no tax equals this value.
//
// Math notes (MUST stay int64 intermediate — BasePrice × 130 × 130 overflows
// int32):
//   - percent          = the per-(port,goods) 시세 (GetPercent; default 100).
//   - BuyPricePercent   = Market.BuyPricePercent (per-ITEM, from MarketByPortItem).
//   - /10000            = the two percent divisions (×percent/100 × ×BPP/100).
//   - CEIL (round UP)   = buy rounds in the seller's favor; the inverse of sell's
//                         floor. Implemented as (num + denom - 1) / denom on
//                         non-negative values.
//
// A goods absent from this port's Market (no BuyPricePercent) is NOT buyable; the
// handler gates that with CodeInvalidParam before charging, but this function
// still returns a computed value (BuyPricePercent defaulted to 100) so callers can
// display a price for a not-offered goods without a special case (documented in
// the plan as "computed-but-not-offered").
func (this *FTradeWorldStore) GetBuyPrice(ctx context.Context, serverId cms.FServerId, portNo cms.FPortNo, goodsNo cms.FGoodsNo) int32 {
	return this.BuyPriceWithPercent(portNo, goodsNo, this.GetPercent(ctx, serverId, portNo, goodsNo))
}

// BuyPriceWithPercent is GetBuyPrice with the 시세 percent SUPPLIED by the caller
// instead of read from Redis. A handler that already read the percent once (to gate
// the request total) reuses that SAME value for the cost basis, so the charged total
// and the recorded cargo AverageCost cannot disagree even if a writer moves the
// percent between two reads (the phase-2 review follow-up; latent until a mid-request
// writer exists — phase 4). The math is byte-identical to GetBuyPrice; no ctx is
// needed (no tax in the pre-tax unit price).
func (this *FTradeWorldStore) BuyPriceWithPercent(portNo cms.FPortNo, goodsNo cms.FGoodsNo, percent int32) int32 {
	goods := cms.Goods[goodsNo]
	if goods == nil {
		return 0
	}
	buyPricePercent := buyPricePercentOf(portNo, goods.ItemNo)

	num := int64(goods.BasePrice) * int64(percent) * int64(buyPricePercent)
	const denom int64 = 10000
	return int32(ceilDiv(num, denom))
}

// GetSellPrice returns the PRE-TAX authoritative per-unit SELL price for one goods at
// one port: floor(BasePrice × percent × SellPricePercent / 10000), then × buyback
// when the docked port is the goods' home port. This is the DISPLAY / parity unit
// helper — what the UI shows (the per-port 총독 customs tax is NOT applied here; tax
// lives ONLY in the request TOTAL, see GetSellTotal). count=1 of GetSellTotal with no
// tax equals this value.
//
// Math notes (MUST stay int64 intermediate):
//   - percent          = per-(port,goods) 시세 (GetPercent; default 100).
//   - SellPricePercent = Port.SellPricePercents[GoodsIndexByNo[goodsNo]], clamped
//                        to 100 when the slice is empty or the index is out of
//                        range — the clamp happens BEFORE the buyback (Arch F4).
//   - FLOOR (round DOWN, via plain integer division on non-negatives) = sell
//                        rounds in the seller's (port's) favor; inverse of buy.
//   - buyback          = × cms.TradeLocalGoodsBuybackPermille / 1000 applied ONLY
//                        when (portNo, goods.ItemNo) ∈ Market (i.e. the docked
//                        port is a home/buying port for this goods). One final
//                        floor over the whole expression.
//
// Sell is NOT market-restricted at the handler (a fleet may sell any tradable
// goods at any docked port); the buyback simply does/doesn't apply based on
// home-port membership.
func (this *FTradeWorldStore) GetSellPrice(ctx context.Context, serverId cms.FServerId, portNo cms.FPortNo, goodsNo cms.FGoodsNo) int32 {
	return this.SellPriceWithPercent(portNo, goodsNo, this.GetPercent(ctx, serverId, portNo, goodsNo))
}

// SellPriceWithPercent is GetSellPrice with the 시세 percent SUPPLIED by the caller
// (the sell-side mirror of BuyPriceWithPercent — see its note). Byte-identical math;
// no ctx (no tax in the pre-tax unit price).
func (this *FTradeWorldStore) SellPriceWithPercent(portNo cms.FPortNo, goodsNo cms.FGoodsNo, percent int32) int32 {
	goods := cms.Goods[goodsNo]
	if goods == nil {
		return 0
	}
	sellPricePercent := sellPricePercentOf(portNo, goodsNo)

	// Single int64 expression: BasePrice × percent × sellPricePercent, then (when
	// home) × buybackPermille, finally / (10000 × 1000-or-1000) with ONE floor.
	num := int64(goods.BasePrice) * int64(percent) * int64(sellPricePercent)
	denom := int64(10000)
	if _, isHome := homeMarketRow(portNo, goods.ItemNo); isHome {
		num *= int64(cms.TradeLocalGoodsBuybackPermille)
		denom *= 1000
	}
	return int32(num / denom) // floor (non-negative integer division)
}

// GetBuyTotal returns the authoritative TAX-INCLUDED TOTAL gold cost to buy `count`
// units of one goods at one port — the value the client sends in c2l.FTradeBuy.
// TotalPrice and the handler charges as-is (NEVER × count again; this IS the total).
//
// FORMULA (locked design — trade-price-transport-redesign.md; both runtimes + the
// C# TradePriceCalculator must agree bit-for-bit):
//
//	preTax   = ceil( BasePrice × percent × BuyPricePercent × count / 10000 )
//	buyTotal = floor( preTax × (1000 + taxPermille) / 1000 )
//
// KEY DESIGN POINTS:
//   - quantity is INSIDE the pre-tax ceil (one rounding over the whole quantity),
//     so buyTotal can DIFFER from ceil(unit)×count for fractional unit prices.
//   - tax is applied ONCE on the pre-tax total (NOT per unit) — this is why
//     GetBuyPrice is now pre-tax and the tax lives only here.
//   - int64 intermediates throughout (BasePrice × 130 × 130 × count overflows
//     int32); int32 return. CEIL rounds in the seller's favor (mirrors GetBuyPrice).
//   - worked example: Base 1000, percent 100, BPP 100, count 1, tax 100 (10%) ⇒
//     preTax 1000 ⇒ buyTotal floor(1000 × 1100 / 1000) = 1100.
func (this *FTradeWorldStore) GetBuyTotal(ctx context.Context, serverId cms.FServerId, portNo cms.FPortNo, goodsNo cms.FGoodsNo, count int32) int32 {
	return this.BuyTotalWithPercent(ctx, serverId, portNo, goodsNo, count, this.GetPercent(ctx, serverId, portNo, goodsNo))
}

// BuyTotalWithPercent is GetBuyTotal with the 시세 percent SUPPLIED by the caller (see
// BuyPriceWithPercent). It still reads the per-port tax itself (tax is independent of
// the percent), so it keeps ctx + serverId. Byte-identical math to GetBuyTotal.
func (this *FTradeWorldStore) BuyTotalWithPercent(ctx context.Context, serverId cms.FServerId, portNo cms.FPortNo, goodsNo cms.FGoodsNo, count, percent int32) int32 {
	goods := cms.Goods[goodsNo]
	if goods == nil {
		return 0
	}
	buyPricePercent := buyPricePercentOf(portNo, goods.ItemNo)

	preTax := ceilDiv(int64(goods.BasePrice)*int64(percent)*int64(buyPricePercent)*int64(count), 10000)

	taxPermille := this.GetTaxPermille(ctx, serverId, portNo)
	buyTotal := preTax * (1000 + int64(taxPermille)) / 1000 // floor (int64-widen tax BEFORE the add)
	// int32 return: total_price is int32 on the wire (c2l), so the WHOLE price pipeline
	// assumes BasePrice×percent×BuyPricePercent×count/10000 (×tax) stays < INT32_MAX. CMS
	// data MUST honor that ceiling — a wrapped total would silently mis-charge. (Sell mirrors.)
	return int32(buyTotal)
}

// GetSellTotal returns the authoritative TAX-INCLUDED TOTAL gold credit for selling
// `count` units of one goods at one port — the value the client sends in
// c2l.FTradeSell.TotalPrice and the handler credits as-is (NEVER × count again).
//
// FORMULA (locked design — trade-price-transport-redesign.md):
//
//	s          = floor( BasePrice × percent × SellPricePercent × count / 10000 ),
//	             then × buyback/1000 (floor) when home
//	customs    = floor( s × TradeSellCustomsValueFactorPermille × taxPermille / 1_000_000 )
//	sellTotal  = max(0, s − customs)
//
// KEY DESIGN POINTS:
//   - quantity is INSIDE the pre-tax floor (one rounding over the whole quantity),
//     so sellTotal can DIFFER from floor(unit)×count for fractional unit prices.
//   - the customs tax (FS1 variant: levied on a FRACTION of the price via the
//     factor permille, then SUBTRACTED) is applied ONCE on the post-buyback total,
//     NOT per unit — tax lives only here, GetSellPrice is now pre-tax.
//   - int64 intermediates throughout; int32 return. FLOOR rounds in the port's
//     favor (mirrors GetSellPrice). Clamp ≥ 0 (a tariff can never make the payout
//     negative even if a 총독 sets factor × tax > 1_000_000).
//   - worked example: Base 5000, sellPercent 100, away, count 1, factor 500,
//     tax 100 (10%) ⇒ s 5000, customs floor(5000 × 500 × 100 / 1_000_000) = 250 ⇒
//     sellTotal 4750.
func (this *FTradeWorldStore) GetSellTotal(ctx context.Context, serverId cms.FServerId, portNo cms.FPortNo, goodsNo cms.FGoodsNo, count int32) int32 {
	return this.SellTotalWithPercent(ctx, serverId, portNo, goodsNo, count, this.GetPercent(ctx, serverId, portNo, goodsNo))
}

// SellTotalWithPercent is GetSellTotal with the 시세 percent SUPPLIED by the caller
// (the sell-side mirror; see BuyTotalWithPercent). Still reads the per-port tax
// itself. Byte-identical math to GetSellTotal.
func (this *FTradeWorldStore) SellTotalWithPercent(ctx context.Context, serverId cms.FServerId, portNo cms.FPortNo, goodsNo cms.FGoodsNo, count, percent int32) int32 {
	goods := cms.Goods[goodsNo]
	if goods == nil {
		return 0
	}
	sellPricePercent := sellPricePercentOf(portNo, goodsNo)

	num := int64(goods.BasePrice) * int64(percent) * int64(sellPricePercent) * int64(count)
	denom := int64(10000)
	if _, isHome := homeMarketRow(portNo, goods.ItemNo); isHome {
		num *= int64(cms.TradeLocalGoodsBuybackPermille)
		denom *= 1000
	}
	s := num / denom // floor (post-buyback pre-tax total)

	taxPermille := this.GetTaxPermille(ctx, serverId, portNo)
	customs := s * int64(cms.TradeSellCustomsValueFactorPermille) * int64(taxPermille) / 1_000_000
	sellTotal := s - customs
	if sellTotal < 0 {
		sellTotal = 0
	}
	// int32 return: same wire ceiling as BuyTotalWithPercent — CMS prices must keep the
	// per-request total below INT32_MAX (the total_price field is int32).
	return int32(sellTotal)
}

// SetTaxPermille is the 총독 trade-tax WRITER (phase-2 — the read path shipped in
// phase 1 with no writer). It writes the frozen tradeTaxPermille:{serverId} hash
// field=portNo, clamping the value to [0, MaxTaxPermille] at WRITE time: a negative
// is meaningless (reads already floor negatives to 0) and the upper clamp bounds the
// customs/buyTotal int64 math against an absurd tariff (see MaxTaxPermille). There is
// no in-game caller yet (no 총독 UI/GM route in phase-2 scope) — the writer + clamp
// ship now so the moment a setter is wired it cannot store an overflow-inducing or
// negative tax. The localbackend twin (LocalTradeTaxModel) mirrors this clamp.
func (this *FTradeWorldStore) SetTaxPermille(ctx context.Context, serverId cms.FServerId, portNo cms.FPortNo, permille int32) error {
	clamped := clampI32(permille, 0, MaxTaxPermille)
	return wredis.HSet(ctx, tradeTaxPermilleKey(serverId), strconv.Itoa(int(portNo)), strconv.Itoa(int(clamped)))
}

// clampI32 returns v clamped to [lo, hi].
func clampI32(v, lo, hi int32) int32 {
	if v < lo {
		return lo
	}
	if v > hi {
		return hi
	}
	return v
}

// buyPricePercentOf returns Market.BuyPricePercent for (port, item), or 100 when
// the item is not in the port's market (computed-but-not-offered path).
func buyPricePercentOf(portNo cms.FPortNo, itemNo cms.FItemNo) int32 {
	if row, ok := homeMarketRow(portNo, itemNo); ok {
		return row.BuyPricePercent
	}
	return defaultPricePercent
}

// sellPricePercentOf returns Port.SellPricePercents[GoodsIndexByNo[goodsNo]],
// clamped to 100 when the port has no sell matrix, the goods has no index, or the
// index is out of range. The clamp runs BEFORE any buyback (GetSellPrice applies
// the buyback after calling this).
func sellPricePercentOf(portNo cms.FPortNo, goodsNo cms.FGoodsNo) int32 {
	port := cms.Port[portNo]
	if port == nil || len(port.SellPricePercents) == 0 {
		return defaultPricePercent
	}
	idx, ok := cms.GoodsIndexByNo[goodsNo]
	if !ok || idx < 0 || idx >= len(port.SellPricePercents) {
		return defaultPricePercent
	}
	return port.SellPricePercents[idx]
}

// homeMarketRow reports whether (port, item) is a market membership pair (the
// docked port is a home/buying port for that item) and returns the row when so.
// Used for buy membership, the BuyPricePercent modifier, and the sell buyback.
func homeMarketRow(portNo cms.FPortNo, itemNo cms.FItemNo) (*cms.FMarketRow, bool) {
	byItem := cms.MarketByPortItem[portNo]
	if byItem == nil {
		return nil, false
	}
	row, ok := byItem[itemNo]
	return row, ok
}

// ceilDiv returns ceil(num/denom) for non-negative integers via the standard
// add-(denom-1)-before-divide trick (no float64). num is already widened to int64
// by the callers so the multiply cannot overflow.
func ceilDiv(num, denom int64) int64 {
	if denom == 0 {
		return 0
	}
	return (num + denom - 1) / denom
}
