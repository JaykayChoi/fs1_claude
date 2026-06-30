#if FS1_INCLUDE_LOCALBACKEND
using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;

namespace FS1.Backend.Local
{
    // The real per-(port, goods) trade economy seam — the byte-identical localbackend mirror of the
    // go server's genv.TradeWorldStore (genv/trade.go). It delegates ALL buy/sell math to the shared
    // FS1.Backend.TradePriceCalculator (the ONE C# formula the UI uses too), supplying CMS modifiers
    // (Market.BuyPricePercent, Port.SellPricePercents) + the per-(port, goods) 시세 percent + the per-port
    // 총독 tax, so the buy/sell numbers cannot drift between the UI display and this validation seam.
    // RunLocalTradeTests.LocalTrade_ParityFixture reproduces the SAME committed fixture numbers go's
    // TestTradePriceParityFixture asserts.
    //
    // PRE-TAX vs TOTAL (locked design — trade-price-transport-redesign.md): GetBuyPrice/GetSellPrice are
    // PRE-TAX per-unit DISPLAY values (NO tax — tax lives ONLY on the request total). GetBuyTotal/
    // GetSellTotal are the TAX-INCLUDED totals for `count` the buy/sell drift gate validates + charges.
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): the price MATH mirrors genv.TradeWorldStore exactly, but the
    // 시세 percent + 총독 tax STORAGE path does not — the go server reads both from persistent Redis per
    // request, this reads them from the in-memory Secure* LocalTradePricePercentModel / LocalTradeTaxModel
    // (each backed by the shared SQLite redis table). The 시세/tax VALUES never match across runtimes
    // (independent worlds); only the formula + the redis key-encoding contract are mirrored. See
    // STEAM_BUILD_MODE.md § Trade 시세 + LocalTradePricePercentModel / LocalTradeTaxModel.
    public sealed class LocalBackendTradeEconomy : ILocalBackendTradeEconomy
    {
        // The 시세 baseline pivot (100 == no change). The fallback for a not-offered goods'
        // BuyPricePercent and an empty/out-of-range SellPricePercent — mirrors go's defaultPricePercent.
        private const int DefaultPercent = 100;

        private readonly ICmsProvider cms;

        // The in-memory 시세 authority — the per-(port, goods) percent source. NEVER the Store. The
        // SERVER-PARITY divergence point: go reads Redis here, the localbackend reads this Secure*
        // model (loaded at game-load, write-through on change).
        private readonly LocalTradePricePercentModel pricePercentModel;

        // The in-memory trade-tax authority — the per-PORT 총독 tariff (천분율) source. NEVER the Store.
        // Same SERVER-PARITY divergence as the 시세 model: go reads Redis per request, the localbackend
        // reads this Secure* model (loaded at game-load, write-through on change). Default 0 (untaxed).
        private readonly LocalTradeTaxModel taxModel;

        // The in-memory commerce authority — the per-PORT 상업 level that scales a port's buyableCount
        // STOCK (BaseBuyableAmount × commerce weight). NEVER the Store. Mirror of the go GetBuyableCount's
        // GetCommerce read (default level 1 ⇒ ×1.0). SERVER-PARITY divergence: go reads Redis per request.
        private readonly LocalTownCommerceModel commerceModel;

        // The in-memory per-(port, user) bought authority — the units already bought this restock window,
        // the second buyableCount input (STOCK − bought). NEVER the Store. Mirror of the go
        // boughtInWindow read.
        private readonly LocalTradeBoughtModel boughtModel;

        // The in-memory per-(port, goods) 교역 이벤트(phase 5) authority — read by ApplyImpact for the impact
        // 보정 (품귀 비시장 매도는 skip, 과잉 비시장 매도는 과적용). NEVER the Store. Mirror of the go GetEvent read in
        // genv.TradeWorldStore.ApplyImpact.
        private readonly LocalTradeEventModel eventModel;

        // The in-memory per-(port, user) personal-investment accumulator (상업 투자 누적치, phase 6) — the
        // running invest-point total Invest reads + clamps + writes. NEVER the Store. Mirror of go
        // genv.TradeWorldStore.getInvestAccum/setInvestAccum.
        private readonly LocalTownInvestAccumModel accumModel;

        // The commerce persistence (write-through for Invest's exp-gain) + the source of the decay
        // catch-up stamp. Invest mutates the in-memory commerce model then persists the moved port here,
        // mirroring genv.TradeWorldStore.Invest's SetCommerce Redis write.
        private readonly ILocalTownCommerceDatabase commerceDb;

        // The accumulator persistence (write-through for Invest's accum gain) — the per-(server,user)
        // redis row the accum loader reads at game-load. Mirror of genv.TradeWorldStore.setInvestAccum.
        private readonly ILocalTownInvestAccumDatabase accumDb;

        public LocalBackendTradeEconomy(
            ICmsProvider cms, LocalTradePricePercentModel pricePercentModel, LocalTradeTaxModel taxModel,
            LocalTownCommerceModel commerceModel, LocalTradeBoughtModel boughtModel,
            LocalTradeEventModel eventModel, LocalTownInvestAccumModel accumModel,
            ILocalTownCommerceDatabase commerceDb, ILocalTownInvestAccumDatabase accumDb)
        {
            this.cms = cms;
            this.pricePercentModel = pricePercentModel;
            this.taxModel = taxModel;
            this.commerceModel = commerceModel;
            this.boughtModel = boughtModel;
            this.eventModel = eventModel;
            this.accumModel = accumModel;
            this.commerceDb = commerceDb;
            this.accumDb = accumDb;
        }

        public int GetPercent(PortNo portNo, GoodsNo goodsNo)
        {
            return pricePercentModel.GetPercent(portNo.Value, goodsNo.Value);
        }

        // The per-PORT 총독 trade tax in 천분율 (mirror of go TradeStore.GetTaxPermille). Reads the
        // in-memory tax model; a missing entry => 0 (untaxed).
        public int GetTaxPermille(PortNo portNo)
        {
            return taxModel.GetTaxPermille(portNo.Value);
        }

        // Moves one (port, goods) 시세 by ONE trade's 거래량 즉시 반영 (phase 4) — the localbackend mirror of
        // go genv.TradeWorldStore.ApplyImpact. Computes the signed delta through the SAME pipeline (stability →
        // impactDevBp → notional core → log shape → edge damp), then accumulates it into the in-memory
        // Secure* 시세 model CLAMPED to the per-goods band. Returns true iff the model moved (the caller
        // then persists the port snapshot). Pure model mutation — NO DB write, NO publish (the
        // LocalTradeBackend owns persist/lock, the "world flips the model, backend persists" split).
        //
        // The go side reads the current percent + accumulates atomically in a Lua script (lobbyd is a
        // second writer alongside the realmd cron); the localbackend has a SINGLE writer under the trade
        // mutationLock, so a plain model read-add-clamp is already atomic. ccu is fixed at CcuBase
        // (single-player) ⇒ ccuFactor ×1.0, mirroring the mean-reversion catch-up. 발전도/동접 constants
        // come from LocalTradePricePercentCvar (shared with phase 2); impact constants from
        // LocalTradePricePercentCvar.Impact. percentAtGate is the caller's already-read percent (edge-damp room).
        public bool ApplyImpact(PortNo portNo, GoodsNo goodsNo, int count, int side, int percentAtGate)
        {
            if (count <= 0 || side == 0)
            {
                return false;
            }
            CmsGoodsRow goods = cms.GetGoods(goodsNo);
            CmsPortRow port = cms.GetPort(portNo);
            if (goods == null || port == null)
            {
                return false;
            }
            int lower = goods.LowerLimitPricePercent;
            int upper = goods.UpperLimitPricePercent;
            // Misconfigured/zero band guard (mirror the mean-reversion cycle + go ApplyImpact): an
            // unset/inverted band has no meaningful 시세 movement — skip rather than write nonsense.
            if (lower <= 0 || upper < lower)
            {
                return false;
            }

            int commerceLevel = commerceModel.GetLevel(portNo.Value);
            int stability = TradePricePercentMeanReversion.ComputeStability(
                commerceLevel, port.TradePower,
                LocalTradePricePercentCvar.CommerceWeight, LocalTradePricePercentCvar.TradePowerWeight,
                LocalTradePricePercentCvar.SynLinWeight, LocalTradePricePercentCvar.SynSynWeight);
            // Single-player CCU == CcuBase ⇒ exactly 10000 (×1.0), mirroring the catch-up.
            int ccuFactor = TradePricePercentMeanReversion.ComputeCcuFactor(
                LocalTradePricePercentCvar.CcuBase, LocalTradePricePercentCvar.CcuBase,
                LocalTradePricePercentCvar.CcuSlopeBp, LocalTradePricePercentCvar.CcuMinFactorBp,
                LocalTradePricePercentCvar.CcuMaxFactorBp);
            int idb = TradeImpactCalculator.ImpactDevBp(
                stability, ccuFactor, LocalTradePricePercentCvar.Impact.DevSpreadBp, LocalTradePricePercentCvar.Impact.DevImpactWeightBp);

            double core = TradeImpactCalculator.ShapeLog(
                TradeImpactCalculator.CoreMagNotional(
                    count, goods.BasePrice, idb, LocalTradePricePercentCvar.Impact.VolBp, LocalTradePricePercentCvar.Impact.CoinDepth),
                LocalTradePricePercentCvar.Impact.ShapeScale);
            double mag = TradeImpactCalculator.DampEdge(
                core, percentAtGate, side, lower, upper, LocalTradePricePercentCvar.Impact.EdgeStartPercent);

            // 교역 이벤트(phase 5) impact 보정 — mirror of go genv.TradeWorldStore.ApplyImpact's event tail. Applies
            // ONLY to a NOT-in-market goods (buy is market-restricted at the handler, so a not-in-market
            // goods is reachable only via SELL). Shortage → skip the 시세 move entirely (selling a 품귀 goods
            // the port doesn't stock has no price effect); Glut → over-apply by the cvar bp multiplier
            // (과잉 비시장 매도 과적용 ×2.0). in-market goods are UNCHANGED here — impact is a 시세 move; the in-market
            // Shortage↓ / Glut↑ effect is the buyableCount stock change in GetBuyableCount/ApplyEventBuyableMod, not
            // a 시세 move. S5 (timescale): while the
            // event is active the mean-reversion override re-rolls this 시세 into the event band every tick,
            // so this impact effect persists ≤1 tick — it is the immediate inter-tick feedback (the Glut
            // band 60–90 and a sell both push the price down), NOT pointless; do not delete it as "washed".
            if (!IsHomeMarket(portNo, goods.ItemNo))
            {
                switch (eventModel.GetEvent(portNo.Value, goodsNo.Value))
                {
                    case ETradeEventType.Shortage:
                        return false; // 품귀 + 비시장: 시세 변화 없음 (skip the model write)
                    case ETradeEventType.Glut:
                        // over-apply: scale mag by the cvar bp multiplier (20000 == ×2.0). The band clamp
                        // below still applies, so this fills the remaining room faster, never overshoots.
                        // Divide by the shared bp pivot (TradeImpactCalculator.ImpactScale, == go impactScale)
                        // rather than a magic 10000 literal.
                        mag = mag * LocalTradePricePercentCvar.Schedule.TradeEvent.Glut.ImpactMultBp
                            / TradeImpactCalculator.ImpactScale;
                        break;
                    default:
                        break;
                }
            }

            if (mag <= 0)
            {
                return false; // no room / zero magnitude — nothing to move.
            }

            double delta = side * mag;
            double cur = pricePercentModel.GetPercentRaw(portNo.Value, goodsNo.Value);
            double next = TradeImpactCalculator.ClampDouble(cur + delta, lower, upper);
            pricePercentModel.SetPercent(portNo.Value, goodsNo.Value, next);
            return true;
        }

        // PRE-TAX per-unit BUY price (go GetBuyPrice) — TradePriceCalculator.BuyUnitPreTax over CMS
        // BasePrice + Market.BuyPricePercent + the 시세 percent. NO tax (tax only on GetBuyTotal).
        public int GetBuyPrice(PortNo portNo, GoodsNo goodsNo)
        {
            CmsGoodsRow goods = cms.GetGoods(goodsNo);
            if (goods == null)
            {
                return 0;
            }
            int percent = GetPercent(portNo, goodsNo);
            int buyPricePercent = BuyPricePercentOf(portNo, goods.ItemNo);
            return TradePriceCalculator.BuyUnitPreTax(goods.BasePrice, percent, buyPricePercent);
        }

        // PRE-TAX per-unit SELL price (go GetSellPrice) — TradePriceCalculator.SellUnitPreTax over CMS
        // BasePrice + the clamped SellPricePercent + the 시세 percent + the home-port buyback. NO tax
        // (tax only on GetSellTotal).
        public int GetSellPrice(PortNo portNo, GoodsNo goodsNo)
        {
            CmsGoodsRow goods = cms.GetGoods(goodsNo);
            if (goods == null)
            {
                return 0;
            }
            int percent = GetPercent(portNo, goodsNo);
            int sellPricePercent = SellPricePercentOf(portNo, goodsNo);
            return TradePriceCalculator.SellUnitPreTax(
                goods.BasePrice, percent, sellPricePercent,
                IsHomeMarket(portNo, goods.ItemNo), TradeLocalGoodsBuybackPermille.Value);
        }

        // TAX-INCLUDED TOTAL buy cost for `count` (go GetBuyTotal) — TradePriceCalculator.BuyTotal with
        // the per-port tax applied once on the pre-tax total. The buy drift gate validates + charges this.
        public int GetBuyTotal(PortNo portNo, GoodsNo goodsNo, int count)
        {
            CmsGoodsRow goods = cms.GetGoods(goodsNo);
            if (goods == null)
            {
                return 0;
            }
            int percent = GetPercent(portNo, goodsNo);
            int buyPricePercent = BuyPricePercentOf(portNo, goods.ItemNo);
            int taxPermille = GetTaxPermille(portNo);
            return TradePriceCalculator.BuyTotal(
                goods.BasePrice, percent, buyPricePercent, taxPermille, count);
        }

        // TAX-INCLUDED TOTAL sell credit for `count` (go GetSellTotal) — TradePriceCalculator.SellTotal
        // with the home-port buyback + the customs tax (factor × tax) subtracted once on the total. The
        // sell drift gate validates + credits this.
        public int GetSellTotal(PortNo portNo, GoodsNo goodsNo, int count)
        {
            CmsGoodsRow goods = cms.GetGoods(goodsNo);
            if (goods == null)
            {
                return 0;
            }
            int percent = GetPercent(portNo, goodsNo);
            int sellPricePercent = SellPricePercentOf(portNo, goodsNo);
            int taxPermille = GetTaxPermille(portNo);
            return TradePriceCalculator.SellTotal(
                goods.BasePrice, percent, sellPricePercent,
                IsHomeMarket(portNo, goods.ItemNo), TradeLocalGoodsBuybackPermille.Value,
                TradeSellCustomsValueFactorPermille.Value, taxPermille, count);
        }

        // GetBuyTotal with the 시세 percent SUPPLIED by the caller (go BuyTotalWithPercent, US-07).
        // Still reads the per-port tax itself (tax is independent of the percent). Byte-identical math
        // to GetBuyTotal — it simply skips the GetPercent read.
        public int GetBuyTotalWithPercent(PortNo portNo, GoodsNo goodsNo, int count, int percent)
        {
            CmsGoodsRow goods = cms.GetGoods(goodsNo);
            if (goods == null)
            {
                return 0;
            }
            int buyPricePercent = BuyPricePercentOf(portNo, goods.ItemNo);
            int taxPermille = GetTaxPermille(portNo);
            return TradePriceCalculator.BuyTotal(
                goods.BasePrice, percent, buyPricePercent, taxPermille, count);
        }

        // GetBuyPrice with the 시세 percent SUPPLIED by the caller (go BuyPriceWithPercent, US-07 — the
        // AverageCost cost-basis side). Byte-identical math to GetBuyPrice; skips the GetPercent read.
        public int GetBuyPriceWithPercent(PortNo portNo, GoodsNo goodsNo, int percent)
        {
            CmsGoodsRow goods = cms.GetGoods(goodsNo);
            if (goods == null)
            {
                return 0;
            }
            int buyPricePercent = BuyPricePercentOf(portNo, goods.ItemNo);
            return TradePriceCalculator.BuyUnitPreTax(goods.BasePrice, percent, buyPricePercent);
        }

        // How many MORE units of goodsNo the user may buy at portNo this restock window (go
        // GetBuyableCount): the per-(port, item) STOCK (BaseBuyableAmount × commerce weight) minus the
        // units already bought in the current window, floored at 0. Not stocked at this port ⇒ 0;
        // BaseBuyableAmount 0 ⇒ stock 0 ⇒ 0 (SOLD OUT — not buyable).
        public int GetBuyableCount(PortNo portNo, GoodsNo goodsNo, long nowSec)
        {
            CmsGoodsRow goods = cms.GetGoods(goodsNo);
            if (goods == null)
            {
                return 0;
            }
            if (!CmsEx.MarketByPortItem.TryGetValue(portNo.Value, out var byItem)
                || !byItem.TryGetValue(goods.ItemNo, out CmsMarketRow row)
                || row == null)
            {
                // A goods not stocked at this port (no Market row) is not buyable here — 0. It may still
                // appear in port_status for selling (selling is not port-restricted).
                return 0;
            }
            int stock = ComputeBuyableStock(row.BaseBuyableAmount, commerceModel.GetLevel(portNo.Value));
            // 교역 이벤트(phase 5): 품귀↓ / 과잉↑ in-market stock — a LIVE overlay on the stock ceiling read on
            // every request, so the 10-min event cadence never couples to the 30-min restock window.
            stock = ApplyEventBuyableMod(stock, eventModel.GetEvent(portNo.Value, goodsNo.Value));
            int bought = boughtModel.GetEffectiveBought(portNo.Value, goods.ItemNo, nowSec);
            return Math.Max(0, stock - bought);
        }

        // Applies the active 교역 이벤트 modifier to a (port, goods)'s per-window STOCK: 품귀(Shortage) shrinks
        // it, 과잉(Glut) grows it, by the cvar bp multiplier (floor). The modifier touches ONLY the stock
        // ceiling — the per-user bought tally + its restock window are event-AGNOSTIC, which is what keeps the
        // 10-min event cadence decoupled from the 30-min window: when the event clears, the next request prices
        // the unmodified stock again. Soar/Slump are price-only events and leave the stock unchanged.
        //
        // INVARIANTS (mirror go applyEventBuyableMod): stock <= 0 (SOLD OUT) is returned as-is — no event, not
        // even Glut, conjures stock where the port stocks none. A multBp <= 0 (unset/misconfigured) is IGNORED
        // (×1.0) rather than zeroing the stock, so an accidental config 0 can never make a port unbuyable.
        //
        // SERVER-PARITY: go/lobbyd/genv/trade_bought.go#applyEventBuyableMod — change both sides.
        private static int ApplyEventBuyableMod(int stock, ETradeEventType eventType)
        {
            if (stock <= 0)
            {
                return stock;
            }
            int multBp;
            switch (eventType)
            {
                case ETradeEventType.Shortage:
                    multBp = LocalTradePricePercentCvar.Schedule.TradeEvent.Shortage.BuyableMultBp;
                    break;
                case ETradeEventType.Glut:
                    multBp = LocalTradePricePercentCvar.Schedule.TradeEvent.Glut.BuyableMultBp;
                    break;
                default:
                    return stock; // None / Soar / Slump — no stock effect.
            }
            if (multBp <= 0)
            {
                return stock; // unset / misconfigured multiplier — ignore (fail-safe).
            }
            return (int)((long)stock * multBp / 10000);
        }

        // The per-restock-window STOCK for a (port, item): the CMS BaseBuyableAmount scaled by the port's
        // commerce level — go computeBuyableStock:
        //   stock = floor( base × (1000 + (commerceLevel-1) × CommerceLevelWeight) / 1000 )
        // base 0 ⇒ stock 0 (SOLD OUT — not buyable); commerceLevel 1 (the default) yields exactly base.
        // long intermediates so base × weight cannot overflow; max(weight,0) is defensive (a malformed
        // sub-1 level never yields negative stock).
        private static int ComputeBuyableStock(int baseAmount, int commerceLevel)
        {
            long weight = 1000L + (long)(commerceLevel - 1) * TradeBuyableAmountCommerceLevelWeight.Value;
            if (weight < 0)
            {
                weight = 0;
            }
            return (int)((long)baseAmount * weight / 1000);
        }

        // Market.BuyPricePercent for (port, item), or 100 when the item is not in the port's market
        // (the computed-but-not-offered path; go buyPricePercentOf).
        private int BuyPricePercentOf(PortNo portNo, int itemNo)
        {
            if (CmsEx.MarketByPortItem.TryGetValue(portNo.Value, out var byItem)
                && byItem.TryGetValue(itemNo, out CmsMarketRow row)
                && row != null)
            {
                return row.BuyPricePercent;
            }
            return DefaultPercent;
        }

        // Port.SellPricePercents[GoodsIndexByNo[goods]], clamped to 100 when the port has no sell
        // matrix, the goods has no index, or the index is out of range. The clamp runs BEFORE any
        // buyback (the calculator applies the buyback after this) — go sellPricePercentOf.
        private int SellPricePercentOf(PortNo portNo, GoodsNo goodsNo)
        {
            CmsPortRow port = cms.GetPort(portNo);
            if (port == null || port.SellPricePercents == null || port.SellPricePercents.Count == 0)
            {
                return DefaultPercent;
            }
            if (!CmsEx.GoodsIndexByNo.TryGetValue(goodsNo.Value, out int idx))
            {
                return DefaultPercent;
            }
            if (idx < 0 || idx >= port.SellPricePercents.Count)
            {
                return DefaultPercent;
            }
            return port.SellPricePercents[idx];
        }

        // Whether (port, item) is a Market membership pair (the docked port is a home/buying port for
        // that item) — the sell buyback gate (go homeMarketRow's ok). Same map the buy membership +
        // BuyPricePercent read from.
        private bool IsHomeMarket(PortNo portNo, int itemNo)
        {
            return CmsEx.MarketByPortItem.TryGetValue(portNo.Value, out var byItem)
                && byItem.ContainsKey(itemNo);
        }

        // SERVER-PARITY: go/lobbyd/genv/town.go#Invest — change both sides
        // Applies one port-commerce INVEST for the active user — the localbackend mirror of
        // genv.TradeWorldStore.Invest. Self-contained: it computes the math (mirror of go), mutates the shared
        // in-memory Secure* commerce + accumulator models, and write-through persists both to the redis
        // table (mirroring genv.Invest's SetCommerce + setInvestAccum Redis writes). It does NOT charge
        // gold — a future invest route charges it first (the seam ships caller-less, like the go seam).
        //
        // SERVER-PARITY (INTENTIONAL DIVERGENCE): go derives the exp divisor from the live server CCU
        // (investDivision(ccu)); the localbackend is single-player, so it uses the DEFAULT divisor (the go
        // ccu<=0 path — InvestExpDivisorDefault), matching town.go Invest comment "A ccu <= 0 uses the
        // default divisor (localbackend single-player parity)". The produced VALUES never match go
        // (independent worlds); only the formula is mirrored.
        public async UniTask<InvestResult> Invest(PortNo portNo, long goldCount)
        {
            int curExp = commerceModel.GetExp(portNo.Value);
            long curAccum = accumModel.GetAccum(portNo.Value);

            // investValue = goldCount × the gold→invest-point conversion. A goldCount <= 0 yields a
            // non-positive value clamped to 0, so the whole call is a no-op that returns the current state
            // (mirror of go: addedExp 0, accum unchanged).
            long investValue = goldCount * InvestItemPointValue.Value;
            if (investValue < 0)
            {
                investValue = 0;
            }

            // addedExp = floor(investValue / division). division is the DEFAULT divisor (single-player
            // ccu=0 path) — always >= InvestExpDivisorMin (>0), so no divide-by-zero.
            long division = InvestDivision(0);
            long addedExp = investValue / division;

            long newExp = (long)curExp + addedExp;
            long maxExp = MaxCommerceExp(cms);
            if (newExp > maxExp)
            {
                newExp = maxExp;
            }
            if (newExp < 0)
            {
                newExp = 0;
            }
            int newLevel = CommerceLevelForExp(cms, (int)newExp);

            long newAccum = curAccum + investValue;
            long hardCap = InvestAccumHardCap.Value;
            if (newAccum > hardCap)
            {
                newAccum = hardCap;
            }

            // Mutate the in-memory authorities (commerce level+exp together so a reader never sees a
            // level/exp mismatch), then write-through persist both — the localbackend equivalent of
            // genv.Invest's Redis writes (single writer under the future invest route's lock, so a plain
            // read-modify-write needs no atomic step).
            commerceModel.SetCommerce(portNo.Value, newLevel, (int)newExp);
            accumModel.SetAccum(portNo.Value, newAccum);

            await commerceDb.SavePortCommerceAsync(portNo.Value, newLevel, (int)newExp);
            await accumDb.SaveAccumsAsync(accumModel.Snapshot());

            return new InvestResult(newLevel, (int)newExp, newAccum);
        }

        // SERVER-PARITY: go/lobbyd/genv/town.go#CommerceLevelForExp — change both sides
        // Maps a commerce exp total to its level using the cms.PortLevel table: the HIGHEST PortLevel.No
        // whose RequiredTotalExp the exp meets or exceeds, floored at DefaultLevel (1 — PortLevel row 1
        // has RequiredTotalExp 0, so any exp >= 0 yields at least level 1; an empty/absent table also
        // yields 1). Mirror of go CommerceLevelForExp. Static so both Invest (here) and the decay
        // catch-up (LocalTradePricePercentCatchup) recompute level identically.
        public static int CommerceLevelForExp(ICmsProvider cms, int exp)
        {
            int level = LocalTownCommerceModel.DefaultLevel; // 1 floor (also the empty-table result).
            foreach (CmsPortLevelRow row in cms.GetAllPortLevelRows())
            {
                if (row == null)
                {
                    continue;
                }
                if (exp >= row.RequiredTotalExp && row.No > level)
                {
                    level = row.No;
                }
            }
            return level;
        }

        // SERVER-PARITY: go/lobbyd/genv/town.go#MaxCommerceExp — change both sides
        // The upper clamp for commerce exp: the largest RequiredTotalExp in the cms.PortLevel table (the
        // lv-max threshold). exp is capped here on every invest so a port at max level cannot bank
        // unbounded exp. Returns 0 only for an empty/absent table (then every port stays level 1). Mirror
        // of go MaxCommerceExp. Static (paired with CommerceLevelForExp).
        public static int MaxCommerceExp(ICmsProvider cms)
        {
            int maxExp = 0;
            foreach (CmsPortLevelRow row in cms.GetAllPortLevelRows())
            {
                if (row != null && row.RequiredTotalExp > maxExp)
                {
                    maxExp = row.RequiredTotalExp;
                }
            }
            return maxExp;
        }

        // The divisor converting invest points to commerce exp (addedExp = floor(investValue / division))
        // — the mirror of go genv.investDivision. ccu <= 0 (the localbackend single-player case) uses the
        // flat InvestExpDivisorDefault; a positive ccu scales the divisor by population (less exp per
        // invest on a busy server), clamped to [Min, Max]. The result is always >= InvestExpDivisorMin
        // (a positive CMS value), so the caller's divide is safe.
        private static long InvestDivision(int ccu)
        {
            if (ccu <= 0)
            {
                return InvestExpDivisorDefault.Value;
            }
            long div = CeilDiv((long)InvestExpDivisorPopPermille.Value * ccu, 1000);
            long lo = InvestExpDivisorMin.Value;
            if (div < lo)
            {
                div = lo;
            }
            long hi = InvestExpDivisorMax.Value;
            if (div > hi)
            {
                div = hi;
            }
            return div;
        }

        // ceil(a / b) for non-negative a, b > 0 — the add-(denom-1) trick (mirror of go ceilDiv).
        private static long CeilDiv(long a, long b)
        {
            return (a + b - 1) / b;
        }
    }
}
#endif
