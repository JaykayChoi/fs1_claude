package genv

import (
	"context"
	"encoding/json"
	"fmt"

	"fs1/cms"
	"fs1/common/wredis"
	"fs1/cvar"
)

// Trade buyableCount (phase 3 — 구매 가능 수량 / 재입고). The per-user purchase allowance
// for a (port, goods): the port's per-restock-window STOCK minus what THIS user has
// already bought in the current window. Stock is the CMS BaseBuyableAmount scaled by the
// port's commerce level; the window restocks (the bought tally resets to 0) every
// TradeGoodsRefillCycleSec.
//
// STOCK FORMULA (shared go ↔ localbackend — integer, parity-tested):
//
//	stock = floor( BaseBuyableAmount × (1000 + (commerceLevel-1) × CommerceLevelWeight) / 1000 )
//
// BaseBuyableAmount == 0 ⇒ stock 0 (SOLD OUT — the goods is not buyable until restock,
// which for a 0-base goods never adds any: it stays unbuyable). Commerce level is read
// through GetCommerce (default 1 ⇒ ×1.0; the 시세-weighting axis UWO also had was
// intentionally DROPPED — 시세 must not move the stock).
//
// STORAGE — per (server, user, port), the user's bought tally + the window start time.
// FROZEN ENCODING CONTRACT (mirror of the 시세/tax/commerce keys — do NOT reshape):
//   - Redis hash KEY   = "tradeBought:{serverId}:{userId}:{portNo}"
//   - hash FIELD       = "state" (the ONLY field)
//   - hash VALUE       = JSON {"reset":<windowStartUnixSec>,"items":{"<itemNo>":<count>}}
//
// The whole bought state is one JSON blob (NOT a field-per-item hash like 시세) so a window
// RESET can clear every item's tally by overwriting the one value — wredis exposes only
// HGet/HSet/HMSet (no DEL/HGETALL), and a field-per-item layout could not enumerate stale
// fields to clear. This blob shape is ALSO the exact value the localbackend redis(key,value)
// table stores under the SAME key string (1:1 parity).
//
// SERVER-PARITY (INTENTIONAL DIVERGENCE): the localbackend twin (LocalTradeBoughtModel)
// keeps this state in an in-memory Secure* model backed by the SQLite redis table and
// advances the window by wall-clock catch-up; the go server reads/writes Redis per request.
// The bought VALUES never match across runtimes (independent play) — only the stock formula
// + window/reset logic + the JSON key-encoding contract are mirrored. See STEAM_BUILD_MODE.md.

// boughtStateField is the single hash field holding the JSON bought state (see the
// encoding contract above). One field, not a field-per-item, so a window reset clears
// the whole tally in one overwrite.
const boughtStateField = "state"

// fTradeBoughtState is the per-(server,user,port) bought tally + restock-window anchor,
// serialized as the JSON hash value. Reset is the current window's START (unix sec; 0 ⇒
// no buy yet at this port). Items maps itemNo → units bought in the current window. JSON
// integer map keys serialize as quoted decimals ("3122"), matching the localbackend twin.
type fTradeBoughtState struct {
	Reset int64           `json:"reset"`
	Items map[int32]int32 `json:"items"`
}

// tradeBoughtKey builds the frozen Redis hash key for one (server, user, port)'s bought
// state. Unlike the per-world 시세/tax/commerce keys this is per-USER (the buy allowance is
// per player), so the userId is in the key.
func tradeBoughtKey(serverId cms.FServerId, userId cms.FUserId, portNo cms.FPortNo) string {
	return fmt.Sprintf("tradeBought:%d:%d:%d", int(serverId), int(userId), int(portNo))
}

// computeBuyableStock returns the per-restock-window stock for a (port, item): the CMS
// BaseBuyableAmount scaled by the port's commerce level (see the file header formula).
// base == 0 yields 0 (SOLD OUT — not buyable); commerceLevel 1 (the default) yields exactly
// base. int64 intermediate so base × weight cannot overflow.
func computeBuyableStock(base, commerceLevel int32) int32 {
	// max(...,0) is defensive: a malformed (sub-1) commerce level never yields negative stock.
	weight := max(int64(1000)+int64(commerceLevel-1)*int64(cms.TradeBuyableAmountCommerceLevelWeight), 0)
	return int32(int64(base) * weight / 1000)
}

// applyEventBuyableMod applies the active 교역 이벤트(phase 5) modifier to a (port, goods)'s per-window
// STOCK: 품귀(Shortage) shrinks it, 과잉(Glut) grows it, by the cvar bp multiplier (floor). It is a LIVE
// OVERLAY read on every buyableCount request — the modifier touches ONLY the stock ceiling here; the
// per-user bought tally + its TradeGoodsRefillCycleSec window are event-AGNOSTIC. That is what keeps the
// 10-min event cadence decoupled from the 30-min restock window: when the event clears, the next request
// simply prices the unmodified stock again (no window bookkeeping). Soar/Slump are price-only events and
// leave the stock unchanged.
//
// INVARIANTS: stock <= 0 (e.g. BaseBuyableAmount 0 = SOLD OUT) is returned as-is — no event, not even
// Glut, conjures stock where the port stocks none (floor(0 × mult) would be 0 anyway, but the early return
// makes it explicit). A multBp <= 0 (unset / misconfigured) is IGNORED (×1.0) rather than zeroing the
// stock, mirroring EventBand's "misconfigured band → leave on the normal path" fail-safe — an accidental 0
// must not silently make a port unbuyable.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalBackendTradeEconomy.cs#ApplyEventBuyableMod — change both sides.
func applyEventBuyableMod(stock int32, event cms.ETradeEventType) int32 {
	if stock <= 0 {
		return stock
	}
	// cvar.Var() is nil until cvar.Load runs (boot ordering / a config-less unit test) —
	// the same guard ApplyImpact carries; an active event without a loaded cvar degrades
	// to the unmodified stock rather than a nil-deref on the buy gate / port_status walk.
	cv := cvar.Var()
	if cv == nil {
		return stock
	}
	var multBp int
	switch event {
	case cms.TradeEventTypeShortage:
		multBp = cv.TradePricePercent.Schedule.TradeEvent.Shortage.BuyableMultBp
	case cms.TradeEventTypeGlut:
		multBp = cv.TradePricePercent.Schedule.TradeEvent.Glut.BuyableMultBp
	default:
		return stock // None / Soar / Slump — no stock effect (cvar not read, so a config-less unit test is safe).
	}
	if multBp <= 0 {
		return stock // unset / misconfigured multiplier — ignore (fail-safe; never zero a port out by accident).
	}
	return int32(int64(stock) * int64(multBp) / 10000)
}

// readBoughtState reads + parses the JSON bought blob for one (server, user, port). A nil
// client, an absent key, or a parse failure ⇒ a zero-value state (Reset 0, no items) — a
// missing bought tally never panics and reads as "nothing bought yet".
func readBoughtState(ctx context.Context, serverId cms.FServerId, userId cms.FUserId, portNo cms.FPortNo) fTradeBoughtState {
	raw, err := wredis.HGet(ctx, tradeBoughtKey(serverId, userId, portNo), boughtStateField)
	if err != nil {
		return fTradeBoughtState{}
	}
	var st fTradeBoughtState
	if jerr := json.Unmarshal([]byte(raw), &st); jerr != nil {
		return fTradeBoughtState{}
	}
	return st
}

// writeBoughtState serializes + writes the bought blob for one (server, user, port) in one
// HSet round-trip.
func writeBoughtState(ctx context.Context, serverId cms.FServerId, userId cms.FUserId, portNo cms.FPortNo, st fTradeBoughtState) error {
	blob, err := json.Marshal(st)
	if err != nil {
		return err
	}
	return wredis.HSet(ctx, tradeBoughtKey(serverId, userId, portNo), boughtStateField, string(blob))
}

// boughtInWindow returns how many units of itemNo count against the CURRENT restock
// window: the stored tally, OR 0 when the window has EXPIRED (now past reset +
// TradeGoodsRefillCycleSec). An expired window reads as fully restocked WITHOUT persisting
// the reset — the reset is persisted lazily on the next AddBought (a read path must not
// write). reset 0 (no buy yet) ⇒ 0.
func boughtInWindow(st fTradeBoughtState, itemNo cms.FItemNo, nowUnix int64) int32 {
	cycle := int64(cms.TradeGoodsRefillCycleSec)
	if st.Reset != 0 && cycle > 0 && nowUnix >= st.Reset+cycle {
		return 0
	}
	return st.Items[int32(itemNo)]
}

// FBuyableSnapshot holds one port's buyableCount inputs read ONCE per request — the port's
// commerce level and the user's whole bought tally — so a multi-goods caller (port_status'
// computePortGoods) can compute every goods' remaining in memory instead of re-reading the
// (port-constant) commerce hash + bought blob from Redis once PER goods. Build it with
// LoadBuyableSnapshot, then call BuyableCountAt per goods. Fields are unexported (the route
// package treats it as an opaque token).
type FBuyableSnapshot struct {
	commerceLevel int32
	bought        fTradeBoughtState
}

// LoadBuyableSnapshot reads the port's commerce level + the user's bought state in ONE pass
// (the two port-constant Redis reads behind GetBuyableCount). A multi-goods walk loads this
// once and reuses it for every goods via BuyableCountAt — turning the per-goods 3 Redis reads
// (2 commerce + 1 bought) into 2 total for the whole port. ctx threads the reads.
func (this *FTradeWorldStore) LoadBuyableSnapshot(ctx context.Context, serverId cms.FServerId, userId cms.FUserId, portNo cms.FPortNo) FBuyableSnapshot {
	return FBuyableSnapshot{
		commerceLevel: TownWorldStore.GetCommerce(ctx, serverId, portNo).Level, // commerce re-homed to the town domain (town.go)
		bought:        readBoughtState(ctx, serverId, userId, portNo),
	}
}

// BuyableCountAt computes how many more units of goodsNo the user may BUY at portNo this
// window FROM A PRELOADED SNAPSHOT — pure in-memory (cms map reads only, NO Redis). Same
// result as GetBuyableCount for the same (port, goods, now, event); the only difference is the
// commerce/bought inputs come from snap instead of a fresh read. A goods not stocked here ⇒
// 0; BaseBuyableAmount 0 ⇒ stock 0 ⇒ 0 (SOLD OUT). `event` is the goods' active 교역 이벤트(phase 5)
// — Shortage shrinks / Glut grows the stock ceiling (applyEventBuyableMod); a multi-goods caller
// (computePortGoods) passes the already-loaded GetPortEvents value, so no extra Redis read per goods.
func (this *FTradeWorldStore) BuyableCountAt(snap FBuyableSnapshot, portNo cms.FPortNo, goodsNo cms.FGoodsNo, nowUnix int64, event cms.ETradeEventType) int32 {
	goods := cms.Goods[goodsNo]
	if goods == nil {
		return 0
	}
	row, ok := homeMarketRow(portNo, goods.ItemNo)
	if !ok {
		return 0
	}
	stock := computeBuyableStock(row.BaseBuyableAmount, snap.commerceLevel)
	stock = applyEventBuyableMod(stock, event) // 교역 이벤트: 품귀↓ / 과잉↑ in-market stock (live overlay).
	bought := boughtInWindow(snap.bought, goods.ItemNo, nowUnix)
	return max(stock-bought, 0)
}

// GetBuyableCount returns how many more units of goodsNo the user may BUY at portNo this
// restock window: the per-(port,item) stock (BaseBuyableAmount × commerce weight) minus the
// units already bought in the current window, floored at 0. A goods NOT stocked at this port
// (e.g. a cargo-only goods present in port_status for SELLING) is not buyable here ⇒ 0.
// BaseBuyableAmount 0 ⇒ stock 0 ⇒ 0 (SOLD OUT — not buyable). nowUnix is the caller's request
// clock (the handlers pass nowFn().Unix()); ctx threads the Redis reads.
//
// This is the SINGLE-goods entry point (the buy gate) — it loads its own snapshot. A
// MULTI-goods caller must use LoadBuyableSnapshot + BuyableCountAt to avoid re-reading the
// port-constant commerce + bought state per goods.
func (this *FTradeWorldStore) GetBuyableCount(ctx context.Context, serverId cms.FServerId, userId cms.FUserId, portNo cms.FPortNo, goodsNo cms.FGoodsNo, nowUnix int64) int32 {
	// Read the goods' active 교역 이벤트(phase 5) once (the single-field read the buy gate path uses) so
	// the stock ceiling reflects 품귀↓ / 과잉↑ just like the multi-goods port_status walk.
	event := this.GetEvent(ctx, serverId, portNo, goodsNo)
	return this.BuyableCountAt(this.LoadBuyableSnapshot(ctx, serverId, userId, portNo), portNo, goodsNo, nowUnix, event)
}

// AddBought records `count` units of (port, item) bought by the user, lazily advancing the
// restock window first when it has expired. Call it AFTER a buy's gold+cargo tx commits —
// best-effort, mirroring UWO's post-commit updateBoughtTradeGoods: a failure only lets the
// user buy slightly past the cap, never a gold/cargo inconsistency (those are the tx's job).
//
// Window handling: reset 0 (first buy here) ⇒ anchor the window at now; expired ⇒ advance
// reset by whole elapsed cycles AND clear every item's tally (the JSON-blob overwrite); the
// active window ⇒ keep reset, accumulate. Then items[itemNo] += count. nowUnix is the
// caller's request clock.
func (this *FTradeWorldStore) AddBought(ctx context.Context, serverId cms.FServerId, userId cms.FUserId, portNo cms.FPortNo, itemNo cms.FItemNo, count int32, nowUnix int64) error {
	cycle := int64(cms.TradeGoodsRefillCycleSec)
	st := readBoughtState(ctx, serverId, userId, portNo)

	switch {
	case st.Reset == 0:
		// First buy at this port — anchor the window at now; start a fresh tally.
		st.Reset = nowUnix
		st.Items = map[int32]int32{}
	case cycle > 0 && nowUnix >= st.Reset+cycle:
		// Window expired — restock: advance reset by whole elapsed cycles (keeping the
		// sub-cycle remainder, so the schedule does not drift) and clear the tally.
		st.Reset += ((nowUnix - st.Reset) / cycle) * cycle
		st.Items = map[int32]int32{}
	default:
		if st.Items == nil {
			st.Items = map[int32]int32{}
		}
	}
	st.Items[int32(itemNo)] += count
	return writeBoughtState(ctx, serverId, userId, portNo, st)
}
