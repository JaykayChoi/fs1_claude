#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Backend.Local;
using FS1.Backend.Local.World;
using FS1.Backend.Dto;
using FS1.Cms;
using FS1.Core.Ocean;
using FS1.Models;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;
using UnityEditor;
using UnityEngine;
// `LocalBackend` is both a namespace (FS1.Backend.Local) and a type
// (FS1.Backend.Local.LocalBackend); inside this file the unqualified name binds to the
// namespace, so alias the type to use it unambiguously (the established runner idiom).
using LocalBackendImpl = FS1.Backend.Local.LocalBackend;

namespace FS1.Editor.Diagnostics
{
    // Trade (교역소) localbackend tests — functional coverage for LocalTradeBackend, the localbackend
    // authority for buying/selling goods between the itemstore GOLD currency and the FirstFleet's
    // cargo hold (the localbackend twin of the go server's route/trade/{port_status,buy,sell}.go
    // handlers). Trade owns no table/model of its own (PURE COMPOSITION): it validates against and
    // mutates the SHARED LocalItemModel (the gold stack) + LocalFleetModel (the FirstFleet's
    // cargo), reading every price through the injected ILocalBackendTradeEconomy seam (the real
    // LocalBackendTradeEconomy: per-(port, goods) ceil-buy / floor-sell over CMS Market.BuyPricePercent
    // + Port.SellPricePercents + the in-memory 시세 percent model, default 100; buyableCount = 100). These
    // tests exercise the real backend end-to-end: seed itemstore (gold + goods) + a docked default
    // fleet via raw SQLite, run GetPortStatus/Buy/Sell, then assert the published NetworkResponse
    // code/IsSuccess, the in-memory + persisted model state, and the published ItemDiffEvent (the
    // LOCALBACKEND.md GOTCHA: localbackend publishing bypasses DispatchResponseEffects, so the backend
    // must publish ItemDiffEvent itself — a buy's NEGATIVE gold delta, a sell's POSITIVE one).
    //
    // The harness mirrors RunLocalCargoTests exactly (NewSaveAsync / OpenRaw raw-seed/inspect / the
    // LocalBackendTestSupport drain ordering / the shared-model wiring / a DEDICATED test SteamID).
    // The trade backend + its in-memory models are built DIRECTLY (not via VContainer) the same way
    // the cargo runner builds its subject: the item model is loaded from the DB and stamped with
    // the active save (so the cross-domain freshness guard passes), the fleet model is loaded by a
    // real LocalFleetBackend.LoadAndPublishAsync (which stamps the save id AND parses the seeded
    // cargo JSON). There is no facility model — trade never touches storage.
    //
    // Trade differs from cargo in two harness-relevant ways: (a) Buy/Sell operate on the FirstFleet
    // (TryGetFirstEntry — the lowest-fleet_idx entry, the single New-Game default fleet), NOT a
    // fleetIdx passed by the caller, so seeding the default fleet's cargo by FirstFleetIdx is what
    // the backend reads; (b) trade needs a GOLD stack seeded (item_no == ItemNoGold == 1) for the
    // buy debit / insufficient-gold cases and the sell credit.
    //
    // CMS facts (resolved at runtime, never hard-coded): a tradable goods is the first CmsGoodsRow
    // with IsTradable && BasePrice > 0; the port is the first CmsPortRow whose MARKET (the cms.Market
    // rows via CmsEx.MarketByPortItem) sells that goods' ItemNo (the buy market gate is membership in
    // that port's Market). A "not in this port's market" goods is the first tradable goods whose ItemNo
    // is NOT in the chosen port's Market (for the market-reject case).
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run Local Trade Tests".
    public static class RunLocalTradeTests
    {
        // Distinct from every other runner's TestSteamId so the runners never share a DB file.
        // (RunLocalCargoTests uses 8642097531086420; RunLocalStorageTests 9753108642097531.)
        private const ulong TestSteamId = 7531086420975310UL;
        private const string ResultKey = "FS1.Test.RunLocalTradeTests.Result";

        // The hard-coded localbackend FleetCargoMax (LocalTradeBackend.FleetCargoMax = 100). Kept in
        // lockstep so the cargo-overflow reject test fills to the documented bound.
        private const long FleetCargoMax = 100;

        // The gold currency item_no (ItemNoGold.Value == 1) — the buy debit / sell credit stack.
        private static readonly int GoldItemNo = (int)ItemNoGold.Value;

        // Resolved at runtime in RunAllTestsAsync.
        private static int tradeGoodsNo;     // a tradable CMS goods (No) sold at the chosen port.
        private static int tradeGoodsItemNo; // that goods' backing ItemNo (the cargo slot key).
        private static int tradePortNo;      // a CMS port whose market contains tradeGoodsItemNo.
        private static int tradeBasePrice;   // that goods' CMS BasePrice (the economy price).
        private static int notInMarketGoodsNo; // a tradable goods NOT sold at tradePortNo, or 0.
        private static int notTradableGoodsNo; // any NON-tradable goods (the !IsTradable arm short-circuits), or 0.

        // Mean-reversion catch-up target — a NON-settlement port (No >= 2) + a tradable goods with a VALID band
        // (lower > 0 && upper >= lower), the (port, goods) the catch-up tests seed + observe. 0 when CMS
        // has none (the catch-up tests then skip with a log).
        private static int walkPortNo;
        private static int walkGoodsNo;
        private static int walkGoodsLower;
        private static int walkGoodsUpper;

        [MenuItem("FS1/Test/Run Local Trade Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== LocalTrade 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            // CMS is needed by every layer (goods/port resolution, the backend's market gate).
            CmsManager.Initialize();
            if (!ResolveTradeGoodsAndPort())
            {
                Debug.LogError(
                    "✗ no tradable goods sold at any CMS port — cannot run trade tests");
                PlayerPrefs.SetString(ResultKey, "0 passed, 1 failed");
                PlayerPrefs.Save();
                return;
            }
            notInMarketGoodsNo = ResolveNotInMarketGoodsNo();
            notTradableGoodsNo = ResolveNotTradableInMarketGoodsNo();
            ResolveWalkTarget();

            PlayerPrefs.DeleteKey(ResultKey);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            await Run("(1) port_status happy: known port → goods non-empty + price/percent/count",
                TestPortStatusHappy, v => passed += v, e => failed += e);
            await Run("(2) port_status unknown port → InvalidParam",
                TestPortStatusUnknownPort, v => passed += v, e => failed += e);
            await Run("(3) buy happy: gold↓ + cargo gains N (AvgCost==price) + negative ItemDiff",
                TestBuyHappy, v => passed += v, e => failed += e);
            await Run("(4) buy reject: count<=0 → InvalidParam",
                TestBuyCountZero, v => passed += v, e => failed += e);
            await Run("(5) buy reject: moving fleet → PortTooFar",
                TestBuyMovingFleet, v => passed += v, e => failed += e);
            await Run("(6) buy reject: goods not in this port's market → InvalidParam",
                TestBuyNotInMarket, v => passed += v, e => failed += e);
            await Run("(7) buy reject: price mismatch → TradePriceChanged",
                TestBuyPriceMismatch, v => passed += v, e => failed += e);
            await Run("(8) buy reject: cargo would overflow → FleetCargoFull",
                TestBuyCargoFull, v => passed += v, e => failed += e);
            await Run("(9) buy reject: insufficient gold → InsufficientItem",
                TestBuyInsufficientGold, v => passed += v, e => failed += e);
            await Run("(10) sell happy: cargo↓ (slot drops at 0) + gold↑ (cost unchanged) + diff",
                TestSellHappy, v => passed += v, e => failed += e);
            await Run("(11) sell reject: no/short cargo → TradeNoCargo",
                TestSellNoCargo, v => passed += v, e => failed += e);
            await Run("(12) sell reject: price mismatch → TradePriceChanged",
                TestSellPriceMismatch, v => passed += v, e => failed += e);
            await Run("(13) buy BLEND into an existing slot: Amount+=C, AvgCost==CargoCostBlend",
                TestBuyBlendExistingSlot, v => passed += v, e => failed += e);
            await Run("(14) buy NO-INVENTORY-LEAK: bought goods never enter the itemstore",
                TestBuyNoInventoryLeak, v => passed += v, e => failed += e);
            await Run("(15) buy cargo-full BOUNDARY: 99+1 ok, then 100+1 → FleetCargoFull",
                TestBuyCargoFullBoundary, v => passed += v, e => failed += e);
            await Run("(16) buy FirstFleet nil → InvalidState",
                TestBuyFirstFleetNil, v => passed += v, e => failed += e);
            await Run("(17) buy reject: unknown goods → InvalidParam",
                TestBuyUnknownGoods, v => passed += v, e => failed += e);
            await Run("(18) buy reject: not-tradable goods arm → InvalidParam",
                TestBuyNotTradable, v => passed += v, e => failed += e);
            await Run("(19) sell PARTIAL: slot remains (Amount−N), AvgCost UNCHANGED, gold +price*N",
                TestSellPartial, v => passed += v, e => failed += e);
            await Run("(20) port_status EMPTY market → IsSuccess with empty Goods list",
                TestPortStatusEmptyMarket, v => passed += v, e => failed += e);
            await Run("(21) NO TrackDiff on trade: buy-happy + sell-happy emit no TrackDiffEvent",
                TestNoTrackDiffOnTrade, v => passed += v, e => failed += e);

            // §6.5 phase-1 price-system tests (per the trade-goods-price plan).
            await Run("(22) LocalTrade_BuyPrice_Math: ceil + Market.BuyPricePercent modifier",
                TestBuyPriceMath, v => passed += v, e => failed += e);
            await Run("(23) LocalTrade_SellPrice_Math: floor + SellPricePercent + home-port buyback",
                TestSellPriceMath, v => passed += v, e => failed += e);
            await Run("(24) LocalTrade_BuyNotInMarket_Rejected: goods not in port market → InvalidParam",
                TestBuyNotInMarketRejected, v => passed += v, e => failed += e);
            await Run("(25) LocalTrade_SellNotRestricted: sell a tradable goods NOT bought here → ok",
                TestSellNotRestricted, v => passed += v, e => failed += e);
            await Run("(26) LocalTrade_BuyDrift_UsesBuyPrice: buy at BuyPrice ok, at SellPrice drifts",
                TestBuyDriftUsesBuyPrice, v => passed += v, e => failed += e);
            await Run("(27) LocalTrade_SellDrift_UsesSellPrice: sell at SellPrice ok, at BuyPrice drifts",
                TestSellDriftUsesSellPrice, v => passed += v, e => failed += e);
            await Run("(28) LocalTrade_PortStatus_MultiGoodsItem_FansOutAll: 1:N item→goods fan-out",
                TestPortStatusMultiGoodsItemFansOutAll, v => passed += v, e => failed += e);
            await Run("(29) LocalTrade_ParityFixture: byte-identical to the shared go fixture",
                TestParityFixture, v => passed += v, e => failed += e);
            await Run("(30) LocalTrade_PricePercentPersist_RoundTrip: non-100 percent survives DB reopen",
                TestPricePercentPersistRoundTrip, v => passed += v, e => failed += e);
            await Run("(30b) LocalTrade_Impact_BuyRaisesSellLowers: 거래량 즉시 반영 moves the 시세 (phase 4)",
                TestTradeImpactBuyRaisesSellLowers, v => passed += v, e => failed += e);
            await Run("(30c) LocalTrade_ImpactFormula_Pure: TradeImpactCalculator units + go-parity constants",
                TestTradeImpactFormulaPure, v => passed += v, e => failed += e);
            await Run("(30d) LocalTrade_Impact_ClampsToBand: economy.ApplyImpact never exceeds the band edge",
                TestTradeImpactClampsToBand, v => passed += v, e => failed += e);

            // §tax phase-1 trade-tax tests (총독 per-port tariff mirrored from go GetTaxPermille).
            await Run("(31) LocalTrade_BuyTax_AddedOnTop: tax raises buy price (UWO-identical)",
                TestBuyTaxAddedOnTop, v => passed += v, e => failed += e);
            await Run("(32) LocalTrade_SellCustomsTax_Subtracted: customs lowers sell (4750 worked example)",
                TestSellCustomsTaxSubtracted, v => passed += v, e => failed += e);
            await Run("(33) LocalTrade_Tax_AbsentDefaultsTo0: no stored tax => buy/sell unchanged",
                TestTaxAbsentDefaultsTo0, v => passed += v, e => failed += e);
            await Run("(34) LocalTrade_TaxPersist_RoundTrip: non-0 per-port tax survives DB reopen",
                TestTaxPersistRoundTrip, v => passed += v, e => failed += e);

            // §calc TradePriceCalculator unit tests (the ONE shared C# formula — UI + economy).
            await Run("(35) TradePriceCalculator_BuyCeil_SellFloor: per-unit rounding direction",
                TestCalcBuyCeilSellFloor, v => passed += v, e => failed += e);
            await Run("(36) TradePriceCalculator_CountInsideRounding: total != unit*count for fractions",
                TestCalcCountInsideRounding, v => passed += v, e => failed += e);
            await Run("(37) TradePriceCalculator_TaxOnTotalOnly: 1100 buy worked example + unit pre-tax",
                TestCalcTaxOnTotal, v => passed += v, e => failed += e);
            await Run("(38) TradePriceCalculator_SellCustoms_4750: worked example + buyback + clamp>=0",
                TestCalcSellCustomsWorkedExample, v => passed += v, e => failed += e);

            // §cargo-union: port_status unions the first fleet's cargo goods (sell is not market-
            // restricted) — the localbackend twin of go's TestComputePortGoods_IncludesCargoGoods.
            await Run("(39) LocalTrade_PortStatus_IncludesCargoGoods: cargo-only goods in 시세 + dedup",
                TestPortStatusIncludesCargoGoods, v => passed += v, e => failed += e);

            // §cms-parity: positional SellPricePercents width on REAL CMS data — the C# mirror of go's
            // testTradeCms (cms/cms_test.go). No DB; pure CMS check.
            await Run("(40) TestSellPricePercentsPositionalWidth: every port's SellPricePercents is 0 or goods count",
                TestSellPricePercentsPositionalWidth, v => passed += v, e => failed += e);

            // §meanreversion phase-2 mean reversion SHAPE parity (TradePricePercentMeanReversion — the byte-mirror of go price_percent_mean_reversion.go).
            // Reproduces the go hand-computed cases with a SCRIPTED rng; only the formula SHAPE is
            // parity-tested (cross-runtime RNG VALUES differ by design).
            await Run("(41) Walk_Stability_BoundsAndMonotonic: 0/1000 extremes + hand-computed mid + monotonic",
                TestWalkStabilityBoundsAndMonotonic, v => passed += v, e => failed += e);
            await Run("(42) Walk_CcuFactor_BaselineAndClamp: ×1.0 at base, sloped, clamped [min,max]",
                TestWalkCcuFactorBaselineAndClamp, v => passed += v, e => failed += e);
            await Run("(43) Walk_PBonusAndAsym: scale with stability×ccu; asym clamps to cap",
                TestWalkPBonusAndAsym, v => passed += v, e => failed += e);
            await Run("(44) Walk_AdvanceTick_ShapeParity: pivot noise + toward 123/away 133 + below-pivot + clamp",
                TestWalkAdvanceTickShapeParity, v => passed += v, e => failed += e);

            // §commerce read seam (LocalTownCommerceModel/Database/Loader).
            await Run("(45) Commerce_AbsentDefaults: absent (port) => level 1 / exp 0",
                TestCommerceAbsentDefaults, v => passed += v, e => failed += e);
            await Run("(46) Commerce_PersistRoundTrip: non-default level/exp survives a real DB reopen",
                TestCommercePersistRoundTrip, v => passed += v, e => failed += e);

            // §tax WRITER (LocalTradeTaxWriter — the byte-mirror of go SetTaxPermille clamp).
            await Run("(47) TaxWriter_RoundTrip: a written tax is read back",
                TestTaxWriterRoundTrip, v => passed += v, e => failed += e);
            await Run("(48) TaxWriter_ClampsAboveMax: > MaxTaxPermille stored clamped to the cap",
                TestTaxWriterClampsAboveMax, v => passed += v, e => failed += e);
            await Run("(49) TaxWriter_ClampsNegativeToZero: a negative write stored as 0",
                TestTaxWriterClampsNegativeToZero, v => passed += v, e => failed += e);

            // §catch-up (LocalTradePricePercentCatchup — wall-clock recovery advancement).
            await Run("(50) Catchup_RecoversTowardPivot: far-from-100 recovers; settlement excluded; remainder kept",
                TestCatchupRecoversTowardPivot, v => passed += v, e => failed += e);
            await Run("(51) Catchup_StepsCapped: huge elapsed applies exactly MaxCatchupSteps; stamp += cap*interval",
                TestCatchupStepsCapped, v => passed += v, e => failed += e);
            await Run("(52) Catchup_FreshSaveAnchorsNoWalk: absent stamp anchors to now, runs 0 cycles",
                TestCatchupFreshSaveAnchorsNoWalk, v => passed += v, e => failed += e);
            await Run("(53) Catchup_PersistRoundTrip: catch-up-written percents survive a real DB reopen",
                TestCatchupPersistRoundTrip, v => passed += v, e => failed += e);

            // §US-07 single-read: the charged buy total + recorded AverageCost use the SAME 시세 percent.
            await Run("(54) US07_BuyChargedTotalMatchesAverageCost: one percent threaded through both",
                TestUs07BuyChargedTotalMatchesAverageCost, v => passed += v, e => failed += e);

            // §sell gate 8.5 + §port_status freshness — the two reject paths the code-review flagged as
            // untested (sell with no gold row; port_status against a stale 시세/tax model).
            await Run("(55) SellReject_NoGoldRow_InvalidState: sell with a cargo slot but no gold row → InvalidState",
                TestSellRejectNoGoldRowInvalidState, v => passed += v, e => failed += e);
            await Run("(56) PortStatusReject_StaleModel_InvalidState: port_status against a stale 시세 model → InvalidState",
                TestPortStatusRejectStaleModelInvalidState, v => passed += v, e => failed += e);

            // §buyableCount phase-3 (구매 가능 수량 / 재입고) — the stock formula, the per-user restock-window
            // bought tally, and the lazy window reset. Mirror of go genv/trade_bought_test.go: the pure
            // model+economy cases drive LocalTradeBoughtModel + LocalBackendTradeEconomy directly with
            // explicit nowSec; the end-to-end cases exercise the real buy gate + post-commit AddBought.
            await Run("(57) BuyableCount_StockFormula: base × (1000 + (lv-1)×weight)/1000 per commerce level",
                TestBuyableCountStockFormula, v => passed += v, e => failed += e);
            await Run("(58) BuyableCount_StockMinusBought: stock − bought-this-window",
                TestBuyableCountStockMinusBought, v => passed += v, e => failed += e);
            await Run("(59) BuyableCount_SoldOut: BaseBuyableAmount 0 ⇒ GetBuyableCount 0 (SOLD OUT)",
                TestBuyableCountSoldOut, v => passed += v, e => failed += e);
            await Run("(60) BuyableCount_NotBuyableHere: goods not in market / unknown goods ⇒ 0",
                TestBuyableCountNotBuyableHere, v => passed += v, e => failed += e);
            await Run("(61) BuyableCount_WindowReset: bought within window drops; after cycle elapses restores",
                TestBuyableCountWindowReset, v => passed += v, e => failed += e);
            await Run("(62) Buy_OverStock_Rejected: count > remaining → TradeNotEnoughStock (gate 7)",
                TestBuyOverStockRejected, v => passed += v, e => failed += e);
            await Run("(63) Buy_RecordsBought: a buy reduces the response + persisted buyableCount",
                TestBuyRecordsBought, v => passed += v, e => failed += e);

            // §buyableCount × events (phase 5): 품귀↓ / 과잉↑ the in-market stock as a LIVE overlay; the bought
            // tally + 30-min window stay event-agnostic. Mirror of go TestApplyEventBuyableMod /
            // TestGetBuyableCount_EventStockMod.
            await Run("(63b) BuyableCount_EventShortageGlut: 품귀 ×0.3 ↓ / 과잉 ×2.0 ↑ stock; Soar/Slump unchanged",
                TestBuyableCountEventShortageGlut, v => passed += v, e => failed += e);
            await Run("(63c) BuyableCount_EventFreezeRecover: bought past 품귀 cap reads 0; clears to stock−bought",
                TestBuyableCountEventFreezeRecover, v => passed += v, e => failed += e);
            await Run("(63d) BuyableCount_EventSoldOutImmune: base 0 + 과잉 ⇒ still 0 (no stock conjured)",
                TestBuyableCountEventSoldOutImmune, v => passed += v, e => failed += e);

            // §events phase-5 (교역 이벤트 Soar/Slump/Shortage/Glut) — the catch-up occurrence/retention/type
            // pass + the mean-reversion band override + the impact 보정 + persist + the wire EventType. The
            // pass cases drive RunCatchupAsync with a SCRIPTED rng (mirror of the go fakeEventRng idea — the
            // catch-up's rng is constructor-injectable, so the pass is controlled at that seam).
            await Run("(64) Event_OccurrenceAndType_AndBandOverride: scripted occurrence ⇒ Soar + 시세 forced into band",
                TestEventOccurrenceAndBandOverride, v => passed += v, e => failed += e);
            await Run("(65) Event_RetentionDelete: an active event fails the retention dice ⇒ cleared",
                TestEventRetentionDelete, v => passed += v, e => failed += e);
            await Run("(66) Event_RetentionKeep: an active event passes the retention dice ⇒ kept",
                TestEventRetentionKeep, v => passed += v, e => failed += e);
            await Run("(67) Event_Impact_ShortageSkip_GlutMult_InMarketUnchanged: 비시장 매도 보정 + in-market unchanged",
                TestEventImpactBoost, v => passed += v, e => failed += e);
            await Run("(68) Event_PersistRoundTrip: a stored event survives a real DB reopen",
                TestEventPersistRoundTrip, v => passed += v, e => failed += e);
            await Run("(69) Event_ComputePortGoods_CarriesEventType: port_status surfaces each goods' EventType",
                TestEventComputePortGoodsCarriesEventType, v => passed += v, e => failed += e);

            // §invest + PortLevel exp-decay phase-6 (LocalBackendTradeEconomy.Invest + the decay catch-up).
            // Invest gain → level → accum, the exp/accum clamps, the time-decay (drops level, settlement
            // excluded), and the commerce+accum redis-table persistence round-trip.
            await Run("(70) Invest_GainRaisesExpLevelAccum: goldCount → exp/level up + accum recorded",
                TestInvestGainRaisesExpLevelAccum, v => passed += v, e => failed += e);
            await Run("(71) Invest_ExpCap_AccumHardCap: huge invest clamps exp to MaxCommerceExp + accum to hardCap",
                TestInvestExpCapAccumHardCap, v => passed += v, e => failed += e);
            await Run("(72) PortLevelExpDecay_DropsLevel_SettlementExcluded: decay lowers exp/level; port 1 untouched",
                TestPortLevelExpDecayDropsLevelSettlementExcluded, v => passed += v, e => failed += e);
            await Run("(73) InvestCommerceAccum_PersistRoundTrip: invested commerce + accum survive a real DB reopen",
                TestInvestCommerceAccumPersistRoundTrip, v => passed += v, e => failed += e);
            await Run("(74) Invest_GoldCountZeroOrNegative_NoOp: goldCount <= 0 leaves commerce + accum unchanged",
                TestInvestGoldCountZeroOrNegativeNoOp, v => passed += v, e => failed += e);
            await Run("(75) Invest_PerPortIndependent_Accumulates: per-port keying + same-port accumulation",
                TestInvestPerPortIndependentAndAccumulates, v => passed += v, e => failed += e);

            // §town/invest route (LocalTownBackend — the gold-consuming commerce investment authority).
            await Run("(76) TownInvest_Happy: in-band invest charges gold exactly → exp/level/accum + ItemDiff",
                TestTownInvestHappy, v => passed += v, e => failed += e);
            await Run("(77) TownInvest_BelowMin: investValue < per-action min → TownInvestBelowMin, gold uncharged",
                TestTownInvestBelowMin, v => passed += v, e => failed += e);
            await Run("(78) TownInvest_AboveMax: investValue > per-action max → TownInvestAboveMax, gold uncharged",
                TestTownInvestAboveMax, v => passed += v, e => failed += e);
            await Run("(79) TownInvest_InsufficientGold: in-band but gold short → InsufficientItem, gold uncharged",
                TestTownInvestInsufficientGold, v => passed += v, e => failed += e);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            string summary = $"=== LocalTrade 테스트 완료: {passed} passed, {failed} failed ===";
            Debug.Log(summary);
            PlayerPrefs.SetString(ResultKey, $"{passed} passed, {failed} failed");
            PlayerPrefs.Save();
        }

        private static async UniTask Run(string name, Func<UniTask> body,
            Action<int> onPass, Action<int> onFail)
        {
            try
            {
                await body();
                onPass(1);
                Debug.Log("✓ " + name);
            }
            catch (Exception e)
            {
                onFail(1);
                Debug.LogError("✗ " + name + " → " + e.Message + "\n" + e.StackTrace);
            }
        }

        // =====================================================================
        // port_status cases
        // =====================================================================

        // (1) port_status happy: a known port → IsSuccess, a non-empty Goods list, and each
        // PortGoods carries the per-(port, goods) economy values: Percent == 100 (phase-1 default) and
        // BuyableCount == the economy seam's buyableCount (STOCK − bought; for a fresh save = the port's
        // stock). The chosen port sells at least the resolved tradable goods. Asserts against the economy
        // seam (not a hardcoded value) so the per-port Market modifiers + the commerce-scaled stock are
        // covered.
        private static async UniTask TestPortStatusHappy()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();

            TradeCtx ctx = await BuildTradeBackend(backend);
            NetworkResponse<TradePortStatus> resp =
                await ctx.Trade.GetPortStatusAsync(new PortNo(tradePortNo));
            if (!resp.IsSuccess)
            {
                throw new Exception(
                    $"port_status happy rejected, Code={CodeOfPortStatus(resp)}");
            }
            if (resp.Data == null || resp.Data.Goods == null || resp.Data.Goods.Count == 0)
            {
                throw new Exception("port_status happy: Goods list is null/empty");
            }

            // The resolved goods must appear.
            PortGoods pg = FindGoods(resp.Data.Goods, tradeGoodsNo);
            if (pg == null)
            {
                throw new Exception(
                    $"port_status Goods has no entry for the resolved goods {tradeGoodsNo}");
            }
            // Every goods entry carries RAW INPUTS ONLY now (locked design — the server no longer sends
            // computed prices): Percent matches the economy seam's 시세, BuyableCount matches the economy
            // seam's phase-3 buyableCount (STOCK − bought this window; for a fresh save nothing is bought,
            // so it is the port's stock — base 100 × lv1 ⇒ 100 for the default CMS data, but asserted
            // against the seam, NOT a hardcoded 100, so it stays correct if CMS changes). There are no
            // BuyPrice/SellPrice fields on PortGoods anymore — the client computes prices from CMS +
            // Percent + the response's TaxPermille. The TaxPermille on the response is the per-port tariff
            // (0 == untaxed with an empty tax model in phase-1).
            foreach (PortGoods g in resp.Data.Goods)
            {
                int goodsNo = (int)g.GoodsNo.Value;
                int wantPercent = ExpectedPercent(tradePortNo, goodsNo);
                if (g.Percent != wantPercent)
                {
                    throw new Exception(
                        $"PortGoods {goodsNo} Percent={g.Percent}, want {wantPercent}");
                }
                // Nothing bought on a fresh save (reset 0 ⇒ window logic is now-independent), so the
                // value is deterministic regardless of the exact NowSec the response sampled.
                int wantBuyable = ctx.Economy.GetBuyableCount(
                    new PortNo(tradePortNo), g.GoodsNo, LocalTradeBoughtModel.NowSec());
                if (g.BuyableCount != wantBuyable)
                {
                    throw new Exception(
                        $"PortGoods {goodsNo} BuyableCount={g.BuyableCount}, want {wantBuyable}");
                }
            }
            if (resp.Data.TaxPermille != ExpectedTaxPermille(tradePortNo))
            {
                throw new Exception(
                    $"port_status TaxPermille={resp.Data.TaxPermille}, want {ExpectedTaxPermille(tradePortNo)}");
            }
        }

        // (2) port_status unknown port → InvalidParam.
        private static async UniTask TestPortStatusUnknownPort()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();

            TradeCtx ctx = await BuildTradeBackend(backend);
            NetworkResponse<TradePortStatus> resp =
                await ctx.Trade.GetPortStatusAsync(new PortNo(UnknownPortNo()));
            if (resp.IsSuccess || CodeOfPortStatus(resp) != EErrorCode.InvalidParam)
            {
                throw new Exception(
                    $"port_status unknown port Code={CodeOfPortStatus(resp)}, want InvalidParam");
            }
        }

        // =====================================================================
        // buy cases
        // =====================================================================

        // (3) buy happy: seed gold >= price*count and an empty hold on the docked default fleet.
        // BuyAsync(port, goods, price=BasePrice, count) →
        //   - IsSuccess,
        //   - the gold itemModel/DB amount decreased by exactly price*count,
        //   - the published Fleet's cargo holds count of the goods with AverageCost == price,
        //   - an ItemDiffEvent with a NEGATIVE gold amount (== -price*count) was published.
        private static async UniTask TestBuyHappy()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const int count = 7;
            int total = ExpectedBuyTotal(tradePortNo, tradeGoodsNo, count); // TAX-INCLUDED total (req).
            int unitPrice = ExpectedBuyPrice(tradePortNo, tradeGoodsNo);     // PRE-TAX unit (AvgCost basis).
            long goldCost = total;
            long startGold = goldCost + 500; // comfortably above the cost.

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                SetItemAmountCost(raw, userId, GoldItemNo, startGold, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx, null); // docked, empty hold.
            }

            (TradeBuy buy, ItemDiffEvent diff) = await BuyCapturing(backend, total, count);

            // gold itemstore decreased by exactly the tax-included total (NOT × count again).
            long remaining = await ItemAmountFromDb(userId, GoldItemNo);
            if (remaining != startGold - goldCost)
            {
                throw new Exception(
                    $"after buy, gold amount={remaining}, want {startGold - goldCost}");
            }

            // The published Fleet cargo gained `count` of the goods at AverageCost == the PRE-TAX unit
            // buy price (a per-unit cost basis — NOT the tax-included total).
            FleetCargo slot = FindCargo(buy.Fleet, tradeGoodsItemNo);
            if (slot == null)
            {
                throw new Exception("buy: published Fleet has no cargo slot for the bought goods");
            }
            if (slot.Amount != count)
            {
                throw new Exception($"buy cargo slot Amount={slot.Amount}, want {count}");
            }
            if (slot.AverageCost != unitPrice)
            {
                throw new Exception(
                    $"buy cargo slot AverageCost={slot.AverageCost}, want {unitPrice} (the pre-tax unit buy price)");
            }

            // A NEGATIVE-gold ItemDiffEvent was published (the localbackend ItemDiff bridge).
            if (diff == null)
            {
                throw new Exception("buy: no ItemDiffEvent published for the gold debit");
            }
            Item gd = FindItem(new List<Item>(diff.Items), GoldItemNo);
            if (gd == null || (long)gd.Amount != -goldCost)
            {
                throw new Exception(
                    "buy ItemDiffEvent gold amount=" +
                    $"{(gd == null ? "missing" : ((long)gd.Amount).ToString())}, want {-goldCost}");
            }
        }

        // (4) buy reject: count <= 0 → InvalidParam.
        private static async UniTask TestBuyCountZero()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SetItemAmountCost(raw, userId, GoldItemNo, 10000, averageCost: 0);
            }
            TradeCtx ctx = await BuildTradeBackend(backend);
            NetworkResponse<TradeBuy> resp = await ctx.Trade.BuyAsync(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), tradeBasePrice, 0);
            AssertBuyReject(resp, EErrorCode.InvalidParam, "count<=0");
        }

        // (5) buy reject: a moving (not docked) fleet → PortTooFar.
        private static async UniTask TestBuyMovingFleet()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                SetItemAmountCost(raw, userId, GoldItemNo, 10000, averageCost: 0);
                MakeFleetMoving(raw, userId, fleetIdx);
            }
            // dock: false — keep the MakeFleetMoving pos!=target so the dock gate rejects (this IS the
            // moving-fleet PortTooFar test); a dock would overwrite the moving state.
            TradeCtx ctx = await BuildTradeBackend(backend, dock: false);
            NetworkResponse<TradeBuy> resp = await ctx.Trade.BuyAsync(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), tradeBasePrice, 1);
            AssertBuyReject(resp, EErrorCode.PortTooFar, "moving fleet");
        }

        // (6) buy reject: a tradable goods NOT sold at this port (not in the port's cms.Market) →
        // InvalidParam. Skipped (with a log) when every tradable goods is in this port's market.
        private static async UniTask TestBuyNotInMarket()
        {
            if (notInMarketGoodsNo == 0)
            {
                Debug.Log(
                    "[RunLocalTradeTests] not-in-market buy reject skipped " +
                    "(every tradable goods is sold at the chosen port)");
                return;
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SetItemAmountCost(raw, userId, GoldItemNo, 100000, averageCost: 0);
            }
            int price = new CmsProvider().GetGoods(new GoodsNo(notInMarketGoodsNo)).BasePrice;
            TradeCtx ctx = await BuildTradeBackend(backend);
            NetworkResponse<TradeBuy> resp = await ctx.Trade.BuyAsync(
                new PortNo(tradePortNo), new GoodsNo(notInMarketGoodsNo), price, 1);
            AssertBuyReject(resp, EErrorCode.InvalidParam, "goods not in market");
        }

        // (7) buy reject: a client price that disagrees with the economy price → TradePriceChanged.
        private static async UniTask TestBuyPriceMismatch()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SetItemAmountCost(raw, userId, GoldItemNo, 100000, averageCost: 0);
            }
            TradeCtx ctx = await BuildTradeBackend(backend);
            // Pass a total intentionally != the server BUY total.
            NetworkResponse<TradeBuy> resp = await ctx.Trade.BuyAsync(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo),
                ExpectedBuyTotal(tradePortNo, tradeGoodsNo, 1) + 1, 1);
            AssertBuyReject(resp, EErrorCode.TradePriceChanged, "price mismatch");
        }

        // (8) buy reject: total cargo + count > FleetCargoMax(100) → FleetCargoFull. Pre-fill the
        // hold to exactly the max so any positive buy overflows.
        private static async UniTask TestBuyCargoFull()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                SetItemAmountCost(raw, userId, GoldItemNo, 100000, averageCost: 0);
                // Hold == FleetCargoMax already (cost basis irrelevant to the capacity gate).
                SetFleetCargo(raw, userId, fleetIdx,
                    CargoJson(tradeGoodsItemNo, (int)FleetCargoMax, tradeBasePrice));
            }
            TradeCtx ctx = await BuildTradeBackend(backend);
            // Send the correct server buy TOTAL so the gate reached is the capacity gate (gate 9),
            // not the price gate (gate 8, which precedes it).
            NetworkResponse<TradeBuy> resp = await ctx.Trade.BuyAsync(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo),
                ExpectedBuyTotal(tradePortNo, tradeGoodsNo, 1), 1);
            AssertBuyReject(resp, EErrorCode.FleetCargoFull, "cargo would overflow");
        }

        // (9) buy reject: the gold stack holds < price*count → InsufficientItem.
        private static async UniTask TestBuyInsufficientGold()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const int count = 5;
            int total = ExpectedBuyTotal(tradePortNo, tradeGoodsNo, count);
            long goldCost = total;

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                // One short of the (tax-included) total so sufficiency fails — and send the matching
                // total so the gate reached is the gold gate (10), not the price gate (8).
                SetItemAmountCost(raw, userId, GoldItemNo, goldCost - 1, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx, null);
            }
            TradeCtx ctx = await BuildTradeBackend(backend);
            NetworkResponse<TradeBuy> resp = await ctx.Trade.BuyAsync(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), total, count);
            AssertBuyReject(resp, EErrorCode.InsufficientItem, "insufficient gold");
        }

        // =====================================================================
        // sell cases
        // =====================================================================

        // (10) sell happy: seed a cargo slot {goods, amount B, AverageCost Pc} on the docked fleet,
        // and a gold stack {amount G, average_cost 0}. SellAsync(price=BasePrice, count N) →
        //   - IsSuccess,
        //   - cargo decremented by N (the slot dropped entirely when sold to 0),
        //   - gold amount increased by exactly price*N,
        //   - the gold stack's average_cost UNCHANGED (stays 0 — a sell never reblends currency),
        //   - a POSITIVE-gold ItemDiffEvent (== +price*N) was published.
        private static async UniTask TestSellHappy()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const int B = 9;   // cargo slot amount.
            const int N = 9;   // sell the whole slot → it drops at 0.
            const int Pc = 12; // the cargo slot's seeded AverageCost (cost basis).
            int total = ExpectedSellTotal(tradePortNo, tradeGoodsNo, N); // TAX-INCLUDED total (req + credit).
            long startGold = 100L;
            long credit = total;

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                SetItemAmountCost(raw, userId, GoldItemNo, startGold, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx, CargoJson(tradeGoodsItemNo, B, Pc));
            }

            (TradeSell sell, ItemDiffEvent diff) = await SellCapturing(backend, total, N);

            // The cargo slot is gone (sold the full amount → slot dropped at 0).
            if (FindCargo(sell.Fleet, tradeGoodsItemNo) != null)
            {
                throw new Exception("sell: cargo slot still present after selling the full amount");
            }
            long leftover = await CargoAmountFromDb(userId, FirstFleetIdxFromDb(userId), tradeGoodsItemNo);
            if (leftover != 0)
            {
                throw new Exception($"sell: persisted cargo leftover={leftover}, want 0");
            }

            // gold amount increased by exactly price*N.
            long gold = await ItemAmountFromDb(userId, GoldItemNo);
            if (gold != startGold + credit)
            {
                throw new Exception($"after sell, gold amount={gold}, want {startGold + credit}");
            }

            // gold average_cost UNCHANGED (a sell credits amount only — currency keeps cost 0).
            int goldCost = await ItemAverageCostFromDb(userId, GoldItemNo);
            if (goldCost != 0)
            {
                throw new Exception(
                    $"after sell, gold average_cost={goldCost}, want 0 (a sell must not reblend gold)");
            }

            // A POSITIVE-gold ItemDiffEvent was published.
            if (diff == null)
            {
                throw new Exception("sell: no ItemDiffEvent published for the gold credit");
            }
            Item gd = FindItem(new List<Item>(diff.Items), GoldItemNo);
            if (gd == null || (long)gd.Amount != credit)
            {
                throw new Exception(
                    "sell ItemDiffEvent gold amount=" +
                    $"{(gd == null ? "missing" : ((long)gd.Amount).ToString())}, want {credit}");
            }
        }

        // (11) sell reject: the fleet holds no/short cargo of the goods → TradeNoCargo. Seed a slot
        // holding fewer than the sell count.
        private static async UniTask TestSellNoCargo()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                // Slot holds only 2, but we sell 5 → short.
                SetFleetCargo(raw, userId, fleetIdx, CargoJson(tradeGoodsItemNo, 2, tradeBasePrice));
            }
            TradeCtx ctx = await BuildTradeBackend(backend);
            NetworkResponse<TradeSell> resp = await ctx.Trade.SellAsync(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), tradeBasePrice, 5);
            AssertSellReject(resp, EErrorCode.TradeNoCargo, "no/short cargo");
        }

        // (12) sell reject: a client price that disagrees with the economy price → TradePriceChanged.
        // The cargo gate (7) precedes the price gate (8), so seed a sufficient slot first.
        private static async UniTask TestSellPriceMismatch()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                SetFleetCargo(raw, userId, fleetIdx, CargoJson(tradeGoodsItemNo, 10, tradeBasePrice));
            }
            TradeCtx ctx = await BuildTradeBackend(backend);
            NetworkResponse<TradeSell> resp = await ctx.Trade.SellAsync(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo),
                ExpectedSellTotal(tradePortNo, tradeGoodsNo, 3) + 1, 3);
            AssertSellReject(resp, EErrorCode.TradePriceChanged, "price mismatch");
        }

        // =====================================================================
        // buy cases — added coverage
        // =====================================================================

        // (13) buy BLEND into an EXISTING slot: pre-seed the docked fleet's hold with
        // {goods, amount=A, AverageCost=Pa}, then buy count=C at the economy price (BasePrice).
        // The resulting slot must hold A+C units AND its AverageCost must equal the weighted
        // blend CargoCostBlend.Blend(A, Pa, C, BasePrice) — the core economy-math path the
        // fresh-slot happy test (3) does NOT cover (it only sees a brand-new slot whose
        // AverageCost trivially == price). Asserts the published slot AND (via re-load) the
        // persisted cargo, plus the gold debit and the negative-gold ItemDiff.
        private static async UniTask TestBuyBlendExistingSlot()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const int A = 6;    // pre-seeded cargo amount.
            const int Pa = 30;  // pre-seeded cargo AverageCost (distinct from BasePrice so the blend moves).
            const int C = 4;    // units to buy.
            int unitPrice = ExpectedBuyPrice(tradePortNo, tradeGoodsNo);     // PRE-TAX unit (blend basis).
            int total = ExpectedBuyTotal(tradePortNo, tradeGoodsNo, C);      // TAX-INCLUDED total (req + cost).
            long goldCost = total;
            long startGold = goldCost + 1000;

            // The expected blended cost, computed the SAME way the backend does (CargoCostBlend.Blend
            // with int64 intermediates + truncating division) over the PRE-TAX UNIT price — NOT the total.
            int expectedBlend = CargoCostBlend.Blend(A, Pa, C, unitPrice);

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                SetItemAmountCost(raw, userId, GoldItemNo, startGold, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx, CargoJson(tradeGoodsItemNo, A, Pa));
            }

            (TradeBuy buy, ItemDiffEvent diff) = await BuyCapturing(backend, total, C);

            // The published slot blends amount and cost.
            FleetCargo slot = FindCargo(buy.Fleet, tradeGoodsItemNo);
            if (slot == null)
            {
                throw new Exception("blend buy: published Fleet has no cargo slot for the goods");
            }
            if (slot.Amount != A + C)
            {
                throw new Exception($"blend buy slot Amount={slot.Amount}, want {A + C}");
            }
            if (slot.AverageCost != expectedBlend)
            {
                throw new Exception(
                    $"blend buy slot AverageCost={slot.AverageCost}, want CargoCostBlend.Blend(" +
                    $"{A},{Pa},{C},{unitPrice})={expectedBlend}");
            }

            // The persisted cargo agrees (amount re-read from the fleets.cargo column).
            long persistedAmount =
                await CargoAmountFromDb(userId, FirstFleetIdxFromDb(userId), tradeGoodsItemNo);
            if (persistedAmount != A + C)
            {
                throw new Exception($"blend buy persisted Amount={persistedAmount}, want {A + C}");
            }

            // gold debited by exactly price*C, and a negative-gold ItemDiff was published.
            long remaining = await ItemAmountFromDb(userId, GoldItemNo);
            if (remaining != startGold - goldCost)
            {
                throw new Exception(
                    $"blend buy gold amount={remaining}, want {startGold - goldCost}");
            }
            Item gd = diff == null ? null : FindItem(new List<Item>(diff.Items), GoldItemNo);
            if (gd == null || (long)gd.Amount != -goldCost)
            {
                throw new Exception(
                    "blend buy ItemDiffEvent gold amount=" +
                    $"{(gd == null ? "missing" : ((long)gd.Amount).ToString())}, want {-goldCost}");
            }
        }

        // (14) buy NO-INVENTORY-LEAK: after a happy buy, the bought goods ride the fleet cargo
        // ONLY — the goods' backing ItemNo must NOT appear (or gain amount) in the itemstore
        // (items table). Mirrors go TestTradeBuyHappy's "goods leaked into inventory" assertion:
        // a cargo buy never touches the itemstore except to debit gold.
        private static async UniTask TestBuyNoInventoryLeak()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const int count = 5;
            int total = ExpectedBuyTotal(tradePortNo, tradeGoodsNo, count);
            long startGold = (long)total + 1000;

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                SetItemAmountCost(raw, userId, GoldItemNo, startGold, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx, null); // docked, empty hold.
            }

            // The itemstore holding of the goods' backing ItemNo BEFORE the buy (normally 0).
            long goodsItemBefore = await ItemAmountFromDb(userId, tradeGoodsItemNo);

            (TradeBuy buy, _) = await BuyCapturing(backend, total, count);

            // The goods landed in cargo (sanity — same as the happy path).
            FleetCargo slot = FindCargo(buy.Fleet, tradeGoodsItemNo);
            if (slot == null || slot.Amount != count)
            {
                throw new Exception(
                    $"no-leak buy: cargo slot Amount={(slot == null ? "missing" : slot.Amount.ToString())}, want {count}");
            }

            // The itemstore amount of the goods' ItemNo is UNCHANGED (no leak into inventory).
            long goodsItemAfter = await ItemAmountFromDb(userId, tradeGoodsItemNo);
            if (goodsItemAfter != goodsItemBefore)
            {
                throw new Exception(
                    $"no-leak buy: goods ItemNo {tradeGoodsItemNo} leaked into itemstore " +
                    $"(before {goodsItemBefore}, after {goodsItemAfter}) — must ride cargo only");
            }
        }

        // (15) buy cargo-full BOUNDARY (mirror of go TestTradeBuyCargoFull): the capacity gate is
        // total+count > FleetCargoMax(100), so hold==99 + buy 1 (→100) SUCCEEDS at the boundary,
        // and hold==100 + buy 1 (→101) is rejected FleetCargoFull. Existing case (8) only covers
        // the at-cap reject; this exercises the exact 99→100 ok / 100→101 reject boundary.
        private static async UniTask TestBuyCargoFullBoundary()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            int unitPrice = ExpectedBuyPrice(tradePortNo, tradeGoodsNo);       // seed cost basis.
            int total1 = ExpectedBuyTotal(tradePortNo, tradeGoodsNo, 1);       // single-unit req total.

            // --- 99 + 1 == 100: the boundary buy SUCCEEDS. ---
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                SetItemAmountCost(raw, userId, GoldItemNo, 1000000, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx,
                    CargoJson(tradeGoodsItemNo, (int)FleetCargoMax - 1, unitPrice)); // hold == 99.
            }
            (TradeBuy buy, _) = await BuyCapturing(backend, total1, 1);
            FleetCargo slot = FindCargo(buy.Fleet, tradeGoodsItemNo);
            if (slot == null || slot.Amount != FleetCargoMax)
            {
                throw new Exception(
                    $"boundary 99+1: slot Amount={(slot == null ? "missing" : slot.Amount.ToString())}, " +
                    $"want {FleetCargoMax}");
            }

            // --- 100 + 1 == 101: one more unit OVERFLOWS → reject (cargo already at the cap). ---
            TradeCtx ctx = await BuildTradeBackend(backend);
            NetworkResponse<TradeBuy> resp = await ctx.Trade.BuyAsync(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), total1, 1);
            AssertBuyReject(resp, EErrorCode.FleetCargoFull, "cargo-full boundary 100+1");

            // The rejected buy mutated nothing — the persisted hold is still exactly the cap.
            long persisted =
                await CargoAmountFromDb(userId, FirstFleetIdxFromDb(userId), tradeGoodsItemNo);
            if (persisted != FleetCargoMax)
            {
                throw new Exception(
                    $"boundary 100+1 reject mutated cargo: persisted={persisted}, want {FleetCargoMax}");
            }
        }

        // (16) buy FirstFleet nil → InvalidState (mirror of go buy gate 4). Delete the save's only
        // fleets row so the model's TryGetFirstEntry returns false; the backend then rejects
        // InvalidState (the localbackend-only "unseeded fleet store" guard). Deleting the row before
        // BuildTradeBackend loads the model is what makes the model load zero fleet entries.
        private static async UniTask TestBuyFirstFleetNil()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SetItemAmountCost(raw, userId, GoldItemNo, 100000, averageCost: 0);
                // Remove every fleet row so the fleet model loads empty → FirstFleet nil.
                raw.Execute("DELETE FROM fleets WHERE user_id = ?", userId);
            }
            TradeCtx ctx = await BuildTradeBackend(backend);
            NetworkResponse<TradeBuy> resp = await ctx.Trade.BuyAsync(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), tradeBasePrice, 1);
            AssertBuyReject(resp, EErrorCode.InvalidState, "FirstFleet nil");
        }

        // (17) buy reject: an unknown goods (a GoodsNo not in CMS) → InvalidParam (go buy gate 3,
        // the goods half — case 2 covers the unknown-port half). cms.GetGoods returns null, so the
        // cms gate rejects before any fleet/market work.
        private static async UniTask TestBuyUnknownGoods()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SetItemAmountCost(raw, userId, GoldItemNo, 100000, averageCost: 0);
            }
            TradeCtx ctx = await BuildTradeBackend(backend);
            NetworkResponse<TradeBuy> resp = await ctx.Trade.BuyAsync(
                new PortNo(tradePortNo), new GoodsNo(UnknownGoodsNo()), tradeBasePrice, 1);
            AssertBuyReject(resp, EErrorCode.InvalidParam, "unknown goods");
        }

        // (18) buy reject: the NON-TRADABLE market arm of the market gate (go buy gate 6:
        // !goods.IsTradable || the port's cms.Market does not sell goods.ItemNo). Case (6) covers the
        // not-in-Market arm with a tradable goods sold elsewhere; this covers the !IsTradable arm — a
        // goods that IS in this port's market but whose IsTradable==false. Skipped (with a log)
        // when CMS has no non-tradable goods backed by an ItemNo in the chosen port's market.
        private static async UniTask TestBuyNotTradable()
        {
            if (notTradableGoodsNo == 0)
            {
                Debug.Log(
                    "[RunLocalTradeTests] not-tradable buy reject skipped " +
                    "(no non-tradable goods whose ItemNo is in the chosen port's market)");
                return;
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SetItemAmountCost(raw, userId, GoldItemNo, 100000, averageCost: 0);
            }
            // The economy price for a non-tradable goods is still its BasePrice; pass it so the
            // reject is unambiguously the IsTradable gate, not a price mismatch.
            int price = new CmsProvider().GetGoods(new GoodsNo(notTradableGoodsNo)).BasePrice;
            TradeCtx ctx = await BuildTradeBackend(backend);
            NetworkResponse<TradeBuy> resp = await ctx.Trade.BuyAsync(
                new PortNo(tradePortNo), new GoodsNo(notTradableGoodsNo), price, 1);
            AssertBuyReject(resp, EErrorCode.InvalidParam, "not-tradable goods");
        }

        // =====================================================================
        // sell cases — added coverage
        // =====================================================================

        // (19) sell PARTIAL: seed a cargo slot {goods, amount=B, AverageCost=Pc} and sell N < B at
        // BasePrice. The slot must REMAIN with Amount == B−N AND its AverageCost UNCHANGED == Pc (a
        // sale never reblends the remaining units' cost basis — go DecrementCargo parity). Gold is
        // credited price*N. Existing case (10) only sells the WHOLE slot (drops at 0); this covers
        // the surviving-remainder cost-preservation path.
        private static async UniTask TestSellPartial()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const int B = 10;  // cargo slot amount.
            const int N = 4;   // sell partial → 6 left.
            const int Pc = 17; // the slot's seeded AverageCost (cost basis to preserve).
            int total = ExpectedSellTotal(tradePortNo, tradeGoodsNo, N);
            long startGold = 100L;
            long credit = total;

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                SetItemAmountCost(raw, userId, GoldItemNo, startGold, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx, CargoJson(tradeGoodsItemNo, B, Pc));
            }

            (TradeSell sell, ItemDiffEvent diff) = await SellCapturing(backend, total, N);

            // The slot REMAINS with the reduced amount and the SAME cost basis.
            FleetCargo slot = FindCargo(sell.Fleet, tradeGoodsItemNo);
            if (slot == null)
            {
                throw new Exception("sell partial: slot gone after a partial sale");
            }
            if (slot.Amount != B - N)
            {
                throw new Exception($"sell partial slot Amount={slot.Amount}, want {B - N}");
            }
            if (slot.AverageCost != Pc)
            {
                throw new Exception(
                    $"sell partial slot AverageCost={slot.AverageCost}, want {Pc} (a sale must not reblend)");
            }

            // Persisted leftover matches.
            long leftover =
                await CargoAmountFromDb(userId, FirstFleetIdxFromDb(userId), tradeGoodsItemNo);
            if (leftover != B - N)
            {
                throw new Exception($"sell partial persisted leftover={leftover}, want {B - N}");
            }

            // gold credited by exactly price*N, and a positive-gold ItemDiff was published.
            long gold = await ItemAmountFromDb(userId, GoldItemNo);
            if (gold != startGold + credit)
            {
                throw new Exception($"sell partial gold amount={gold}, want {startGold + credit}");
            }
            Item gd = diff == null ? null : FindItem(new List<Item>(diff.Items), GoldItemNo);
            if (gd == null || (long)gd.Amount != credit)
            {
                throw new Exception(
                    "sell partial ItemDiffEvent gold amount=" +
                    $"{(gd == null ? "missing" : ((long)gd.Amount).ToString())}, want {credit}");
            }
        }

        // =====================================================================
        // port_status / cross-cutting — added coverage
        // =====================================================================

        // (20) port_status EMPTY market: a port whose market yields NO tradable goods returns
        // IsSuccess with an EMPTY Goods list — NOT an error (mirror of go TestTradePortStatus's
        // empty-market arm). Resolved from CMS; log-skipped when every port has at least one
        // tradable goods.
        private static async UniTask TestPortStatusEmptyMarket()
        {
            int emptyPortNo = ResolveEmptyMarketPortNo();
            if (emptyPortNo == 0)
            {
                Debug.Log(
                    "[RunLocalTradeTests] empty-market port_status skipped " +
                    "(every CMS port has at least one tradable goods)");
                return;
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();

            TradeCtx ctx = await BuildTradeBackend(backend);
            NetworkResponse<TradePortStatus> resp =
                await ctx.Trade.GetPortStatusAsync(new PortNo(emptyPortNo));
            if (!resp.IsSuccess)
            {
                throw new Exception(
                    $"empty-market port_status rejected, Code={CodeOfPortStatus(resp)}, want IsSuccess");
            }
            if (resp.Data == null || resp.Data.Goods == null || resp.Data.Goods.Count != 0)
            {
                throw new Exception(
                    "empty-market port_status: Goods must be a present-but-empty list, got " +
                    $"{(resp.Data?.Goods == null ? "null" : resp.Data.Goods.Count.ToString())}");
            }
        }

        // (21) NO TrackDiff on trade (server parity): a cargo buy/sell credits/debits the hold, not
        // the inventory GetItem hook, so the localbackend emits NO TrackDiffEvent (LocalTradeBackend
        // header: "NO TrackDiff … server parity"). Run a happy buy AND a happy sell while subscribed to
        // TrackDiffEvent and assert NONE was published on either.
        private static async UniTask TestNoTrackDiffOnTrade()
        {
            // --- buy-happy: no TrackDiff. ---
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl buyBackend, long buyUserId) = await NewSaveAsync();

            const int buyCount = 3;
            int buyTotal = ExpectedBuyTotal(tradePortNo, tradeGoodsNo, buyCount);
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, buyUserId);
                SetItemAmountCost(raw, buyUserId, GoldItemNo, (long)buyTotal + 500, averageCost: 0);
                SetFleetCargo(raw, buyUserId, fleetIdx, null);
            }
            TradeCtx buyCtx = await BuildTradeBackend(buyBackend);
            int buyTrackDiffs = 0;
            Action<TrackDiffEvent> buyTrackHandler = _ => buyTrackDiffs++;
            buyCtx.Bus.Subscribe(buyTrackHandler);
            try
            {
                NetworkResponse<TradeBuy> buyResp = await buyCtx.Trade.BuyAsync(
                    new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), buyTotal, buyCount);
                if (!buyResp.IsSuccess)
                {
                    throw new Exception($"no-trackdiff buy failed, Code={CodeOfBuy(buyResp)}");
                }
            }
            finally
            {
                buyCtx.Bus.Unsubscribe(buyTrackHandler);
            }
            if (buyTrackDiffs != 0)
            {
                throw new Exception(
                    $"buy published {buyTrackDiffs} TrackDiffEvent(s); trade emits none (server parity)");
            }

            // --- sell-happy: no TrackDiff. ---
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl sellBackend, long sellUserId) = await NewSaveAsync();

            const int sellB = 5;
            const int sellN = 5;
            int sellUnit = ExpectedSellPrice(tradePortNo, tradeGoodsNo);          // seed cost basis.
            int sellTotal = ExpectedSellTotal(tradePortNo, tradeGoodsNo, sellN);  // req total.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, sellUserId);
                SetItemAmountCost(raw, sellUserId, GoldItemNo, 100, averageCost: 0);
                SetFleetCargo(raw, sellUserId, fleetIdx, CargoJson(tradeGoodsItemNo, sellB, sellUnit));
            }
            TradeCtx sellCtx = await BuildTradeBackend(sellBackend);
            int sellTrackDiffs = 0;
            Action<TrackDiffEvent> sellTrackHandler = _ => sellTrackDiffs++;
            sellCtx.Bus.Subscribe(sellTrackHandler);
            try
            {
                NetworkResponse<TradeSell> sellResp = await sellCtx.Trade.SellAsync(
                    new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), sellTotal, sellN);
                if (!sellResp.IsSuccess)
                {
                    throw new Exception($"no-trackdiff sell failed, Code={CodeOfSell(sellResp)}");
                }
            }
            finally
            {
                sellCtx.Bus.Unsubscribe(sellTrackHandler);
            }
            if (sellTrackDiffs != 0)
            {
                throw new Exception(
                    $"sell published {sellTrackDiffs} TrackDiffEvent(s); trade emits none (server parity)");
            }
        }

        // (39) LocalTrade_PortStatus_IncludesCargoGoods: the localbackend twin of go's
        // TestComputePortGoods_IncludesCargoGoods. port_status returns the UNION of the port's market
        // goods AND the first fleet's cargo goods (sell is not port-restricted), so:
        //   - a tradable goods held in cargo but NOT in the docked port's market MUST appear in the 시세
        //     list (with its 시세 percent), so the client can price a SELL of it; and
        //   - a goods in BOTH the market and the cargo appears EXACTLY ONCE (dedup by goods_no).
        // Seeds the out-of-market goods into the docked FirstFleet's cargo, then asserts port_status.
        // Skipped (logged) when CMS has no out-of-market tradable goods (the cargo-only arm is then
        // untestable); the dedup arm still runs (the resolved goods is in both market and cargo).
        private static async UniTask TestPortStatusIncludesCargoGoods()
        {
            // --- cargo-only goods appears (not in this port's market). ---
            if (notInMarketGoodsNo != 0)
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
                (LocalBackendImpl backend, long userId) = await NewSaveAsync();

                int awayItemNo = new CmsProvider().GetGoods(new GoodsNo(notInMarketGoodsNo)).ItemNo;
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    int fleetIdx = FirstFleetIdx(raw, userId);
                    SetFleetCargo(raw, userId, fleetIdx, CargoJson(awayItemNo, 5, 7));
                }
                TradeCtx ctx = await BuildTradeBackend(backend);
                NetworkResponse<TradePortStatus> resp =
                    await ctx.Trade.GetPortStatusAsync(new PortNo(tradePortNo));
                if (!resp.IsSuccess || resp.Data?.Goods == null)
                {
                    throw new Exception(
                        $"cargo-union port_status rejected, Code={CodeOfPortStatus(resp)}");
                }
                // The cargo-only goods must be present, carrying its 시세 percent (the whole point — the
                // client gets the real 시세 for a goods it can SELL but this port does not stock).
                PortGoods cargoPg = FindGoods(resp.Data.Goods, notInMarketGoodsNo);
                if (cargoPg == null)
                {
                    throw new Exception(
                        $"cargo-union: out-of-market cargo goods {notInMarketGoodsNo} missing from " +
                        "port_status (it must be unioned in so a sell can be priced)");
                }
                if (cargoPg.Percent != ExpectedPercent(tradePortNo, notInMarketGoodsNo))
                {
                    throw new Exception(
                        $"cargo-union: cargo goods Percent={cargoPg.Percent}, " +
                        $"want {ExpectedPercent(tradePortNo, notInMarketGoodsNo)}");
                }
            }
            else
            {
                Debug.Log(
                    "[RunLocalTradeTests] cargo-only-goods arm skipped " +
                    "(every tradable goods is sold at the chosen port)");
            }

            // --- a goods in BOTH the market and the cargo appears EXACTLY ONCE (dedup). The resolved
            // goods is in tradePortNo's market by construction; hold it in cargo too. ---
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend2, long userId2) = await NewSaveAsync();
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId2);
                SetFleetCargo(raw, userId2, fleetIdx, CargoJson(tradeGoodsItemNo, 3, 9));
            }
            TradeCtx ctx2 = await BuildTradeBackend(backend2);
            NetworkResponse<TradePortStatus> resp2 =
                await ctx2.Trade.GetPortStatusAsync(new PortNo(tradePortNo));
            if (!resp2.IsSuccess || resp2.Data?.Goods == null)
            {
                throw new Exception($"dedup port_status rejected, Code={CodeOfPortStatus(resp2)}");
            }
            int count = 0;
            foreach (PortGoods g in resp2.Data.Goods)
            {
                if ((int)g.GoodsNo.Value == tradeGoodsNo)
                {
                    count++;
                }
            }
            if (count != 1)
            {
                throw new Exception(
                    $"cargo-union dedup: goods {tradeGoodsNo} (in both market+cargo) appears " +
                    $"{count} times, want 1");
            }
        }

        // =====================================================================
        // §cms-parity: positional SellPricePercents width (mirror of go testTradeCms)
        // =====================================================================

        // (40) TestSellPricePercentsPositionalWidth — the C# mirror of go cms_test.go's testTradeCms
        // on REAL CMS data. Sell pricing reads Port.SellPricePercents[GoodsIndexByNo[goodsNo]], where
        // the index is the goods' POSITIONAL slot. CmsEx.GoodsIndexByNo is built by enumerating
        // CmsManager.GetAllGoodsRows() with idx++ on EVERY slot (nil rows keep their slot), the mirror
        // of go ranging cms.GoodsArr. So a port's SellPricePercents row must be a per-(port,goods)
        // matrix row of width == the goods-table length (go's len(GoodsArr)) — or empty (a non-trade
        // port). A loader order/length divergence between the two CMS runtimes would silently shift
        // every slot and mis-price every client sell; this asserts the invariant the go test guards.
        // No DB — pure CMS (CmsManager.Initialize() already ran in RunAllTestsAsync). Synchronous.
        private static UniTask TestSellPricePercentsPositionalWidth()
        {
            // The goods-table length INCLUDING nil slots — the count GoodsIndexByNo's idx++ walks over
            // and the C# mirror of go's len(cms.GoodsArr). Must use the same enumeration the ex-map is
            // built from (CmsManager.GetAllGoodsRows()), counting every slot, nil or not.
            int goodsCount = 0;
            foreach (CmsGoodsRow _ in CmsManager.GetAllGoodsRows())
            {
                goodsCount++;
            }
            if (goodsCount == 0)
            {
                throw new Exception("GetAllGoodsRows() is empty — trade requires at least one goods row");
            }

            // Every port's SellPricePercents must be empty (non-trade port) or exactly the goods count
            // — otherwise index i no longer maps to goods slot i and sells mis-price.
            foreach (CmsPortRow port in CmsManager.GetAllPortRows())
            {
                if (port == null)
                {
                    continue;
                }
                int n = port.SellPricePercents == null ? 0 : port.SellPricePercents.Count;
                if (n != 0 && n != goodsCount)
                {
                    throw new Exception(
                        $"Port {port.No} ({port.Name}): SellPricePercents length {n} != goods count " +
                        $"{goodsCount} — it is a per-(port,goods) matrix row, so index i maps to goods " +
                        "slot i; it must be empty (non-trade port) or exactly the goods count");
                }
            }

            // Sanity: for a known tradable goods, GoodsIndexByNo equals its positional slot in the
            // SAME GetAllGoodsRows() enumeration — proving the ex-map matches the array position the
            // SellPricePercents matrix is indexed by (the resolved tradeGoodsNo is dense/non-nil).
            int expectedIdx = -1;
            int scan = 0;
            foreach (CmsGoodsRow row in CmsManager.GetAllGoodsRows())
            {
                if (row != null && row.No == tradeGoodsNo)
                {
                    expectedIdx = scan;
                    break;
                }
                scan++;
            }
            if (expectedIdx < 0)
            {
                throw new Exception(
                    $"resolved tradeGoodsNo {tradeGoodsNo} not found in GetAllGoodsRows() enumeration");
            }
            if (!CmsEx.GoodsIndexByNo.TryGetValue(tradeGoodsNo, out int mappedIdx))
            {
                throw new Exception(
                    $"GoodsIndexByNo has no entry for tradeGoodsNo {tradeGoodsNo}");
            }
            if (mappedIdx != expectedIdx)
            {
                throw new Exception(
                    $"GoodsIndexByNo[{tradeGoodsNo}]={mappedIdx} != positional slot {expectedIdx} — " +
                    "the ex-map and the goods-array position diverge, so SellPricePercents would mis-index");
            }

            return UniTask.CompletedTask;
        }

        // =====================================================================
        // §6.5 phase-1 price-system tests
        // =====================================================================

        // (22) LocalTrade_BuyPrice_Math: the economy BUY price for the resolved (port, goods) equals
        // ceil(BasePrice × percent × Market.BuyPricePercent / 10000) with LONG intermediates and
        // percent == 100 (phase-1). Computed independently here (from the CMS BasePrice +
        // BuyPricePercent) and compared to the seam — proving the seam's ceil + per-port modifier.
        private static UniTask TestBuyPriceMath()
        {
            var cms = new CmsProvider();
            int basePrice = cms.GetGoods(new GoodsNo(tradeGoodsNo)).BasePrice;
            int buyPricePercent = BuyPricePercentForResolved(cms);

            long num = (long)basePrice * 100 * buyPricePercent;
            int expected = (int)((num + 10000 - 1) / 10000); // ceil
            int actual = ExpectedBuyPrice(tradePortNo, tradeGoodsNo);
            if (actual != expected)
            {
                throw new Exception(
                    $"BuyPrice math: seam={actual}, hand-computed ceil({basePrice}*100*{buyPricePercent}/10000)={expected}");
            }
            return UniTask.CompletedTask;
        }

        // (23) LocalTrade_SellPrice_Math: the economy SELL price for the resolved (port, goods) equals
        // floor(BasePrice × percent × SellPricePercent / 10000), then × buyback (the resolved port IS
        // the goods' home/buying market, so the buyback applies). percent == 100. Computed
        // independently and compared to the seam — proving the floor + clamp + home-port buyback.
        private static UniTask TestSellPriceMath()
        {
            var cms = new CmsProvider();
            int basePrice = cms.GetGoods(new GoodsNo(tradeGoodsNo)).BasePrice;
            int sellPricePercent = SellPricePercentForResolved(cms);

            // The resolved goods is sold at tradePortNo (that is how it was resolved), so tradePortNo
            // IS its home/buying port → the buyback applies.
            long num = (long)basePrice * 100 * sellPricePercent;
            long denom = 10000L;
            num *= TradeLocalGoodsBuybackPermille.Value;
            denom *= 1000L;
            int expected = (int)(num / denom); // floor
            int actual = ExpectedSellPrice(tradePortNo, tradeGoodsNo);
            if (actual != expected)
            {
                throw new Exception(
                    $"SellPrice math: seam={actual}, hand-computed floor({basePrice}*100*{sellPricePercent}" +
                    $"*{TradeLocalGoodsBuybackPermille.Value}/(10000*1000))={expected}");
            }
            return UniTask.CompletedTask;
        }

        // (24) LocalTrade_BuyNotInMarket_Rejected: buying a tradable goods NOT in this port's market
        // → InvalidParam (mirror of go TestTradeBuy_NotInMarket_InvalidParam). Twin of case (6) under
        // the §6.5 name. Skipped (logged) when every tradable goods is sold at the chosen port.
        private static async UniTask TestBuyNotInMarketRejected()
        {
            if (notInMarketGoodsNo == 0)
            {
                Debug.Log("[RunLocalTradeTests] LocalTrade_BuyNotInMarket_Rejected skipped (no out-of-market goods)");
                return;
            }
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SetItemAmountCost(raw, userId, GoldItemNo, 100000, averageCost: 0);
            }
            int price = ExpectedBuyPrice(tradePortNo, notInMarketGoodsNo);
            TradeCtx ctx = await BuildTradeBackend(backend);
            NetworkResponse<TradeBuy> resp = await ctx.Trade.BuyAsync(
                new PortNo(tradePortNo), new GoodsNo(notInMarketGoodsNo), price, 1);
            AssertBuyReject(resp, EErrorCode.InvalidParam, "buy not in market");
        }

        // (25) LocalTrade_SellNotRestricted: selling a tradable goods that this port does NOT buy
        // (its item_no not in the port's market) SUCCEEDS — sell is NOT port-restricted (mirror of go
        // TestTradeSell_NotMarketRestricted). Seeds the out-of-market goods into the docked fleet's
        // cargo and sells it; the sell price for an away (non-home) port has NO buyback. Skipped
        // (logged) when no out-of-market tradable goods exists.
        private static async UniTask TestSellNotRestricted()
        {
            if (notInMarketGoodsNo == 0)
            {
                Debug.Log("[RunLocalTradeTests] LocalTrade_SellNotRestricted skipped (no out-of-market goods)");
                return;
            }
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            var cms = new CmsProvider();
            int awayItemNo = cms.GetGoods(new GoodsNo(notInMarketGoodsNo)).ItemNo;
            const int B = 6;
            const int N = 4;
            int sellTotal = ExpectedSellTotal(tradePortNo, notInMarketGoodsNo, N); // req + credit.
            long startGold = 50L;

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                SetItemAmountCost(raw, userId, GoldItemNo, startGold, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx, CargoJson(awayItemNo, B, 7));
            }
            TradeCtx ctx = await BuildTradeBackend(backend);
            NetworkResponse<TradeSell> resp = await ctx.Trade.SellAsync(
                new PortNo(tradePortNo), new GoodsNo(notInMarketGoodsNo), sellTotal, N);
            if (!resp.IsSuccess)
            {
                throw new Exception(
                    $"sell-not-restricted rejected, Code={CodeOfSell(resp)} (sell must NOT be port-restricted)");
            }
            long gold = await ItemAmountFromDb(userId, GoldItemNo);
            if (gold != startGold + sellTotal)
            {
                throw new Exception(
                    $"sell-not-restricted gold={gold}, want {startGold + sellTotal}");
            }
        }

        // (26) LocalTrade_BuyDrift_UsesBuyPrice: a buy whose req price == the displayed BUY price
        // SUCCEEDS; the same buy at the SELL price (when they differ) DRIFTS → TradePriceChanged.
        // Catches a proto field-swap (sending SellPrice as the buy drift price). Skipped (logged) when
        // buy == sell for the resolved goods (the swap would be undetectable — choose a clearer goods).
        private static async UniTask TestBuyDriftUsesBuyPrice()
        {
            // Compare the TAX-INCLUDED TOTALS for count 1 (the value the request now carries).
            int buyTotal = ExpectedBuyTotal(tradePortNo, tradeGoodsNo, 1);
            int sellTotal = ExpectedSellTotal(tradePortNo, tradeGoodsNo, 1);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                SetItemAmountCost(raw, userId, GoldItemNo, 1000000, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx, null);
            }

            // At the BUY total → success.
            TradeCtx okCtx = await BuildTradeBackend(backend);
            NetworkResponse<TradeBuy> ok = await okCtx.Trade.BuyAsync(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), buyTotal, 1);
            if (!ok.IsSuccess)
            {
                throw new Exception($"buy at BuyTotal rejected, Code={CodeOfBuy(ok)}");
            }

            // At the SELL total (when different) → drift. When buy == sell the swap is undetectable.
            if (buyTotal == sellTotal)
            {
                Debug.Log("[RunLocalTradeTests] BuyDrift sell-price arm skipped (BuyTotal == SellTotal)");
                return;
            }
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend2, long userId2) = await NewSaveAsync();
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId2);
                SetItemAmountCost(raw, userId2, GoldItemNo, 1000000, averageCost: 0);
                SetFleetCargo(raw, userId2, fleetIdx, null);
            }
            TradeCtx driftCtx = await BuildTradeBackend(backend2);
            NetworkResponse<TradeBuy> drift = await driftCtx.Trade.BuyAsync(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), sellTotal, 1);
            AssertBuyReject(drift, EErrorCode.TradePriceChanged, "buy at SellTotal drifts");
        }

        // (27) LocalTrade_SellDrift_UsesSellPrice: a sell whose req price == the displayed SELL price
        // SUCCEEDS; the same sell at the BUY price (when they differ) DRIFTS → TradePriceChanged. The
        // inverse of (26). Skipped (logged) when buy == sell.
        private static async UniTask TestSellDriftUsesSellPrice()
        {
            // Compare the TAX-INCLUDED TOTALS for count 1 (the value the request now carries).
            int buyTotal = ExpectedBuyTotal(tradePortNo, tradeGoodsNo, 1);
            int sellTotal = ExpectedSellTotal(tradePortNo, tradeGoodsNo, 1);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                SetItemAmountCost(raw, userId, GoldItemNo, 100, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx, CargoJson(tradeGoodsItemNo, 10, 5));
            }
            TradeCtx okCtx = await BuildTradeBackend(backend);
            NetworkResponse<TradeSell> ok = await okCtx.Trade.SellAsync(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), sellTotal, 1);
            if (!ok.IsSuccess)
            {
                throw new Exception($"sell at SellTotal rejected, Code={CodeOfSell(ok)}");
            }

            if (buyTotal == sellTotal)
            {
                Debug.Log("[RunLocalTradeTests] SellDrift buy-price arm skipped (BuyTotal == SellTotal)");
                return;
            }
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend2, long userId2) = await NewSaveAsync();
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId2);
                SetItemAmountCost(raw, userId2, GoldItemNo, 100, averageCost: 0);
                SetFleetCargo(raw, userId2, fleetIdx, CargoJson(tradeGoodsItemNo, 10, 5));
            }
            TradeCtx driftCtx = await BuildTradeBackend(backend2);
            NetworkResponse<TradeSell> drift = await driftCtx.Trade.SellAsync(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), buyTotal, 1);
            AssertSellReject(drift, EErrorCode.TradePriceChanged, "sell at BuyTotal drifts");
        }

        // (28) LocalTrade_PortStatus_MultiGoodsItem_FansOutAll: port_status fans one Market item out to
        // ALL its tradable goods (item→goods is 1:N). Finds a port + market item whose item_no maps to
        // ≥2 tradable goods (CmsItemRow.GoodsNoRows), then asserts port_status returns a PortGoods for
        // EVERY one of that item's tradable goods. Mirror of go TestComputePortGoods_MultiGoodsItem_
        // FansOutAll. Skipped (logged) when CMS has no multi-goods market item.
        private static async UniTask TestPortStatusMultiGoodsItemFansOutAll()
        {
            (int portNo, List<int> expectedGoodsNos) = ResolveMultiGoodsMarketItem();
            if (portNo == 0)
            {
                Debug.Log("[RunLocalTradeTests] MultiGoodsItem fan-out skipped (no market item with ≥2 tradable goods)");
                return;
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();
            TradeCtx ctx = await BuildTradeBackend(backend);
            NetworkResponse<TradePortStatus> resp = await ctx.Trade.GetPortStatusAsync(new PortNo(portNo));
            if (!resp.IsSuccess || resp.Data?.Goods == null)
            {
                throw new Exception($"multi-goods port_status rejected, Code={CodeOfPortStatus(resp)}");
            }

            foreach (int goodsNo in expectedGoodsNos)
            {
                if (FindGoods(resp.Data.Goods, goodsNo) == null)
                {
                    throw new Exception(
                        $"multi-goods fan-out: port_status missing goods {goodsNo} (one item's goods must ALL appear)");
                }
            }
        }

        // (29) LocalTrade_ParityFixture: reproduce EVERY row of the SHARED committed go fixture
        // (go/lobbyd/genv/testdata/trade_price_parity.json) from its input columns using the SAME
        // integer ceil/floor + buyback math the seam uses, and assert it equals the fixture's
        // hand-computed expectBuy/expectSell. Reading the SAME file go's TestTradePriceParityFixture
        // reads is what proves go↔localbackend numeric parity (the int64/long intermediates survive
        // the NearInt32Overflow row). The fixture's expected columns are NEVER emitted by either
        // impl — both must independently reproduce them.
        private static UniTask TestParityFixture()
        {
            string path = ParityFixturePath();
            if (!System.IO.File.Exists(path))
            {
                throw new Exception($"parity fixture not found at repo-rel path: {path}");
            }
            string json = System.IO.File.ReadAllText(path);
            ParityFixtureFile file = Newtonsoft.Json.JsonConvert.DeserializeObject<ParityFixtureFile>(json);
            if (file?.fixtures == null || file.fixtures.Count == 0)
            {
                throw new Exception("parity fixture deserialized empty");
            }

            foreach (ParityFixtureRow row in file.fixtures)
            {
                // The fixture's customsFactorPermille MUST equal the production const (the go test
                // asserts the same invariant) — a const change must not silently invalidate the fixture.
                if (row.customsFactorPermille != TradeSellCustomsValueFactorPermille.Value)
                {
                    throw new Exception(
                        $"parity {row.name}: customsFactorPermille={row.customsFactorPermille}, " +
                        $"want cms.TradeSellCustomsValueFactorPermille {TradeSellCustomsValueFactorPermille.Value} — fixture stale");
                }
                if (row.buybackPermille != TradeLocalGoodsBuybackPermille.Value)
                {
                    throw new Exception(
                        $"parity {row.name}: buybackPermille={row.buybackPermille}, " +
                        $"want cms.TradeLocalGoodsBuybackPermille {TradeLocalGoodsBuybackPermille.Value} — fixture stale");
                }

                // Reproduce ALL FOUR expect columns through the SHARED C# formula
                // (FS1.Backend.TradePriceCalculator) — the SAME class the UI + LocalBackendTradeEconomy
                // use — so a parity break here means the one formula drifted from go.

                // PRE-TAX unit helpers (display, count-agnostic, NO tax).
                int gotBuyUnit = TradePriceCalculator.BuyUnitPreTax(
                    row.basePrice, row.percent, row.buyPricePercent);
                if (gotBuyUnit != row.expectBuyUnitPreTax)
                {
                    throw new Exception(
                        $"parity {row.name}: buyUnitPreTax={gotBuyUnit}, want {row.expectBuyUnitPreTax}");
                }
                int gotSellUnit = TradePriceCalculator.SellUnitPreTax(
                    row.basePrice, row.percent, row.sellPricePercent, row.isHome, row.buybackPermille);
                if (gotSellUnit != row.expectSellUnitPreTax)
                {
                    throw new Exception(
                        $"parity {row.name}: sellUnitPreTax={gotSellUnit}, want {row.expectSellUnitPreTax}");
                }

                // TAX-INCLUDED totals for `count` — quantity INSIDE the pre-tax rounding, tax once on
                // the total. The NearInt32Overflow row proves the long intermediates.
                int gotBuyTotal = TradePriceCalculator.BuyTotal(
                    row.basePrice, row.percent, row.buyPricePercent, row.taxPermille, row.count);
                if (gotBuyTotal != row.expectBuyTotal)
                {
                    throw new Exception(
                        $"parity {row.name}: buyTotal(count={row.count})={gotBuyTotal}, want {row.expectBuyTotal}");
                }
                int gotSellTotal = TradePriceCalculator.SellTotal(
                    row.basePrice, row.percent, row.sellPricePercent, row.isHome, row.buybackPermille,
                    row.customsFactorPermille, row.taxPermille, row.count);
                if (gotSellTotal != row.expectSellTotal)
                {
                    throw new Exception(
                        $"parity {row.name}: sellTotal(count={row.count})={gotSellTotal}, want {row.expectSellTotal}");
                }
            }
            return UniTask.CompletedTask;
        }

        // (30) LocalTrade_PricePercentPersist_RoundTrip: write a non-100 시세 percent through the redis-table
        // persistence (write-through), DRAIN + RE-OPEN the DB (a real reopen, not in-process), reload
        // the 시세 model from the reopened DB, and assert the percent survives — AND assert the stored
        // redis.value JSON shape ({"<goodsNo>": <percent>}) so it cannot drift from go. Exercises the
        // frozen encoding contract in phase 1 (the localbackend twin of go's WriteThenRead round-trip).
        private static async UniTask TestPricePercentPersistRoundTrip()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const int writtenPercent = 137; // a distinctive non-100 value.
            int portNo = tradePortNo;
            int goodsNo = tradeGoodsNo;

            // Write-through: mutate the in-memory model + persist the port's blob via the pricePercent DB.
            var pricePercentDb = new LocalTradePricePercentDatabase(backend);
            var writeModel = new LocalTradePricePercentModel();
            writeModel.LoadFrom(new List<TradePricePercentRow>(), backend.ActiveSaveId.GetValueOrDefault());
            writeModel.SetPercent(portNo, goodsNo, writtenPercent);
            await pricePercentDb.SavePortPercentsAsync(portNo, writeModel.SnapshotPort(portNo));

            // Assert the persisted redis.value JSON shape directly (raw read) — {"<goodsNo>": <pct>}.
            // The percent is stored as a DOUBLE (unrounded) so the mean reversion / phase-4 trade impact
            // accumulate sub-1%p moves; an integer write like 137 serializes as 137.0, so deserialize as
            // double here (deserializing as int would throw on the "137.0" form).
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            string key = LocalTradePricePercentDatabase.PortKey(LocalTradePricePercentModel.LocalServerId, portNo);
            string value;
            using (var raw = OpenRaw())
            {
                value = raw.ExecuteScalar<string>("SELECT value FROM redis WHERE key = ?", key);
            }
            if (string.IsNullOrEmpty(value))
            {
                throw new Exception($"pricePercent round-trip: no redis row for key {key}");
            }
            var parsed = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, double>>(value);
            if (parsed == null || !parsed.TryGetValue(goodsNo.ToString(), out double storedPct)
                || storedPct != writtenPercent)
            {
                throw new Exception(
                    $"pricePercent round-trip: redis.value '{value}' missing/wrong \"{goodsNo}\":{writtenPercent}");
            }

            // REAL reopen: drain the async pool (closes the connection), then load the model from the
            // reopened DB through the pricePercent loader path and assert the percent survives.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var reopenDb = new LocalTradePricePercentDatabase(backend);
            List<TradePricePercentRow> reopened = await reopenDb.GetActiveSaveTradePricePercentRowsAsync();
            var reopenModel = new LocalTradePricePercentModel();
            reopenModel.LoadFrom(reopened, backend.ActiveSaveId.GetValueOrDefault());
            int got = reopenModel.GetPercent(portNo, goodsNo);
            if (got != writtenPercent)
            {
                throw new Exception(
                    $"pricePercent round-trip: after reopen GetPercent({portNo},{goodsNo})={got}, want {writtenPercent}");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // (30b) trade impact: a buy raises the (port, goods) 시세 and a sell lowers it (거래량 즉시 반영,
        // phase 4) — the localbackend mirror of go genv.TradeWorldStore.ApplyImpact applied post-commit by
        // LocalTradeBackend. Asserts the RAW (unrounded) stored percent MOVES — robust regardless of the
        // port's CMS TradePower (which scales the magnitude via stability), since even a sub-1%p move
        // accumulates into the double. The formula NUMBERS are pinned by the go genv test; this asserts
        // the localbackend WIRES it (buy up, sell down) + the model write-through round-trips.
        private static async UniTask TestTradeImpactBuyRaisesSellLowers()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                // Ample gold for a multi-unit buy (basePrice × count, whatever the CMS price is).
                SetItemAmountCost(raw, userId, GoldItemNo, 100000000, averageCost: 0);
            }
            TradeCtx ctx = await BuildTradeBackend(backend);

            // A fresh save has no stored 시세 → the default 100 (unrounded).
            double before = ctx.TradePricePercentModel.GetPercentRaw(tradePortNo, tradeGoodsNo);
            if (before != 100.0)
            {
                throw new Exception($"impact: baseline raw percent {before}, want 100");
            }

            // Buy: the gate prices at the pre-impact percent (100), so the empty-model ExpectedBuyTotal
            // is the right request total. The impact is applied AFTER the commit and raises the 시세.
            const int buyCount = 50;
            NetworkResponse<TradeBuy> buy = await ctx.Trade.BuyAsync(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo),
                ExpectedBuyTotal(tradePortNo, tradeGoodsNo, buyCount), buyCount);
            if (!buy.IsSuccess)
            {
                throw new Exception($"impact buy rejected, Code={CodeOfBuy(buy)}");
            }
            double afterBuy = ctx.TradePricePercentModel.GetPercentRaw(tradePortNo, tradeGoodsNo);
            if (afterBuy <= before)
            {
                throw new Exception($"impact: buy did not raise the 시세: {before} -> {afterBuy}");
            }
            // The buy response carries the moved 시세 (rounded) via its port_goods walk.
            PortGoods buyPg = FindGoods(buy.Data.Goods, tradeGoodsNo);
            if (buyPg == null || buyPg.Percent != ctx.Economy.GetPercent(new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo)))
            {
                throw new Exception("impact: buy response 시세 does not match the moved economy percent");
            }

            // Sell some back: the price gate now uses the MOVED percent, so the request total must come
            // from the ctx economy (NOT the empty-model ExpectedSellTotal, which still prices at 100).
            // The impact then lowers the 시세 from its post-buy level.
            const int sellCount = 25;
            int sellTotal = ctx.Economy.GetSellTotal(new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), sellCount);
            NetworkResponse<TradeSell> sell = await ctx.Trade.SellAsync(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), sellTotal, sellCount);
            if (!sell.IsSuccess)
            {
                throw new Exception("impact sell rejected");
            }
            double afterSell = ctx.TradePricePercentModel.GetPercentRaw(tradePortNo, tradeGoodsNo);
            if (afterSell >= afterBuy)
            {
                throw new Exception($"impact: sell did not lower the 시세: {afterBuy} -> {afterSell}");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // (30c) trade-impact pure formula units + go↔C# parity constants. Exercises
        // TradeImpactCalculator (the ungated C# mirror of go genv/trade_impact.go) directly:
        // impactDevBp / coreMag / shapeLog / dampEdge / clamp, plus the canonical pipeline value
        // 5*ln(1.2) that the go genv test (TestApplyImpact_BuyRaisesSellLowers) also asserts — so a
        // formula drift between the runtimes fails here. Uses the LocalTrade*Cvar consts where the
        // value must equal the go cvar, so a const mismatch also fails. Pure math, no DB.
        private static UniTask TestTradeImpactFormulaPure()
        {
            // impactDevBp: pivot S at ccuFactor==S & stability 0; rises with ccuFactor; monotonic.
            if (TradeImpactCalculator.ImpactDevBp(0, 10000, 30000, 7000) != 10000)
            {
                throw new Exception("impactDevBp pivot: want 10000");
            }
            if (TradeImpactCalculator.ImpactDevBp(0, 5000, 30000, 7000) != 6500)
            {
                throw new Exception("impactDevBp ccuFactor 5000: want 6500");
            }
            if (TradeImpactCalculator.ImpactDevBp(0, 20000, 30000, 7000) != 17000)
            {
                throw new Exception("impactDevBp ccuFactor 20000: want 17000");
            }
            if (TradeImpactCalculator.ImpactDevBp(1000, 10000, 30000, 7000) <= 10000)
            {
                throw new Exception("impactDevBp must rise with stability");
            }

            // coreMag (notional): linear in count & basePrice, inverse in impactDevBp; count<=0 ⇒ 0.
            double core = TradeImpactCalculator.CoreMagNotional(100, 1000, 10000, 10000, 100000);
            if (Math.Abs(core - 1.0) > 1e-9)
            {
                throw new Exception($"coreMag canonical: want 1.0, got {core}");
            }
            if (Math.Abs(TradeImpactCalculator.CoreMagNotional(200, 1000, 10000, 10000, 100000) - 2.0) > 1e-9)
            {
                throw new Exception("coreMag 2x count: want 2.0");
            }
            if (Math.Abs(TradeImpactCalculator.CoreMagNotional(100, 2000, 10000, 10000, 100000) - 2.0) > 1e-9)
            {
                throw new Exception("coreMag 2x basePrice: want 2.0");
            }
            if (Math.Abs(TradeImpactCalculator.CoreMagNotional(100, 1000, 20000, 10000, 100000) - 0.5) > 1e-9)
            {
                throw new Exception("coreMag 2x impactDevBp: want 0.5");
            }
            if (TradeImpactCalculator.CoreMagNotional(0, 1000, 10000, 10000, 100000) != 0)
            {
                throw new Exception("coreMag count 0: want 0");
            }

            // shapeLog: 0 at 0; 5*ln(1.2) at coreMag 1; concave (diminishing).
            if (TradeImpactCalculator.ShapeLog(0, 5) != 0)
            {
                throw new Exception("shapeLog(0): want 0");
            }
            if (Math.Abs(TradeImpactCalculator.ShapeLog(1, 5) - 5 * Math.Log(1.2)) > 1e-9)
            {
                throw new Exception("shapeLog(1,5): want 5*ln(1.2)");
            }
            double inc1 = TradeImpactCalculator.ShapeLog(40, 5);
            double inc2 = TradeImpactCalculator.ShapeLog(80, 5) - inc1;
            if (inc2 >= inc1)
            {
                throw new Exception("shapeLog must be concave: f(80)-f(40) < f(40)");
            }

            // dampEdge: 0 at the edge; full move with ample room; scaled under edgeStart; clamped to room.
            if (TradeImpactCalculator.DampEdge(5, 200, +1, 50, 200, 20) != 0)
            {
                throw new Exception("dampEdge at upper edge: want 0");
            }
            if (Math.Abs(TradeImpactCalculator.DampEdge(5, 100, +1, 50, 200, 20) - 5) > 1e-9)
            {
                throw new Exception("dampEdge full room: want 5");
            }
            if (Math.Abs(TradeImpactCalculator.DampEdge(5, 190, +1, 50, 200, 20) - 2.5) > 1e-9)
            {
                throw new Exception("dampEdge room 10 (<edgeStart 20): want 5*10/20 = 2.5");
            }
            if (Math.Abs(TradeImpactCalculator.DampEdge(30, 100, +1, 50, 110, 20) - 10) > 1e-9)
            {
                throw new Exception("dampEdge room clamp: want 10");
            }

            // clampDouble.
            if (TradeImpactCalculator.ClampDouble(250, 50, 200) != 200 ||
                TradeImpactCalculator.ClampDouble(10, 50, 200) != 50 ||
                TradeImpactCalculator.ClampDouble(120, 50, 200) != 120)
            {
                throw new Exception("clampDouble bounds");
            }

            // go↔C# PARITY: the canonical pipeline (count 100, basePrice 1000, stability 0 via
            // TradePower 1 + commerce 1, single-player CCU == CcuBase ⇒ ccuFactor ×1.0) must equal
            // 5*ln(1.2) — the exact magnitude the go genv test asserts. Uses the LocalTrade*Cvar
            // consts so a value diverging from the go cvar also fails here.
            int stability = TradePricePercentMeanReversion.ComputeStability(
                1, 1, LocalTradePricePercentCvar.CommerceWeight, LocalTradePricePercentCvar.TradePowerWeight,
                LocalTradePricePercentCvar.SynLinWeight, LocalTradePricePercentCvar.SynSynWeight);
            int ccuFactor = TradePricePercentMeanReversion.ComputeCcuFactor(
                LocalTradePricePercentCvar.CcuBase, LocalTradePricePercentCvar.CcuBase,
                LocalTradePricePercentCvar.CcuSlopeBp, LocalTradePricePercentCvar.CcuMinFactorBp,
                LocalTradePricePercentCvar.CcuMaxFactorBp);
            int idb = TradeImpactCalculator.ImpactDevBp(
                stability, ccuFactor, LocalTradePricePercentCvar.Impact.DevSpreadBp, LocalTradePricePercentCvar.Impact.DevImpactWeightBp);
            double shapedBase = TradeImpactCalculator.ShapeLog(
                TradeImpactCalculator.CoreMagNotional(100, 1000, idb, LocalTradePricePercentCvar.Impact.VolBp, LocalTradePricePercentCvar.Impact.CoinDepth),
                LocalTradePricePercentCvar.Impact.ShapeScale);
            double magBase = TradeImpactCalculator.DampEdge(shapedBase, 100, +1, 50, 200, LocalTradePricePercentCvar.Impact.EdgeStartPercent);
            if (Math.Abs(magBase - 5 * Math.Log(1.2)) > 1e-9)
            {
                throw new Exception($"go-parity canonical magnitude: want 5*ln(1.2)={5 * Math.Log(1.2)}, got {magBase}");
            }

            // Developed port (higher TradePower ⇒ higher stability) moves LESS for the same trade.
            int stabHi = TradePricePercentMeanReversion.ComputeStability(
                1, 100, LocalTradePricePercentCvar.CommerceWeight, LocalTradePricePercentCvar.TradePowerWeight,
                LocalTradePricePercentCvar.SynLinWeight, LocalTradePricePercentCvar.SynSynWeight);
            int idbHi = TradeImpactCalculator.ImpactDevBp(
                stabHi, ccuFactor, LocalTradePricePercentCvar.Impact.DevSpreadBp, LocalTradePricePercentCvar.Impact.DevImpactWeightBp);
            double shapedDeveloped = TradeImpactCalculator.ShapeLog(
                TradeImpactCalculator.CoreMagNotional(100, 1000, idbHi, LocalTradePricePercentCvar.Impact.VolBp, LocalTradePricePercentCvar.Impact.CoinDepth),
                LocalTradePricePercentCvar.Impact.ShapeScale);
            if (!(shapedDeveloped < shapedBase))
            {
                throw new Exception($"developed port should move less: base={shapedBase}, developed={shapedDeveloped}");
            }

            // Higher CCU ⇒ higher ccuFactor ⇒ higher impactDevBp ⇒ SMALLER move (matches the go ccu test).
            int ccuHi = TradePricePercentMeanReversion.ComputeCcuFactor(
                1500, LocalTradePricePercentCvar.CcuBase, LocalTradePricePercentCvar.CcuSlopeBp,
                LocalTradePricePercentCvar.CcuMinFactorBp, LocalTradePricePercentCvar.CcuMaxFactorBp);
            int idbCcuHi = TradeImpactCalculator.ImpactDevBp(
                0, ccuHi, LocalTradePricePercentCvar.Impact.DevSpreadBp, LocalTradePricePercentCvar.Impact.DevImpactWeightBp);
            double shapedCcuHi = TradeImpactCalculator.ShapeLog(
                TradeImpactCalculator.CoreMagNotional(100, 1000, idbCcuHi, LocalTradePricePercentCvar.Impact.VolBp, LocalTradePricePercentCvar.Impact.CoinDepth),
                LocalTradePricePercentCvar.Impact.ShapeScale);
            if (!(shapedCcuHi < shapedBase))
            {
                throw new Exception($"higher CCU should move less: base={shapedBase}, ccu1500={shapedCcuHi}");
            }

            return UniTask.CompletedTask;
        }

        // (30d) economy.ApplyImpact never pushes the 시세 past the band edge: seed just under the
        // resolved goods' upper band, a buy lands exactly on the ceiling (the in-process clamp,
        // mirror of the go atomic Lua clamp). Skips if the resolved goods' band does not straddle
        // 100 (no buy room at the seed). Builds a fresh economy so the percent model is observable.
        private static UniTask TestTradeImpactClampsToBand()
        {
            var cms = new CmsProvider();
            CmsGoodsRow goods = cms.GetGoods(new GoodsNo(tradeGoodsNo));
            if (goods == null)
            {
                throw new Exception("clamp test: resolved goods not found in CMS");
            }
            int upper = goods.UpperLimitPricePercent;
            int lower = goods.LowerLimitPricePercent;
            if (lower <= 0 || lower >= 100 || upper <= 100)
            {
                Debug.Log("[RunLocalTradeTests] impact clamp test skipped (resolved goods band does not straddle 100)");
                return UniTask.CompletedTask;
            }

            var pricePercent = new LocalTradePricePercentModel();
            pricePercent.LoadFrom(new List<TradePricePercentRow>(), new SaveId(0L));
            var tax = new LocalTradeTaxModel();
            tax.LoadFrom(new List<TradeTaxPermilleRow>(), new SaveId(0L));
            var commerce = new LocalTownCommerceModel();
            commerce.LoadFrom(new List<TownCommerceRow>(), new SaveId(0L));
            var bought = new LocalTradeBoughtModel();
            bought.LoadFrom(new List<TradeBoughtRow>(), new SaveId(0L));
            var economy = new LocalBackendTradeEconomy(
                cms, pricePercent, tax, commerce, bought, EmptyEventModel(),
                new LocalTownInvestAccumModel(), null, null); // pure-math: never calls Invest, so no persistence deps.

            // Seed the stored 시세 EXACTLY at the ceiling, then apply a buy with percentAtGate=100 (far
            // from the edge ⇒ a FULL, undamped delta). Any positive move added to the ceiling must clamp
            // back to exactly the ceiling — basePrice-independent (a broken clamp would land above upper).
            pricePercent.SetPercent(tradePortNo, tradeGoodsNo, upper);
            bool moved = economy.ApplyImpact(new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), 100, +1, 100);
            if (!moved)
            {
                throw new Exception("impact clamp: ApplyImpact reported no move (expected a full delta at p=100)");
            }
            double after = pricePercent.GetPercentRaw(tradePortNo, tradeGoodsNo);
            if (after != upper)
            {
                throw new Exception($"impact clamp (buy at ceiling): want exactly {upper}, got {after}");
            }

            // Symmetrically: seed EXACTLY at the floor, a sell clamps back to exactly the floor.
            pricePercent.SetPercent(tradePortNo, tradeGoodsNo, lower);
            economy.ApplyImpact(new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), 100, -1, 100);
            double afterSell = pricePercent.GetPercentRaw(tradePortNo, tradeGoodsNo);
            if (afterSell != lower)
            {
                throw new Exception($"impact clamp (sell at floor): want exactly {lower}, got {afterSell}");
            }

            return UniTask.CompletedTask;
        }

        // =====================================================================
        // §tax phase-1 trade-tax tests
        // =====================================================================

        // A CMS-only economy over an EMPTY 시세 model (percent 100) and a tax model seeded with ONE
        // port's permille — the deterministic subject for the tax tests. No DB needed; the economy
        // reads CMS modifiers + the in-memory models. portNo/permille seed the per-port tariff (0 ==
        // untaxed, which an EMPTY tax model also yields).
        private static ILocalBackendTradeEconomy EconomyWithTax(int portNo, int permille)
        {
            var pricePercent = new LocalTradePricePercentModel();
            pricePercent.LoadFrom(new List<TradePricePercentRow>(), new SaveId(0L));
            var tax = new LocalTradeTaxModel();
            tax.LoadFrom(new List<TradeTaxPermilleRow>(), new SaveId(0L));
            if (permille != 0)
            {
                tax.SetTaxPermille(portNo, permille);
            }
            // Default commerce (level 1) + an empty bought tally — the tax tests don't exercise
            // buyableCount, so the economy's stock inputs stay at their defaults.
            var commerce = new LocalTownCommerceModel();
            commerce.LoadFrom(new List<TownCommerceRow>(), new SaveId(0L));
            var bought = new LocalTradeBoughtModel();
            bought.LoadFrom(new List<TradeBoughtRow>(), new SaveId(0L));
            return new LocalBackendTradeEconomy(
                new CmsProvider(), pricePercent, tax, commerce, bought, EmptyEventModel(),
                new LocalTownInvestAccumModel(), null, null); // pure-math: never calls Invest.
        }

        // (31) LocalTrade_BuyTax_AddedOnTop: the 총독 tax RAISES the buy TOTAL (UWO-identical, added on
        // top of the pre-tax total). Tax lives ONLY on the total now (the per-unit GetBuyPrice is
        // PRE-TAX). The untaxed total T (count 1) and the taxed total at permille P must satisfy
        // taxedTotal == floor(T * (1000 + P) / 1000), and (for P > 0, T > 0) taxedTotal > T. Asserts
        // ALSO that the per-unit GetBuyPrice is UNCHANGED by tax (pre-tax invariant).
        private static UniTask TestBuyTaxAddedOnTop()
        {
            const int permille = 250; // 25%.
            var port = new PortNo(tradePortNo);
            var goods = new GoodsNo(tradeGoodsNo);

            int untaxedUnit = EconomyWithTax(tradePortNo, 0).GetBuyPrice(port, goods);
            int taxedUnit = EconomyWithTax(tradePortNo, permille).GetBuyPrice(port, goods);
            if (taxedUnit != untaxedUnit)
            {
                throw new Exception(
                    $"buy tax: per-unit GetBuyPrice changed by tax ({untaxedUnit} -> {taxedUnit}); it must stay PRE-TAX");
            }

            int untaxedTotal = EconomyWithTax(tradePortNo, 0).GetBuyTotal(port, goods, 1);
            int taxedTotal = EconomyWithTax(tradePortNo, permille).GetBuyTotal(port, goods, 1);
            int expected = (int)((long)untaxedTotal * (1000 + permille) / 1000);
            if (taxedTotal != expected)
            {
                throw new Exception(
                    $"buy tax: taxedTotal={taxedTotal}, want floor({untaxedTotal}*(1000+{permille})/1000)={expected}");
            }
            // A positive tariff on a non-zero base must strictly increase the buy total.
            if (untaxedTotal > 0 && taxedTotal <= untaxedTotal)
            {
                throw new Exception(
                    $"buy tax: taxedTotal {taxedTotal} did not exceed untaxedTotal {untaxedTotal} for permille {permille}");
            }
            return UniTask.CompletedTask;
        }

        // (32) LocalTrade_SellCustomsTax_Subtracted: the 총독 customs tax LOWERS the sell price by a
        // FRACTION of the price. Asserts BOTH: (a) the FROZEN worked example from the task/comments —
        // sellPrice 5000, factor 500, tax 100 => customs 250 => 4750 — via the pure formula, and
        // (b) the resolved-(port,goods) economy: taxedSell == untaxedSell - floor(untaxedSell *
        // factor * tax / 1_000_000).
        private static UniTask TestSellCustomsTaxSubtracted()
        {
            // (a) The worked example, computed by the SAME formula the economy uses.
            const long workedSell = 5000;
            const long workedFactor = 500;
            const long workedTax = 100;
            long workedCustoms = workedSell * workedFactor * workedTax / 1_000_000L;
            long workedPayout = Math.Max(0, workedSell - workedCustoms);
            if (workedPayout != 4750)
            {
                throw new Exception(
                    $"sell customs worked example: payout={workedPayout}, want 4750 " +
                    $"(customs={workedCustoms}, want 250)");
            }
            // The factor used here MUST equal the production const (the formula's factor source).
            if (TradeSellCustomsValueFactorPermille.Value != (int)workedFactor)
            {
                throw new Exception(
                    $"sell customs: const TradeSellCustomsValueFactorPermille={TradeSellCustomsValueFactorPermille.Value}, " +
                    $"the 4750 worked example assumes {workedFactor}");
            }

            // (b) The economy over the resolved (port, goods). Tax lives ONLY on the total now (the
            // per-unit GetSellPrice is PRE-TAX), so compare the count-1 TOTALS and assert the per-unit
            // is unchanged by tax.
            const int permille = 100; // 10%.
            var port = new PortNo(tradePortNo);
            var goods = new GoodsNo(tradeGoodsNo);

            int untaxedUnit = EconomyWithTax(tradePortNo, 0).GetSellPrice(port, goods);
            int taxedUnit = EconomyWithTax(tradePortNo, permille).GetSellPrice(port, goods);
            if (taxedUnit != untaxedUnit)
            {
                throw new Exception(
                    $"sell customs: per-unit GetSellPrice changed by tax ({untaxedUnit} -> {taxedUnit}); it must stay PRE-TAX");
            }

            int untaxedTotal = EconomyWithTax(tradePortNo, 0).GetSellTotal(port, goods, 1);
            int taxedTotal = EconomyWithTax(tradePortNo, permille).GetSellTotal(port, goods, 1);
            long customs =
                (long)untaxedTotal * TradeSellCustomsValueFactorPermille.Value * permille / 1_000_000L;
            int expected = (int)Math.Max(0, untaxedTotal - customs);
            if (taxedTotal != expected)
            {
                throw new Exception(
                    $"sell customs: taxedTotal={taxedTotal}, want {untaxedTotal} - floor({untaxedTotal}*" +
                    $"{TradeSellCustomsValueFactorPermille.Value}*{permille}/1000000)={expected}");
            }
            return UniTask.CompletedTask;
        }

        // (33) LocalTrade_Tax_AbsentDefaultsTo0: a port with NO stored tax (the phase-1 default — the
        // tax model is empty) prices buy/sell EXACTLY as without tax. Asserts the economy's
        // GetTaxPermille is 0 and the taxed-by-empty-model buy/sell equal the no-tax baseline.
        private static UniTask TestTaxAbsentDefaultsTo0()
        {
            ILocalBackendTradeEconomy econ = EconomyWithTax(tradePortNo, 0); // empty tax model.
            if (econ.GetTaxPermille(new PortNo(tradePortNo)) != 0)
            {
                throw new Exception(
                    $"absent tax: GetTaxPermille={econ.GetTaxPermille(new PortNo(tradePortNo))}, want 0");
            }
            int buy = econ.GetBuyPrice(new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo));
            int sell = econ.GetSellPrice(new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo));
            int wantBuy = ExpectedBuyPrice(tradePortNo, tradeGoodsNo);   // SharedEconomy: empty tax too.
            int wantSell = ExpectedSellPrice(tradePortNo, tradeGoodsNo);
            if (buy != wantBuy || sell != wantSell)
            {
                throw new Exception(
                    $"absent tax: buy={buy}/sell={sell}, want untaxed buy={wantBuy}/sell={wantSell}");
            }
            return UniTask.CompletedTask;
        }

        // (34) LocalTrade_TaxPersist_RoundTrip: write a non-0 per-port tax through the redis-table
        // persistence (write-through), DRAIN + RE-OPEN the DB (a real reopen), reload the tax model,
        // and assert the permille survives — AND assert the stored redis.value JSON shape
        // ({"<portNo>": <permille>}) so it cannot drift from go. Mirrors TestPricePercentPersistRoundTrip.
        private static async UniTask TestTaxPersistRoundTrip()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();

            const int writtenPermille = 175; // a distinctive non-0 value.
            int portNo = tradePortNo;

            // Write-through: mutate the in-memory model + persist the whole port->permille blob.
            var taxDb = new LocalTradeTaxDatabase(backend);
            var writeModel = new LocalTradeTaxModel();
            writeModel.LoadFrom(new List<TradeTaxPermilleRow>(), backend.ActiveSaveId.GetValueOrDefault());
            writeModel.SetTaxPermille(portNo, writtenPermille);
            await taxDb.SaveTaxPermillesAsync(writeModel.Snapshot());

            // Assert the persisted redis.value JSON shape directly (raw read) — {"<portNo>": <permille>}.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            string key = LocalTradeTaxDatabase.ServerKey(LocalTradePricePercentModel.LocalServerId);
            string value;
            using (var raw = OpenRaw())
            {
                value = raw.ExecuteScalar<string>("SELECT value FROM redis WHERE key = ?", key);
            }
            if (string.IsNullOrEmpty(value))
            {
                throw new Exception($"tax round-trip: no redis row for key {key}");
            }
            var parsed = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, int>>(value);
            if (parsed == null || !parsed.TryGetValue(portNo.ToString(), out int storedPermille)
                || storedPermille != writtenPermille)
            {
                throw new Exception(
                    $"tax round-trip: redis.value '{value}' missing/wrong \"{portNo}\":{writtenPermille}");
            }

            // REAL reopen: drain the async pool, then load the model from the reopened DB and assert
            // the permille survives.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var reopenDb = new LocalTradeTaxDatabase(backend);
            List<TradeTaxPermilleRow> reopened = await reopenDb.GetActiveSaveTaxRowsAsync();
            var reopenModel = new LocalTradeTaxModel();
            reopenModel.LoadFrom(reopened, backend.ActiveSaveId.GetValueOrDefault());
            int got = reopenModel.GetTaxPermille(portNo);
            if (got != writtenPermille)
            {
                throw new Exception(
                    $"tax round-trip: after reopen GetTaxPermille({portNo})={got}, want {writtenPermille}");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // =====================================================================
        // §calc TradePriceCalculator unit tests (the ONE shared C# formula)
        // =====================================================================

        // (35) Per-unit rounding direction: buy CEILs, sell FLOORs (in the seller's favor each way).
        // Base 3, percent 100, percent-modifier 50 => 3*100*50/10000 = 1.5: buy ceil = 2, sell floor = 1.
        // No tax, away (no buyback).
        private static UniTask TestCalcBuyCeilSellFloor()
        {
            int buy = TradePriceCalculator.BuyUnitPreTax(3, 100, 50);
            if (buy != 2)
            {
                throw new Exception($"calc buy ceil(1.5)={buy}, want 2");
            }
            int sell = TradePriceCalculator.SellUnitPreTax(3, 100, 50, isHome: false, buybackPermille: 500);
            if (sell != 1)
            {
                throw new Exception($"calc sell floor(1.5)={sell}, want 1");
            }
            return UniTask.CompletedTask;
        }

        // (36) Quantity is INSIDE the pre-tax rounding, so the total can DIFFER from unit*count for a
        // fractional unit price (the parity fixture's CountInside rows). Base 3, percent 100, mod 50,
        // count 3, no tax: buyTotal = ceil(3*100*50*3/10000) = ceil(4.5) = 5 (NOT ceil(1.5)*3 = 6);
        // sellTotal = floor(4.5) = 4 (NOT floor(1.5)*3 = 3).
        private static UniTask TestCalcCountInsideRounding()
        {
            int buyTotal = TradePriceCalculator.BuyTotal(3, 100, 50, taxPermille: 0, count: 3);
            if (buyTotal != 5)
            {
                throw new Exception($"calc buyTotal count-inside={buyTotal}, want 5 (NOT unit*count=6)");
            }
            int sellTotal = TradePriceCalculator.SellTotal(
                3, 100, 50, isHome: false, buybackPermille: 500,
                customsFactorPermille: 500, taxPermille: 0, count: 3);
            if (sellTotal != 4)
            {
                throw new Exception($"calc sellTotal count-inside={sellTotal}, want 4 (NOT unit*count=3)");
            }
            return UniTask.CompletedTask;
        }

        // (37) Tax lives ONLY on the total. The 1100 worked example: Base 1000, percent 100, mod 100,
        // count 1, tax 100 (10%) => preTax 1000 => buyTotal floor(1000*1100/1000) = 1100. The per-unit
        // pre-tax price is UNAFFECTED by tax (stays 1000).
        private static UniTask TestCalcTaxOnTotal()
        {
            int unit = TradePriceCalculator.BuyUnitPreTax(1000, 100, 100);
            if (unit != 1000)
            {
                throw new Exception($"calc buy unit pre-tax={unit}, want 1000 (no tax on the unit)");
            }
            int total = TradePriceCalculator.BuyTotal(1000, 100, 100, taxPermille: 100, count: 1);
            if (total != 1100)
            {
                throw new Exception($"calc buyTotal 1100 worked example={total}, want 1100");
            }
            // Untaxed total equals the pre-tax (no add-on) for count 1.
            int untaxedTotal = TradePriceCalculator.BuyTotal(1000, 100, 100, taxPermille: 0, count: 1);
            if (untaxedTotal != 1000)
            {
                throw new Exception($"calc untaxed buyTotal={untaxedTotal}, want 1000");
            }
            return UniTask.CompletedTask;
        }

        // (38) The 4750 sell customs worked example (away): Base 5000, percent 100, mod 100, count 1,
        // factor 500, tax 100 => s 5000, customs floor(5000*500*100/1_000_000) = 250 => 4750. Also
        // covers the home-port buyback (Base 1000 home => unit 500) and the sell clamp >= 0 (a tariff
        // that would exceed the price cannot make the payout negative).
        private static UniTask TestCalcSellCustomsWorkedExample()
        {
            int sellTotal = TradePriceCalculator.SellTotal(
                5000, 100, 100, isHome: false, buybackPermille: 500,
                customsFactorPermille: 500, taxPermille: 100, count: 1);
            if (sellTotal != 4750)
            {
                throw new Exception($"calc sellTotal 4750 worked example={sellTotal}, want 4750");
            }

            // Home-port buyback: Base 1000, percent 100, mod 100, buyback 500/1000 => unit 500.
            int homeUnit = TradePriceCalculator.SellUnitPreTax(
                1000, 100, 100, isHome: true, buybackPermille: 500);
            if (homeUnit != 500)
            {
                throw new Exception($"calc home buyback unit={homeUnit}, want 500");
            }

            // Clamp >= 0: an absurd factor*tax that exceeds 1_000_000 cannot drive the payout negative.
            int clamped = TradePriceCalculator.SellTotal(
                100, 100, 100, isHome: false, buybackPermille: 500,
                customsFactorPermille: 1000, taxPermille: 1000, count: 1);
            if (clamped < 0)
            {
                throw new Exception($"calc sell clamp produced negative {clamped}, want >= 0");
            }
            if (clamped != 0)
            {
                throw new Exception($"calc sell clamp: customs == price => payout {clamped}, want 0");
            }
            return UniTask.CompletedTask;
        }

        // =====================================================================
        // §meanreversion — mean reversion SHAPE parity (TradePricePercentMeanReversion, the byte-mirror of go price_percent_mean_reversion.go)
        // =====================================================================

        // A scripted IMeanReversionRng for the AdvanceTick shape tests — each primitive returns a fixed value
        // (UpTo clamps to [0, n] like the go scriptedRng), so the toward/away/step branches are pinned
        // and the integer math is asserted exactly. Mirror of go price_percent_mean_reversion_test.go's scriptedRng.
        private sealed class ScriptedRng : IMeanReversionRng
        {
            private readonly int sign;
            private readonly int upTo;
            private readonly int pct;

            public ScriptedRng(int sign, int upTo, int pct)
            {
                this.sign = sign;
                this.upTo = upTo;
                this.pct = pct;
            }

            public int Sign() => sign;

            public int UpTo(int n)
            {
                if (upTo > n)
                {
                    return n;
                }
                return upTo < 0 ? 0 : upTo;
            }

            public int Pct() => pct;
        }

        private static int Stability(int c, int tp)
        {
            return TradePricePercentMeanReversion.ComputeStability(
                c, tp, LocalTradePricePercentCvar.CommerceWeight, LocalTradePricePercentCvar.TradePowerWeight,
                LocalTradePricePercentCvar.SynLinWeight, LocalTradePricePercentCvar.SynSynWeight);
        }

        // (41) The extremes pin 0 and 1000, the hand-computed mid point matches go, and stability rises
        // with both commerce level and TradePower. Mirror of go TestComputeStability_BoundsAndMonotonic.
        private static UniTask TestWalkStabilityBoundsAndMonotonic()
        {
            if (Stability(1, 1) != 0)
            {
                throw new Exception($"stability(C=1,T=1)={Stability(1, 1)}, want 0");
            }
            if (Stability(10, 100) != 1000)
            {
                throw new Exception($"stability(C=10,T=100)={Stability(10, 100)}, want 1000");
            }
            // Hand-computed: C=5,T=50 => cNorm 444, tNorm 494, linear 464, synergy 219, stability 390.
            if (Stability(5, 50) != 390)
            {
                throw new Exception($"stability(C=5,T=50)={Stability(5, 50)}, want 390 (hand-computed)");
            }
            if (!(Stability(1, 50) < Stability(5, 50) && Stability(5, 50) < Stability(10, 50)))
            {
                throw new Exception("stability must rise with commerce level at fixed T=50");
            }
            if (!(Stability(5, 1) < Stability(5, 50) && Stability(5, 50) < Stability(5, 100)))
            {
                throw new Exception("stability must rise with TradePower at fixed C=5");
            }
            return UniTask.CompletedTask;
        }

        // (42) ×1.0 at ccuBase, sloped above/below, clamped to [min,max]. Mirror of go
        // TestComputeCcuFactor_BaselineAndClamp.
        private static UniTask TestWalkCcuFactorBaselineAndClamp()
        {
            int Cf(int ccu) => TradePricePercentMeanReversion.ComputeCcuFactor(
                ccu, LocalTradePricePercentCvar.CcuBase, LocalTradePricePercentCvar.CcuSlopeBp,
                LocalTradePricePercentCvar.CcuMinFactorBp, LocalTradePricePercentCvar.CcuMaxFactorBp);

            if (Cf(1000) != 10000)
            {
                throw new Exception($"ccuFactor at base={Cf(1000)}, want 10000 (×1.0)");
            }
            if (Cf(1500) != 15000) // 10000 + 500*10000/1000
            {
                throw new Exception($"ccuFactor 1500={Cf(1500)}, want 15000");
            }
            if (Cf(5000) != LocalTradePricePercentCvar.CcuMaxFactorBp) // 50000 clamp 20000
            {
                throw new Exception($"ccuFactor high={Cf(5000)}, want clamp {LocalTradePricePercentCvar.CcuMaxFactorBp}");
            }
            if (Cf(0) != LocalTradePricePercentCvar.CcuMinFactorBp) // 0 clamp 5000
            {
                throw new Exception($"ccuFactor low={Cf(0)}, want clamp {LocalTradePricePercentCvar.CcuMinFactorBp}");
            }
            return UniTask.CompletedTask;
        }

        // (43) pBonus/asym scale with stability × the CCU factor; asym clamps to the cap. Mirror of go
        // TestComputePBonusAndAsym.
        private static UniTask TestWalkPBonusAndAsym()
        {
            // fixed canonical literals — decoupled from LocalTradePricePercentCvar so the SHAPE test is independent of cadence-scaled tuning values (mirrors go price_percent_mean_reversion_test.go tw* constants).
            if (TradePricePercentMeanReversion.ComputePBonus(1000, 30, 10000) != 30)
            {
                throw new Exception("pBonus base != 30");
            }
            if (TradePricePercentMeanReversion.ComputePBonus(1000, 30, 20000) != 60)
            {
                throw new Exception("pBonus ×2 ccu != 60");
            }
            if (TradePricePercentMeanReversion.ComputeAsym(1000, 4000, 10000, 9000) != 4000)
            {
                throw new Exception("asym base != 4000");
            }
            if (TradePricePercentMeanReversion.ComputeAsym(1000, 4000, 20000, 9000) != 8000)
            {
                throw new Exception("asym ×2 ccu != 8000");
            }
            if (TradePricePercentMeanReversion.ComputeAsym(1000, 4000, 30000, 9000)
                != 9000)
            {
                throw new Exception("asym cap != 9000");
            }
            return UniTask.CompletedTask;
        }

        // (44) The AdvanceTick branches reproduce the go hand-computed values exactly (scripted rng):
        // pivot ± noise; toward 130->123 / away 130->133; below-pivot 70->77; band clamp. Mirror of go
        // TestAdvanceTick_* (the LOCKED formula shape). Cross-runtime RNG VALUES differ by design — this
        // pins only the SHAPE via a scripted rng.
        private static UniTask TestWalkAdvanceTickShapeParity()
        {
            const int lower = 50;
            const int upper = 200;
            // fixed canonical literals — decoupled from LocalTradePricePercentCvar so the SHAPE test is independent of cadence-scaled tuning values (mirrors go price_percent_mean_reversion_test.go tw* constants).
            double Tick(double percent, int pBonus, int asym, ScriptedRng rng) =>
                TradePricePercentMeanReversion.AdvanceTick(
                    percent, lower, upper, pBonus, asym, 5,
                    55, 2, 92, rng);

            // Pivot ± noise (Sign then UpTo).
            double up = Tick(100, 0, 0, new ScriptedRng(sign: 1, upTo: 3, pct: 0));
            if (up != 103)
            {
                throw new Exception($"pivot +noise={up}, want 103");
            }
            double down = Tick(100, 0, 0, new ScriptedRng(sign: -1, upTo: 3, pct: 0));
            if (down != 97)
            {
                throw new Exception($"pivot -noise={down}, want 97");
            }

            // toward (pct 0 < 92): mult 14000, step 7, 130-7=123. away (pct 95 >= 92): mult 6000, step 3, 133.
            double toward = Tick(130, 30, 4000, new ScriptedRng(sign: 0, upTo: 5, pct: 0));
            if (toward != 123)
            {
                throw new Exception($"toward step={toward}, want 123 (130-7)");
            }
            double away = Tick(130, 30, 4000, new ScriptedRng(sign: 0, upTo: 5, pct: 95));
            if (away != 133)
            {
                throw new Exception($"away step={away}, want 133 (130+3)");
            }
            if (130 - toward <= away - 130)
            {
                throw new Exception("toward move must exceed away move — asymmetry broken");
            }

            // Below the pivot the toward direction is UPWARD: 70 -> 77.
            double belowToward = Tick(70, 30, 4000, new ScriptedRng(sign: 0, upTo: 5, pct: 0));
            if (belowToward != 77)
            {
                throw new Exception($"below-pivot toward={belowToward}, want 77 (70+7)");
            }

            // Band clamp: 199 away +3 -> 202 clamp 200; 51 away -3 -> 48 clamp 50.
            double hi = Tick(199, 30, 4000, new ScriptedRng(sign: 0, upTo: 5, pct: 95));
            if (hi != upper)
            {
                throw new Exception($"upper clamp={hi}, want {upper}");
            }
            double lo = Tick(51, 30, 4000, new ScriptedRng(sign: 0, upTo: 5, pct: 95));
            if (lo != lower)
            {
                throw new Exception($"lower clamp={lo}, want {lower}");
            }
            return UniTask.CompletedTask;
        }

        // =====================================================================
        // §commerce — read seam (LocalTownCommerceModel / Database / Loader)
        // =====================================================================

        // (45) An absent port reads the default level=1 / exp=0 (mirror of go GetCommerce's absent
        // fallback). Pure model check; no DB.
        private static UniTask TestCommerceAbsentDefaults()
        {
            var model = new LocalTownCommerceModel();
            model.LoadFrom(new List<TownCommerceRow>(), new SaveId(0L));
            if (model.GetLevel(12345) != LocalTownCommerceModel.DefaultLevel)
            {
                throw new Exception($"absent commerce level={model.GetLevel(12345)}, want {LocalTownCommerceModel.DefaultLevel}");
            }
            if (model.GetExp(12345) != LocalTownCommerceModel.DefaultExp)
            {
                throw new Exception($"absent commerce exp={model.GetExp(12345)}, want {LocalTownCommerceModel.DefaultExp}");
            }
            return UniTask.CompletedTask;
        }

        // (46) A non-default (level, exp) written through the redis-table persistence survives a REAL
        // DB reopen, AND the stored redis.value JSON shape is {"level":N,"exp":M} (so it cannot drift
        // from go). Mirror of TestPricePercentPersistRoundTrip for the commerce triad.
        private static async UniTask TestCommercePersistRoundTrip()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();

            const int portNo = 880077;
            const int level = 4;
            const int exp = 1500;

            var commerceDb = new LocalTownCommerceDatabase(backend);
            await commerceDb.SavePortCommerceAsync(portNo, level, exp);

            // Assert the persisted redis.value JSON shape directly (raw read).
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            string key = LocalTownCommerceDatabase.PortKey(LocalTradePricePercentModel.LocalServerId, portNo);
            string value;
            using (var raw = OpenRaw())
            {
                value = raw.ExecuteScalar<string>("SELECT value FROM redis WHERE key = ?", key);
            }
            if (string.IsNullOrEmpty(value))
            {
                throw new Exception($"commerce round-trip: no redis row for key {key}");
            }
            var parsed = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, int>>(value);
            if (parsed == null || !parsed.TryGetValue("level", out int storedLevel) || storedLevel != level
                || !parsed.TryGetValue("exp", out int storedExp) || storedExp != exp)
            {
                throw new Exception(
                    $"commerce round-trip: redis.value '{value}' missing/wrong level:{level} exp:{exp}");
            }

            // REAL reopen: drain the async pool, reload the model, assert level + exp survive.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var reopenDb = new LocalTownCommerceDatabase(backend);
            List<TownCommerceRow> reopened = await reopenDb.GetActiveSaveCommerceRowsAsync();
            var reopenModel = new LocalTownCommerceModel();
            reopenModel.LoadFrom(reopened, backend.ActiveSaveId.GetValueOrDefault());
            if (reopenModel.GetLevel(portNo) != level || reopenModel.GetExp(portNo) != exp)
            {
                throw new Exception(
                    $"commerce round-trip: after reopen level={reopenModel.GetLevel(portNo)}/exp=" +
                    $"{reopenModel.GetExp(portNo)}, want {level}/{exp}");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // =====================================================================
        // §tax WRITER (LocalTradeTaxWriter — the byte-mirror of go SetTaxPermille clamp)
        // =====================================================================

        // (47) A written tax is read back (write -> model + DB; reopen -> read). Mirror of go
        // TestSetTaxPermille_RoundTrip.
        private static async UniTask TestTaxWriterRoundTrip()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();

            const int portNo = 880055;
            const int permille = 120;

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var taxDb = new LocalTradeTaxDatabase(backend);
            var taxModel = new LocalTradeTaxModel();
            taxModel.LoadFrom(new List<TradeTaxPermilleRow>(), backend.ActiveSaveId.GetValueOrDefault());
            var writer = new LocalTradeTaxWriter(taxModel, taxDb);

            await writer.SetTaxPermilleAsync(portNo, permille);
            if (taxModel.GetTaxPermille(portNo) != permille)
            {
                throw new Exception($"tax writer: in-memory={taxModel.GetTaxPermille(portNo)}, want {permille}");
            }

            int reopened = await ReopenTaxPermille(backend, portNo);
            if (reopened != permille)
            {
                throw new Exception($"tax writer round-trip: after reopen={reopened}, want {permille}");
            }
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // (48) A value above MaxTaxPermille is STORED clamped to the cap (proven by the raw stored
        // value, not just the read). Mirror of go TestSetTaxPermille_ClampsAboveMax.
        private static async UniTask TestTaxWriterClampsAboveMax()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();

            const int portNo = 880056;

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var taxDb = new LocalTradeTaxDatabase(backend);
            var taxModel = new LocalTradeTaxModel();
            taxModel.LoadFrom(new List<TradeTaxPermilleRow>(), backend.ActiveSaveId.GetValueOrDefault());
            var writer = new LocalTradeTaxWriter(taxModel, taxDb);

            await writer.SetTaxPermilleAsync(portNo, LocalTradeTaxWriter.MaxTaxPermille + 5000);
            if (taxModel.GetTaxPermille(portNo) != LocalTradeTaxWriter.MaxTaxPermille)
            {
                throw new Exception(
                    $"tax over-max: in-memory={taxModel.GetTaxPermille(portNo)}, want {LocalTradeTaxWriter.MaxTaxPermille}");
            }
            int reopened = await ReopenTaxPermille(backend, portNo);
            if (reopened != LocalTradeTaxWriter.MaxTaxPermille)
            {
                throw new Exception($"tax over-max round-trip: stored={reopened}, want {LocalTradeTaxWriter.MaxTaxPermille}");
            }
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // (49) A negative write is STORED as 0 (proven by the raw stored value — the write clamps, not
        // only the read floor). Mirror of go TestSetTaxPermille_ClampsNegativeToZero.
        private static async UniTask TestTaxWriterClampsNegativeToZero()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();

            const int portNo = 880057;

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var taxDb = new LocalTradeTaxDatabase(backend);
            var taxModel = new LocalTradeTaxModel();
            taxModel.LoadFrom(new List<TradeTaxPermilleRow>(), backend.ActiveSaveId.GetValueOrDefault());
            var writer = new LocalTradeTaxWriter(taxModel, taxDb);

            await writer.SetTaxPermilleAsync(portNo, -250);

            // Raw stored value must be 0, not -250 (proving the WRITE clamped — a read floor alone would
            // also yield 0 on read, so the raw assertion is what distinguishes the two).
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            string key = LocalTradeTaxDatabase.ServerKey(LocalTradePricePercentModel.LocalServerId);
            string value;
            using (var raw = OpenRaw())
            {
                value = raw.ExecuteScalar<string>("SELECT value FROM redis WHERE key = ?", key);
            }
            var parsed = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, int>>(value);
            if (parsed == null || !parsed.TryGetValue(portNo.ToString(), out int storedPermille)
                || storedPermille != 0)
            {
                throw new Exception(
                    $"tax negative clamp: raw stored '{value}' for port {portNo} is not 0 (write must clamp)");
            }
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // Drains + reopens the DB and reads back one port's tax permille through a fresh tax model.
        private static async UniTask<int> ReopenTaxPermille(LocalBackendImpl backend, int portNo)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var taxDb = new LocalTradeTaxDatabase(backend);
            List<TradeTaxPermilleRow> rows = await taxDb.GetActiveSaveTaxRowsAsync();
            var model = new LocalTradeTaxModel();
            model.LoadFrom(rows, backend.ActiveSaveId.GetValueOrDefault());
            return model.GetTaxPermille(portNo);
        }

        // =====================================================================
        // §catch-up (LocalTradePricePercentCatchup — wall-clock recovery advancement)
        // =====================================================================

        // Builds a catch-up subject directly (not via the trade backend) for deterministic control of
        // the elapsed-time math: a fresh 시세 + commerce model stamped for the active save, a seeded
        // MeanReversionRng, and the real pricePercent DB. commerceLevelForWalkPort > 0 seeds the mean-reversion port's commerce so
        // the recovery bias is strong (single-player defaults to level 1).
        private static async UniTask<(LocalTradePricePercentModel, LocalTradePricePercentDatabase, LocalTradePricePercentCatchup)>
            BuildCatchupSubject(LocalBackendImpl backend, int seed, int commerceLevelForWalkPort)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var pricePercentDb = new LocalTradePricePercentDatabase(backend);
            var pricePercentModel = new LocalTradePricePercentModel();
            pricePercentModel.LoadFrom(new List<TradePricePercentRow>(), backend.ActiveSaveId.GetValueOrDefault());
            var commerceModel = new LocalTownCommerceModel();
            commerceModel.LoadFrom(new List<TownCommerceRow>(), backend.ActiveSaveId.GetValueOrDefault());
            if (commerceLevelForWalkPort > 0)
            {
                commerceModel.SetCommerce(walkPortNo, commerceLevelForWalkPort, 0);
            }
            // An empty (no active event), active-save-stamped event model + its DB — the catch-up's event
            // pass freshness guard needs it loaded; with a real MeanReversionRng the 0.1% occurrence rarely
            // fires, so the mean-reversion recovery assertions stay deterministic for these seeds.
            var eventModel = new LocalTradeEventModel();
            eventModel.LoadFrom(new List<TradeEventRow>(), backend.ActiveSaveId.GetValueOrDefault());
            var eventDb = new LocalTradeEventDatabase(backend);
            var commerceDb = new LocalTownCommerceDatabase(backend);
            var catchup = new LocalTradePricePercentCatchup(
                backend, new CmsProvider(), pricePercentModel, commerceModel, pricePercentDb,
                new MeanReversionRng(seed), eventModel, eventDb, commerceDb);
            return (pricePercentModel, pricePercentDb, catchup);
        }

        // The far-from-100 start percent for the mean-reversion goods (inside its band): the upper bound when the
        // band reaches above 100, else the lower bound. Guarantees a non-zero deviation to recover from.
        private static int FarStartPercent()
        {
            return walkGoodsUpper > 100 ? walkGoodsUpper : walkGoodsLower;
        }

        // (50) A far-from-100 percent recovers TOWARD 100 over N elapsed hours; the settlement port
        // (No 1) is EXCLUDED from the mean reversion; and the last-advanced stamp advances by exactly
        // appliedSteps*interval, preserving the sub-hour remainder. Mirror of go
        // TestRunMeanReversionCycle_RecoversTowardPivot + _ExcludesSettlementPort.
        private static async UniTask TestCatchupRecoversTowardPivot()
        {
            if (walkPortNo == 0 || walkGoodsNo == 0)
            {
                Debug.Log("[RunLocalTradeTests] catch-up recovery skipped (no mean-reversion port/goods in CMS)");
                return;
            }
            int start = FarStartPercent();
            if (start == 100)
            {
                Debug.Log("[RunLocalTradeTests] catch-up recovery skipped (mean-reversion goods band has no deviation)");
                return;
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();
            (LocalTradePricePercentModel pricePercentModel, LocalTradePricePercentDatabase pricePercentDb, LocalTradePricePercentCatchup catchup) =
                await BuildCatchupSubject(backend, seed: 7, commerceLevelForWalkPort: 10);

            pricePercentModel.SetPercent(walkPortNo, walkGoodsNo, start);
            const int settlementSentinel = 177; // a sentinel at the settlement port (No 1) — never mean-reverted.
            pricePercentModel.SetPercent(1, walkGoodsNo, settlementSentinel);

            const long nowSec = 1_700_000_000L;
            const int elapsedIntervals = 300;   // < MaxCatchupSteps so all steps apply.
            const long remainderSec = 300;      // sub-interval (< IntervalSec) — must survive the advance.
            long lastAdvanced = nowSec - ((long)elapsedIntervals * LocalTradePricePercentCatchup.IntervalSec + remainderSec);
            await pricePercentDb.SetTradePricePercentLastAdvancedAsync(lastAdvanced);

            int applied = await catchup.RunCatchupAsync(nowSec);
            if (applied != elapsedIntervals)
            {
                throw new Exception($"catch-up applied={applied}, want {elapsedIntervals}");
            }

            int end = pricePercentModel.GetPercent(walkPortNo, walkGoodsNo);
            int startDev = System.Math.Abs(start - 100);
            int endDev = System.Math.Abs(end - 100);
            if (endDev >= startDev)
            {
                throw new Exception(
                    $"catch-up recovery: end={end} (dev {endDev}) did not move toward 100 from start={start} (dev {startDev})");
            }
            if (end < walkGoodsLower || end > walkGoodsUpper)
            {
                throw new Exception($"catch-up recovery: end={end} escaped band [{walkGoodsLower},{walkGoodsUpper}]");
            }

            // Settlement port (No 1) is excluded — the sentinel is untouched.
            if (pricePercentModel.GetPercent(1, walkGoodsNo) != settlementSentinel)
            {
                throw new Exception(
                    $"catch-up: settlement port (No 1) was mean-reverted — sentinel {settlementSentinel} -> " +
                    $"{pricePercentModel.GetPercent(1, walkGoodsNo)}");
            }

            // Stamp advanced by exactly applied*interval (sub-interval remainder preserved, NOT set to now).
            long newStamp = (await pricePercentDb.GetTradePricePercentLastAdvancedAsync()).Value;
            if (newStamp != lastAdvanced + (long)applied * LocalTradePricePercentCatchup.IntervalSec)
            {
                throw new Exception(
                    $"catch-up stamp={newStamp}, want {lastAdvanced + (long)applied * LocalTradePricePercentCatchup.IntervalSec}");
            }
            if (nowSec - newStamp != remainderSec)
            {
                throw new Exception($"catch-up remainder={nowSec - newStamp}, want {remainderSec} preserved");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // (51) An elapsed time far beyond the cap applies EXACTLY MaxCatchupSteps cycles, and the stamp
        // advances by only cap*interval (the leftover whole-intervals are dropped for the next login to
        // re-cap). Bounds login cost.
        private static async UniTask TestCatchupStepsCapped()
        {
            if (walkPortNo == 0 || walkGoodsNo == 0)
            {
                Debug.Log("[RunLocalTradeTests] catch-up cap skipped (no mean-reversion port/goods in CMS)");
                return;
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();
            (LocalTradePricePercentModel pricePercentModel, LocalTradePricePercentDatabase pricePercentDb, LocalTradePricePercentCatchup catchup) =
                await BuildCatchupSubject(backend, seed: 11, commerceLevelForWalkPort: 10);

            pricePercentModel.SetPercent(walkPortNo, walkGoodsNo, FarStartPercent());

            const long nowSec = 1_700_000_000L;
            const int overshoot = 50; // whole intervals beyond the cap that must be dropped.
            long lastAdvanced = nowSec - (long)(LocalTradePricePercentCatchup.MaxCatchupSteps + overshoot) * LocalTradePricePercentCatchup.IntervalSec;
            await pricePercentDb.SetTradePricePercentLastAdvancedAsync(lastAdvanced);

            int applied = await catchup.RunCatchupAsync(nowSec);
            if (applied != LocalTradePricePercentCatchup.MaxCatchupSteps)
            {
                throw new Exception($"catch-up cap: applied={applied}, want {LocalTradePricePercentCatchup.MaxCatchupSteps}");
            }
            long newStamp = (await pricePercentDb.GetTradePricePercentLastAdvancedAsync()).Value;
            long wantStamp = lastAdvanced + (long)LocalTradePricePercentCatchup.MaxCatchupSteps * LocalTradePricePercentCatchup.IntervalSec;
            if (newStamp != wantStamp)
            {
                throw new Exception($"catch-up cap stamp={newStamp}, want {wantStamp} (cap*interval only)");
            }
            // The overshoot whole-intervals remain unapplied (the next login re-caps them).
            if (nowSec - newStamp != (long)overshoot * LocalTradePricePercentCatchup.IntervalSec)
            {
                throw new Exception($"catch-up cap leftover={nowSec - newStamp}, want {(long)overshoot * LocalTradePricePercentCatchup.IntervalSec}");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // (52) A brand-new save (absent stamp) anchors the stamp to "now" and runs ZERO cycles — no
        // retro-advance on a fresh save. The seeded in-memory percent is left untouched.
        private static async UniTask TestCatchupFreshSaveAnchorsNoWalk()
        {
            if (walkPortNo == 0 || walkGoodsNo == 0)
            {
                Debug.Log("[RunLocalTradeTests] catch-up fresh-save skipped (no mean-reversion port/goods in CMS)");
                return;
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();
            (LocalTradePricePercentModel pricePercentModel, LocalTradePricePercentDatabase pricePercentDb, LocalTradePricePercentCatchup catchup) =
                await BuildCatchupSubject(backend, seed: 13, commerceLevelForWalkPort: 10);

            int seeded = FarStartPercent();
            pricePercentModel.SetPercent(walkPortNo, walkGoodsNo, seeded);

            const long nowSec = 1_700_000_000L;
            int applied = await catchup.RunCatchupAsync(nowSec); // no stamp yet => anchor only.
            if (applied != 0)
            {
                throw new Exception($"fresh-save catch-up applied={applied}, want 0 (no retro-advance)");
            }
            long? stamp = await pricePercentDb.GetTradePricePercentLastAdvancedAsync();
            if (stamp == null || stamp.Value != nowSec)
            {
                throw new Exception($"fresh-save catch-up stamp={(stamp == null ? "null" : stamp.Value.ToString())}, want {nowSec}");
            }
            if (pricePercentModel.GetPercent(walkPortNo, walkGoodsNo) != seeded)
            {
                throw new Exception(
                    $"fresh-save catch-up mean-reverted the seed {seeded} -> {pricePercentModel.GetPercent(walkPortNo, walkGoodsNo)}");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // (53) Percents moved by the catch-up are WRITE-THROUGH-persisted and survive a REAL DB reopen
        // (the localbackend twin of the go cycle's HMSET-back). Runs a multi-hour catch-up, captures the
        // in-memory mean-reverted value, reopens the DB, reloads the 시세 model, and asserts they match.
        private static async UniTask TestCatchupPersistRoundTrip()
        {
            if (walkPortNo == 0 || walkGoodsNo == 0)
            {
                Debug.Log("[RunLocalTradeTests] catch-up persist skipped (no mean-reversion port/goods in CMS)");
                return;
            }
            int start = FarStartPercent();
            if (start == 100)
            {
                Debug.Log("[RunLocalTradeTests] catch-up persist skipped (mean-reversion goods band has no deviation)");
                return;
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();
            (LocalTradePricePercentModel pricePercentModel, LocalTradePricePercentDatabase pricePercentDb, LocalTradePricePercentCatchup catchup) =
                await BuildCatchupSubject(backend, seed: 17, commerceLevelForWalkPort: 10);

            pricePercentModel.SetPercent(walkPortNo, walkGoodsNo, start);

            const long nowSec = 1_700_000_000L;
            const int elapsedIntervals = 100;
            long lastAdvanced = nowSec - (long)elapsedIntervals * LocalTradePricePercentCatchup.IntervalSec;
            await pricePercentDb.SetTradePricePercentLastAdvancedAsync(lastAdvanced);

            int applied = await catchup.RunCatchupAsync(nowSec);
            if (applied != elapsedIntervals)
            {
                throw new Exception($"catch-up persist applied={applied}, want {elapsedIntervals}");
            }
            int inMemory = pricePercentModel.GetPercent(walkPortNo, walkGoodsNo);
            if (inMemory == start)
            {
                throw new Exception("catch-up persist: percent never moved — cannot verify persistence");
            }

            // REAL reopen: drain the pool, reload the model from the reopened DB, assert it matches.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var reopenDb = new LocalTradePricePercentDatabase(backend);
            List<TradePricePercentRow> reopened = await reopenDb.GetActiveSaveTradePricePercentRowsAsync();
            var reopenModel = new LocalTradePricePercentModel();
            reopenModel.LoadFrom(reopened, backend.ActiveSaveId.GetValueOrDefault());
            int got = reopenModel.GetPercent(walkPortNo, walkGoodsNo);
            if (got != inMemory)
            {
                throw new Exception(
                    $"catch-up persist: after reopen GetPercent({walkPortNo},{walkGoodsNo})={got}, want {inMemory}");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // Resolves a NON-settlement port (No >= 2) + a tradable goods with a valid band — the
        // (port, goods) the catch-up tests seed + observe.
        private static void ResolveWalkTarget()
        {
            walkPortNo = 0;
            walkGoodsNo = 0;
            foreach (CmsPortRow port in CmsManager.GetAllPortRows())
            {
                if (port != null && port.No >= 2)
                {
                    walkPortNo = port.No;
                    break;
                }
            }
            foreach (CmsGoodsRow goods in CmsManager.GetAllGoodsRows())
            {
                if (goods == null || !goods.IsTradable)
                {
                    continue;
                }
                if (goods.LowerLimitPricePercent > 0
                    && goods.UpperLimitPricePercent >= goods.LowerLimitPricePercent)
                {
                    walkGoodsNo = goods.No;
                    walkGoodsLower = goods.LowerLimitPricePercent;
                    walkGoodsUpper = goods.UpperLimitPricePercent;
                    break;
                }
            }
        }

        // =====================================================================
        // §events — 교역 이벤트(phase 5) occurrence/retention/band + impact + persist + wire
        // =====================================================================

        // Builds a catch-up subject wired to an INJECTED rng (a ScriptedRng for the event pass tests) +
        // a fresh, active-save-stamped event + 시세 + commerce model, returning the event model/db + the
        // 시세 model/db + the catch-up. Lets the occurrence/retention/type/band-override dice be pinned.
        private static async UniTask<(LocalTradeEventModel, ILocalTradeEventDatabase, LocalTradePricePercentModel, LocalTradePricePercentDatabase, LocalTradePricePercentCatchup)>
            BuildEventCatchupSubject(LocalBackendImpl backend, IMeanReversionRng rng)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var pricePercentDb = new LocalTradePricePercentDatabase(backend);
            var pricePercentModel = new LocalTradePricePercentModel();
            pricePercentModel.LoadFrom(new List<TradePricePercentRow>(), backend.ActiveSaveId.GetValueOrDefault());
            var commerceModel = new LocalTownCommerceModel();
            commerceModel.LoadFrom(new List<TownCommerceRow>(), backend.ActiveSaveId.GetValueOrDefault());
            var eventDb = new LocalTradeEventDatabase(backend);
            var eventModel = new LocalTradeEventModel();
            eventModel.LoadFrom(new List<TradeEventRow>(), backend.ActiveSaveId.GetValueOrDefault());
            var commerceDb = new LocalTownCommerceDatabase(backend);
            var catchup = new LocalTradePricePercentCatchup(
                backend, new CmsProvider(), pricePercentModel, commerceModel, pricePercentDb, rng, eventModel, eventDb,
                commerceDb);
            return (eventModel, eventDb, pricePercentModel, pricePercentDb, catchup);
        }

        // (64) A scripted rng forcing every occurrence dice to hit (UpTo always 0 < OccurProbBp) makes the
        // catch-up's event pass set Soar (type = Soar + UpTo(3)=0) on the mean-reversion goods, and the
        // following mean-reversion cycle then FORCES the 시세 into the Soar band (next = Soar.Lower +
        // UpTo(span)=Soar.Lower). Pins both the occurrence/type pass AND the band override.
        private static async UniTask TestEventOccurrenceAndBandOverride()
        {
            if (walkPortNo == 0 || walkGoodsNo == 0)
            {
                Debug.Log("[RunLocalTradeTests] event occurrence skipped (no mean-reversion port/goods in CMS)");
                return;
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();
            (LocalTradeEventModel eventModel, ILocalTradeEventDatabase _, LocalTradePricePercentModel pricePercentModel,
                LocalTradePricePercentDatabase pricePercentDb, LocalTradePricePercentCatchup catchup) =
                await BuildEventCatchupSubject(backend, new ScriptedRng(sign: 0, upTo: 0, pct: 0));

            const long nowSec = 1_700_000_000L;
            long lastAdvanced = nowSec - LocalTradePricePercentCatchup.IntervalSec; // exactly one interval ⇒ 1 cycle.
            await pricePercentDb.SetTradePricePercentLastAdvancedAsync(lastAdvanced);

            int applied = await catchup.RunCatchupAsync(nowSec);
            if (applied != 1)
            {
                throw new Exception($"event pass: applied={applied}, want 1");
            }
            if (eventModel.GetEvent(walkPortNo, walkGoodsNo) != ETradeEventType.Soar)
            {
                throw new Exception(
                    $"event occurrence: (walkPort,walkGoods) got {eventModel.GetEvent(walkPortNo, walkGoodsNo)}, want Soar");
            }
            int percent = pricePercentModel.GetPercent(walkPortNo, walkGoodsNo);
            int lo = LocalTradePricePercentCvar.Schedule.TradeEvent.Soar.Lower;
            int hi = LocalTradePricePercentCvar.Schedule.TradeEvent.Soar.Upper;
            if (percent < lo || percent > hi)
            {
                throw new Exception($"event band override: 시세 {percent} escaped Soar band [{lo},{hi}]");
            }
            if (percent != lo)
            {
                throw new Exception($"event band override: 시세 {percent}, want {lo} (Soar.Lower + UpTo(0))");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // (65) An already-active event whose retention dice FAILS (UpTo(9999)=9999 >= RetainProbBp) is
        // cleared by the pass; the same scripted value makes every occurrence dice miss, so only the
        // pre-seeded event is touched.
        private static async UniTask TestEventRetentionDelete()
        {
            if (walkPortNo == 0 || walkGoodsNo == 0)
            {
                Debug.Log("[RunLocalTradeTests] event retention-delete skipped (no mean-reversion port/goods in CMS)");
                return;
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();
            (LocalTradeEventModel eventModel, ILocalTradeEventDatabase _, LocalTradePricePercentModel _,
                LocalTradePricePercentDatabase pricePercentDb, LocalTradePricePercentCatchup catchup) =
                await BuildEventCatchupSubject(backend, new ScriptedRng(sign: 0, upTo: 9999, pct: 0));

            eventModel.SetEvent(walkPortNo, walkGoodsNo, ETradeEventType.Slump);

            const long nowSec = 1_700_000_000L;
            await pricePercentDb.SetTradePricePercentLastAdvancedAsync(nowSec - LocalTradePricePercentCatchup.IntervalSec);
            await catchup.RunCatchupAsync(nowSec);

            if (eventModel.GetEvent(walkPortNo, walkGoodsNo) != ETradeEventType.None)
            {
                throw new Exception(
                    $"retention-delete: event still {eventModel.GetEvent(walkPortNo, walkGoodsNo)}, want None (deleted)");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // (66) An already-active event whose retention dice PASSES (UpTo(9999)=100 < RetainProbBp) is kept;
        // the same scripted value makes every occurrence dice miss (100 >= OccurProbBp), so nothing else
        // changes.
        private static async UniTask TestEventRetentionKeep()
        {
            if (walkPortNo == 0 || walkGoodsNo == 0)
            {
                Debug.Log("[RunLocalTradeTests] event retention-keep skipped (no mean-reversion port/goods in CMS)");
                return;
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();
            (LocalTradeEventModel eventModel, ILocalTradeEventDatabase _, LocalTradePricePercentModel _,
                LocalTradePricePercentDatabase pricePercentDb, LocalTradePricePercentCatchup catchup) =
                await BuildEventCatchupSubject(backend, new ScriptedRng(sign: 0, upTo: 100, pct: 0));

            eventModel.SetEvent(walkPortNo, walkGoodsNo, ETradeEventType.Slump);

            const long nowSec = 1_700_000_000L;
            await pricePercentDb.SetTradePricePercentLastAdvancedAsync(nowSec - LocalTradePricePercentCatchup.IntervalSec);
            await catchup.RunCatchupAsync(nowSec);

            if (eventModel.GetEvent(walkPortNo, walkGoodsNo) != ETradeEventType.Slump)
            {
                throw new Exception(
                    $"retention-keep: event {eventModel.GetEvent(walkPortNo, walkGoodsNo)}, want Slump (kept)");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // (67) The impact 보정 for a NOT-in-market goods (reachable only via SELL): Shortage SKIPS the move
        // (ApplyImpact returns false, 시세 unchanged); Glut OVER-APPLIES by ×ImpactMultBp/10000 (a strictly
        // larger move, exactly ×2 of the no-event move in the undamped interior); an IN-market goods with
        // the SAME Glut event is UNCHANGED (the 보정 is not-in-market only). No DB — pure economy.
        private static UniTask TestEventImpactBoost()
        {
            if (notInMarketGoodsNo == 0)
            {
                Debug.Log("[RunLocalTradeTests] event impact skipped (no not-in-market goods in CMS)");
                return UniTask.CompletedTask;
            }
            var cms = new CmsProvider();
            CmsGoodsRow nim = cms.GetGoods(new GoodsNo(notInMarketGoodsNo));
            if (nim == null || nim.BasePrice <= 0
                || nim.LowerLimitPricePercent <= 0 || nim.UpperLimitPricePercent <= nim.LowerLimitPricePercent)
            {
                Debug.Log("[RunLocalTradeTests] event impact skipped (not-in-market goods has no usable band/price)");
                return UniTask.CompletedTask;
            }
            int lower = nim.LowerLimitPricePercent;
            int upper = nim.UpperLimitPricePercent;

            var pricePercent = new LocalTradePricePercentModel();
            pricePercent.LoadFrom(new List<TradePricePercentRow>(), new SaveId(0L));
            var tax = new LocalTradeTaxModel();
            tax.LoadFrom(new List<TradeTaxPermilleRow>(), new SaveId(0L));
            var commerce = new LocalTownCommerceModel();
            commerce.LoadFrom(new List<TownCommerceRow>(), new SaveId(0L));
            var bought = new LocalTradeBoughtModel();
            bought.LoadFrom(new List<TradeBoughtRow>(), new SaveId(0L));
            var eventModel = new LocalTradeEventModel();
            eventModel.LoadFrom(new List<TradeEventRow>(), new SaveId(0L));
            var economy = new LocalBackendTradeEconomy(
                cms, pricePercent, tax, commerce, bought, eventModel,
                new LocalTownInvestAccumModel(), null, null); // pure-math: never calls Invest.

            var port = new PortNo(tradePortNo);
            var goods = new GoodsNo(notInMarketGoodsNo);

            // Baseline (no event): a sell from the band ceiling (max room below) moves by `dBase`.
            pricePercent.SetPercent(tradePortNo, notInMarketGoodsNo, upper);
            bool movedBase = economy.ApplyImpact(port, goods, 1, -1, upper);
            double dBase = upper - pricePercent.GetPercentRaw(tradePortNo, notInMarketGoodsNo);
            if (!movedBase || dBase <= 0)
            {
                Debug.Log("[RunLocalTradeTests] event impact skipped (baseline sell produced no move for this goods)");
                return UniTask.CompletedTask;
            }

            // Shortage + not-in-market ⇒ the move is SKIPPED entirely (returns false, 시세 untouched).
            pricePercent.SetPercent(tradePortNo, notInMarketGoodsNo, upper);
            eventModel.SetEvent(tradePortNo, notInMarketGoodsNo, ETradeEventType.Shortage);
            bool movedShortage = economy.ApplyImpact(port, goods, 1, -1, upper);
            if (movedShortage || pricePercent.GetPercentRaw(tradePortNo, notInMarketGoodsNo) != upper)
            {
                throw new Exception(
                    $"event impact Shortage: expected SKIP (no move), moved={movedShortage}, 시세={pricePercent.GetPercentRaw(tradePortNo, notInMarketGoodsNo)} (want {upper})");
            }

            // Glut + not-in-market ⇒ over-applied: exactly ×ImpactMultBp/10000 of the baseline move (the
            // seed is far from the floor so neither move clamps).
            pricePercent.SetPercent(tradePortNo, notInMarketGoodsNo, upper);
            eventModel.SetEvent(tradePortNo, notInMarketGoodsNo, ETradeEventType.Glut);
            economy.ApplyImpact(port, goods, 1, -1, upper);
            double dGlut = upper - pricePercent.GetPercentRaw(tradePortNo, notInMarketGoodsNo);
            double mult = LocalTradePricePercentCvar.Schedule.TradeEvent.Glut.ImpactMultBp / 10000.0;
            if (!(dGlut > dBase) || System.Math.Abs(dGlut - dBase * mult) > 1e-6)
            {
                throw new Exception(
                    $"event impact Glut: dGlut={dGlut}, want dBase×{mult}={dBase * mult} (and > dBase={dBase})");
            }

            // In-market goods with the SAME Glut event ⇒ UNCHANGED (보정 is not-in-market only). Compare the
            // in-market move with vs without the event — they must be identical.
            var inMarketGoods = new GoodsNo(tradeGoodsNo);
            if (tradeBasePrice > 0 && cms.GetGoods(inMarketGoods) is CmsGoodsRow im
                && im.LowerLimitPricePercent > 0 && im.UpperLimitPricePercent > im.LowerLimitPricePercent)
            {
                int imUpper = im.UpperLimitPricePercent;
                pricePercent.SetPercent(tradePortNo, tradeGoodsNo, imUpper);
                economy.ApplyImpact(port, inMarketGoods, 1, -1, imUpper);
                double dInNoEvent = imUpper - pricePercent.GetPercentRaw(tradePortNo, tradeGoodsNo);

                pricePercent.SetPercent(tradePortNo, tradeGoodsNo, imUpper);
                eventModel.SetEvent(tradePortNo, tradeGoodsNo, ETradeEventType.Glut);
                economy.ApplyImpact(port, inMarketGoods, 1, -1, imUpper);
                double dInEvent = imUpper - pricePercent.GetPercentRaw(tradePortNo, tradeGoodsNo);

                if (System.Math.Abs(dInEvent - dInNoEvent) > 1e-9)
                {
                    throw new Exception(
                        $"event impact in-market: Glut changed the move ({dInNoEvent} -> {dInEvent}); in-market must be unchanged");
                }
            }

            return UniTask.CompletedTask;
        }

        // (68) A stored event is WRITE-THROUGH-persisted and survives a REAL DB reopen (the localbackend
        // twin of the go SetEvent HSET). Seeds an event, persists the port blob, reopens the DB, reloads a
        // fresh event model, and asserts it matches.
        private static async UniTask TestEventPersistRoundTrip()
        {
            if (walkPortNo == 0 || walkGoodsNo == 0)
            {
                Debug.Log("[RunLocalTradeTests] event persist skipped (no mean-reversion port/goods in CMS)");
                return;
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var eventDb = new LocalTradeEventDatabase(backend);
            var eventModel = new LocalTradeEventModel();
            eventModel.LoadFrom(new List<TradeEventRow>(), backend.ActiveSaveId.GetValueOrDefault());
            eventModel.SetEvent(walkPortNo, walkGoodsNo, ETradeEventType.Glut);
            await eventDb.SavePortEventsAsync(walkPortNo, eventModel.SnapshotPort(walkPortNo));

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var reopenDb = new LocalTradeEventDatabase(backend);
            List<TradeEventRow> reopened = await reopenDb.GetActiveSaveTradeEventRowsAsync();
            var reopenModel = new LocalTradeEventModel();
            reopenModel.LoadFrom(reopened, backend.ActiveSaveId.GetValueOrDefault());
            if (reopenModel.GetEvent(walkPortNo, walkGoodsNo) != ETradeEventType.Glut)
            {
                throw new Exception(
                    $"event persist: after reopen GetEvent({walkPortNo},{walkGoodsNo})={reopenModel.GetEvent(walkPortNo, walkGoodsNo)}, want Glut");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // (69) port_status surfaces each goods' active event on the wire (PortGoods.EventType) — the
        // localbackend twin of go computePortGoods setting co.FPortGoods.EventType. Seeds an event on the
        // trade goods (the fresh-save lazy catch-up only anchors the stamp, so the seed survives) and
        // asserts the published port_goods entry carries it.
        private static async UniTask TestEventComputePortGoodsCarriesEventType()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();

            TradeCtx ctx = await BuildTradeBackend(backend);
            ctx.EventModel.SetEvent(tradePortNo, tradeGoodsNo, ETradeEventType.Shortage);

            NetworkResponse<TradePortStatus> resp =
                await ctx.Trade.GetPortStatusAsync(new PortNo(tradePortNo));
            if (!resp.IsSuccess)
            {
                throw new Exception($"event wire: port_status rejected, Code={CodeOfPortStatus(resp)}");
            }
            PortGoods pg = FindGoods(resp.Data.Goods, tradeGoodsNo);
            if (pg == null)
            {
                throw new Exception($"event wire: no PortGoods entry for goods {tradeGoodsNo}");
            }
            if (pg.EventType != ETradeEventType.Shortage)
            {
                throw new Exception($"event wire: PortGoods.EventType={pg.EventType}, want Shortage");
            }
            // A goods with NO event must carry None (default), proving the field is per-goods, not blanket.
            if (notInMarketGoodsNo != 0)
            {
                PortGoods other = FindGoods(resp.Data.Goods, notInMarketGoodsNo);
                if (other != null && other.EventType != ETradeEventType.None)
                {
                    throw new Exception($"event wire: un-evented goods {notInMarketGoodsNo} EventType={other.EventType}, want None");
                }
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // =====================================================================
        // §US-07 — the charged buy total + recorded AverageCost use ONE 시세 percent
        // =====================================================================

        // (54) With a non-100 시세 percent + a tax in play, a buy charges the TAX-INCLUDED total and
        // records the PRE-TAX unit AverageCost computed from the SAME percent read (the single-read
        // refactor — go buy.go). Asserts the charged gold == GetBuyTotalWithPercent and the cargo slot
        // AverageCost == GetBuyPriceWithPercent for that one percent, so the two can never disagree.
        private static async UniTask TestUs07BuyChargedTotalMatchesAverageCost()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const int percent = 130; // a distinctive non-100 시세 so percent threading is observable.
            const int taxPermille = 100; // 10% — tax lives only on the total, not the unit basis.
            const int count = 7;

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                SetItemAmountCost(raw, userId, GoldItemNo, 1_000_000_000L, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx, null); // docked, empty hold.
            }

            // Persist a non-100 시세 percent + a tax so BuildTradeBackend loads them into the economy.
            var pricePercentDb = new LocalTradePricePercentDatabase(backend);
            var pricePercentSeed = new LocalTradePricePercentModel();
            pricePercentSeed.LoadFrom(new List<TradePricePercentRow>(), backend.ActiveSaveId.GetValueOrDefault());
            pricePercentSeed.SetPercent(tradePortNo, tradeGoodsNo, percent);
            await pricePercentDb.SavePortPercentsAsync(tradePortNo, pricePercentSeed.SnapshotPort(tradePortNo));

            var taxDb = new LocalTradeTaxDatabase(backend);
            var taxSeed = new LocalTradeTaxModel();
            taxSeed.LoadFrom(new List<TradeTaxPermilleRow>(), backend.ActiveSaveId.GetValueOrDefault());
            taxSeed.SetTaxPermille(tradePortNo, taxPermille);
            await taxDb.SaveTaxPermillesAsync(taxSeed.Snapshot());

            TradeCtx ctx = await BuildTradeBackend(backend);

            // The economy loaded the seeded percent + tax (the lazy catch-up on a fresh save only
            // anchors the stamp — no mean reversion — so the percent is preserved).
            int loadedPercent = ctx.Economy.GetPercent(new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo));
            if (loadedPercent != percent)
            {
                throw new Exception($"US-07: loaded percent={loadedPercent}, want {percent} (catch-up must not mean-revert a fresh save)");
            }

            int expectedTotal = ctx.Economy.GetBuyTotal(new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), count);
            int expectedUnit = ctx.Economy.GetBuyPrice(new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo));

            // The single-read path (percent SUPPLIED) reproduces the read-twice path exactly.
            int viaPercentTotal = ctx.Economy.GetBuyTotalWithPercent(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), count, loadedPercent);
            int viaPercentUnit = ctx.Economy.GetBuyPriceWithPercent(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), loadedPercent);
            if (viaPercentTotal != expectedTotal || viaPercentUnit != expectedUnit)
            {
                throw new Exception(
                    $"US-07: WithPercent variants ({viaPercentTotal}/{viaPercentUnit}) != read-twice ({expectedTotal}/{expectedUnit})");
            }

            TradeBuy buy = null;
            ItemDiffEvent diff = null;
            Action<TradeBuy> buyHandler = e => buy = e;
            Action<ItemDiffEvent> diffHandler = e => diff = e;
            ctx.Bus.Subscribe(buyHandler);
            ctx.Bus.Subscribe(diffHandler);
            NetworkResponse<TradeBuy> resp;
            try
            {
                resp = await ctx.Trade.BuyAsync(
                    new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), expectedTotal, count);
            }
            finally
            {
                ctx.Bus.Unsubscribe(buyHandler);
                ctx.Bus.Unsubscribe(diffHandler);
            }
            if (!resp.IsSuccess)
            {
                throw new Exception($"US-07 buy rejected, Code={CodeOfBuy(resp)}");
            }

            // The recorded cargo AverageCost is the PRE-TAX unit price for THIS percent.
            FleetCargo slot = FindCargo(buy.Fleet, tradeGoodsItemNo);
            if (slot == null || slot.AverageCost != expectedUnit)
            {
                throw new Exception(
                    $"US-07: cargo AverageCost={(slot == null ? "missing" : slot.AverageCost.ToString())}, " +
                    $"want the pre-tax unit {expectedUnit} for percent {percent}");
            }

            // The charged gold is the TAX-INCLUDED total for THIS percent (the negative ItemDiff).
            Item gd = diff == null ? null : FindItem(new List<Item>(diff.Items), GoldItemNo);
            if (gd == null || (long)gd.Amount != -(long)expectedTotal)
            {
                throw new Exception(
                    "US-07: charged gold=" +
                    $"{(gd == null ? "missing" : ((long)gd.Amount).ToString())}, want {-(long)expectedTotal}");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // =====================================================================
        // §sell gate 8.5 + §port_status freshness — reject-path coverage
        // =====================================================================

        // (55) SellReject_NoGoldRow_InvalidState: SellAsync gate 8.5 rejects InvalidState when the user
        // holds NO gold item row (go sell.go:135-139 parity — a missing gold row would silently credit
        // nothing while the cargo decrement still committed, losing the proceeds). Seeds a sufficient
        // cargo slot for the tradable goods (so gates 7/8 pass), DELETEs the gold row, sends the correct
        // sell total, and asserts the reject AND that the rejected sell mutated NOTHING (the persisted
        // cargo is untouched — the reject fires before the tx).
        private static async UniTask TestSellRejectNoGoldRowInvalidState()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const int B = 8; // cargo slot amount.
            const int N = 5; // sell fewer than the slot holds → gate 7 (cargo) passes.
            int total = ExpectedSellTotal(tradePortNo, tradeGoodsNo, N); // correct total → gate 8 passes.

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                // No gold row: DELETE any seeded gold stack so the item model loads WITHOUT one
                // (HasStack(gold, 0) is then false → gate 8.5 rejects).
                raw.Execute("DELETE FROM items WHERE user_id = ? AND item_no = ?", userId, GoldItemNo);
                SetFleetCargo(raw, userId, fleetIdx, CargoJson(tradeGoodsItemNo, B, tradeBasePrice));
            }

            TradeCtx ctx = await BuildTradeBackend(backend);
            NetworkResponse<TradeSell> resp = await ctx.Trade.SellAsync(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), total, N);
            AssertSellReject(resp, EErrorCode.InvalidState, "no gold row");

            // The rejected sell mutated nothing — the persisted cargo is still the full seeded amount.
            long persisted =
                await CargoAmountFromDb(userId, FirstFleetIdxFromDb(userId), tradeGoodsItemNo);
            if (persisted != B)
            {
                throw new Exception(
                    $"no-gold-row sell reject mutated cargo: persisted={persisted}, want {B}");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // (56) PortStatusReject_StaleModel_InvalidState: GetPortStatusAsync now applies the SAME
        // ModelsFresh() guard BuyAsync/SellAsync apply (the M2 fix). With the 시세/tax models stamped for a
        // DIFFERENT save than the active one (freshTradeModels: false — the save-switch window where the
        // trade loaders, Order 6/7, had not yet repopulated 시세/tax), port_status must reject InvalidState
        // rather than price against the previous save's percent/tax. The contrast build (fresh models)
        // proves the guard — not some other gate — is what rejects: the same port SUCCEEDS when fresh.
        private static async UniTask TestPortStatusRejectStaleModelInvalidState()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();

            // Stale 시세/tax models → ModelsFresh() false → InvalidState (the M2 guard).
            TradeCtx staleCtx = await BuildTradeBackend(backend, freshTradeModels: false);
            NetworkResponse<TradePortStatus> staleResp =
                await staleCtx.Trade.GetPortStatusAsync(new PortNo(tradePortNo));
            if (staleResp.IsSuccess || CodeOfPortStatus(staleResp) != EErrorCode.InvalidState)
            {
                throw new Exception(
                    "stale-model port_status Code=" +
                    $"{CodeOfPortStatus(staleResp)}, want InvalidState (the M2 freshness guard)");
            }

            // Contrast: the SAME port with FRESH models succeeds — confirming the reject above is the
            // freshness guard and not the port/CMS gate or an unrelated failure.
            TradeCtx freshCtx = await BuildTradeBackend(backend);
            NetworkResponse<TradePortStatus> freshResp =
                await freshCtx.Trade.GetPortStatusAsync(new PortNo(tradePortNo));
            if (!freshResp.IsSuccess)
            {
                throw new Exception(
                    $"fresh-model port_status rejected, Code={CodeOfPortStatus(freshResp)} " +
                    "(the freshness guard must pass when the trade models are loaded for the active save)");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // =====================================================================
        // §buyableCount phase-3 (구매 가능 수량 / 재입고) — stock formula, bought tally, window reset
        // =====================================================================

        // (57) The stock formula scales the resolved goods' CMS BaseBuyableAmount by the port's commerce
        // level: lv1 ⇒ ×1.0, each level above adds CommerceLevelWeight/1000 (=+10% at 100). Mirror of go
        // TestComputeBuyableStock_CommerceLevelWeight, exercised through the economy seam's GetBuyableCount
        // (the formula is private). Skipped if the resolved goods has base 0 (SOLD OUT — stock 0).
        private static UniTask TestBuyableCountStockFormula()
        {
            int baseAmt = ResolvedBaseBuyableAmount();
            if (baseAmt <= 0)
            {
                Debug.Log("[RunLocalTradeTests] stock-formula skipped (resolved goods has base 0 / SOLD OUT)");
                return UniTask.CompletedTask;
            }
            var port = new PortNo(tradePortNo);
            var goods = new GoodsNo(tradeGoodsNo);
            long now = LocalTradeBoughtModel.NowSec();
            foreach (int lv in new[] { 1, 2, 5, 10 })
            {
                var commerce = new LocalTownCommerceModel();
                commerce.LoadFrom(new List<TownCommerceRow>(), new SaveId(0L));
                commerce.SetCommerce(tradePortNo, lv, 0);
                var bought = new LocalTradeBoughtModel();
                bought.LoadFrom(new List<TradeBoughtRow>(), new SaveId(0L));
                ILocalBackendTradeEconomy economy = EconomyWithCommerceAndBought(commerce, bought);
                int want = ExpectedStock(baseAmt, lv);
                int got = economy.GetBuyableCount(port, goods, now);
                if (got != want)
                {
                    throw new Exception($"stock formula lv{lv}: got {got}, want {want} (base {baseAmt})");
                }
            }
            return UniTask.CompletedTask;
        }

        // (58) remaining = stock − bought-this-window. lv1 default ⇒ stock == base. After recording 30
        // bought of the resolved goods, base−30 remain. Mirror of go TestGetBuyableCount_StockMinusBought.
        // Skipped if the resolved goods base < 31 (the buy amount).
        private static UniTask TestBuyableCountStockMinusBought()
        {
            int baseAmt = ResolvedBaseBuyableAmount();
            if (baseAmt < 31)
            {
                Debug.Log("[RunLocalTradeTests] stock-minus-bought skipped (resolved goods base < 31)");
                return UniTask.CompletedTask;
            }
            var port = new PortNo(tradePortNo);
            var goods = new GoodsNo(tradeGoodsNo);
            const long now = 1_000_000;
            var commerce = new LocalTownCommerceModel();
            commerce.LoadFrom(new List<TownCommerceRow>(), new SaveId(0L)); // lv1 ⇒ stock == base.
            var bought = new LocalTradeBoughtModel();
            bought.LoadFrom(new List<TradeBoughtRow>(), new SaveId(0L));
            ILocalBackendTradeEconomy economy = EconomyWithCommerceAndBought(commerce, bought);

            int fresh = economy.GetBuyableCount(port, goods, now);
            if (fresh != baseAmt)
            {
                throw new Exception($"fresh buyable: got {fresh}, want {baseAmt}");
            }
            bought.AddBought(tradePortNo, tradeGoodsItemNo, 30, now);
            int after = economy.GetBuyableCount(port, goods, now);
            if (after != baseAmt - 30)
            {
                throw new Exception($"after buying 30: got {after}, want {baseAmt - 30}");
            }
            return UniTask.CompletedTask;
        }

        // (59) BaseBuyableAmount 0 ⇒ GetBuyableCount 0 (SOLD OUT), regardless of how much has been
        // bought. Mirror of go TestGetBuyableCount_SoldOut. Skipped when no CMS market goods has base 0
        // (current CMS data has none — every Market row carries a positive base).
        private static UniTask TestBuyableCountSoldOut()
        {
            (int portNo, int goodsNo) = ResolveZeroBaseMarketGoods();
            if (portNo == 0)
            {
                Debug.Log(
                    "[RunLocalTradeTests] soldOut buyableCount skipped " +
                    "(no CMS market goods has BaseBuyableAmount 0)");
                return UniTask.CompletedTask;
            }
            var commerce = new LocalTownCommerceModel();
            commerce.LoadFrom(new List<TownCommerceRow>(), new SaveId(0L));
            var bought = new LocalTradeBoughtModel();
            bought.LoadFrom(new List<TradeBoughtRow>(), new SaveId(0L));
            ILocalBackendTradeEconomy economy = EconomyWithCommerceAndBought(commerce, bought);
            long now = LocalTradeBoughtModel.NowSec();

            // base 0 ⇒ stock 0 ⇒ remaining 0 (SOLD OUT), even with no prior bought tally.
            int got = economy.GetBuyableCount(new PortNo(portNo), new GoodsNo(goodsNo), now);
            if (got != 0)
            {
                throw new Exception($"soldOut goods (base 0): got {got}, want 0");
            }
            return UniTask.CompletedTask;
        }

        // (60) A goods not buyable at this port ⇒ 0: an unknown goods (not in CMS) AND a tradable goods
        // whose ItemNo is not in this port's Market (it can still appear in port_status for selling).
        // Mirror of go TestGetBuyableCount_NotInMarket. The not-in-market arm is skip-guarded when every
        // tradable goods is sold at the chosen port.
        private static UniTask TestBuyableCountNotBuyableHere()
        {
            var commerce = new LocalTownCommerceModel();
            commerce.LoadFrom(new List<TownCommerceRow>(), new SaveId(0L));
            var bought = new LocalTradeBoughtModel();
            bought.LoadFrom(new List<TradeBoughtRow>(), new SaveId(0L));
            ILocalBackendTradeEconomy economy = EconomyWithCommerceAndBought(commerce, bought);
            long now = LocalTradeBoughtModel.NowSec();

            int unknown = economy.GetBuyableCount(
                new PortNo(tradePortNo), new GoodsNo(UnknownGoodsNo()), now);
            if (unknown != 0)
            {
                throw new Exception($"unknown goods buyableCount={unknown}, want 0");
            }
            if (notInMarketGoodsNo != 0)
            {
                int got = economy.GetBuyableCount(
                    new PortNo(tradePortNo), new GoodsNo(notInMarketGoodsNo), now);
                if (got != 0)
                {
                    throw new Exception($"not-in-market goods buyableCount={got}, want 0");
                }
            }
            return UniTask.CompletedTask;
        }

        // (61) After the restock cycle elapses, the bought tally reads as 0 (lazy expiry on read) and the
        // next AddBought starts a fresh window. Mirror of go TestAddBought_WindowReset. Skipped if the
        // resolved goods base < 50.
        private static UniTask TestBuyableCountWindowReset()
        {
            int baseAmt = ResolvedBaseBuyableAmount();
            if (baseAmt < 50)
            {
                Debug.Log("[RunLocalTradeTests] window-reset skipped (resolved goods base < 50)");
                return UniTask.CompletedTask;
            }
            var port = new PortNo(tradePortNo);
            var goods = new GoodsNo(tradeGoodsNo);
            var commerce = new LocalTownCommerceModel();
            commerce.LoadFrom(new List<TownCommerceRow>(), new SaveId(0L)); // lv1 ⇒ stock == base.
            var bought = new LocalTradeBoughtModel();
            bought.LoadFrom(new List<TradeBoughtRow>(), new SaveId(0L));
            ILocalBackendTradeEconomy economy = EconomyWithCommerceAndBought(commerce, bought);
            long cycle = TradeGoodsRefillCycleSec.Value;
            const long t0 = 1_000_000;

            bought.AddBought(tradePortNo, tradeGoodsItemNo, 40, t0);
            int within = economy.GetBuyableCount(port, goods, t0);
            if (within != baseAmt - 40)
            {
                throw new Exception($"within window: got {within}, want {baseAmt - 40}");
            }

            // One full cycle later the window has expired → restocked (reads as bought 0 → base).
            long tNext = t0 + cycle + 1;
            int restocked = economy.GetBuyableCount(port, goods, tNext);
            if (restocked != baseAmt)
            {
                throw new Exception($"after restock window: got {restocked}, want {baseAmt}");
            }

            // A buy in the new window resets the tally and records only the new purchase.
            bought.AddBought(tradePortNo, tradeGoodsItemNo, 10, tNext);
            int newWindow = economy.GetBuyableCount(port, goods, tNext);
            if (newWindow != baseAmt - 10)
            {
                throw new Exception($"new window after buying 10: got {newWindow}, want {baseAmt - 10}");
            }
            return UniTask.CompletedTask;
        }

        // (62) End-to-end: a buy whose count EXCEEDS the per-window remaining is rejected at gate 7 with
        // TradeNotEnoughStock — BEFORE the price/capacity/gold gates. Seeds a docked fleet + ample gold, so
        // the only failing gate is the buyableCount gate. Skipped when the resolved goods has zero stock.
        private static async UniTask TestBuyOverStockRejected()
        {
            int stock = SharedEconomy().GetBuyableCount(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), LocalTradeBoughtModel.NowSec());
            if (stock <= 0)
            {
                Debug.Log("[RunLocalTradeTests] over-stock reject skipped (resolved goods zero stock)");
                return;
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                SetItemAmountCost(raw, userId, GoldItemNo, 100000000, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx, null); // docked, empty hold.
            }

            TradeCtx ctx = await BuildTradeBackend(backend);
            int over = stock + 1;
            NetworkResponse<TradeBuy> resp = await ctx.Trade.BuyAsync(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo),
                ExpectedBuyTotal(tradePortNo, tradeGoodsNo, over), over);
            AssertBuyReject(resp, EErrorCode.TradeNotEnoughStock, "buy over stock");
        }

        // (63) End-to-end: a successful buy of C records C against the restock window — the buy RESPONSE's
        // port_goods shows the reduced remaining (stock − C), AND a fresh backend (reloading the bought
        // tally from the persisted redis row) sees the same reduced remaining. Proves AddBought +
        // SavePortBoughtAsync + the bought loader round-trip. Skipped when stock <= C.
        private static async UniTask TestBuyRecordsBought()
        {
            const int C = 5;
            int stock = SharedEconomy().GetBuyableCount(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), LocalTradeBoughtModel.NowSec());
            if (stock <= C)
            {
                Debug.Log("[RunLocalTradeTests] records-bought skipped (stock <= C)");
                return;
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            int total = ExpectedBuyTotal(tradePortNo, tradeGoodsNo, C);
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                SetItemAmountCost(raw, userId, GoldItemNo, (long)total + 1000, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx, null);
            }

            (TradeBuy buy, _) = await BuyCapturing(backend, total, C);

            // (a) in-session: the buy response's port_goods shows the reduced remaining (AddBought ran
            // before ComputePortGoods built the response).
            PortGoods pg = FindGoods(buy.Goods, tradeGoodsNo);
            if (pg == null || pg.BuyableCount != stock - C)
            {
                throw new Exception(
                    $"buy response BuyableCount={(pg == null ? "missing" : pg.BuyableCount.ToString())}, " +
                    $"want {stock - C}");
            }

            // (b) persistence: a fresh backend reloads the bought tally from the redis row and prices the
            // same reduced remaining.
            TradeCtx ctx2 = await BuildTradeBackend(backend);
            NetworkResponse<TradePortStatus> resp =
                await ctx2.Trade.GetPortStatusAsync(new PortNo(tradePortNo));
            if (!resp.IsSuccess)
            {
                throw new Exception($"records-bought reload port_status rejected, Code={CodeOfPortStatus(resp)}");
            }
            PortGoods pg2 = FindGoods(resp.Data.Goods, tradeGoodsNo);
            if (pg2 == null || pg2.BuyableCount != stock - C)
            {
                throw new Exception(
                    $"reloaded BuyableCount={(pg2 == null ? "missing" : pg2.BuyableCount.ToString())}, " +
                    $"want {stock - C} (the bought tally did not persist)");
            }
        }

        // (63b) The active 교역 이벤트 shrinks (Shortage ×0.3) / grows (Glut ×2.0) the in-market buyableCount
        // stock by the cvar bp multiplier (floor), applied as a LIVE overlay; Soar/Slump (price-only) leave it
        // unchanged. Mirror of go TestApplyEventBuyableMod, exercised through the economy seam's
        // GetBuyableCount on the resolved CMS (port, goods). Skipped if the resolved goods has base 0.
        private static UniTask TestBuyableCountEventShortageGlut()
        {
            int baseAmt = ResolvedBaseBuyableAmount();
            if (baseAmt <= 0)
            {
                Debug.Log("[RunLocalTradeTests] event buyableCount skipped (resolved goods base 0 / SOLD OUT)");
                return UniTask.CompletedTask;
            }
            var port = new PortNo(tradePortNo);
            var goods = new GoodsNo(tradeGoodsNo);
            long now = LocalTradeBoughtModel.NowSec();
            (ILocalBackendTradeEconomy economy, LocalTradeEventModel ev, LocalTradeBoughtModel _) =
                BuildEventBuyableEconomy();

            // No event / Soar / Slump ⇒ unchanged base (lv1 ⇒ stock == base; price-only events do not move stock).
            foreach (ETradeEventType noop in new[] { ETradeEventType.None, ETradeEventType.Soar, ETradeEventType.Slump })
            {
                ev.SetEvent(tradePortNo, tradeGoodsNo, noop);
                int got = economy.GetBuyableCount(port, goods, now);
                if (got != baseAmt)
                {
                    throw new Exception($"event {noop}: buyableCount {got}, want {baseAmt} (no stock effect)");
                }
            }

            // Shortage ⇒ floor(base × 3000/10000).
            ev.SetEvent(tradePortNo, tradeGoodsNo, ETradeEventType.Shortage);
            int wantShortage = ExpectedEventStock(baseAmt, LocalTradePricePercentCvar.Schedule.TradeEvent.Shortage.BuyableMultBp);
            int gotShortage = economy.GetBuyableCount(port, goods, now);
            if (gotShortage != wantShortage)
            {
                throw new Exception($"Shortage buyableCount {gotShortage}, want {wantShortage} (floor(base×0.3))");
            }

            // Glut ⇒ floor(base × 20000/10000) = base × 2.
            ev.SetEvent(tradePortNo, tradeGoodsNo, ETradeEventType.Glut);
            int wantGlut = ExpectedEventStock(baseAmt, LocalTradePricePercentCvar.Schedule.TradeEvent.Glut.BuyableMultBp);
            int gotGlut = economy.GetBuyableCount(port, goods, now);
            if (gotGlut != wantGlut)
            {
                throw new Exception($"Glut buyableCount {gotGlut}, want {wantGlut} (base×2.0)");
            }
            return UniTask.CompletedTask;
        }

        // (63c) The 품귀 freeze-then-recover: the bought tally + restock window are event-AGNOSTIC, so when the
        // user has already bought past the shrunken shortage cap the remaining reads 0 while 품귀 is active, and
        // clearing the event returns it to stock−bought (the 30-min window never coupled to the 10-min event).
        // Buys exactly the shortage-cap amount, then asserts 0 under Shortage and base−cap once cleared. Mirror
        // of go TestGetBuyableCount_EventStockMod. Skipped when the shortage cap is < 1 (base too small).
        private static UniTask TestBuyableCountEventFreezeRecover()
        {
            int baseAmt = ResolvedBaseBuyableAmount();
            int shortCap = ExpectedEventStock(baseAmt, LocalTradePricePercentCvar.Schedule.TradeEvent.Shortage.BuyableMultBp);
            if (baseAmt <= 0 || shortCap < 1 || shortCap >= baseAmt)
            {
                Debug.Log("[RunLocalTradeTests] event freeze-recover skipped (resolved goods base too small for a 품귀 cap)");
                return UniTask.CompletedTask;
            }
            var port = new PortNo(tradePortNo);
            var goods = new GoodsNo(tradeGoodsNo);
            const long now = 1_000_000;
            (ILocalBackendTradeEconomy economy, LocalTradeEventModel ev, LocalTradeBoughtModel bought) =
                BuildEventBuyableEconomy();

            // Buy exactly the shortage cap (no event active during the buy).
            bought.AddBought(tradePortNo, tradeGoodsItemNo, shortCap, now);

            // Shortage active: effectiveStock == shortCap, bought == shortCap ⇒ remaining 0 (frozen).
            ev.SetEvent(tradePortNo, tradeGoodsNo, ETradeEventType.Shortage);
            int frozen = economy.GetBuyableCount(port, goods, now);
            if (frozen != 0)
            {
                throw new Exception($"Shortage freeze: buyableCount {frozen}, want 0 (bought==cap {shortCap})");
            }

            // Event cleared: the tally is untouched, so remaining returns to base − shortCap.
            ev.SetEvent(tradePortNo, tradeGoodsNo, ETradeEventType.None);
            int recovered = economy.GetBuyableCount(port, goods, now);
            if (recovered != baseAmt - shortCap)
            {
                throw new Exception($"after clear: buyableCount {recovered}, want {baseAmt - shortCap} (tally preserved)");
            }
            return UniTask.CompletedTask;
        }

        // (63d) A SOLD-OUT (base 0) goods stays 0 under a Glut event — no event conjures stock where the port
        // stocks none (floor(0 × mult) == 0; the invariant is explicit in ApplyEventBuyableMod). Mirror of the
        // go applyEventBuyableMod stock<=0 early return. Skipped when CMS has no base-0 market goods.
        private static UniTask TestBuyableCountEventSoldOutImmune()
        {
            (int portNo, int goodsNo) = ResolveZeroBaseMarketGoods();
            if (portNo == 0)
            {
                Debug.Log("[RunLocalTradeTests] event sold-out skipped (no CMS market goods has BaseBuyableAmount 0)");
                return UniTask.CompletedTask;
            }
            (ILocalBackendTradeEconomy economy, LocalTradeEventModel ev, LocalTradeBoughtModel _) =
                BuildEventBuyableEconomy();
            long now = LocalTradeBoughtModel.NowSec();

            ev.SetEvent(portNo, goodsNo, ETradeEventType.Glut);
            int got = economy.GetBuyableCount(new PortNo(portNo), new GoodsNo(goodsNo), now);
            if (got != 0)
            {
                throw new Exception($"sold-out + Glut: buyableCount {got}, want 0 (no stock conjured)");
            }
            return UniTask.CompletedTask;
        }

        // floor(stock × multBp / 10000) — the SAME integer bp formula LocalBackendTradeEconomy.ApplyEventBuyableMod
        // (go applyEventBuyableMod) applies, recomputed here so the test asserts the contract, not the impl.
        private static int ExpectedEventStock(int stock, int multBp)
        {
            return (int)((long)stock * multBp / 10000);
        }

        // A CMS-only economy over EMPTY 시세/tax models + a fresh commerce(lv1)/bought/EVENT model — the
        // deterministic subject for the buyableCount×event tests. Returns the event + bought models so a test
        // can seed an event / record a buy and re-price through the same economy.
        private static (ILocalBackendTradeEconomy, LocalTradeEventModel, LocalTradeBoughtModel) BuildEventBuyableEconomy()
        {
            var pricePercent = new LocalTradePricePercentModel();
            pricePercent.LoadFrom(new List<TradePricePercentRow>(), new SaveId(0L));
            var tax = new LocalTradeTaxModel();
            tax.LoadFrom(new List<TradeTaxPermilleRow>(), new SaveId(0L));
            var commerce = new LocalTownCommerceModel();
            commerce.LoadFrom(new List<TownCommerceRow>(), new SaveId(0L)); // lv1 ⇒ stock == base.
            var bought = new LocalTradeBoughtModel();
            bought.LoadFrom(new List<TradeBoughtRow>(), new SaveId(0L));
            var ev = new LocalTradeEventModel();
            ev.LoadFrom(new List<TradeEventRow>(), new SaveId(0L));
            var economy = new LocalBackendTradeEconomy(
                new CmsProvider(), pricePercent, tax, commerce, bought, ev,
                new LocalTownInvestAccumModel(), null, null); // pure-math: never calls Invest.
            return (economy, ev, bought);
        }

        // The resolved (tradePortNo, tradeGoodsItemNo)'s CMS Market.BaseBuyableAmount — the per-window
        // stock at commerce lv1. The resolved goods IS in the market by construction, so this returns the
        // real row value (0 ⇒ SOLD OUT, stock 0).
        private static int ResolvedBaseBuyableAmount()
        {
            if (CmsEx.MarketByPortItem.TryGetValue(tradePortNo, out var byItem)
                && byItem.TryGetValue(tradeGoodsItemNo, out CmsMarketRow row) && row != null)
            {
                return row.BaseBuyableAmount;
            }
            return 0;
        }

        // floor(base × (1000 + (lv-1)×CommerceLevelWeight) / 1000) — the SAME integer formula
        // LocalBackendTradeEconomy.ComputeBuyableStock applies (go computeBuyableStock), recomputed here so
        // the test asserts against the contract, not the implementation.
        private static int ExpectedStock(int baseAmt, int lv)
        {
            long weight = 1000L + (long)(lv - 1) * TradeBuyableAmountCommerceLevelWeight.Value;
            return (int)((long)baseAmt * weight / 1000);
        }

        // A CMS market (port, goods) whose Market.BaseBuyableAmount is 0 (SOLD OUT — stock 0), or (0, 0)
        // when none exists. Walks CmsEx.MarketByPortItem → market row (base 0) → ItemNoRow → tradable goods.
        private static (int, int) ResolveZeroBaseMarketGoods()
        {
            foreach (KeyValuePair<int, Dictionary<int, CmsMarketRow>> portKv in CmsEx.MarketByPortItem)
            {
                foreach (CmsMarketRow row in portKv.Value.Values)
                {
                    if (row == null || row.BaseBuyableAmount > 0 || row.ItemNoRow?.GoodsNoRows == null)
                    {
                        continue;
                    }
                    foreach (CmsGoodsRow g in row.ItemNoRow.GoodsNoRows)
                    {
                        if (g != null && g.IsTradable)
                        {
                            return (portKv.Key, g.No);
                        }
                    }
                }
            }
            return (0, 0);
        }

        // A CMS-only economy over an EMPTY 시세/tax model + the given commerce + bought models — the
        // deterministic subject for the buyableCount tests (the price inputs stay at their defaults so only
        // the stock/bought axis varies).
        private static ILocalBackendTradeEconomy EconomyWithCommerceAndBought(
            LocalTownCommerceModel commerce, LocalTradeBoughtModel bought)
        {
            var pricePercent = new LocalTradePricePercentModel();
            pricePercent.LoadFrom(new List<TradePricePercentRow>(), new SaveId(0L));
            var tax = new LocalTradeTaxModel();
            tax.LoadFrom(new List<TradeTaxPermilleRow>(), new SaveId(0L));
            return new LocalBackendTradeEconomy(
                new CmsProvider(), pricePercent, tax, commerce, bought, EmptyEventModel(),
                new LocalTownInvestAccumModel(), null, null); // pure-math: never calls Invest.
        }

        // An empty, save-0-stamped 교역 이벤트 model for the pure-economy builders (no event seeded ⇒ the
        // impact path's event 보정 is inert, so the existing tax/buyableCount/clamp tests are unaffected).
        private static LocalTradeEventModel EmptyEventModel()
        {
            var m = new LocalTradeEventModel();
            m.LoadFrom(new List<TradeEventRow>(), new SaveId(0L));
            return m;
        }

        // =====================================================================
        // §invest + PortLevel exp-decay (phase 6)
        // =====================================================================

        // The smallest RequiredTotalExp among cms.PortLevel rows with No >= 2 (the level-2 threshold) and
        // the largest RequiredTotalExp (MaxCommerceExp). Resolved at runtime (the FS1 PortLevel table is
        // 0/100/300/…/4500 for No 1..10). hasLevel2 is false when CMS has only the base tier — the
        // level-CHANGE tests then skip with a log (mirror of the walkPortNo guard).
        private static (bool hasLevel2, int levelTwoExp, int maxExp) ResolvePortLevelThresholds()
        {
            bool found = false;
            int levelTwoExp = 0;
            int maxExp = 0;
            foreach (CmsPortLevelRow row in new CmsProvider().GetAllPortLevelRows())
            {
                if (row == null)
                {
                    continue;
                }
                if (row.RequiredTotalExp > maxExp)
                {
                    maxExp = row.RequiredTotalExp;
                }
                if (row.No >= 2 && row.RequiredTotalExp > 0 && (!found || row.RequiredTotalExp < levelTwoExp))
                {
                    levelTwoExp = row.RequiredTotalExp;
                    found = true;
                }
            }
            return (found, levelTwoExp, maxExp);
        }

        // (70) A single invest of `goldCount` gold raises the port's commerce exp (addedExp =
        // floor(goldCount × InvestItemPointValue / InvestExpDivisorDefault) — the single-player DEFAULT
        // divisor), recomputes its level, and records the same investValue into the per-port accumulator.
        // Asserts the returned InvestResult AND the shared in-memory models. Mirror of go TestInvest_Gain.
        private static async UniTask TestInvestGainRaisesExpLevelAccum()
        {
            (bool hasLevel2, int levelTwoExp, int maxExp) = ResolvePortLevelThresholds();
            if (!hasLevel2)
            {
                Debug.Log("[RunLocalTradeTests] invest gain skipped (CMS PortLevel has no level >= 2)");
                return;
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();
            TradeCtx ctx = await BuildTradeBackend(backend);

            // goldCount chosen so addedExp == levelTwoExp exactly (gold→points ×1, ÷ default divisor).
            long division = InvestExpDivisorDefault.Value;
            long pointVal = InvestItemPointValue.Value;
            long goldCount = levelTwoExp * division / pointVal; // integer-exact (pointVal == 1).
            long investValue = goldCount * pointVal;
            int expectedExp = (int)System.Math.Min(investValue / division, (long)maxExp);
            int expectedLevel = LocalBackendTradeEconomy.CommerceLevelForExp(new CmsProvider(), expectedExp);

            var port = new PortNo(tradePortNo);
            InvestResult res = await ctx.Economy.Invest(port, goldCount);

            if (res.Exp != expectedExp || res.Level != expectedLevel || res.Accum != investValue)
            {
                throw new Exception(
                    $"invest gain: result exp={res.Exp}/level={res.Level}/accum={res.Accum}, " +
                    $"want {expectedExp}/{expectedLevel}/{investValue}");
            }
            if (expectedLevel < 2)
            {
                throw new Exception($"invest gain: expected level >= 2 from exp {expectedExp}, got {expectedLevel}");
            }
            // The shared in-memory models reflect the invest (the economy mutated them in place).
            if (ctx.CommerceModel.GetExp(tradePortNo) != expectedExp
                || ctx.CommerceModel.GetLevel(tradePortNo) != expectedLevel)
            {
                throw new Exception(
                    $"invest gain: in-memory commerce exp={ctx.CommerceModel.GetExp(tradePortNo)}/" +
                    $"level={ctx.CommerceModel.GetLevel(tradePortNo)}, want {expectedExp}/{expectedLevel}");
            }
            if (ctx.AccumModel.GetAccum(tradePortNo) != investValue)
            {
                throw new Exception(
                    $"invest gain: in-memory accum={ctx.AccumModel.GetAccum(tradePortNo)}, want {investValue}");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // (71) A single huge invest clamps the commerce exp to MaxCommerceExp (the lv-max threshold) and
        // the accumulator to InvestAccumHardCap. goldCount = hardCap + 5000 ⇒ addedExp far exceeds maxExp
        // (clamped) AND investValue exceeds the hardCap (clamped). Mirror of go TestInvest_ExpCap +
        // _AccumHardCap.
        private static async UniTask TestInvestExpCapAccumHardCap()
        {
            (bool hasLevel2, int _, int maxExp) = ResolvePortLevelThresholds();
            if (!hasLevel2 || maxExp <= 0)
            {
                Debug.Log("[RunLocalTradeTests] invest cap skipped (CMS PortLevel has no level >= 2)");
                return;
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();
            TradeCtx ctx = await BuildTradeBackend(backend);

            long hardCap = InvestAccumHardCap.Value;
            long goldCount = hardCap + 5000; // investValue = goldCount × 1 > hardCap; addedExp ≫ maxExp.
            int expectedLevel = LocalBackendTradeEconomy.CommerceLevelForExp(new CmsProvider(), maxExp);

            var port = new PortNo(tradePortNo);
            InvestResult res = await ctx.Economy.Invest(port, goldCount);

            if (res.Exp != maxExp)
            {
                throw new Exception($"invest exp cap: result exp={res.Exp}, want clamp to MaxCommerceExp {maxExp}");
            }
            if (res.Accum != hardCap)
            {
                throw new Exception($"invest accum hardCap: result accum={res.Accum}, want clamp to {hardCap}");
            }
            if (res.Level != expectedLevel)
            {
                throw new Exception($"invest exp cap: result level={res.Level}, want {expectedLevel} (level at maxExp)");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // (72) The PortLevel exp-decay catch-up lowers a non-settlement port's commerce exp over elapsed
        // 8h cycles (exp -= ceil(exp × permille / 1000)) → its level DROPS; the settlement port (No 1) is
        // EXCLUDED (its sentinel commerce is untouched). Mirror of go
        // TestRunPortLevelExpDecayCycle_DecaysAndRecomputesLevel + _ExcludesSettlementPort.
        private static async UniTask TestPortLevelExpDecayDropsLevelSettlementExcluded()
        {
            (bool hasLevel2, int levelTwoExp, int _) = ResolvePortLevelThresholds();
            if (!hasLevel2)
            {
                Debug.Log("[RunLocalTradeTests] decay skipped (CMS PortLevel has no level >= 2)");
                return;
            }
            if (walkPortNo == 0)
            {
                Debug.Log("[RunLocalTradeTests] decay skipped (no non-settlement port in CMS)");
                return;
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();
            TradeCtx ctx = await BuildTradeBackend(backend);

            int seedLevel = LocalBackendTradeEconomy.CommerceLevelForExp(new CmsProvider(), levelTwoExp); // == 2.
            // Seed the non-settlement target AND a settlement (No 1) sentinel at exactly the level-2
            // threshold (level 2). One decay cycle drops the non-settlement exp below the threshold
            // (dec = ceil(exp/1000) >= 1) ⇒ level 1; the settlement port must stay level 2.
            ctx.CommerceModel.SetCommerce(walkPortNo, seedLevel, levelTwoExp);
            ctx.CommerceModel.SetCommerce(1, seedLevel, levelTwoExp);

            // Drive a deterministic "now" with the decay stamp 2 whole intervals + a remainder in the past.
            const long nowSec = 1_700_000_000L;
            int interval = LocalTownCvar.PortLevelExpDecay.IntervalSec;
            long decayStamp = nowSec - (2L * interval + 100L);
            await ctx.CommerceDb.SetPortLevelExpDecayLastAdvancedAsync(decayStamp);

            await ctx.Catchup.RunCatchupAsync(nowSec);

            // The non-settlement port decayed below the threshold ⇒ exp dropped AND level fell to 1.
            int walkExp = ctx.CommerceModel.GetExp(walkPortNo);
            int walkLevel = ctx.CommerceModel.GetLevel(walkPortNo);
            if (walkExp >= levelTwoExp)
            {
                throw new Exception($"decay: walk port exp={walkExp} did not drop below threshold {levelTwoExp}");
            }
            if (walkLevel >= seedLevel)
            {
                throw new Exception($"decay: walk port level={walkLevel} did not drop below seed {seedLevel}");
            }

            // The settlement port (No 1) is excluded — its sentinel is untouched.
            if (ctx.CommerceModel.GetExp(1) != levelTwoExp || ctx.CommerceModel.GetLevel(1) != seedLevel)
            {
                throw new Exception(
                    $"decay: settlement port (No 1) was decayed — exp={ctx.CommerceModel.GetExp(1)}/" +
                    $"level={ctx.CommerceModel.GetLevel(1)}, want {levelTwoExp}/{seedLevel}");
            }

            // The decay stamp advanced by exactly the applied 2 cycles (sub-interval remainder preserved).
            long newStamp = (await ctx.CommerceDb.GetPortLevelExpDecayLastAdvancedAsync()).Value;
            if (newStamp != decayStamp + 2L * interval)
            {
                throw new Exception($"decay stamp={newStamp}, want {decayStamp + 2L * interval}");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // (73) An invested commerce (level+exp) AND the per-port accumulator both survive a REAL DB reopen,
        // and the stored redis.value JSON shapes are the frozen {"level":N,"exp":M} (commerce) and
        // {"<port>":accum} (accum) — so neither can drift from go. Mirror of TestCommercePersistRoundTrip
        // for the phase-6 invest writers.
        private static async UniTask TestInvestCommerceAccumPersistRoundTrip()
        {
            (bool hasLevel2, int levelTwoExp, int maxExp) = ResolvePortLevelThresholds();
            if (!hasLevel2)
            {
                Debug.Log("[RunLocalTradeTests] invest persist skipped (CMS PortLevel has no level >= 2)");
                return;
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();
            TradeCtx ctx = await BuildTradeBackend(backend);

            long division = InvestExpDivisorDefault.Value;
            long pointVal = InvestItemPointValue.Value;
            long goldCount = levelTwoExp * division / pointVal;
            long investValue = goldCount * pointVal;
            int expectedExp = (int)System.Math.Min(investValue / division, (long)maxExp);
            int expectedLevel = LocalBackendTradeEconomy.CommerceLevelForExp(new CmsProvider(), expectedExp);

            await ctx.Economy.Invest(new PortNo(tradePortNo), goldCount);

            // Raw redis.value JSON assertions (the frozen shapes the go side must agree with).
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            string commerceKey =
                LocalTownCommerceDatabase.PortKey(LocalTradePricePercentModel.LocalServerId, tradePortNo);
            string accumKey = LocalTownInvestAccumDatabase.UserKey(
                LocalTradePricePercentModel.LocalServerId, backend.ActiveSaveId.Value.Value);
            string commerceValue;
            string accumValue;
            using (var raw = OpenRaw())
            {
                commerceValue = raw.ExecuteScalar<string>("SELECT value FROM redis WHERE key = ?", commerceKey);
                accumValue = raw.ExecuteScalar<string>("SELECT value FROM redis WHERE key = ?", accumKey);
            }
            var commerceParsed = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, int>>(commerceValue);
            if (commerceParsed == null
                || !commerceParsed.TryGetValue("level", out int storedLevel) || storedLevel != expectedLevel
                || !commerceParsed.TryGetValue("exp", out int storedExp) || storedExp != expectedExp)
            {
                throw new Exception(
                    $"invest persist: commerce redis.value '{commerceValue}' missing/wrong level:{expectedLevel} exp:{expectedExp}");
            }
            var accumParsed = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, long>>(accumValue);
            if (accumParsed == null
                || !accumParsed.TryGetValue(tradePortNo.ToString(), out long storedAccum) || storedAccum != investValue)
            {
                throw new Exception(
                    $"invest persist: accum redis.value '{accumValue}' missing/wrong port {tradePortNo}:{investValue}");
            }

            // REAL reopen: drain the async pool, reload both models, assert the invested state survives.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var reopenCommerceDb = new LocalTownCommerceDatabase(backend);
            var reopenCommerceModel = new LocalTownCommerceModel();
            reopenCommerceModel.LoadFrom(
                await reopenCommerceDb.GetActiveSaveCommerceRowsAsync(), backend.ActiveSaveId.GetValueOrDefault());
            var reopenAccumDb = new LocalTownInvestAccumDatabase(backend);
            var reopenAccumModel = new LocalTownInvestAccumModel();
            reopenAccumModel.LoadFrom(
                await reopenAccumDb.GetActiveSaveInvestAccumRowsAsync(), backend.ActiveSaveId.GetValueOrDefault());

            if (reopenCommerceModel.GetLevel(tradePortNo) != expectedLevel
                || reopenCommerceModel.GetExp(tradePortNo) != expectedExp)
            {
                throw new Exception(
                    $"invest persist: after reopen commerce level={reopenCommerceModel.GetLevel(tradePortNo)}/" +
                    $"exp={reopenCommerceModel.GetExp(tradePortNo)}, want {expectedLevel}/{expectedExp}");
            }
            if (reopenAccumModel.GetAccum(tradePortNo) != investValue)
            {
                throw new Exception(
                    $"invest persist: after reopen accum={reopenAccumModel.GetAccum(tradePortNo)}, want {investValue}");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // (74) A goldCount <= 0 is a no-op: investValue clamps to 0, so the commerce exp/level and the
        // per-port accumulator are unchanged from the prior state and the returned result reflects that
        // unchanged state (the seam stays total — the caller rejects a non-positive count before
        // charging). Mirror of go TestInvest_GoldCountZeroOrNegative_NoOp.
        private static async UniTask TestInvestGoldCountZeroOrNegativeNoOp()
        {
            (bool hasLevel2, int levelTwoExp, int maxExp) = ResolvePortLevelThresholds();
            if (!hasLevel2)
            {
                Debug.Log("[RunLocalTradeTests] invest no-op skipped (CMS PortLevel has no level >= 2)");
                return;
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();
            TradeCtx ctx = await BuildTradeBackend(backend);

            long division = InvestExpDivisorDefault.Value;
            long pointVal = InvestItemPointValue.Value;
            long goldCount = levelTwoExp * division / pointVal;
            long investValue = goldCount * pointVal;
            int baseExp = (int)System.Math.Min(investValue / division, (long)maxExp);
            int baseLevel = LocalBackendTradeEconomy.CommerceLevelForExp(new CmsProvider(), baseExp);

            var port = new PortNo(tradePortNo);
            await ctx.Economy.Invest(port, goldCount); // baseline

            foreach (long noop in new long[] { 0, -5, -goldCount })
            {
                InvestResult res = await ctx.Economy.Invest(port, noop);
                if (res.Exp != baseExp || res.Level != baseLevel || res.Accum != investValue)
                {
                    throw new Exception(
                        $"invest no-op gold={noop}: result exp={res.Exp}/level={res.Level}/accum={res.Accum}, " +
                        $"want unchanged {baseExp}/{baseLevel}/{investValue}");
                }
            }
            if (ctx.CommerceModel.GetExp(tradePortNo) != baseExp
                || ctx.AccumModel.GetAccum(tradePortNo) != investValue)
            {
                throw new Exception(
                    $"invest no-op: in-memory exp={ctx.CommerceModel.GetExp(tradePortNo)}/" +
                    $"accum={ctx.AccumModel.GetAccum(tradePortNo)}, want {baseExp}/{investValue}");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // (75) Commerce exp/level + the accumulator are PER PORT: investing port A does not touch port B,
        // and re-investing the SAME port ACCUMULATES (exp + accum both grow). Proves both the per-port
        // keying and the additive accumulation in one pass. Mirror of go
        // TestInvest_CommercePerPort_AccumPerUser (single-player ⇒ the per-user axis is the one user; the
        // per-PORT axis is what matters here).
        private static async UniTask TestInvestPerPortIndependentAndAccumulates()
        {
            (bool hasLevel2, int levelTwoExp, int maxExp) = ResolvePortLevelThresholds();
            if (!hasLevel2)
            {
                Debug.Log("[RunLocalTradeTests] invest per-port skipped (CMS PortLevel has no level >= 2)");
                return;
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long _) = await NewSaveAsync();
            TradeCtx ctx = await BuildTradeBackend(backend);

            long division = InvestExpDivisorDefault.Value;
            long pointVal = InvestItemPointValue.Value;
            long unitGold = levelTwoExp * division / pointVal; // one invest ⇒ addedExp == levelTwoExp.
            long unitValue = unitGold * pointVal;
            int portA = tradePortNo;
            int portB = tradePortNo + 1; // a distinct, never-invested port key.
            var cms = new CmsProvider();

            // Invest A once, then B once: each is independent (same exp/accum, separate ports).
            await ctx.Economy.Invest(new PortNo(portA), unitGold);
            InvestResult resB = await ctx.Economy.Invest(new PortNo(portB), unitGold);

            if (resB.Exp != levelTwoExp || resB.Accum != unitValue)
            {
                throw new Exception($"invest B: exp={resB.Exp}/accum={resB.Accum}, want {levelTwoExp}/{unitValue}");
            }
            if (ctx.CommerceModel.GetExp(portA) != levelTwoExp || ctx.AccumModel.GetAccum(portA) != unitValue)
            {
                throw new Exception(
                    $"invest B leaked into A: A exp={ctx.CommerceModel.GetExp(portA)}/accum={ctx.AccumModel.GetAccum(portA)}, " +
                    $"want {levelTwoExp}/{unitValue}");
            }

            // Re-invest A: exp + accum ACCUMULATE on A (exp 2×levelTwoExp capped at maxExp, accum 2×unit).
            int expA2 = (int)System.Math.Min(2L * levelTwoExp, (long)maxExp);
            long accumA2 = 2L * unitValue;
            int levelA2 = LocalBackendTradeEconomy.CommerceLevelForExp(cms, expA2);
            InvestResult resA2 = await ctx.Economy.Invest(new PortNo(portA), unitGold);

            if (resA2.Exp != expA2 || resA2.Level != levelA2 || resA2.Accum != accumA2)
            {
                throw new Exception(
                    $"invest A re-invest: exp={resA2.Exp}/level={resA2.Level}/accum={resA2.Accum}, " +
                    $"want {expA2}/{levelA2}/{accumA2}");
            }
            // B is untouched by A's re-invest (per-port isolation).
            if (ctx.CommerceModel.GetExp(portB) != levelTwoExp || ctx.AccumModel.GetAccum(portB) != unitValue)
            {
                throw new Exception(
                    $"A re-invest leaked into B: B exp={ctx.CommerceModel.GetExp(portB)}/accum={ctx.AccumModel.GetAccum(portB)}, " +
                    $"want {levelTwoExp}/{unitValue}");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // =====================================================================
        // §town/invest route (LocalTownBackend — the gold-consuming commerce investment authority)
        // =====================================================================

        // Builds a LocalTownBackend over the SAME freshly loaded shared graph BuildTradeBackend wires
        // (the shared item/commerce/accum Secure* models + the economy seam + the bus), then constructs
        // the route authority with its own LocalTownDatabase (the gold-debit tx) + a LocalItemWorld over
        // the shared item model. The returned TradeCtx's CommerceModel/AccumModel/ItemModel ARE the
        // models the economy mutates, so a route invest is observable on them.
        private static async UniTask<(LocalTownBackend, TradeCtx)> BuildTownBackend(LocalBackendImpl backend)
        {
            TradeCtx ctx = await BuildTradeBackend(backend);
            var cms = new CmsProvider();
            var town = new LocalTownBackend(
                backend, new LocalTownDatabase(backend), ctx.Bus, cms,
                ctx.ItemModel, new LocalItemWorld(ctx.ItemModel, cms), ctx.Economy,
                ctx.CommerceModel, ctx.AccumModel);
            return (town, ctx);
        }

        // The per-action invest bound for a FRESH user (accum 0): min = InvestMinBase; max = min ×
        // InvestMaxMultiple. The route gates investValue (= goldCount × InvestItemPointValue, and
        // InvestItemPointValue == 1 ⇒ investValue == goldCount) on it.
        private static long FreshInvestMin() => InvestMinBase.Value;
        private static long FreshInvestMax() => (long)InvestMinBase.Value * InvestMaxMultiple.Value;

        private static void AssertTownReject(
            NetworkResponse<TownInvest> resp, EErrorCode want, string label)
        {
            if (resp.IsSuccess)
            {
                throw new Exception($"town/invest reject '{label}' succeeded, want {want}");
            }
            if (ErrCode(resp.ErrorData) != want)
            {
                throw new Exception($"town/invest reject '{label}' Code={ErrCode(resp.ErrorData)}, want {want}");
            }
        }

        // (76) town/invest happy: a gold-funded invest inside the per-action [min, max] band SUCCEEDS —
        // charges EXACTLY goldCount gold, raises commerce exp/level (= floor(investValue/divisor) clamped
        // → CommerceLevelForExp), records the accumulator (= investValue), publishes L2C.TownInvest with
        // those values + a NEGATIVE-gold ItemDiffEvent (the localbackend bridge). Mirror of go
        // TestTownInvestHappy.
        private static async UniTask TestTownInvestHappy()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            long goldCount = FreshInvestMin() + 50000; // comfortably inside [min, max] for a fresh user.
            long startGold = goldCount + 500;

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SetItemAmountCost(raw, userId, GoldItemNo, startGold, averageCost: 0);
            }

            (LocalTownBackend town, TradeCtx ctx) = await BuildTownBackend(backend);
            TownInvest published = null;
            ItemDiffEvent diff = null;
            Action<TownInvest> pubHandler = e => published = e;
            Action<ItemDiffEvent> diffHandler = e => diff = e;
            ctx.Bus.Subscribe(pubHandler);
            ctx.Bus.Subscribe(diffHandler);

            long pointVal = InvestItemPointValue.Value;
            long division = InvestExpDivisorDefault.Value;
            long investValue = goldCount * pointVal;
            var cms = new CmsProvider();
            int expectedExp = (int)System.Math.Min(investValue / division, (long)LocalBackendTradeEconomy.MaxCommerceExp(cms));
            int expectedLevel = LocalBackendTradeEconomy.CommerceLevelForExp(cms, expectedExp);

            NetworkResponse<TownInvest> resp;
            try
            {
                resp = await town.InvestAsync(new PortNo(tradePortNo), goldCount);
            }
            finally
            {
                ctx.Bus.Unsubscribe(pubHandler);
                ctx.Bus.Unsubscribe(diffHandler);
            }

            if (!resp.IsSuccess)
            {
                throw new Exception($"town/invest happy failed: Code={ErrCode(resp.ErrorData)}");
            }
            // gold charged EXACTLY goldCount.
            long remaining = await ItemAmountFromDb(userId, GoldItemNo);
            if (remaining != startGold - goldCount)
            {
                throw new Exception($"town/invest happy: gold amount={remaining}, want {startGold - goldCount}");
            }
            // the response carries the new commerce + accum.
            if (resp.Data.Level != expectedLevel || resp.Data.Exp != expectedExp || (long)resp.Data.Accum != investValue)
            {
                throw new Exception(
                    $"town/invest happy: resp level={resp.Data.Level}/exp={resp.Data.Exp}/accum={(long)resp.Data.Accum}, " +
                    $"want {expectedLevel}/{expectedExp}/{investValue}");
            }
            // the published L2C event matches.
            if (published == null || published.Level != expectedLevel || published.Exp != expectedExp || (long)published.Accum != investValue)
            {
                throw new Exception("town/invest happy: published TownInvest missing or mismatched");
            }
            // the shared in-memory commerce + accum advanced.
            if (ctx.CommerceModel.GetExp(tradePortNo) != expectedExp
                || ctx.CommerceModel.GetLevel(tradePortNo) != expectedLevel
                || ctx.AccumModel.GetAccum(tradePortNo) != investValue)
            {
                throw new Exception("town/invest happy: in-memory commerce/accum did not match the invest");
            }
            // a NEGATIVE-gold ItemDiffEvent was published (the localbackend bridge).
            Item gd = diff == null ? null : FindItem(new List<Item>(diff.Items), GoldItemNo);
            if (gd == null || (long)gd.Amount != -goldCount)
            {
                throw new Exception(
                    "town/invest happy: ItemDiffEvent gold amount=" +
                    $"{(gd == null ? "missing" : ((long)gd.Amount).ToString())}, want {-goldCount}");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // (77) town/invest reject: investValue below the per-action minimum → TownInvestBelowMin, with
        // the gold UNCHARGED (the gate fires before the gold debit). Mirror of go TestTownInvestBelowMin.
        private static async UniTask TestTownInvestBelowMin()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long startGold = 1_000_000; // plenty — so the reject is the bound, not insufficient gold.
            long goldCount = FreshInvestMin() - 1; // investValue just below min.

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SetItemAmountCost(raw, userId, GoldItemNo, startGold, averageCost: 0);
            }

            (LocalTownBackend town, TradeCtx _) = await BuildTownBackend(backend);
            NetworkResponse<TownInvest> resp = await town.InvestAsync(new PortNo(tradePortNo), goldCount);
            AssertTownReject(resp, EErrorCode.TownInvestBelowMin, "below min");

            long remaining = await ItemAmountFromDb(userId, GoldItemNo);
            if (remaining != startGold)
            {
                throw new Exception($"town/invest below-min: gold was charged ({remaining}), want unchanged {startGold}");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // (78) town/invest reject: investValue above the per-action maximum (min × InvestMaxMultiple for a
        // fresh user) → TownInvestAboveMax, gold UNCHARGED. Mirror of go TestTownInvestAboveMax.
        private static async UniTask TestTownInvestAboveMax()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            long goldCount = FreshInvestMax() + 1; // investValue just above max.
            long startGold = goldCount + 1;        // enough gold so the reject is the bound, not insufficient.

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SetItemAmountCost(raw, userId, GoldItemNo, startGold, averageCost: 0);
            }

            (LocalTownBackend town, TradeCtx _) = await BuildTownBackend(backend);
            NetworkResponse<TownInvest> resp = await town.InvestAsync(new PortNo(tradePortNo), goldCount);
            AssertTownReject(resp, EErrorCode.TownInvestAboveMax, "above max");

            long remaining = await ItemAmountFromDb(userId, GoldItemNo);
            if (remaining != startGold)
            {
                throw new Exception($"town/invest above-max: gold was charged ({remaining}), want unchanged {startGold}");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // (79) town/invest reject: an in-band investValue but the gold stack is short of goldCount →
        // InsufficientItem (the witem CheckCost gate, AFTER the min/max gate), gold UNCHARGED. Mirror of
        // go TestTownInvestInsufficientGold.
        private static async UniTask TestTownInvestInsufficientGold()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            long goldCount = FreshInvestMin() + 50000; // inside [min, max].
            long startGold = goldCount - 1;            // one short — passes the bound, fails the gold gate.

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SetItemAmountCost(raw, userId, GoldItemNo, startGold, averageCost: 0);
            }

            (LocalTownBackend town, TradeCtx _) = await BuildTownBackend(backend);
            NetworkResponse<TownInvest> resp = await town.InvestAsync(new PortNo(tradePortNo), goldCount);
            AssertTownReject(resp, EErrorCode.InsufficientItem, "insufficient gold");

            long remaining = await ItemAmountFromDb(userId, GoldItemNo);
            if (remaining != startGold)
            {
                throw new Exception($"town/invest insufficient: gold changed ({remaining}), want unchanged {startGold}");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // =====================================================================
        // Harness — backend construction
        // =====================================================================

        // The shared graph a trade test runs against: the backend handle, the bus the trade backend
        // publishes on, and the two shared models (item + fleet) loaded for the active save.
        private sealed class TradeCtx
        {
            public LocalTradeBackend Trade;
            public NetworkEventBus Bus;
            public LocalItemModel ItemModel;
            public LocalFleetModel FleetModel;
            public LocalTradePricePercentModel TradePricePercentModel;
            public LocalTradeTaxModel TaxModel;
            public LocalTownCommerceModel CommerceModel;
            public LocalTradeBoughtModel BoughtModel;
            public LocalTradeEventModel EventModel;
            public LocalTownInvestAccumModel AccumModel;
            public ILocalTownCommerceDatabase CommerceDb;
            public ILocalTownInvestAccumDatabase AccumDb;
            public ILocalBackendTradeEconomy Economy;
            public LocalTradePricePercentCatchup Catchup;
        }

        // A null-safe IWorldTilemapProvider used inside the test harness — see RunLocalCargoTests'
        // NullTilemapProvider. LocalFleetBackend.LoadAndPublishAsync calls GetAsync() when loading a
        // MOVING fleet (the moving-fleet reject test seeds pos!=target + move_start). The real
        // WorldTilemapProvider would NPE with a null IAssetLoader; this stub returns null (the same
        // value a real provider returns when the Addressable is missing) so ToWireDto degrades to
        // the unreachable shape (eta=0/wc=0, a logged warning) rather than throwing. The trade
        // backend never calls the tilemap — a trade only runs on a docked fleet, and the
        // moving-fleet reject fires before ToWireDto is reached.
        private sealed class NullTilemapProvider : IWorldTilemapProvider
        {
            public UniTask<WorldTilemapData> GetAsync() =>
                UniTask.FromResult<WorldTilemapData>(null);
        }

        // Builds a LocalTradeBackend over a freshly loaded shared graph — the same wiring the cargo
        // runner uses, minus the facility model (trade never touches storage):
        //   - the item model is loaded from the DB and STAMPED with the active save (so the trade
        //     freshness guard passes — ModelsFresh reads BOTH the item and fleet stamps);
        //   - the fleet model is loaded by a real LocalFleetBackend.LoadAndPublishAsync, which
        //     stamps the save id AND parses the seeded fleets.cargo JSON onto the entry.
        // The trade backend is then constructed directly with its own LocalTradeDatabase + the
        // LocalBackendTradeEconomy (price = CMS BasePrice) + the two shared models + the same bus.
        // `freshTradeModels` (default true): when false, the 시세 + 총독 tax models are stamped with a
        // BOGUS save id (SaveId 0, never the real active user_id), simulating the save-switch window the
        // M2 freshness guard exists for — the item/fleet loaders re-populated but the trade loaders
        // (Order 6/7) had NOT yet repopulated 시세/tax for the new save. ModelsFresh() then returns false,
        // so BuyAsync/SellAsync/GetPortStatusAsync must all reject InvalidState rather than price against
        // the stale percent/tax.
        private static async UniTask<TradeCtx> BuildTradeBackend(
            LocalBackendImpl backend, bool dock = true, bool freshTradeModels = true)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var bus = new NetworkEventBus();
            var cms = new CmsProvider();
            var itemDb = new LocalItemDatabase(backend);

            // Item model — load + stamp the active save (the cross-domain freshness guard source).
            var itemModel = new LocalItemModel();
            List<ItemRow> itemRows = await itemDb.GetActiveSaveItemRowsAsync();
            itemModel.LoadFrom(itemRows, backend.ActiveSaveId.GetValueOrDefault());

            // Fleet model — loaded (and stamped) by a real LocalFleetBackend so the seeded cargo
            // JSON is parsed onto the entry and the freshness stamp is set. NullTilemapProvider
            // keeps a moving-fleet seed (pos!=target + move_start) from NPEing the load.
            var fleetModel = new LocalFleetModel();
            var crewDb = new LocalCrewDatabase(backend);
            var crewModel = new LocalCrewModel();
            var facilityModel = new LocalFacilityModel();
            var rebuilder = new LocalAssignmentRebuilder(
                backend, crewDb, crewModel, facilityModel, fleetModel, cms);
            var fleetBackend = new LocalFleetBackend(
                backend, new LocalFleetDatabase(backend), bus,
                new NullTilemapProvider(), new GameClock(),
                fleetModel, new LocalTrackModel(), crewModel, crewDb, rebuilder, cms,
                new LocalFleetWorld(fleetModel, cms, rebuilder));

            // Dock the FirstFleet at the trade port (pos == target == the CMS port marker, stationary)
            // so the buy/sell dock gate (Decision 4 — IsFirstEntryDockedAtPort) passes. The fleet
            // backend uses a NullTilemapProvider, so the on-load stuck-position repair is skipped and
            // the port marker pos is taken verbatim. Skipped when `dock` is false — the moving-fleet
            // reject test keeps its MakeFleetMoving pos!=target so the gate rejects PortTooFar.
            if (dock)
            {
                CmsPortRow tradePort = cms.GetPort(new PortNo(tradePortNo));
                await backend.Db.RunInTransactionAsync(conn =>
                    conn.Execute(
                        "UPDATE fleets SET pos_x = ?, pos_y = ?, target_pos_x = ?, target_pos_y = ?, " +
                        "move_start_unix_sec = NULL WHERE user_id = ?",
                        tradePort.PosX, tradePort.PosY, tradePort.PosX, tradePort.PosY,
                        backend.ActiveSaveId.Value.Value));
            }

            await fleetBackend.LoadAndPublishAsync();

            // The 시세 model — loaded from the redis table (empty in phase-1's all-100 default,
            // unless a test wrote a non-100 percent) and stamped with the active save so the
            // economy's percent reads see this save's stored 시세. The economy reads it for percent;
            // the price math uses CMS modifiers (Market.BuyPricePercent / Port.SellPricePercents).
            // The stamp the trade models load under: the real active save when fresh, or a BOGUS id
            // (SaveId 0) when freshTradeModels is false (the M2 stale-model case — ModelsFresh fails).
            SaveId tradeModelStamp = freshTradeModels
                ? backend.ActiveSaveId.GetValueOrDefault()
                : new SaveId(0L);

            var pricePercentDb = new LocalTradePricePercentDatabase(backend);
            var pricePercentModel = new LocalTradePricePercentModel();
            List<TradePricePercentRow> pricePercentRows = await pricePercentDb.GetActiveSaveTradePricePercentRowsAsync();
            pricePercentModel.LoadFrom(pricePercentRows, tradeModelStamp);

            // The 총독 tax model — loaded from the SAME redis table (empty in phase-1's all-untaxed
            // default, unless a test wrote a non-0 permille) and stamped with the active save. The
            // economy reads it for the buy add-on / sell customs subtraction (default 0 == untaxed).
            var taxDb = new LocalTradeTaxDatabase(backend);
            var taxModel = new LocalTradeTaxModel();
            List<TradeTaxPermilleRow> taxRows = await taxDb.GetActiveSaveTaxRowsAsync();
            taxModel.LoadFrom(taxRows, tradeModelStamp);

            // The commerce model — loaded + stamped so the catch-up's freshness guard passes (it reads
            // commerce for ComputeStability) AND the economy's buyableCount STOCK scales by it. Empty in
            // the all-default level=1 state.
            var commerceDb = new LocalTownCommerceDatabase(backend);
            var commerceModel = new LocalTownCommerceModel();
            List<TownCommerceRow> commerceRows = await commerceDb.GetActiveSaveCommerceRowsAsync();
            commerceModel.LoadFrom(commerceRows, backend.ActiveSaveId.GetValueOrDefault());

            // The per-(port, user) personal-investment accumulator model (phase 6) — loaded + stamped so a
            // future invest's freshness guard passes. Empty until a first invest. The economy's Invest seam
            // reads/clamps/writes it; the accum DB is its write-through persistence.
            var accumDb = new LocalTownInvestAccumDatabase(backend);
            var accumModel = new LocalTownInvestAccumModel();
            List<TownInvestAccumRow> accumRows = await accumDb.GetActiveSaveInvestAccumRowsAsync();
            accumModel.LoadFrom(accumRows, backend.ActiveSaveId.GetValueOrDefault());

            // The per-(port, user) bought model — loaded + stamped with tradeModelStamp (so the M2
            // stale-model case marks it stale too, like 시세/tax). Empty until a buy records a tally. The
            // economy reads it for buyableCount (STOCK − bought); LocalTradeBackend writes it after each
            // buy commit.
            var boughtDb = new LocalTradeBoughtDatabase(backend);
            var boughtModel = new LocalTradeBoughtModel();
            List<TradeBoughtRow> boughtRows = await boughtDb.GetActiveSaveBoughtRowsAsync();
            boughtModel.LoadFrom(boughtRows, tradeModelStamp);

            // The 교역 이벤트 model — loaded from the redis table (empty in the all-None default, unless a
            // test wrote an event) and stamped with tradeModelStamp (so the M2 stale-model case marks it
            // stale too, like 시세/tax/bought). The economy reads it in ApplyImpact; ComputePortGoods
            // surfaces it; the catch-up's event pass mutates+persists it.
            var eventDb = new LocalTradeEventDatabase(backend);
            var eventModel = new LocalTradeEventModel();
            List<TradeEventRow> eventRows = await eventDb.GetActiveSaveTradeEventRowsAsync();
            eventModel.LoadFrom(eventRows, tradeModelStamp);

            var economy = new LocalBackendTradeEconomy(
                cms, pricePercentModel, taxModel, commerceModel, boughtModel, eventModel,
                accumModel, commerceDb, accumDb);

            // The wall-clock catch-up wired into the trade backend (run lazily before each
            // port_status/buy/sell). On a fresh save its stamp is absent, so the first trade op just
            // anchors the stamp to "now" and runs NO mean reversion / event pass — every existing trade
            // test still sees the phase-1 default percent 100. A SEEDED MeanReversionRng keeps any mean
            // reversion deterministic.
            var catchup = new LocalTradePricePercentCatchup(
                backend, cms, pricePercentModel, commerceModel, pricePercentDb, new MeanReversionRng(12345),
                eventModel, eventDb, commerceDb);

            var trade = new LocalTradeBackend(
                backend, new LocalTradeDatabase(backend), bus, cms,
                itemModel, fleetModel, economy,
                new LocalItemWorld(itemModel, cms), pricePercentModel, taxModel, pricePercentDb, catchup,
                boughtModel, boughtDb, commerceModel, eventModel);

            return new TradeCtx
            {
                Trade = trade,
                Bus = bus,
                ItemModel = itemModel,
                FleetModel = fleetModel,
                TradePricePercentModel = pricePercentModel,
                TaxModel = taxModel,
                CommerceModel = commerceModel,
                BoughtModel = boughtModel,
                EventModel = eventModel,
                AccumModel = accumModel,
                CommerceDb = commerceDb,
                AccumDb = accumDb,
                Economy = economy,
                Catchup = catchup,
            };
        }

        // Runs BuyAsync while capturing the published L2C TradeBuy + the ItemDiffEvent (the localbackend
        // bridge) on the trade backend's bus, asserting the call succeeded.
        private static async UniTask<(TradeBuy, ItemDiffEvent)> BuyCapturing(
            LocalBackendImpl backend, int totalPrice, int count)
        {
            TradeCtx ctx = await BuildTradeBackend(backend);
            TradeBuy buy = null;
            ItemDiffEvent diff = null;
            Action<TradeBuy> buyHandler = e => buy = e;
            Action<ItemDiffEvent> diffHandler = e => diff = e;
            ctx.Bus.Subscribe(buyHandler);
            ctx.Bus.Subscribe(diffHandler);
            NetworkResponse<TradeBuy> resp;
            try
            {
                resp = await ctx.Trade.BuyAsync(
                    new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), totalPrice, count);
            }
            finally
            {
                ctx.Bus.Unsubscribe(buyHandler);
                ctx.Bus.Unsubscribe(diffHandler);
            }
            if (!resp.IsSuccess)
            {
                throw new Exception($"Buy failed, Code={CodeOfBuy(resp)}");
            }
            if (buy == null)
            {
                throw new Exception("Buy published no TradeBuy event");
            }
            return (buy, diff);
        }

        private static async UniTask<(TradeSell, ItemDiffEvent)> SellCapturing(
            LocalBackendImpl backend, int totalPrice, int count)
        {
            TradeCtx ctx = await BuildTradeBackend(backend);
            TradeSell sell = null;
            ItemDiffEvent diff = null;
            Action<TradeSell> sellHandler = e => sell = e;
            Action<ItemDiffEvent> diffHandler = e => diff = e;
            ctx.Bus.Subscribe(sellHandler);
            ctx.Bus.Subscribe(diffHandler);
            NetworkResponse<TradeSell> resp;
            try
            {
                resp = await ctx.Trade.SellAsync(
                    new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), totalPrice, count);
            }
            finally
            {
                ctx.Bus.Unsubscribe(sellHandler);
                ctx.Bus.Unsubscribe(diffHandler);
            }
            if (!resp.IsSuccess)
            {
                throw new Exception($"Sell failed, Code={CodeOfSell(resp)}");
            }
            if (sell == null)
            {
                throw new Exception("Sell published no TradeSell event");
            }
            return (sell, diff);
        }

        // =====================================================================
        // Harness — save + raw seed/inspect (mirrors RunLocalCargoTests)
        // =====================================================================

        private static async UniTask<(LocalBackendImpl, long)> NewSaveAsync()
        {
            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(backend, clock, new CmsProvider(), NewSaveDb(backend));
            NewSaveResult result = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!result.IsSuccess)
            {
                throw new Exception($"CreateNew IsSuccess=false, Error={result.Error}");
            }
            return (backend, result.SaveId.Value.Value);
        }

        private static LocalSaveDatabase NewSaveDb(LocalBackendImpl backend)
        {
            var crewDb = new LocalCrewDatabase(backend);
            return new LocalSaveDatabase(
                backend,
                new LocalItemDatabase(backend),
                new LocalFacilityDatabase(backend, new LocalItemDatabase(backend), crewDb),
                new LocalFleetDatabase(backend),
                new LocalMailDatabase(backend, new LocalItemDatabase(backend)));
        }

        // The first fleet's natural index for this save (the single New-Game default fleet — the
        // FirstFleet the trade backend's TryGetFirstEntry returns).
        private static int FirstFleetIdx(SQLite.SQLiteConnection raw, long userId)
        {
            return raw.ExecuteScalar<int>(
                "SELECT fleet_idx FROM fleets WHERE user_id = ? ORDER BY fleet_idx LIMIT 1", userId);
        }

        // Sets a stack item's amount AND average_cost to exact values — UPDATE-ing the single seeded
        // row, or INSERT-ing one when the New-Game seed didn't grant the item_no. Keeps one row per
        // item_no (the model's by-item_no identity + the trade DB's WHERE item_no=? UPDATE both
        // assume one folded row per stack no).
        private static void SetItemAmountCost(
            SQLite.SQLiteConnection raw, long userId, int itemNo, long amount, int averageCost)
        {
            int updated = raw.Execute(
                "UPDATE items SET amount = ?, average_cost = ? WHERE user_id = ? AND item_no = ?",
                amount, averageCost, userId, itemNo);
            if (updated == 0)
            {
                long itemId = 970000L + itemNo;
                raw.Execute(
                    "INSERT INTO items (user_id, item_id, item_no, amount, lv, average_cost, opt) " +
                    "VALUES (?, ?, ?, ?, 0, ?, '{}')",
                    userId, itemId, itemNo, amount, averageCost);
            }
        }

        // Writes a fleet's cargo column verbatim (null binds SQL NULL = empty hold). The cargo JSON
        // shape mirrors the go server manifest the load parses tolerantly (quoted item_no).
        private static void SetFleetCargo(
            SQLite.SQLiteConnection raw, long userId, int fleetIdx, string cargoJson)
        {
            raw.Execute(
                "UPDATE fleets SET cargo = ? WHERE user_id = ? AND fleet_idx = ?",
                cargoJson, userId, fleetIdx);
        }

        // Makes the fleet MOVING (LocalFleetModel.IsMoving == true): pos != target AND a recorded
        // move_start. The New-Game seed leaves pos==target, move_start NULL (docked), so push the
        // target away and stamp a positive move_start (Unix seconds, written verbatim — the localbackend
        // path is seconds despite the move_start_unix_sec column name).
        private static void MakeFleetMoving(SQLite.SQLiteConnection raw, long userId, int fleetIdx)
        {
            raw.Execute(
                "UPDATE fleets SET target_pos_x = pos_x + 5, move_start_unix_sec = 1700000000 " +
                "WHERE user_id = ? AND fleet_idx = ?",
                userId, fleetIdx);
        }

        // A single-slot cargo manifest JSON (go-style quoted item_no string).
        private static string CargoJson(int itemNo, int amount, int averageCost)
        {
            return $"[{{\"item_no\":\"{itemNo}\",\"amount\":{amount},\"average_cost\":{averageCost}}}]";
        }

        // --- Raw reads ---

        private static async UniTask<long> ItemAmountFromDb(long userId, int itemNo)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                return raw.ExecuteScalar<long>(
                    "SELECT IFNULL(SUM(amount), 0) FROM items WHERE user_id = ? AND item_no = ?",
                    userId, itemNo);
            }
        }

        private static async UniTask<int> ItemAverageCostFromDb(long userId, int itemNo)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                return raw.ExecuteScalar<int>(
                    "SELECT average_cost FROM items WHERE user_id = ? AND item_no = ? LIMIT 1",
                    userId, itemNo);
            }
        }

        private static int FirstFleetIdxFromDb(long userId)
        {
            using (var raw = OpenRaw())
            {
                return FirstFleetIdx(raw, userId);
            }
        }

        private static async UniTask<string> CargoColumnFromDb(long userId, int fleetIdx)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                return raw.ExecuteScalar<string>(
                    "SELECT cargo FROM fleets WHERE user_id = ? AND fleet_idx = ?",
                    userId, fleetIdx);
            }
        }

        // The amount of `itemNo` in the persisted fleets.cargo JSON, or 0 when absent. Parses the
        // raw column the same tolerant way the model does (a quoted-string item_no manifest).
        private static async UniTask<long> CargoAmountFromDb(long userId, int fleetIdx, int itemNo)
        {
            string cargo = await CargoColumnFromDb(userId, fleetIdx);
            if (IsEmptyCargo(cargo))
            {
                return 0;
            }
            List<CargoJsonRow> parsed =
                Newtonsoft.Json.JsonConvert.DeserializeObject<List<CargoJsonRow>>(cargo);
            if (parsed == null)
            {
                return 0;
            }
            foreach (CargoJsonRow c in parsed)
            {
                if (c.item_no == itemNo)
                {
                    return c.amount;
                }
            }
            return 0;
        }

        private static bool IsEmptyCargo(string cargo)
        {
            return string.IsNullOrEmpty(cargo) || cargo == "null" || cargo == "[]";
        }

        // A tolerant cargo-manifest row for read-back. The server serializes item_no as a quoted
        // decimal string; Newtonsoft parses a numeric JSON string into an int field, so this maps
        // both the quoted and bare forms.
        private sealed class CargoJsonRow
        {
            public int item_no { get; set; }
            public long amount { get; set; }
            public int average_cost { get; set; }
        }

        // The shared parity fixture's top-level shape (go/lobbyd/genv/testdata/trade_price_parity.json).
        // Only the input + expected columns are read; the "_comment"/"_buyMath"/etc. annotation fields
        // are ignored by Newtonsoft (no matching property). The SAME file go's TestTradePriceParityFixture
        // reads — both runtimes must reproduce expectBuy/expectSell from the inputs.
        private sealed class ParityFixtureFile
        {
            public List<ParityFixtureRow> fixtures { get; set; }
        }

        private sealed class ParityFixtureRow
        {
            public string name { get; set; }
            public int basePrice { get; set; }
            public int percent { get; set; }
            public int buyPricePercent { get; set; }
            public int sellPricePercent { get; set; }
            public int buybackPermille { get; set; }
            public int taxPermille { get; set; }
            public int customsFactorPermille { get; set; }
            public bool isHome { get; set; }
            public int count { get; set; }
            public int expectBuyUnitPreTax { get; set; }
            public int expectSellUnitPreTax { get; set; }
            public int expectBuyTotal { get; set; }
            public int expectSellTotal { get; set; }
        }

        // --- DTO helpers ---

        private static FleetCargo FindCargo(Fleet fleet, int itemNo)
        {
            if (fleet == null || fleet.Cargos == null)
            {
                return null;
            }
            foreach (FleetCargo c in fleet.Cargos)
            {
                if ((int)c.ItemNo == itemNo)
                {
                    return c;
                }
            }
            return null;
        }

        private static Item FindItem(List<Item> items, int itemNo)
        {
            if (items == null)
            {
                return null;
            }
            foreach (Item it in items)
            {
                if ((int)it.No == itemNo)
                {
                    return it;
                }
            }
            return null;
        }

        private static PortGoods FindGoods(List<PortGoods> goods, int goodsNo)
        {
            if (goods == null)
            {
                return null;
            }
            foreach (PortGoods g in goods)
            {
                if ((int)g.GoodsNo.Value == goodsNo)
                {
                    return g;
                }
            }
            return null;
        }

        // --- CMS resolution ---

        // Resolves a tradable goods (IsTradable && BasePrice > 0) and a CMS port whose MARKET (the
        // cms.Market rows via CmsEx.MarketByPortItem — the SAME membership source the buy gate +
        // port_status fan-out use) sells that goods' ItemNo — the
        // (goods, port) pair the buy/sell market gate accepts. Returns false when no such pair exists
        // (the suite aborts with a clear error). Walks goods in CMS order; for each, scans ports for
        // the first whose Market contains its item.
        private static bool ResolveTradeGoodsAndPort()
        {
            foreach (CmsGoodsRow goods in CmsManager.GetAllGoodsRows())
            {
                if (goods == null || !goods.IsTradable || goods.BasePrice <= 0)
                {
                    continue;
                }
                foreach (CmsPortRow port in CmsManager.GetAllPortRows())
                {
                    if (port == null
                        || !CmsEx.MarketByPortItem.TryGetValue(port.No, out var byItem))
                    {
                        continue;
                    }
                    if (byItem.ContainsKey(goods.ItemNo))
                    {
                        tradeGoodsNo = goods.No;
                        tradeGoodsItemNo = goods.ItemNo;
                        tradePortNo = port.No;
                        tradeBasePrice = goods.BasePrice;
                        return true;
                    }
                }
            }
            return false;
        }

        // A tradable goods (IsTradable && BasePrice > 0) whose ItemNo is NOT in tradePortNo's market
        // (cms.Market via CmsEx.MarketByPortItem) — the "goods not in this port's market" reject case.
        // 0 when every tradable goods is sold at the chosen port (the case is then skipped with a log).
        private static int ResolveNotInMarketGoodsNo()
        {
            CmsEx.MarketByPortItem.TryGetValue(tradePortNo, out var byItem);
            foreach (CmsGoodsRow goods in CmsManager.GetAllGoodsRows())
            {
                if (goods == null || !goods.IsTradable || goods.BasePrice <= 0)
                {
                    continue;
                }
                if (byItem == null || !byItem.ContainsKey(goods.ItemNo))
                {
                    return goods.No;
                }
            }
            return 0;
        }

        // A port no that does NOT exist in CMS (for the unknown-port reject). Returns max(No)+1.
        private static int UnknownPortNo()
        {
            int max = 0;
            foreach (CmsPortRow port in CmsManager.GetAllPortRows())
            {
                if (port != null && port.No > max)
                {
                    max = port.No;
                }
            }
            return max + 1;
        }

        // A goods no that does NOT exist in CMS (for the unknown-goods reject). Returns max(No)+1.
        private static int UnknownGoodsNo()
        {
            int max = 0;
            foreach (CmsGoodsRow goods in CmsManager.GetAllGoodsRows())
            {
                if (goods != null && goods.No > max)
                {
                    max = goods.No;
                }
            }
            return max + 1;
        }

        // A NON-tradable goods (IsTradable == false) whose backing ItemNo IS in tradePortNo's
        // market — the !IsTradable arm of the buy/sell market gate. 0 when CMS has no such goods
        // (the case is then skipped with a log). Walking by ItemNo-in-market guarantees the reject
        // is the IsTradable gate, not the !Contains arm (which case 6 already covers).
        private static int ResolveNotTradableInMarketGoodsNo()
        {
            // The buy/sell market gate is `!goods.IsTradable || port's cms.Market does not sell it`;
            // `||` evaluates the IsTradable arm FIRST, so ANY non-tradable goods rejects via that arm
            // regardless of market membership (case 6 covers the not-in-Market arm). No market filter
            // needed — requiring market membership only made the case skip (no non-tradable goods
            // happens to sit in the chosen port's market, though CMS has 24 non-tradable goods).
            foreach (CmsGoodsRow goods in CmsManager.GetAllGoodsRows())
            {
                if (goods == null || goods.IsTradable)
                {
                    continue;
                }
                return goods.No;
            }
            return 0;
        }

        // A port whose market yields NO tradable goods — the empty-market port_status case. Mirrors
        // the backend's ComputePortGoods walk (CmsEx.MarketByPortItem → market row → ItemNoRow →
        // GoodsNoRows, tradable only) so a port qualifies iff that walk would emit zero goods. 0 when
        // every CMS port has at least one tradable goods (the case is then skipped with a log).
        private static int ResolveEmptyMarketPortNo()
        {
            foreach (CmsPortRow port in CmsManager.GetAllPortRows())
            {
                if (port == null)
                {
                    continue;
                }
                bool hasTradable = false;
                if (CmsEx.MarketByPortItem.TryGetValue(port.No, out var byItem))
                {
                    foreach (CmsMarketRow marketRow in byItem.Values)
                    {
                        CmsItemRow itemRow = marketRow?.ItemNoRow;
                        if (itemRow?.GoodsNoRows == null)
                        {
                            continue;
                        }
                        foreach (CmsGoodsRow goodsRow in itemRow.GoodsNoRows)
                        {
                            if (goodsRow != null && goodsRow.IsTradable)
                            {
                                hasTradable = true;
                                break;
                            }
                        }
                        if (hasTradable)
                        {
                            break;
                        }
                    }
                }
                if (!hasTradable)
                {
                    return port.No;
                }
            }
            return 0;
        }

        // --- §6.5 helpers (CMS modifiers, multi-goods resolution, parity fixture) ---

        // Market.BuyPricePercent for the resolved (tradePortNo, resolved goods' item) — the per-item
        // buy modifier the buy-price math multiplies by. Defaults to 100 when not in the market (the
        // resolved goods IS in the market by construction, so this returns the real row value).
        private static int BuyPricePercentForResolved(CmsProvider cms)
        {
            CmsGoodsRow goods = cms.GetGoods(new GoodsNo(tradeGoodsNo));
            if (CmsEx.MarketByPortItem.TryGetValue(tradePortNo, out var byItem)
                && byItem.TryGetValue(goods.ItemNo, out CmsMarketRow row) && row != null)
            {
                return row.BuyPricePercent;
            }
            return 100;
        }

        // Port.SellPricePercents[GoodsIndexByNo[tradeGoodsNo]] for the resolved port, clamped to 100
        // when empty/out-of-range — the per-goods sell modifier the sell-price math multiplies by.
        private static int SellPricePercentForResolved(CmsProvider cms)
        {
            CmsPortRow port = cms.GetPort(new PortNo(tradePortNo));
            if (port?.SellPricePercents == null || port.SellPricePercents.Count == 0)
            {
                return 100;
            }
            if (!CmsEx.GoodsIndexByNo.TryGetValue(tradeGoodsNo, out int idx)
                || idx < 0 || idx >= port.SellPricePercents.Count)
            {
                return 100;
            }
            return port.SellPricePercents[idx];
        }

        // Finds a (port, market-item) whose item_no maps to ≥2 TRADABLE goods (item→goods 1:N), and
        // returns (portNo, the full list of that item's tradable goods_nos) so the fan-out test can
        // assert port_status returns ALL of them. (0, empty) when CMS has no multi-goods market item.
        private static (int, List<int>) ResolveMultiGoodsMarketItem()
        {
            foreach (CmsPortRow port in CmsManager.GetAllPortRows())
            {
                if (port == null
                    || !CmsEx.MarketByPortItem.TryGetValue(port.No, out var byItem))
                {
                    continue;
                }
                foreach (CmsMarketRow marketRow in byItem.Values)
                {
                    CmsItemRow itemRow = marketRow?.ItemNoRow;
                    if (itemRow?.GoodsNoRows == null)
                    {
                        continue;
                    }
                    var tradable = new List<int>();
                    foreach (CmsGoodsRow g in itemRow.GoodsNoRows)
                    {
                        if (g != null && g.IsTradable)
                        {
                            tradable.Add(g.No);
                        }
                    }
                    if (tradable.Count >= 2)
                    {
                        return (port.No, tradable);
                    }
                }
            }
            return (0, new List<int>());
        }

        // The repo-root-relative path to the SHARED go parity fixture. Editor cwd is unreliable, so
        // derive the repo root from Application.dataPath (= <repo>/FS1/Assets): its grandparent is the
        // repo root. The localbackend test reads the EXACT file go's TestTradePriceParityFixture reads
        // — that shared read is what proves the two runtimes' numbers are byte-identical.
        private static string ParityFixturePath()
        {
            // <repo>/FS1/Assets → parent = <repo>/FS1 → parent = <repo>.
            string repoRoot = System.IO.Directory.GetParent(Application.dataPath).Parent.FullName;
            return System.IO.Path.Combine(
                repoRoot, "go", "lobbyd", "genv", "testdata", "trade_price_parity.json");
        }

        // --- Economy price helpers (the server-authoritative per-(port, goods) prices) ---

        // The per-(port, goods) BUY price the backend will validate against — computed via the SAME
        // LocalBackendTradeEconomy over a fresh CMS + an EMPTY 시세 model (phase-1 default: percent
        // 100, no stored rows), so the test's "displayed" price matches the backend's gate exactly.
        // With percent=100, buyPrice = ceil(BasePrice × Market.BuyPricePercent / 100). For the
        // resolved (tradePortNo, tradeGoodsNo) this is NOT necessarily BasePrice (the port's
        // BuyPricePercent may differ from 100), which is precisely why the old tradeBasePrice price
        // would now drift.
        private static int ExpectedBuyPrice(int portNo, int goodsNo)
        {
            return SharedEconomy().GetBuyPrice(new PortNo(portNo), new GoodsNo(goodsNo));
        }

        // The per-(port, goods) SELL price the backend will validate against (floor + home-port
        // buyback), computed the same way. Empty 시세 model => percent 100.
        private static int ExpectedSellPrice(int portNo, int goodsNo)
        {
            return SharedEconomy().GetSellPrice(new PortNo(portNo), new GoodsNo(goodsNo));
        }

        // The per-(port, goods) 시세 percent (phase-1 default 100).
        private static int ExpectedPercent(int portNo, int goodsNo)
        {
            return SharedEconomy().GetPercent(new PortNo(portNo), new GoodsNo(goodsNo));
        }

        // The TAX-INCLUDED total the buy/sell drift gate validates against (the value the request now
        // carries — count INSIDE the pre-tax rounding, tax once on the total). Empty 시세 model => percent
        // 100; empty tax model => 0 (so with no stored tax these equal the pre-tax unit × count for an
        // exact-integer unit, but differ for fractional units — the count-inside-rounding property).
        private static int ExpectedBuyTotal(int portNo, int goodsNo, int count)
        {
            return SharedEconomy().GetBuyTotal(new PortNo(portNo), new GoodsNo(goodsNo), count);
        }

        private static int ExpectedSellTotal(int portNo, int goodsNo, int count)
        {
            return SharedEconomy().GetSellTotal(new PortNo(portNo), new GoodsNo(goodsNo), count);
        }

        // The per-port 총독 tax (phase-1 default 0 — the shared economy uses an empty tax model).
        private static int ExpectedTaxPermille(int portNo)
        {
            return SharedEconomy().GetTaxPermille(new PortNo(portNo));
        }

        // A process-wide economy over an EMPTY 시세 model (percent 100 everywhere) — phase-1 stores no
        // 시세 rows, so this reproduces the backend's price reads exactly. Lazily built; CMS-only.
        private static ILocalBackendTradeEconomy sharedEconomy;

        private static ILocalBackendTradeEconomy SharedEconomy()
        {
            if (sharedEconomy == null)
            {
                var pricePercent = new LocalTradePricePercentModel();
                pricePercent.LoadFrom(new List<TradePricePercentRow>(), new SaveId(0L));
                var tax = new LocalTradeTaxModel();
                tax.LoadFrom(new List<TradeTaxPermilleRow>(), new SaveId(0L));
                var commerce = new LocalTownCommerceModel();
                commerce.LoadFrom(new List<TownCommerceRow>(), new SaveId(0L));
                var bought = new LocalTradeBoughtModel();
                bought.LoadFrom(new List<TradeBoughtRow>(), new SaveId(0L));
                sharedEconomy = new LocalBackendTradeEconomy(
                    new CmsProvider(), pricePercent, tax, commerce, bought, EmptyEventModel(),
                    new LocalTownInvestAccumModel(), null, null); // pure-math: never calls Invest.
            }
            return sharedEconomy;
        }

        // --- Reject-code extractors + assertions ---

        private static EErrorCode CodeOfPortStatus(NetworkResponse<TradePortStatus> resp)
        {
            return ErrCode(resp.ErrorData);
        }

        private static EErrorCode CodeOfBuy(NetworkResponse<TradeBuy> resp)
        {
            return ErrCode(resp.ErrorData);
        }

        private static EErrorCode CodeOfSell(NetworkResponse<TradeSell> resp)
        {
            return ErrCode(resp.ErrorData);
        }

        private static EErrorCode ErrCode(FS1.Network.Error error)
        {
            if (error == null || error.Info == null)
            {
                return EErrorCode.NoError;
            }
            return error.Info.Code;
        }

        private static void AssertBuyReject(
            NetworkResponse<TradeBuy> resp, EErrorCode want, string label)
        {
            if (resp.IsSuccess)
            {
                throw new Exception($"buy reject '{label}' succeeded, want {want}");
            }
            if (CodeOfBuy(resp) != want)
            {
                throw new Exception($"buy reject '{label}' Code={CodeOfBuy(resp)}, want {want}");
            }
        }

        private static void AssertSellReject(
            NetworkResponse<TradeSell> resp, EErrorCode want, string label)
        {
            if (resp.IsSuccess)
            {
                throw new Exception($"sell reject '{label}' succeeded, want {want}");
            }
            if (CodeOfSell(resp) != want)
            {
                throw new Exception($"sell reject '{label}' Code={CodeOfSell(resp)}, want {want}");
            }
        }

        // --- Raw connection (white-box seed/inspect) ---

        private static SQLite.SQLiteConnection OpenRaw()
        {
            // Backend default (editor) mode is plaintext (see LocalBackend.encrypt), so white-box
            // inspection opens the same unencrypted .editor.db with no key.
            var connString = new SQLite.SQLiteConnectionString(
                TestDbPath(),
                SQLite.SQLiteOpenFlags.Create | SQLite.SQLiteOpenFlags.ReadWrite | SQLite.SQLiteOpenFlags.FullMutex,
                storeDateTimeAsTicks: false,
                key: null);
            return new SQLite.SQLiteConnection(connString);
        }

        private static string TestDbPath()
        {
            return System.IO.Path.Combine(
                Application.persistentDataPath, $"LocalBackend_{TestSteamId}.editor.db");
        }
    }
}
#endif
