package genv

import "fs1/cms"

// TradeStore is the server-side authority for 교역품 시세 (price/percent) and
// per-user 구매 가능 수량 (buyableCount). It is the single seam every trade
// handler reads economy values through, so the placeholders below become a
// one-line swap when the real systems land.
//
// SHAPE THIS PASS — stateless. Every accessor returns a CMS-derived placeholder;
// the struct holds no per-user or per-port state and persists nothing. A single
// package-level value (`TradeStore`) is exported rather than a constructor: the
// handlers need a stable, dependency-free seam at L1 (genv), importable by both
// route/trade and any future world code without an import cycle.
//
// FUTURE SHAPE — state. Real 시세 is a GLOBAL per-port (or per-region) price map
// updated on a market tick; real buyableCount is PER-USER (a user's remaining
// daily/periodic purchase allowance per goods). Both are fundamentally state, and
// state in this codebase lives in genv — so when implemented this value grows a
// `map[cms.FPortNo]...` (or per-region) 시세 table plus a per-user buyableCount
// source, and GetPrice/GetPercent/GetBuyableCount read through them instead of the
// CMS/literal placeholders. The package-level singleton then either holds that
// state directly or is fed by a loader at startup; the accessor signatures stay
// the same so the route handlers do not change.
//
// SERVER-PARITY (INTENTIONAL DIVERGENCE): the localbackend twin
// FS1/Assets/Scripts/Backend/Local/LocalBackendTradeEconomy.cs is a placeholder byte-mirror of
// this TradeStore; one-line swap on both sides when the real economy lands. No 1:1 pair.
type FTradeStore struct{}

// TradeStore is the package-level trade economy accessor (stateless this pass).
var TradeStore = &FTradeStore{}

// GetPrice returns the current buy price for one unit of the given goods.
//
// Placeholder: the goods' CMS BasePrice. Unknown goods → 0 (the caller validates
// the goods row exists before reaching here, so a 0 here means a missing CMS row).
func (this *FTradeStore) GetPrice(goodsNo cms.FGoodsNo) int32 {
	// TODO trade:교역품 시세 구현
	row := cms.Goods[goodsNo]
	if row == nil {
		return 0
	}
	return row.BasePrice
}

// GetPercent returns the price-change percent indicator for the given goods
// (100 == baseline, no change). Placeholder: always 100.
func (this *FTradeStore) GetPercent(goodsNo cms.FGoodsNo) int32 {
	// TODO trade:교역품 시세 구현
	return 100
}

// GetBuyableCount returns how many units of the given goods the user may still
// buy. Placeholder: always 100, independent of user. The userId parameter is
// already threaded so the real per-user allowance is a body-only change.
func (this *FTradeStore) GetBuyableCount(userId cms.FUserId, goodsNo cms.FGoodsNo) int32 {
	// TODO trade:구매 가능 수량 구현
	return 100
}
