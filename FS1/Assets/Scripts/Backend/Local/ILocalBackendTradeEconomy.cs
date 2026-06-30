#if FS1_INCLUDE_LOCALBACKEND
using Cysharp.Threading.Tasks;
using FS1.Cms;

namespace FS1.Backend.Local
{
    // The post-apply commerce + accumulator state Invest returns, so a caller can build the
    // response/sync without a second read — the localbackend mirror of go genv.FInvestResult.
    public readonly struct InvestResult
    {
        public readonly int Level;   // the port's commerce level after the invest (recomputed from Exp).
        public readonly int Exp;     // the port's commerce exp after the invest (clamped to [0, MaxCommerceExp]).
        public readonly long Accum;  // the user's accumulated invest at this port after (clamped to InvestAccumHardCap).

        public InvestResult(int level, int exp, long accum)
        {
            Level = level;
            Exp = exp;
            Accum = accum;
        }
    }

    // The localbackend trade economy seam — the byte-identical localbackend mirror of the go server's
    // genv.TradeWorldStore (genv/trade.go). It delegates ALL buy/sell math to the shared
    // FS1.Backend.TradePriceCalculator (the ONE C# formula the UI uses too), supplying the CMS-derived
    // inputs + its in-memory 시세 percent + per-port tax. The price MATH therefore lives in exactly one
    // place and both runtimes can be proven numerically identical (RunLocalTradeTests.LocalTrade_ParityFixture
    // asserts against the SAME committed fixture go's TestTradePriceParityFixture reads).
    //
    // PER-(PORT, GOODS) — the price depends on the PORT (its Market.BuyPricePercent + Port.SellPricePercents
    // matrix) AND the 시세 percent (per-(port, goods), default 100). serverId is fixed at
    // LocalTradePricePercentModel.LocalServerId (1) in localbackend mode.
    //
    // PRE-TAX vs TOTAL (locked design — trade-price-transport-redesign.md): the per-unit helpers
    // (GetBuyPrice/GetSellPrice) are PRE-TAX display values (the 총독 tax is NOT applied to them — tax
    // lives ONLY on the request total). GetBuyTotal/GetSellTotal are the TAX-INCLUDED totals for `count`
    // the buy/sell drift gate validates + charges/credits AS-IS.
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): the price MATH mirrors genv.TradeWorldStore exactly; the
    // 시세 + 총독 tax STORAGE path does not — the go server reads persistent Redis per request, the
    // localbackend reads in-memory Secure* models (LocalTradePricePercentModel / LocalTradeTaxModel) backed by a
    // SQLite redis(key,value) table. The VALUES never match across runtimes (independent worlds); only
    // the formula is mirrored. See STEAM_BUILD_MODE.md § Trade 시세.
    public interface ILocalBackendTradeEconomy
    {
        // The per-(port, goods) 시세 percent (100 == baseline / no change) — the localbackend mirror
        // of TradeStore.GetPercent. Reads the in-memory 시세 model; a missing entry => 100.
        int GetPercent(PortNo portNo, GoodsNo goodsNo);

        // The per-PORT 총독 trade tax in 천분율 (permille; 100 == 10%; 0 == untaxed) — the localbackend
        // mirror of TradeStore.GetTaxPermille. Reads the in-memory tax model; a missing entry => 0.
        // It is applied ONLY on GetBuyTotal/GetSellTotal, NEVER on the per-unit GetBuyPrice/GetSellPrice.
        int GetTaxPermille(PortNo portNo);

        // The PRE-TAX per-unit BUY price for one goods at one port — the localbackend mirror of
        // TradeStore.GetBuyPrice: ceil(BasePrice × percent × Market.BuyPricePercent / 10000) via
        // TradePriceCalculator.BuyUnitPreTax (long intermediates). NO tax (tax lives only on the total).
        // BuyPricePercent defaults to 100 for a goods not offered at the port (computed-but-not-offered;
        // the handler gates membership). Unknown goods => 0.
        int GetBuyPrice(PortNo portNo, GoodsNo goodsNo);

        // The PRE-TAX per-unit SELL price for one goods at one port — the localbackend mirror of
        // TradeStore.GetSellPrice: floor(BasePrice × percent × SellPricePercent / 10000), then
        // × TradeLocalGoodsBuybackPermille / 1000 when home (its item_no in the port's Market), via
        // TradePriceCalculator.SellUnitPreTax. NO tax. SellPricePercent = Port.SellPricePercents[goodsIndex]
        // CLAMPED to 100 when empty/out-of-range BEFORE the buyback. Unknown goods => 0.
        int GetSellPrice(PortNo portNo, GoodsNo goodsNo);

        // The TAX-INCLUDED TOTAL gold cost to buy `count` units — the value the buy drift gate
        // validates + charges AS-IS (never × count again). Mirror of TradeStore.GetBuyTotal:
        // preTax = ceil(BasePrice × percent × BuyPricePercent × count / 10000), then
        // buyTotal = floor(preTax × (1000 + taxPermille) / 1000). Unknown goods => 0.
        int GetBuyTotal(PortNo portNo, GoodsNo goodsNo, int count);

        // GetBuyTotal with the 시세 percent SUPPLIED by the caller instead of read from the model — the
        // mirror of go TradeStore.BuyTotalWithPercent (US-07). The buy handler reads the percent ONCE
        // and threads that SAME value through both the total gate AND the AverageCost basis
        // (GetBuyPriceWithPercent), so a writer that moved the percent between two reads could never make
        // the charged total and the recorded cargo cost disagree. Still reads the per-port tax itself
        // (tax is independent of the percent). Byte-identical math to GetBuyTotal. Unknown goods => 0.
        int GetBuyTotalWithPercent(PortNo portNo, GoodsNo goodsNo, int count, int percent);

        // GetBuyPrice with the 시세 percent SUPPLIED by the caller — the mirror of go
        // TradeStore.BuyPriceWithPercent (US-07; the cost-basis side of the single-read refactor).
        // Byte-identical math to GetBuyPrice. Unknown goods => 0.
        int GetBuyPriceWithPercent(PortNo portNo, GoodsNo goodsNo, int percent);

        // The TAX-INCLUDED TOTAL gold credit to sell `count` units — the value the sell drift gate
        // validates + credits AS-IS (never × count again). Mirror of TradeStore.GetSellTotal:
        // s = floor(BasePrice × percent × SellPricePercent × count / 10000) (× buyback when home),
        // customs = floor(s × customsFactor × taxPermille / 1_000_000), sellTotal = max(0, s − customs).
        // Unknown goods => 0.
        int GetSellTotal(PortNo portNo, GoodsNo goodsNo, int count);

        // Moves one (port, goods) 시세 percent by ONE trade's 거래량 즉시 반영 (phase 4) — the localbackend
        // mirror of go genv.TradeWorldStore.ApplyImpact. A buy (side +1) raises the 시세, a sell (side -1)
        // lowers it, proportional to `count` (notional core → log shape → edge damp), accumulated as a
        // DOUBLE into the in-memory Secure* 시세 model and CLAMPED to the per-goods band. percentAtGate is
        // the percent the caller already read for pricing (reused for the edge-damp room). Returns true
        // iff the model was mutated (so the caller persists the port's snapshot); a non-positive count,
        // unknown port/goods, unset/inverted band, or a zero magnitude (no room) is a false no-op. The
        // caller (LocalTradeBackend) owns the write-through persist + the freshness/lock, mirroring the
        // localbackend "world flips the model, backend persists" split. Single-player CCU == CcuBase ⇒
        // ccuFactor ×1.0.
        bool ApplyImpact(PortNo portNo, GoodsNo goodsNo, int count, int side, int percentAtGate);

        // How many MORE units of goodsNo the user may buy at portNo this restock window — the
        // localbackend mirror of go TradeStore.GetBuyableCount: the per-(port, item) STOCK
        // (BaseBuyableAmount scaled by the port's commerce level) minus the units already bought in the
        // current window (LocalTradeBoughtModel.GetEffectiveBought), floored at 0. A goods NOT stocked at
        // this port (no Market row) ⇒ 0 (not buyable here — it can still appear in port_status for
        // selling). BaseBuyableAmount 0 ⇒ stock 0 ⇒ 0 (SOLD OUT — not buyable). nowSec is the request's
        // wall-clock (LocalTradeBoughtModel.NowSec) for the window-expiry check.
        int GetBuyableCount(PortNo portNo, GoodsNo goodsNo, long nowSec);

        // Applies ONE port-commerce INVEST of `goldCount` units of gold at one port for the active user —
        // the localbackend mirror of go genv.TradeWorldStore.Invest. It does NOT touch the player's gold (a
        // future caller charges it first — the seam ships caller-less, like the go seam). Steps:
        //   1. investValue = goldCount × Const.InvestItemPointValue (clamped >= 0).
        //   2. addedExp = floor(investValue / InvestExpDivisorDefault) — localbackend single-player uses
        //      the DEFAULT divisor (the go ccu<=0 path; CCU has no meaning in single-player).
        //   3. exp' = clamp(curExp + addedExp, 0, MaxCommerceExp); level' = CommerceLevelForExp(exp') —
        //      written TOGETHER to the in-memory Secure* commerce model + the redis table.
        //   4. accum' = min(curAccum + investValue, Const.InvestAccumHardCap) — written to the in-memory
        //      Secure* accumulator model + the redis table.
        // A goldCount <= 0 is a no-op that still returns the current state. Returns the post-apply state.
        // Self-contained (mutates the models AND persists), mirroring genv.TradeWorldStore.Invest's Redis
        // writes — there is no LocalTradeBackend route yet (the invest packet API is deferred).
        UniTask<InvestResult> Invest(PortNo portNo, long goldCount);
    }
}
#endif
