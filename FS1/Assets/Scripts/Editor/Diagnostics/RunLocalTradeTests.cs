#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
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
    // cargo), reading every price through the injected ILocalBackendTradeEconomy seam (the placeholder
    // LocalBackendTradeEconomy: price = CMS Goods.BasePrice, percent = 100, buyableCount = 100). These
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
    // with IsTradable && BasePrice > 0; the port is the first CmsPortRow whose MarketItemNos
    // contains that goods' ItemNo (the buy/sell market gate is port.MarketItemNos.Contains(
    // goods.ItemNo)). A "not in this port's market" goods is the first tradable goods whose ItemNo
    // is NOT in the chosen port's market (for the market-reject case).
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
        // PortGoods carries Price==BasePrice / Percent==100 / BuyableCount==100 (the placeholder
        // LocalBackendTradeEconomy values). The chosen port sells at least the resolved tradable goods.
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

            // The resolved goods must appear with the placeholder economy values.
            PortGoods pg = FindGoods(resp.Data.Goods, tradeGoodsNo);
            if (pg == null)
            {
                throw new Exception(
                    $"port_status Goods has no entry for the resolved goods {tradeGoodsNo}");
            }
            // Every goods entry: Price == its CMS BasePrice, Percent == 100, BuyableCount == 100.
            foreach (PortGoods g in resp.Data.Goods)
            {
                int basePrice = new CmsProvider().GetGoods(g.GoodsNo)?.BasePrice ?? -1;
                if (g.Price != basePrice)
                {
                    throw new Exception(
                        $"PortGoods {(int)g.GoodsNo.Value} Price={g.Price}, want BasePrice {basePrice}");
                }
                if (g.Percent != 100)
                {
                    throw new Exception(
                        $"PortGoods {(int)g.GoodsNo.Value} Percent={g.Percent}, want 100");
                }
                if (g.BuyableCount != 100)
                {
                    throw new Exception(
                        $"PortGoods {(int)g.GoodsNo.Value} BuyableCount={g.BuyableCount}, want 100");
                }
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
            int price = tradeBasePrice;
            long goldCost = (long)price * count;
            long startGold = goldCost + 500; // comfortably above the cost.

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                SetItemAmountCost(raw, userId, GoldItemNo, startGold, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx, null); // docked, empty hold.
            }

            (TradeBuy buy, ItemDiffEvent diff) = await BuyCapturing(backend, price, count);

            // gold itemstore decreased by exactly price*count.
            long remaining = await ItemAmountFromDb(userId, GoldItemNo);
            if (remaining != startGold - goldCost)
            {
                throw new Exception(
                    $"after buy, gold amount={remaining}, want {startGold - goldCost}");
            }

            // The published Fleet cargo gained `count` of the goods at AverageCost == price.
            FleetCargo slot = FindCargo(buy.Fleet, tradeGoodsItemNo);
            if (slot == null)
            {
                throw new Exception("buy: published Fleet has no cargo slot for the bought goods");
            }
            if (slot.Amount != count)
            {
                throw new Exception($"buy cargo slot Amount={slot.Amount}, want {count}");
            }
            if (slot.AverageCost != price)
            {
                throw new Exception(
                    $"buy cargo slot AverageCost={slot.AverageCost}, want {price} (the buy price)");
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

        // (6) buy reject: a tradable goods NOT sold at this port (not in MarketItemNos) →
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
            // Pass a price intentionally != BasePrice.
            NetworkResponse<TradeBuy> resp = await ctx.Trade.BuyAsync(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), tradeBasePrice + 1, 1);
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
            NetworkResponse<TradeBuy> resp = await ctx.Trade.BuyAsync(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), tradeBasePrice, 1);
            AssertBuyReject(resp, EErrorCode.FleetCargoFull, "cargo would overflow");
        }

        // (9) buy reject: the gold stack holds < price*count → InsufficientItem.
        private static async UniTask TestBuyInsufficientGold()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const int count = 5;
            long goldCost = (long)tradeBasePrice * count;

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                // One short of the cost so sufficiency fails.
                SetItemAmountCost(raw, userId, GoldItemNo, goldCost - 1, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx, null);
            }
            TradeCtx ctx = await BuildTradeBackend(backend);
            NetworkResponse<TradeBuy> resp = await ctx.Trade.BuyAsync(
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), tradeBasePrice, count);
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
            int price = tradeBasePrice;
            long startGold = 100L;
            long credit = (long)price * N;

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                SetItemAmountCost(raw, userId, GoldItemNo, startGold, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx, CargoJson(tradeGoodsItemNo, B, Pc));
            }

            (TradeSell sell, ItemDiffEvent diff) = await SellCapturing(backend, price, N);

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
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), tradeBasePrice + 1, 3);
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
            int price = tradeBasePrice;
            long goldCost = (long)price * C;
            long startGold = goldCost + 1000;

            // The expected blended cost, computed the SAME way the backend does
            // (CargoCostBlend.Blend with int64 intermediates + truncating division).
            int expectedBlend = CargoCostBlend.Blend(A, Pa, C, price);

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                SetItemAmountCost(raw, userId, GoldItemNo, startGold, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx, CargoJson(tradeGoodsItemNo, A, Pa));
            }

            (TradeBuy buy, ItemDiffEvent diff) = await BuyCapturing(backend, price, C);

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
                    $"{A},{Pa},{C},{price})={expectedBlend}");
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
            int price = tradeBasePrice;
            long startGold = (long)price * count + 1000;

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                SetItemAmountCost(raw, userId, GoldItemNo, startGold, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx, null); // docked, empty hold.
            }

            // The itemstore holding of the goods' backing ItemNo BEFORE the buy (normally 0).
            long goodsItemBefore = await ItemAmountFromDb(userId, tradeGoodsItemNo);

            (TradeBuy buy, _) = await BuyCapturing(backend, price, count);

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

            int price = tradeBasePrice;

            // --- 99 + 1 == 100: the boundary buy SUCCEEDS. ---
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                SetItemAmountCost(raw, userId, GoldItemNo, 1000000, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx,
                    CargoJson(tradeGoodsItemNo, (int)FleetCargoMax - 1, price)); // hold == 99.
            }
            (TradeBuy buy, _) = await BuyCapturing(backend, price, 1);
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
                new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), price, 1);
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
        // !goods.IsTradable || !port.MarketItemNos.Contains(goods.ItemNo)). Case (6) covers the
        // !Contains arm with a tradable goods sold elsewhere; this covers the !IsTradable arm — a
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
            int price = tradeBasePrice;
            long startGold = 100L;
            long credit = (long)price * N;

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, userId);
                SetItemAmountCost(raw, userId, GoldItemNo, startGold, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx, CargoJson(tradeGoodsItemNo, B, Pc));
            }

            (TradeSell sell, ItemDiffEvent diff) = await SellCapturing(backend, price, N);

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
            int buyPrice = tradeBasePrice;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, buyUserId);
                SetItemAmountCost(raw, buyUserId, GoldItemNo, (long)buyPrice * buyCount + 500, averageCost: 0);
                SetFleetCargo(raw, buyUserId, fleetIdx, null);
            }
            TradeCtx buyCtx = await BuildTradeBackend(buyBackend);
            int buyTrackDiffs = 0;
            Action<TrackDiffEvent> buyTrackHandler = _ => buyTrackDiffs++;
            buyCtx.Bus.Subscribe(buyTrackHandler);
            try
            {
                NetworkResponse<TradeBuy> buyResp = await buyCtx.Trade.BuyAsync(
                    new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), buyPrice, buyCount);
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
            int sellPrice = tradeBasePrice;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fleetIdx = FirstFleetIdx(raw, sellUserId);
                SetItemAmountCost(raw, sellUserId, GoldItemNo, 100, averageCost: 0);
                SetFleetCargo(raw, sellUserId, fleetIdx, CargoJson(tradeGoodsItemNo, sellB, sellPrice));
            }
            TradeCtx sellCtx = await BuildTradeBackend(sellBackend);
            int sellTrackDiffs = 0;
            Action<TrackDiffEvent> sellTrackHandler = _ => sellTrackDiffs++;
            sellCtx.Bus.Subscribe(sellTrackHandler);
            try
            {
                NetworkResponse<TradeSell> sellResp = await sellCtx.Trade.SellAsync(
                    new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), sellPrice, sellN);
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
        private static async UniTask<TradeCtx> BuildTradeBackend(LocalBackendImpl backend, bool dock = true)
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

            var trade = new LocalTradeBackend(
                backend, new LocalTradeDatabase(backend), bus, cms,
                itemModel, fleetModel, new LocalBackendTradeEconomy(cms),
                new LocalItemWorld(itemModel, cms));

            return new TradeCtx
            {
                Trade = trade,
                Bus = bus,
                ItemModel = itemModel,
                FleetModel = fleetModel,
            };
        }

        // Runs BuyAsync while capturing the published L2C TradeBuy + the ItemDiffEvent (the localbackend
        // bridge) on the trade backend's bus, asserting the call succeeded.
        private static async UniTask<(TradeBuy, ItemDiffEvent)> BuyCapturing(
            LocalBackendImpl backend, int price, int count)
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
                    new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), price, count);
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
            LocalBackendImpl backend, int price, int count)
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
                    new PortNo(tradePortNo), new GoodsNo(tradeGoodsNo), price, count);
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

        // Resolves a tradable goods (IsTradable && BasePrice > 0) and a CMS port whose MarketItemNos
        // contains that goods' ItemNo — the (goods, port) pair the buy/sell market gate accepts.
        // Returns false when no such pair exists (the suite aborts with a clear error). Walks goods
        // in CMS order; for each, scans ports for the first whose market sells it.
        private static bool ResolveTradeGoodsAndPort()
        {
            var cms = new CmsProvider();
            foreach (CmsGoodsRow goods in CmsManager.GetAllGoodsRows())
            {
                if (goods == null || !goods.IsTradable || goods.BasePrice <= 0)
                {
                    continue;
                }
                foreach (CmsPortRow port in CmsManager.GetAllPortRows())
                {
                    if (port == null || port.MarketItemNos == null)
                    {
                        continue;
                    }
                    if (port.MarketItemNos.Contains(goods.ItemNo))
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
        // — the "goods not in this port's market" reject case. 0 when every tradable goods is sold
        // at the chosen port (the case is then skipped with a log).
        private static int ResolveNotInMarketGoodsNo()
        {
            CmsPortRow port = new CmsProvider().GetPort(new PortNo(tradePortNo));
            if (port == null || port.MarketItemNos == null)
            {
                return 0;
            }
            foreach (CmsGoodsRow goods in CmsManager.GetAllGoodsRows())
            {
                if (goods == null || !goods.IsTradable || goods.BasePrice <= 0)
                {
                    continue;
                }
                if (!port.MarketItemNos.Contains(goods.ItemNo))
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
            // The buy/sell market gate is `!goods.IsTradable || !MarketItemNos.Contains(...)`; `||`
            // evaluates the IsTradable arm FIRST, so ANY non-tradable goods rejects via that arm
            // regardless of market membership (case 6 covers the !Contains arm). No market filter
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
        // the backend's ComputePortGoods walk (MarketItemNosRows → GoodsNoRows, tradable only) so a
        // port qualifies iff that walk would emit zero goods. 0 when every CMS port has at least one
        // tradable goods (the case is then skipped with a log).
        private static int ResolveEmptyMarketPortNo()
        {
            foreach (CmsPortRow port in CmsManager.GetAllPortRows())
            {
                if (port == null)
                {
                    continue;
                }
                bool hasTradable = false;
                if (port.MarketItemNosRows != null)
                {
                    foreach (CmsItemRow itemRow in port.MarketItemNosRows)
                    {
                        if (itemRow == null || itemRow.GoodsNoRows == null)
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
