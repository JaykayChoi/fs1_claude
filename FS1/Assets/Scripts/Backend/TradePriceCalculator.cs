using FS1.Cms;

namespace FS1.Backend
{
    // The ONE C# trade price formula — the byte-identical mirror of the go server's genv/trade.go
    // (GetBuyPrice/GetSellPrice = PRE-TAX per-unit display; GetBuyTotal/GetSellTotal = TAX-INCLUDED
    // total for `count`). BOTH the UI (MarketPopupViewModel + the buy/sell popups) AND the
    // localbackend authority (LocalBackendTradeEconomy) call THIS class, so the buy/sell math lives
    // in exactly one place and can be proven numerically identical to go (the shared parity fixture
    // go/lobbyd/genv/testdata/trade_price_parity.json drives both runtimes).
    //
    // NOT #if-gated: the UI computes the displayed pre-tax price from CMS in EVERY build (the go
    // server stopped sending computed prices — it now sends only the 시세 percent + the per-port tax),
    // so this must compile online too. The price MATH (BuyUnitPreTax/SellUnitPreTax/BuyTotal/SellTotal)
    // is pure integer math over caller-supplied inputs; the percent-SELECTION helpers
    // (PickBuyPricePercent/PickSellPricePercent/IsHomeMarket) additionally read the CMS static maps
    // (CmsEx.MarketByPortItem / GoodsIndexByNo) — the ONE place the (port, goods) → buy/sell-percent
    // lookup lives, shared by the UI ViewModels and LocalBackendTradeEconomy so it cannot drift.
    //
    // FORMULA (locked design — .omc/state/trade-price-transport-redesign.md). All intermediates are
    // long (BasePrice × 130 × 130 × count overflows int32 — see the fixture's NearInt32Overflow row);
    // every method returns a clamped-≥0 int. CEIL on buy (rounds in the seller's favor), FLOOR on
    // sell (the inverse). taxPermille is 천분율 (100 == 10%; 0 == untaxed). buybackPermille /
    // customsFactorPermille are the cms.TradeLocalGoodsBuybackPermille / TradeSellCustomsValueFactorPermille
    // constants the callers pass in.
    public static class TradePriceCalculator
    {
        // The percent pivot (100 == no modifier). The fallback for a not-offered goods' BuyPricePercent
        // and an empty/out-of-range SellPricePercent — mirrors go's defaultPricePercent.
        private const int DefaultPercent = 100;

        // PRE-TAX per-unit BUY price (the DISPLAY value the UI shows):
        //   ceil(basePrice × percent × buyPricePercent / 10000)
        // Mirror of go GetBuyPrice. No tax (tax lives only on the total — BuyTotal). percent is the
        // 시세 (default 100); buyPricePercent is Market.BuyPricePercent (default 100 when not offered).
        public static int BuyUnitPreTax(int basePrice, int percent, int buyPricePercent)
        {
            long num = (long)basePrice * percent * buyPricePercent;
            long unit = CeilDiv(num, 10000L);
            return ClampToInt(unit);
        }

        // PRE-TAX per-unit SELL price (the DISPLAY value the UI shows):
        //   floor(basePrice × percent × sellPricePercent / 10000), then × buyback/1000 (floor) when home
        // Mirror of go GetSellPrice. No tax (tax lives only on the total — SellTotal). sellPricePercent
        // is Port.SellPricePercents[goodsIndex] CLAMPED to 100 by the caller BEFORE the buyback; isHome
        // is whether the docked port is the goods' home/buying market (its item_no ∈ the port's Market).
        public static int SellUnitPreTax(
            int basePrice, int percent, int sellPricePercent, bool isHome, int buybackPermille)
        {
            long num = (long)basePrice * percent * sellPricePercent;
            long denom = 10000L;
            if (isHome)
            {
                num *= buybackPermille;
                denom *= 1000L;
            }
            long unit = num / denom; // floor (non-negative integer division)
            return ClampToInt(unit);
        }

        // TAX-INCLUDED TOTAL gold cost to buy `count` units — the value the client sends in
        // c2l.TradeBuy.TotalPrice and the server validates + charges AS-IS (never × count again):
        //   preTax   = ceil(basePrice × percent × buyPricePercent × count / 10000)
        //   buyTotal = floor(preTax × (1000 + taxPermille) / 1000)
        // Mirror of go GetBuyTotal. Quantity is INSIDE the pre-tax ceil (one rounding over the whole
        // quantity), so this can DIFFER from BuyUnitPreTax × count for fractional unit prices.
        public static int BuyTotal(
            int basePrice, int percent, int buyPricePercent, int taxPermille, int count)
        {
            long preTax = CeilDiv((long)basePrice * percent * buyPricePercent * count, 10000L);
            long buyTotal = preTax * (1000 + taxPermille) / 1000; // floor
            return ClampToInt(buyTotal);
        }

        // TAX-INCLUDED TOTAL gold credit to sell `count` units — the value the client sends in
        // c2l.TradeSell.TotalPrice and the server validates + credits AS-IS (never × count again):
        //   s         = floor(basePrice × percent × sellPricePercent × count / 10000),
        //               then × buyback/1000 (floor) when home
        //   customs   = floor(s × customsFactorPermille × taxPermille / 1_000_000)
        //   sellTotal = max(0, s − customs)
        // Mirror of go GetSellTotal. Quantity is INSIDE the pre-tax floor (one rounding over the whole
        // quantity), so this can DIFFER from SellUnitPreTax × count. Clamp ≥ 0 (a tariff can never make
        // the payout negative even if a 총독 sets factor × tax > 1_000_000).
        public static int SellTotal(
            int basePrice, int percent, int sellPricePercent, bool isHome, int buybackPermille,
            int customsFactorPermille, int taxPermille, int count)
        {
            long num = (long)basePrice * percent * sellPricePercent * count;
            long denom = 10000L;
            if (isHome)
            {
                num *= buybackPermille;
                denom *= 1000L;
            }
            long s = num / denom; // floor (post-buyback pre-tax total)

            long customs = s * customsFactorPermille * taxPermille / 1_000_000L;
            long sellTotal = s - customs;
            if (sellTotal < 0)
            {
                sellTotal = 0;
            }
            return ClampToInt(sellTotal);
        }

        // The per-(port, item) BUY-percent SELECTION: Market.BuyPricePercent for (port, item), or
        // DefaultPercent (100) when the item is not in the port's market (the computed-but-not-offered
        // path; mirror of go buyPricePercentOf). Null port folds to the default. The ONE buy-percent
        // lookup — the UI ViewModels and LocalBackendTradeEconomy both call this.
        public static int PickBuyPricePercent(CmsPortRow port, int itemNo)
        {
            if (port != null
                && CmsEx.MarketByPortItem.TryGetValue(port.No, out var byItem)
                && byItem.TryGetValue(itemNo, out CmsMarketRow row)
                && row != null)
            {
                return row.BuyPricePercent;
            }
            return DefaultPercent;
        }

        // The per-(port, goods) SELL-percent SELECTION: Port.SellPricePercents[GoodsIndexByNo[goods]],
        // clamped to DefaultPercent (100) when the port has no sell matrix, the goods has no index, or the
        // index is out of range. The clamp runs BEFORE any buyback (SellUnitPreTax/SellTotal apply the
        // buyback after this) — mirror of go sellPricePercentOf. Null port/goods folds to the default.
        public static int PickSellPricePercent(CmsPortRow port, CmsGoodsRow goods)
        {
            if (port?.SellPricePercents == null || port.SellPricePercents.Count == 0)
            {
                return DefaultPercent;
            }
            if (goods == null || !CmsEx.GoodsIndexByNo.TryGetValue(goods.No, out int idx)
                || idx < 0 || idx >= port.SellPricePercents.Count)
            {
                return DefaultPercent;
            }
            return port.SellPricePercents[idx];
        }

        // Whether (port, item) is a Market membership pair (the docked port is a home/buying port for
        // that item) — the sell buyback gate (mirror of go homeMarketRow's ok). Same map the buy
        // membership + BuyPricePercent read from. Null port folds to false.
        public static bool IsHomeMarket(CmsPortRow port, int itemNo)
        {
            return port != null
                && CmsEx.MarketByPortItem.TryGetValue(port.No, out var byItem)
                && byItem.ContainsKey(itemNo);
        }

        // ceil(num/denom) for non-negative longs via the add-(denom-1)-before-divide trick (no float)
        // — the go ceilDiv mirror. num is already long-widened by the callers so the multiply cannot
        // overflow.
        private static long CeilDiv(long num, long denom)
        {
            if (denom == 0)
            {
                return 0;
            }
            return (num + denom - 1) / denom;
        }

        // Clamp a non-negative long result to a non-negative int (the price columns are int32). A
        // negative input (only reachable for sell after customs, already clamped above) folds to 0.
        private static int ClampToInt(long value)
        {
            if (value < 0)
            {
                return 0;
            }
            return (int)value;
        }
    }
}
