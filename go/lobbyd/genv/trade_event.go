package genv

import (
	"context"
	"strconv"

	"fs1/cms"
	"fs1/common/wredis"
	"fs1/cvar"
)

// Trade 시세 events (phase 5) — the per-(port, goods) market-event store seam.
//
// An event (폭등 Soar / 폭락 Slump / 품귀 Shortage / 과잉 Glut) is decided per fire by the
// realmd schedule (RunTradeEventCycle) and, while active, forces the (port, goods) 시세
// into the event's cvar band (the mean-reversion cycle reads it via GetPortEvents and
// re-rolls a value in [lower, upper] each tick). The impact writer (ApplyImpact) also
// reads it to skip (Shortage) / over-apply (Glut) a not-in-market sell.
//
// FROZEN ENCODING CONTRACT (do NOT reshape) — mirrors the 시세 hash shape:
//   - Redis hash KEY   = "tradeEvents:{serverId}:{portNo}"
//   - hash FIELD       = the goodsNo as a DECIMAL string ("12")
//   - hash VALUE       = the eventType int as a DECIMAL string ("1".."4"); None(0) is
//                        never stored — an absent field IS "no event".
// There is NO expiration key: retention is a per-fire dice (retainProbBp), not a
// session-count, so the store holds only the live event per key.
//
// SERVER-PARITY (INTENTIONAL DIVERGENCE): the localbackend twin
// (FS1/Assets/Scripts/Backend/Local/LocalTradeEventModel.cs) mirrors this seam but keeps an
// in-memory Secure* model backed by the SQLite redis(key,value) JSON table instead of Redis —
// the same storage divergence the 시세/tax/commerce seams already document. The event VALUES
// never match across runtimes (independent worlds); only the occurrence/retention/band logic
// is mirrored. See STEAM_BUILD_MODE.md § Trade 시세 + LOCALBACKEND_NO_COUNTERPART.md.

// tradeEventsKey builds the frozen Redis hash key for one (server, port).
func tradeEventsKey(serverId cms.FServerId, portNo cms.FPortNo) string {
	return "tradeEvents:" + strconv.Itoa(int(serverId)) + ":" + strconv.Itoa(int(portNo))
}

// GetPortEvents reads every active event of one port in ONE round-trip (goodsNo →
// eventType). It is the per-port batch read the event cycle AND the mean-reversion override
// both call once per port. FAIL-SAFE: a nil client / absent key / unparsable or None(0)
// field is skipped, and a transport error yields an EMPTY (non-nil) map + nil error — a
// failed event read degrades to "no events" (normal mean reversion) rather than aborting the
// port (mirrors GetPercentRaw's default-on-error). The returned map is never nil.
func (this *FTradeWorldStore) GetPortEvents(ctx context.Context, serverId cms.FServerId, portNo cms.FPortNo) map[cms.FGoodsNo]cms.ETradeEventType {
	out := map[cms.FGoodsNo]cms.ETradeEventType{}
	raw, err := wredis.HGetAll(ctx, tradeEventsKey(serverId, portNo))
	if err != nil {
		return out // treat any read failure as "no events" — never abort the cycle/port
	}
	for field, val := range raw {
		goodsNo, gerr := strconv.Atoi(field)
		if gerr != nil {
			continue
		}
		evt, eerr := strconv.Atoi(val)
		if eerr != nil || evt <= int(cms.TradeEventTypeNone) || evt >= int(cms.TradeEventTypeMax) {
			continue // unparsable / None / out-of-range ⇒ no event for this goods
		}
		out[cms.FGoodsNo(goodsNo)] = cms.ETradeEventType(evt)
	}
	return out
}

// GetEvent returns the active event at one (port, goods) — the single-field read the
// per-request impact path (buy/sell/port_status) uses. Absent / parse-fail / nil client ⇒
// None (no event).
func (this *FTradeWorldStore) GetEvent(ctx context.Context, serverId cms.FServerId, portNo cms.FPortNo, goodsNo cms.FGoodsNo) cms.ETradeEventType {
	raw, err := wredis.HGet(ctx, tradeEventsKey(serverId, portNo), strconv.Itoa(int(goodsNo)))
	if err != nil {
		return cms.TradeEventTypeNone
	}
	evt, perr := strconv.Atoi(raw)
	if perr != nil || evt <= int(cms.TradeEventTypeNone) || evt >= int(cms.TradeEventTypeMax) {
		return cms.TradeEventTypeNone
	}
	return cms.ETradeEventType(evt)
}

// SetEvent stores an active event at one (port, goods). The event cycle calls it on an
// occurrence hit. Storing None is meaningless (absent == None) — callers pass a real type.
func (this *FTradeWorldStore) SetEvent(ctx context.Context, serverId cms.FServerId, portNo cms.FPortNo, goodsNo cms.FGoodsNo, eventType cms.ETradeEventType) error {
	return wredis.HSet(ctx, tradeEventsKey(serverId, portNo), strconv.Itoa(int(goodsNo)), strconv.Itoa(int(eventType)))
}

// DeleteEvent clears the event at one (port, goods). The event cycle calls it when the
// per-fire retention dice fails.
func (this *FTradeWorldStore) DeleteEvent(ctx context.Context, serverId cms.FServerId, portNo cms.FPortNo, goodsNo cms.FGoodsNo) error {
	return wredis.HDel(ctx, tradeEventsKey(serverId, portNo), strconv.Itoa(int(goodsNo)))
}

// EventBand maps an active event type to its cvar 시세 band [lower, upper] (the range the
// mean-reversion override re-rolls into while the event is active). ok is false for None /
// an unknown type / an unset (≤0 or inverted) band — the caller then leaves the goods on the
// normal mean-reversion path. The type→band switch lives ONLY here so both the override and
// the impact-mod resolve a band the same way.
func EventBand(cv cvar.FTradeEventCvar, eventType cms.ETradeEventType) (lower, upper int32, ok bool) {
	var lo, hi int
	switch eventType {
	case cms.TradeEventTypeSoar:
		lo, hi = cv.Soar.Lower, cv.Soar.Upper
	case cms.TradeEventTypeSlump:
		lo, hi = cv.Slump.Lower, cv.Slump.Upper
	case cms.TradeEventTypeShortage:
		lo, hi = cv.Shortage.Lower, cv.Shortage.Upper
	case cms.TradeEventTypeGlut:
		lo, hi = cv.Glut.Lower, cv.Glut.Upper
	default:
		return 0, 0, false
	}
	if lo <= 0 || hi < lo {
		return 0, 0, false // misconfigured band — leave the goods on normal mean reversion
	}
	return int32(lo), int32(hi), true
}
