#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Backend.Dto;
using FS1.Backend.Local;
using FS1.Backend.Local.World;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;
using UnityEditor;
using UnityEngine;
using LocalBackendImpl = FS1.Backend.Local.LocalBackend;

namespace FS1.Editor.Diagnostics
{
    // Auction (거래소) localbackend tests — the go lobbyd auction_test.go mirror scenarios over
    // the LocalAuctionBackend authority. Two layers (the RunLocalStorageTests shape):
    //   1. PURE unit cases (no SQLite): LocalAuctionWorld economy math (fee/commission/bounds,
    //      extra codec, attachment build, the listable gate) + LocalAuctionModel transitions.
    //   2. Real-DB E2E over a dedicated keyed save: register → status → SELF-purchase (the
    //      sanctioned localbackend divergence) → mail-borne delivery rows → receiveProceeds →
    //      cancel → reregister(expired-only) → query sort/paging — asserting the two-table
    //      hot/cold split (auctions row moves to auction_sales on buy) and the delivery mails.
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run LocalAuction Tests" (one-at-a-time — EDITOR_TESTING.md).
    public static class RunLocalAuctionTests
    {
        // Distinct from every other runner's TestSteamId so the runners never share a DB file.
        private const ulong TestSteamId = 8642097531086420UL;
        private const string ResultKey = "FS1.Test.RunLocalAuctionTests.Result";

        private const int GoldItemNo = 1;

        // wood(3122) = a Goods-type item — listable through the goods-only gate.
        private const int WoodGoodsItemNo = 3122;

        [MenuItem("FS1/Test/Run LocalAuction Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== LocalAuction 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            CmsManager.Initialize();
            PlayerPrefs.DeleteKey(ResultKey);

            // --- Layer 1: PURE unit cases ---
            RunSync("World: ListingFee/SaleCommission permil ceil + 0-permil 스킵 계약",
                TestWorldFeeMath, ref passed, ref failed);
            RunSync("World: IsPriceInBounds 경계 (0/1/min/max/max+1)",
                TestWorldPriceBounds, ref passed, ref failed);
            RunSync("World: extra 코덱 라운드트립 + corrupt → false",
                TestWorldExtraCodec, ref passed, ref failed);
            RunSync("World: 게이트 goods 허용 / money·unique 거부 + 임시 확장",
                TestWorldListableGate, ref passed, ref failed);
            RunSync("World: AttachmentFromEntry (stack / unique lv+opt / corrupt→null)",
                TestWorldAttachment, ref passed, ref failed);
            RunSync("Model: LoadFrom/CountListed/Apply*/ToStatusDtos 정렬",
                TestModelTransitions, ref passed, ref failed);

            // --- Layer 2: real-DB E2E ---
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            try
            {
                await Run("(a) board 게이트 + register: 수수료/에스크로 차감 + LISTED 행",
                    TestRegisterFlow, v => passed += v, e => failed += e);
                await Run("(b) register 거절: price 0 / money 게이트 / 수량 부족",
                    TestRegisterRejections, v => passed += v, e => failed += e);
                await Run("(c) SELF-buy(의도적 분기): 행 이동 + 배달 우편 + 재구매 거절",
                    TestSelfBuyFlow, v => passed += v, e => failed += e);
                await Run("(d) buy 거절: 활성화 쿨타임 전 NotBuyableYet",
                    TestBuyNotYet, v => passed += v, e => failed += e);
                await Run("(e) receiveProceeds: 커미션 차감 골드 + DONE + 재수령 거절",
                    TestReceiveProceeds, v => passed += v, e => failed += e);
                await Run("(f) cancel: 반환 우편 + 행 삭제 + 재회수 거절",
                    TestCancelFlow, v => passed += v, e => failed += e);
                await Run("(g) reregister: 미만료 거절 → 만료 후 가격/시계 갱신 + 수수료",
                    TestReregisterFlow, v => passed += v, e => failed += e);
                await Run("(h) query: price_low/high/recent 정렬 + lastPage",
                    TestQuerySort, v => passed += v, e => failed += e);
                await Run("(i) unique 라운드트립: 게이트 확장 + 에스크로 삭제 + lv/opt 첨부",
                    TestUniqueRoundTrip, v => passed += v, e => failed += e);
                await Run("(j) max listings cap: 상한 도달 시 등록 거절",
                    TestMaxListingsCap, v => passed += v, e => failed += e);
                await Run("(k) query filter + seller_name: product_nos 필터 + 닉네임 비정규화",
                    TestQueryFilterAndSellerName, v => passed += v, e => failed += e);
                await Run("(l) salePrices: 무이력 zero + gap-fill + 구매 fold",
                    TestSalePrices, v => passed += v, e => failed += e);
            }
            finally
            {
                LocalAuctionBackend.ActivationDelayOverrideSec = null;
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            }

            string summary = $"=== LocalAuction 테스트 완료: {passed} passed, {failed} failed ===";
            Debug.Log(summary);
            PlayerPrefs.SetString(ResultKey, $"{passed} passed, {failed} failed");
            PlayerPrefs.Save();
        }

        private static void RunSync(string name, Action body, ref int passed, ref int failed)
        {
            try
            {
                body();
                passed++;
                Debug.Log("✓ " + name);
            }
            catch (Exception e)
            {
                failed++;
                Debug.LogError("✗ " + name + " → " + e.Message + "\n" + e.StackTrace);
            }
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
        // Layer 1 — PURE unit cases
        // =====================================================================

        private static void TestWorldFeeMath()
        {
            var world = new LocalAuctionWorld();

            // The live consts drive the formula — assert the ceil shape against them, mirroring
            // the go wauction helpers (fee = ceil(price*permil/1000)).
            long permilFee = AuctionListingFeePermil.Value;
            long permilCom = AuctionSaleCommissionPermil.Value;
            if (permilFee > 0)
            {
                long want = (1000 * permilFee + 999) / 1000;
                if (world.ListingFee(1000) != want)
                {
                    throw new Exception($"ListingFee(1000)={world.ListingFee(1000)}, want {want}");
                }
                // ceil: price 1 always charges at least 1 when the fee is enabled.
                if (world.ListingFee(1) < 1)
                {
                    throw new Exception("ListingFee(1) must be >= 1 (ceil)");
                }
            }
            if (permilCom > 0)
            {
                long want = (1000 * permilCom + 999) / 1000;
                if (world.SaleCommission(1000) != want)
                {
                    throw new Exception(
                        $"SaleCommission(1000)={world.SaleCommission(1000)}, want {want}");
                }
            }
        }

        private static void TestWorldPriceBounds()
        {
            var world = new LocalAuctionWorld();
            if (world.IsPriceInBounds(0))
            {
                throw new Exception("price 0 must be out of bounds");
            }
            long min = AuctionPriceMin.Value;
            long max = AuctionPriceMax.Value;
            long lowestValid = Math.Max(1, min);
            if (!world.IsPriceInBounds(lowestValid))
            {
                throw new Exception($"price {lowestValid} must be in bounds");
            }
            if (max > 0)
            {
                if (!world.IsPriceInBounds(max))
                {
                    throw new Exception($"price max({max}) must be in bounds (inclusive)");
                }
                if (world.IsPriceInBounds(max + 1))
                {
                    throw new Exception($"price max+1 must be out of bounds");
                }
            }
        }

        private static void TestWorldExtraCodec()
        {
            var world = new LocalAuctionWorld();
            string extra = world.MarshalExtra(7, "{\"native\":[]}");
            if (!world.UnmarshalExtra(extra, out int lv, out string opt) ||
                lv != 7 || opt != "{\"native\":[]}")
            {
                throw new Exception($"extra round trip failed: '{extra}' → lv={lv}, opt='{opt}'");
            }
            if (world.UnmarshalExtra("not-json", out _, out _))
            {
                throw new Exception("corrupt extra must fail UnmarshalExtra");
            }
            if (world.UnmarshalExtra(null, out _, out _))
            {
                throw new Exception("null extra must fail UnmarshalExtra");
            }
        }

        private static void TestWorldListableGate()
        {
            var world = new LocalAuctionWorld();
            var cms = new CmsProvider();

            CmsItemRow goods = cms.GetItem(WoodGoodsItemNo);
            CmsItemRow money = cms.GetItem(GoldItemNo);
            if (goods == null || money == null)
            {
                throw new Exception("CMS lacks the wood/gold fixture rows");
            }
            if (!world.IsListable(goods))
            {
                throw new Exception("goods must be listable (v1 gate)");
            }
            if (world.IsListable(money))
            {
                throw new Exception("money must NOT be listable");
            }
            if (world.IsListable(null))
            {
                throw new Exception("null row must NOT be listable");
            }

            // The gate extends by one entry (the test-time extension contract the go var mirrors).
            LocalAuctionWorld.ListableItemTypes.Add(EItemType.Money);
            try
            {
                if (!world.IsListable(money))
                {
                    throw new Exception("extended gate must allow money");
                }
            }
            finally
            {
                LocalAuctionWorld.ListableItemTypes.Remove(EItemType.Money);
            }
        }

        private static void TestWorldAttachment()
        {
            var world = new LocalAuctionWorld();

            var stack = new AuctionModelEntry
            {
                ProductCategory = (int)EAuctionCategory.Item,
                ProductNo = (FS1.Core.Base.SecureInt)WoodGoodsItemNo,
                Count = (FS1.Core.Base.SecureInt)10,
            };
            List<AttachmentJson> a = world.AttachmentFromEntry(stack);
            if (a == null || a.Count != 1 || a[0].No != WoodGoodsItemNo || a[0].Amount != 10 ||
                a[0].Lv != 0)
            {
                throw new Exception("stack attachment shape mismatch");
            }

            var unique = new AuctionModelEntry
            {
                ProductCategory = (int)EAuctionCategory.Unique,
                ProductNo = (FS1.Core.Base.SecureInt)12345,
                Count = (FS1.Core.Base.SecureInt)1,
                Extra = world.MarshalExtra(3, "{\"x\":1}"),
            };
            a = world.AttachmentFromEntry(unique);
            if (a == null || a.Count != 1 || a[0].Amount != 1 || a[0].Lv != 3 ||
                a[0].Opt != "{\"x\":1}")
            {
                throw new Exception("unique attachment must carry amount1 + lv/opt");
            }

            unique.Extra = "corrupt";
            if (world.AttachmentFromEntry(unique) != null)
            {
                throw new Exception("corrupt unique extra must yield null attachment");
            }
        }

        private static void TestModelTransitions()
        {
            var model = new LocalAuctionModel();
            var active = new List<AuctionRow>
            {
                new AuctionRow { Id = 1, SellerUserId = 9, ProductCategory = 0,
                    ProductNo = WoodGoodsItemNo, Price = 100, Count = 2,
                    CreateUnixSec = 50, ExpirationUnixSec = 500 },
                new AuctionRow { Id = 2, SellerUserId = 9, ProductCategory = 0,
                    ProductNo = WoodGoodsItemNo, Price = 300, Count = 1,
                    CreateUnixSec = 80, ExpirationUnixSec = 500 },
            };
            var sales = new List<AuctionSaleRow>
            {
                new AuctionSaleRow { Id = 3, SellerUserId = 9, BuyerUserId = 9, State = 1,
                    ProductCategory = 0, ProductNo = WoodGoodsItemNo, Price = 700, Count = 1,
                    CreateUnixSec = 10, ExpirationUnixSec = 400, TransactionUnixSec = 90 },
            };
            model.LoadFrom(active, sales, null);

            if (model.CountListed() != 2)
            {
                throw new Exception($"CountListed={model.CountListed()}, want 2");
            }

            // ToStatusDtos: newest activation first → 2(80), 1(50), 3(10).
            List<AuctionProduct> dtos = model.ToStatusDtos();
            if (dtos.Count != 3 || (ulong)dtos[0].Id != 2UL || (ulong)dtos[1].Id != 1UL ||
                (ulong)dtos[2].Id != 3UL)
            {
                throw new Exception("ToStatusDtos ordering mismatch (want 2,1,3)");
            }
            if (dtos[2].State != EAuctionState.Sold)
            {
                throw new Exception("sale row must surface state sold");
            }

            model.ApplyBuy(1, 9, 123);
            if ((int)model.FindById(1).State != (int)EAuctionState.Sold ||
                model.FindById(1).TransactionUnixSec != 123)
            {
                throw new Exception("ApplyBuy must flip sold + stamp transaction");
            }
            if (model.CountListed() != 1)
            {
                throw new Exception("CountListed after buy must drop to 1");
            }

            model.ApplyReceiveProceeds(new List<long> { 3 });
            if ((int)model.FindById(3).State != (int)EAuctionState.Done)
            {
                throw new Exception("ApplyReceiveProceeds must flip done");
            }

            model.ApplyCancel(2);
            if (model.FindById(2) != null)
            {
                throw new Exception("ApplyCancel must drop the entry");
            }

            model.ApplyReregister(1, 999, 200, 900);
            AuctionModelEntry rereg = model.FindById(1);
            if ((long)rereg.Price != 999 || rereg.CreateUnixSec != 200 ||
                rereg.ExpirationUnixSec != 900)
            {
                throw new Exception("ApplyReregister must refresh price + clocks");
            }
        }

        // =====================================================================
        // Layer 2 — real-DB E2E (a shared save across the ordered cases)
        // =====================================================================

        // The shared graph across the Layer-2 cases (each case reuses the SAME backend + models
        // so the board/item state carries forward like a live session).
        private static LocalBackendImpl backend;
        private static long userId;
        private static LocalAuctionBackend auction;
        private static LocalItemWorld itemWorld;
        private static LocalAuctionModel auctionModel;

        // Ids carried between the ordered cases.
        private static ulong soldListingId;

        private static async UniTask TestRegisterFlow()
        {
            (backend, userId) = await NewSaveAsync();

            // Seed a deterministic wallet + goods BEFORE the graph loads the item model.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SetItemAmount(raw, userId, GoldItemNo, 1_000_000);
                SetItemAmount(raw, userId, WoodGoodsItemNo, 20);
            }
            await BuildAuctionGraph();

            // Board gate: a mutation before StatusAsync rejects InvalidState (go "status first").
            NetworkResponse<AuctionRegister> gated = await auction.RegisterAsync(
                EAuctionCategory.Item, (ItemNo)WoodGoodsItemNo, default, 1000, 10);
            if (gated.IsSuccess)
            {
                throw new Exception("register before status must reject");
            }

            NetworkResponse<AuctionStatus> status = await auction.StatusAsync();
            if (!status.IsSuccess || status.Data.Products.Count != 0)
            {
                throw new Exception("fresh board must be empty");
            }

            LocalAuctionBackend.ActivationDelayOverrideSec = () => 0;
            NetworkResponse<AuctionRegister> reg = await auction.RegisterAsync(
                EAuctionCategory.Item, (ItemNo)WoodGoodsItemNo, default, 1000, 10);
            if (!reg.IsSuccess || reg.Data.Product.State != EAuctionState.Listed)
            {
                throw new Exception("register happy path failed");
            }
            soldListingId = (ulong)reg.Data.Product.Id;

            long fee = new LocalAuctionWorld().ListingFee(1000);
            long wantGold = 1_000_000 - fee;
            if (itemWorld.OwnedAmount(GoldItemNo) != wantGold)
            {
                throw new Exception(
                    $"gold={itemWorld.OwnedAmount(GoldItemNo)}, want {wantGold} (fee {fee})");
            }
            if (itemWorld.OwnedAmount(WoodGoodsItemNo) != 10)
            {
                throw new Exception(
                    $"wood={itemWorld.OwnedAmount(WoodGoodsItemNo)}, want 10 (escrow 10)");
            }
            long activeRows = await RawScalar(
                "SELECT COUNT(*) FROM auctions WHERE user_id = ?", userId);
            if (activeRows != 1)
            {
                throw new Exception($"auctions rows={activeRows}, want 1");
            }
        }

        private static async UniTask TestRegisterRejections()
        {
            NetworkResponse<AuctionRegister> r = await auction.RegisterAsync(
                EAuctionCategory.Item, (ItemNo)WoodGoodsItemNo, default, 0, 1);
            if (r.IsSuccess)
            {
                throw new Exception("price 0 must reject (NotRegisterablePrice)");
            }
            r = await auction.RegisterAsync(
                EAuctionCategory.Item, (ItemNo)GoldItemNo, default, 100, 1);
            if (r.IsSuccess)
            {
                throw new Exception("money listing must reject (CannotUse gate)");
            }
            r = await auction.RegisterAsync(
                EAuctionCategory.Item, (ItemNo)WoodGoodsItemNo, default, 100, 100000);
            if (r.IsSuccess)
            {
                throw new Exception("warehouse shortfall must reject (InsufficientItem)");
            }
        }

        private static async UniTask TestSelfBuyFlow()
        {
            long goldBefore = itemWorld.OwnedAmount(GoldItemNo);

            // SELF-purchase — the sanctioned localbackend divergence (go rejects CannotBuyOwn).
            NetworkResponse<AuctionBuy> buy = await auction.BuyAsync((AuctionProductId)soldListingId);
            if (!buy.IsSuccess || buy.Data.Product.State != EAuctionState.Sold)
            {
                throw new Exception("self buy must succeed on localbackend");
            }
            if (itemWorld.OwnedAmount(GoldItemNo) != goldBefore - 1000)
            {
                throw new Exception("buy must deduct the full price in gold");
            }

            // The hot/cold move: active row gone, one sold archive row.
            if (await RawScalar("SELECT COUNT(*) FROM auctions WHERE user_id = ?", userId) != 0)
            {
                throw new Exception("active row must move out on buy");
            }
            if (await RawScalar(
                    "SELECT COUNT(*) FROM auction_sales WHERE user_id = ? AND state = 1", userId) != 1)
            {
                throw new Exception("sold archive row missing");
            }

            // The delivery mail row (MailNoAuctionBuy) with the escrow attachment.
            long mailCms = await RawScalar(
                "SELECT cms_id FROM mails WHERE user_id = ? ORDER BY mail_id DESC LIMIT 1", userId);
            if (mailCms != (long)(int)MailNoAuctionBuy.Value)
            {
                throw new Exception($"delivery mail cms={mailCms}, want MailNoAuctionBuy");
            }
            string attachment = await RawScalarString(
                "SELECT attachment FROM mails WHERE user_id = ? ORDER BY mail_id DESC LIMIT 1", userId);
            if (attachment == null || !attachment.Contains($"\"No\":{WoodGoodsItemNo}") ||
                !attachment.Contains("\"Amount\":10"))
            {
                throw new Exception($"delivery attachment mismatch: {attachment}");
            }

            // Re-buy of the moved listing rejects (already sold).
            NetworkResponse<AuctionBuy> again = await auction.BuyAsync((AuctionProductId)soldListingId);
            if (again.IsSuccess)
            {
                throw new Exception("re-buy must reject (AlreadySold)");
            }
        }

        private static async UniTask TestBuyNotYet()
        {
            LocalAuctionBackend.ActivationDelayOverrideSec = () => 600;
            NetworkResponse<AuctionRegister> reg = await auction.RegisterAsync(
                EAuctionCategory.Item, (ItemNo)WoodGoodsItemNo, default, 500, 2);
            if (!reg.IsSuccess)
            {
                throw new Exception("delayed register failed");
            }
            NetworkResponse<AuctionBuy> buy = await auction.BuyAsync(reg.Data.Product.Id);
            if (buy.IsSuccess)
            {
                throw new Exception("pre-activation buy must reject (NotBuyableYet)");
            }
            // Clean up: the delayed listing stays LISTED for the cancel case below.
            LocalAuctionBackend.ActivationDelayOverrideSec = () => 0;
        }

        private static async UniTask TestReceiveProceeds()
        {
            long goldBefore = itemWorld.OwnedAmount(GoldItemNo);
            long commission = new LocalAuctionWorld().SaleCommission(1000);

            var ids = new List<AuctionProductId> { (AuctionProductId)soldListingId };
            NetworkResponse<AuctionReceiveProceeds> recv = await auction.ReceiveProceedsAsync(ids);
            if (!recv.IsSuccess)
            {
                throw new Exception("receiveProceeds failed");
            }
            long want = goldBefore + (1000 - commission);
            if (itemWorld.OwnedAmount(GoldItemNo) != want)
            {
                throw new Exception(
                    $"gold={itemWorld.OwnedAmount(GoldItemNo)}, want {want} (proceeds)");
            }
            if (await RawScalar(
                    "SELECT state FROM auction_sales WHERE user_id = ? AND id = ?",
                    userId, (long)soldListingId) != 2)
            {
                throw new Exception("sale row must flip to done");
            }
            NetworkResponse<AuctionReceiveProceeds> again = await auction.ReceiveProceedsAsync(ids);
            if (again.IsSuccess)
            {
                throw new Exception("re-collect must reject (NotSold)");
            }
        }

        private static async UniTask TestCancelFlow()
        {
            // The delayed listing from (d) is still LISTED — cancel it.
            NetworkResponse<AuctionStatus> status = await auction.StatusAsync();
            AuctionProduct listed = null;
            foreach (AuctionProduct p in status.Data.Products)
            {
                if (p.State == EAuctionState.Listed)
                {
                    listed = p;
                }
            }
            if (listed == null)
            {
                throw new Exception("no LISTED entry to cancel");
            }

            long woodBefore = itemWorld.OwnedAmount(WoodGoodsItemNo);
            NetworkResponse<AuctionCancel> cancel = await auction.CancelAsync(listed.Id);
            if (!cancel.IsSuccess)
            {
                throw new Exception("cancel failed");
            }
            // Mail-borne return: the warehouse does NOT change at cancel time.
            if (itemWorld.OwnedAmount(WoodGoodsItemNo) != woodBefore)
            {
                throw new Exception("cancel must not grant directly (mail-borne)");
            }
            long mailCms = await RawScalar(
                "SELECT cms_id FROM mails WHERE user_id = ? ORDER BY mail_id DESC LIMIT 1", userId);
            if (mailCms != (long)(int)MailNoAuctionCancel.Value)
            {
                throw new Exception($"return mail cms={mailCms}, want MailNoAuctionCancel");
            }
            if (await RawScalar(
                    "SELECT COUNT(*) FROM auctions WHERE user_id = ? AND id = ?",
                    userId, (long)(ulong)listed.Id) != 0)
            {
                throw new Exception("cancelled active row must be deleted");
            }
            NetworkResponse<AuctionCancel> again = await auction.CancelAsync(listed.Id);
            if (again.IsSuccess)
            {
                throw new Exception("re-cancel must reject (NotFound)");
            }
        }

        private static async UniTask TestReregisterFlow()
        {
            NetworkResponse<AuctionRegister> reg = await auction.RegisterAsync(
                EAuctionCategory.Item, (ItemNo)WoodGoodsItemNo, default, 1000, 2);
            if (!reg.IsSuccess)
            {
                throw new Exception("reregister fixture register failed");
            }
            ulong id = (ulong)reg.Data.Product.Id;

            NetworkResponse<AuctionReregister> early = await auction.ReregisterAsync(
                (AuctionProductId)id, 2000);
            if (early.IsSuccess)
            {
                throw new Exception("active listing reregister must reject (NotExpired)");
            }

            // Force-expire in the DB, then reload the board (the route validates from the model).
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                raw.Execute(
                    "UPDATE auctions SET expiration_unix_sec = 1 WHERE user_id = ? AND id = ?",
                    userId, (long)id);
            }
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            await auction.StatusAsync();

            long goldBefore = itemWorld.OwnedAmount(GoldItemNo);
            NetworkResponse<AuctionReregister> ok = await auction.ReregisterAsync(
                (AuctionProductId)id, 2000);
            if (!ok.IsSuccess || (long)ok.Data.Product.Price != 2000)
            {
                throw new Exception("expired reregister must succeed with the new price");
            }
            long fee = new LocalAuctionWorld().ListingFee(2000);
            if (itemWorld.OwnedAmount(GoldItemNo) != goldBefore - fee)
            {
                throw new Exception("reregister must charge the listing fee again");
            }
            if (await RawScalar(
                    "SELECT price FROM auctions WHERE user_id = ? AND id = ?",
                    userId, (long)id) != 2000)
            {
                throw new Exception("reregistered price not persisted");
            }
        }

        // The unique machinery E2E over the real DB (the go TestAuctionUniqueItemRoundTrip
        // mirror): temporarily extend the listable gate, seed a unique instance row, register
        // (the escrow DELETEs the items row + captures lv/opt into extra), SELF-buy, and assert
        // the delivery-mail attachment carries the instance state. STOPS at the attachment —
        // the localbackend mail RECEIVE cannot reconstruct lv/opt yet (the documented deferred
        // gap in DEVELOPMENT_BACKLOG.md; the attachment JSON is the localbackend-complete part).
        // PASSES (with a skip log) while the CMS has no unique-type item — auto-activates when
        // one lands, exactly like the go test's t.Skip.
        private static async UniTask TestUniqueRoundTrip()
        {
            CmsItemRow uniqueRow = null;
            foreach (CmsItemRow row in CmsManager.GetAllItemRows())
            {
                if (ItemTypeEx.IsUniqueType(row.ItemType))
                {
                    uniqueRow = row;
                    break;
                }
            }
            if (uniqueRow == null)
            {
                Debug.Log("  (skip) CMS 에 unique 타입 아이템이 없어 unique 라운드트립을 건너뜀");
                return;
            }

            const long uniqueItemId = 970001L;
            const int uniqueLv = 2;
            const string uniqueOpt = "{\"a\":1}";

            // Seed the unique instance row, then rebuild the graph so the item model loads it.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                raw.Execute(
                    "INSERT INTO items (user_id, item_id, item_no, amount, lv, opt) " +
                    "VALUES (?, ?, ?, 1, ?, ?)",
                    userId, uniqueItemId, (int)uniqueRow.No, uniqueLv, uniqueOpt);
            }
            await BuildAuctionGraph();
            await auction.StatusAsync();

            LocalAuctionWorld.ListableItemTypes.Add(uniqueRow.ItemType);
            try
            {
                NetworkResponse<AuctionRegister> reg = await auction.RegisterAsync(
                    EAuctionCategory.Unique, default, (ItemId)(ulong)uniqueItemId, 5000, 1);
                if (!reg.IsSuccess || string.IsNullOrEmpty(reg.Data.Product.Extra))
                {
                    throw new Exception("unique register must succeed and carry extra (lv/opt)");
                }
                // The escrow DELETES the instance row (DeleteUniqueForEscrow).
                if (await RawScalar(
                        "SELECT COUNT(*) FROM items WHERE user_id = ? AND item_id = ?",
                        userId, uniqueItemId) != 0)
                {
                    throw new Exception("escrowed unique items row must be deleted");
                }

                NetworkResponse<AuctionBuy> buy = await auction.BuyAsync(reg.Data.Product.Id);
                if (!buy.IsSuccess)
                {
                    throw new Exception("unique self-buy failed");
                }
                string attachment = await RawScalarString(
                    "SELECT attachment FROM mails WHERE user_id = ? " +
                    "ORDER BY mail_id DESC LIMIT 1", userId);
                // The Opt string is JSON-embedded-in-JSON, so it appears escaped (\"a\":1) in
                // the stored attachment column; accept the unescaped form defensively too.
                if (attachment == null ||
                    !attachment.Contains($"\"Lv\":{uniqueLv}") ||
                    (!attachment.Contains("\\\"a\\\":1") && !attachment.Contains("\"a\":1")))
                {
                    throw new Exception($"unique attachment must carry lv/opt: {attachment}");
                }
            }
            finally
            {
                LocalAuctionWorld.ListableItemTypes.Remove(uniqueRow.ItemType);
            }
        }

        // The AuctionMaxListingsPerUser cap E2E (the go TestAuctionRejectionMatrix cap case
        // mirror): fill every remaining slot with 1-wood listings, then assert the next
        // register rejects (CannotRegisterMore). Runs LAST — it leaves the board at the cap.
        private static async UniTask TestMaxListingsCap()
        {
            int capN = AuctionMaxListingsPerUser.Value;
            if (capN <= 0 || capN > 20)
            {
                Debug.Log($"  (skip) AuctionMaxListingsPerUser={capN} 는 테스트 가능 범위 밖");
                return;
            }

            // Fund enough wood for the fill, then rebuild so the item model sees it.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SetItemAmount(raw, userId, WoodGoodsItemNo, 50);
                SetItemAmount(raw, userId, GoldItemNo, 1_000_000);
            }
            await BuildAuctionGraph();
            LocalAuctionBackend.ActivationDelayOverrideSec = () => 0;

            NetworkResponse<AuctionStatus> status = await auction.StatusAsync();
            if (!status.IsSuccess)
            {
                throw new Exception("cap fixture status failed");
            }
            int listed = 0;
            foreach (AuctionProduct p in status.Data.Products)
            {
                if (p.State == EAuctionState.Listed)
                {
                    listed++;
                }
            }

            for (int i = listed; i < capN; i++)
            {
                NetworkResponse<AuctionRegister> fill = await auction.RegisterAsync(
                    EAuctionCategory.Item, (ItemNo)WoodGoodsItemNo, default, 100, 1);
                if (!fill.IsSuccess)
                {
                    throw new Exception($"cap fill register #{i + 1} failed");
                }
            }

            NetworkResponse<AuctionRegister> over = await auction.RegisterAsync(
                EAuctionCategory.Item, (ItemNo)WoodGoodsItemNo, default, 100, 1);
            if (over.IsSuccess)
            {
                throw new Exception("register over the cap must reject (CannotRegisterMore)");
            }
        }

        private static async UniTask TestQuerySort()
        {
            // Two live listings exist at this point: the reregistered one (price 2000, count 2 →
            // unit 1000) and a fresh cheap one (price 300, count 3 → unit 100).
            NetworkResponse<AuctionRegister> cheap = await auction.RegisterAsync(
                EAuctionCategory.Item, (ItemNo)WoodGoodsItemNo, default, 300, 3);
            if (!cheap.IsSuccess)
            {
                throw new Exception("query fixture register failed");
            }
            ulong cheapId = (ulong)cheap.Data.Product.Id;

            NetworkResponse<AuctionQueryProducts> low = await auction.QueryProductsAsync(
                EAuctionCategory.Item, EAuctionSortPolicy.PriceLow, 1);
            if (!low.IsSuccess || low.Data.Products.Count < 2 ||
                (ulong)low.Data.Products[0].Id != cheapId)
            {
                throw new Exception("price_low must order the cheap unit price first");
            }
            if (low.Data.LastPage != 1)
            {
                throw new Exception($"lastPage={low.Data.LastPage}, want 1 (partial page)");
            }

            NetworkResponse<AuctionQueryProducts> high = await auction.QueryProductsAsync(
                EAuctionCategory.Item, EAuctionSortPolicy.PriceHigh, 1);
            if (!high.IsSuccess || (ulong)high.Data.Products[0].Id == cheapId)
            {
                throw new Exception("price_high must order the expensive unit price first");
            }

            NetworkResponse<AuctionQueryProducts> recent = await auction.QueryProductsAsync(
                EAuctionCategory.Item, EAuctionSortPolicy.Recent, 1);
            if (!recent.IsSuccess || (ulong)recent.Data.Products[0].Id != cheapId)
            {
                throw new Exception("recent must order the newest activation first");
            }
        }

        // (k) The product_nos name-search filter + the register-time seller_name
        // denormalization. Runs right after the cap fixture, so the board holds cap-many LISTED
        // wood rows (all activation-0 → browse-visible).
        private static async UniTask TestQueryFilterAndSellerName()
        {
            // Expected seller name = the save's character_name (the "Player" fallback mirrors
            // the backend's register-time rule).
            string wantName = await RawScalarString(
                "SELECT character_name FROM users WHERE user_id = ?", userId);
            if (string.IsNullOrEmpty(wantName))
            {
                wantName = "Player";
            }

            string colName = await RawScalarString(
                "SELECT seller_name FROM auctions WHERE user_id = ? LIMIT 1", userId);
            if (colName != wantName)
            {
                throw new Exception($"auctions.seller_name='{colName}', want '{wantName}'");
            }

            NetworkResponse<AuctionStatus> status = await auction.StatusAsync();
            if (!status.IsSuccess)
            {
                throw new Exception("filter fixture status failed");
            }
            foreach (AuctionProduct p in status.Data.Products)
            {
                if (p.State == EAuctionState.Listed && p.SellerName != wantName)
                {
                    throw new Exception($"board row seller_name='{p.SellerName}', want '{wantName}'");
                }
            }

            // Filter narrowing: [wood] keeps only wood rows (and finds the cap listings)…
            NetworkResponse<AuctionQueryProducts> woodOnly = await auction.QueryProductsAsync(
                EAuctionCategory.Item, EAuctionSortPolicy.Recent, 1,
                new List<ItemNo> { (ItemNo)WoodGoodsItemNo });
            if (!woodOnly.IsSuccess || woodOnly.Data.Products.Count == 0)
            {
                throw new Exception("wood filter must return the live wood listings");
            }
            foreach (AuctionProduct p in woodOnly.Data.Products)
            {
                if ((int)p.ProductNo != WoodGoodsItemNo)
                {
                    throw new Exception($"filter leak: product_no {(int)p.ProductNo}");
                }
                if (p.SellerName != wantName)
                {
                    throw new Exception($"browse row seller_name='{p.SellerName}', want '{wantName}'");
                }
            }

            // …and a different-goods filter excludes every one of them.
            int otherGoods = FindOtherGoodsNo();
            NetworkResponse<AuctionQueryProducts> none = await auction.QueryProductsAsync(
                EAuctionCategory.Item, EAuctionSortPolicy.Recent, 1,
                new List<ItemNo> { (ItemNo)otherGoods });
            if (!none.IsSuccess || none.Data.Products.Count != 0)
            {
                throw new Exception("other-goods filter must return no rows");
            }

            // An over-cap filter list is a crafted request → InvalidParam.
            var big = new List<ItemNo>(LocalAuctionWorld.QueryProductNosMax + 1);
            for (int i = 0; i <= LocalAuctionWorld.QueryProductNosMax; i++)
            {
                big.Add((ItemNo)WoodGoodsItemNo);
            }
            NetworkResponse<AuctionQueryProducts> over = await auction.QueryProductsAsync(
                EAuctionCategory.Item, EAuctionSortPolicy.Recent, 1, big);
            if (over.IsSuccess)
            {
                throw new Exception("over-cap product_nos must reject (InvalidParam)");
            }
        }

        // (l) 시세 — the redis-table day buckets: a no-history product answers zeros; seeded
        // past-day buckets gap-fill exactly like the go window (go TestAuctionSalePricesGapFill
        // twin); a live buy folds today's bucket in the same tx.
        private static async UniTask TestSalePrices()
        {
            var world = new LocalAuctionWorld();
            int otherGoods = FindOtherGoodsNo();

            NetworkResponse<AuctionQuerySalePrices> empty = await auction.QuerySalePricesAsync(
                EAuctionCategory.Item, (ItemNo)otherGoods);
            if (!empty.IsSuccess || empty.Data.Count != 0 || (long)empty.Data.Min != 0 ||
                (long)empty.Data.Avg != 0 || (long)empty.Data.Max != 0 ||
                empty.Data.DailyAvgs.Count != 0)
            {
                throw new Exception("no-history stats must be all zero");
            }

            // Seed synthetic past days straight into the redis table (the go-parity key/JSON
            // shapes): unit 100 five days ago, unit 300 two days ago.
            long today = world.SalePriceDayOf(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            await backend.Db.ExecuteAsync(
                "INSERT OR REPLACE INTO redis (key, value) VALUES (?, ?)",
                world.SalePriceKey(1, (int)EAuctionCategory.Item, otherGoods, today - 5),
                "{\"count\":1,\"sum\":100,\"min\":100,\"max\":100}");
            await backend.Db.ExecuteAsync(
                "INSERT OR REPLACE INTO redis (key, value) VALUES (?, ?)",
                world.SalePriceKey(1, (int)EAuctionCategory.Item, otherGoods, today - 2),
                "{\"count\":1,\"sum\":300,\"min\":300,\"max\":300}");

            NetworkResponse<AuctionQuerySalePrices> gap = await auction.QuerySalePricesAsync(
                EAuctionCategory.Item, (ItemNo)otherGoods);
            var want = new long[] { 100, 100, 100, 300, 300, 300 };
            if (!gap.IsSuccess || gap.Data.DailyAvgs.Count != want.Length)
            {
                throw new Exception($"gap series length={gap.Data?.DailyAvgs?.Count}, want {want.Length}");
            }
            for (int i = 0; i < want.Length; i++)
            {
                if ((long)gap.Data.DailyAvgs[i] != want[i])
                {
                    throw new Exception($"gap series[{i}]={(long)gap.Data.DailyAvgs[i]}, want {want[i]}");
                }
            }
            if (gap.Data.Count != 2 || (long)gap.Data.Min != 100 ||
                (long)gap.Data.Avg != 200 || (long)gap.Data.Max != 300)
            {
                throw new Exception("gap window stats mismatch (want count 2 min 100 avg 200 max 300)");
            }

            // A live buy folds today's wood bucket inside the buy tx.
            NetworkResponse<AuctionQueryProducts> browse = await auction.QueryProductsAsync(
                EAuctionCategory.Item, EAuctionSortPolicy.Recent, 1,
                new List<ItemNo> { (ItemNo)WoodGoodsItemNo });
            if (!browse.IsSuccess || browse.Data.Products.Count == 0)
            {
                throw new Exception("fold fixture needs a live wood listing");
            }
            AuctionProduct target = browse.Data.Products[0];
            long unit = world.SalePriceUnit((long)target.Price, target.Count);

            NetworkResponse<AuctionQuerySalePrices> before = await auction.QuerySalePricesAsync(
                EAuctionCategory.Item, (ItemNo)WoodGoodsItemNo);
            NetworkResponse<AuctionBuy> buy = await auction.BuyAsync(target.Id);
            if (!buy.IsSuccess)
            {
                throw new Exception("fold fixture self-buy failed");
            }
            NetworkResponse<AuctionQuerySalePrices> after = await auction.QuerySalePricesAsync(
                EAuctionCategory.Item, (ItemNo)WoodGoodsItemNo);
            if (after.Data.Count != before.Data.Count + 1)
            {
                throw new Exception($"fold count={after.Data.Count}, want {before.Data.Count + 1}");
            }
            if ((long)after.Data.Max < unit || ((long)after.Data.Min != 0 && (long)after.Data.Min > unit))
            {
                throw new Exception($"fold min/max must absorb unit {unit}");
            }
        }

        // The second goods row (≠ wood) — the filter/시세 fixtures need a product that never
        // has listings or sales in this suite.
        private static int FindOtherGoodsNo()
        {
            foreach (CmsItemRow row in CmsManager.GetAllItemRows())
            {
                if (row.ItemType == EItemType.Goods && (int)row.No != WoodGoodsItemNo)
                {
                    return (int)row.No;
                }
            }
            throw new Exception("CMS에 두 번째 goods row가 없어 필터/시세 픽스처 불가");
        }

        // =====================================================================
        // Harness helpers (the RunLocalStorageTests shape)
        // =====================================================================

        private static async UniTask<(LocalBackendImpl, long)> NewSaveAsync()
        {
            var b = new LocalBackendImpl();
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(b, clock, new CmsProvider(), NewSaveDb(b));
            NewSaveResult result = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!result.IsSuccess)
            {
                throw new Exception($"CreateNew IsSuccess=false, Error={result.Error}");
            }
            return (b, result.SaveId.Value.Value);
        }

        // Assembles the full auction graph over the shared save: item model/world, the track
        // accumulation entry point, the mail backend (delivery surface), and the auction quad.
        private static async UniTask BuildAuctionGraph()
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var bus = new NetworkEventBus();
            var cms = new CmsProvider();
            var itemDb = new LocalItemDatabase(backend);
            var itemModel = new LocalItemModel();
            List<ItemRow> itemRows = await itemDb.GetActiveSaveItemRowsAsync();
            itemModel.LoadFrom(itemRows, backend.ActiveSaveId.GetValueOrDefault());
            itemWorld = new LocalItemWorld(itemModel, cms);

            var facilityModel = new LocalFacilityModel();
            var crewDb = new LocalCrewDatabase(backend);
            var crewModel = new LocalCrewModel();
            var fleetModel = new LocalFleetModel();
            var trackModel = new LocalTrackModel();
            var trackDb = new LocalTrackDatabase(backend, itemDb);
            var track = new LocalTrackBackend(backend, bus, trackDb, cms,
                trackModel, itemModel, facilityModel, itemWorld,
                new LocalTrackWorld(backend, trackDb, cms, trackModel, itemModel, facilityModel,
                    fleetModel, crewModel, new LocalUserModel()));
            // Load the track model so the receiveProceeds GetItem accumulation is live (an
            // unloaded track model would skip-with-warning).
            await track.LoadAndPublishAsync();

            var mailDb = new LocalMailDatabase(backend, itemDb);
            var mailModel = new LocalMailModel();
            var mail = new LocalMailBackend(backend, bus, mailDb, cms, mailModel, facilityModel,
                crewModel, track, itemWorld, new LocalMailWorld(mailModel, cms));
            await mail.LoadAndPublishAsync();

            auctionModel = new LocalAuctionModel();
            var auctionDb = new LocalAuctionDatabase(backend, itemDb);
            auction = new LocalAuctionBackend(backend, auctionDb, bus, new GameClock(),
                auctionModel, new LocalAuctionWorld(), itemWorld, itemModel, track, mail, cms);
        }

        private static LocalSaveDatabase NewSaveDb(LocalBackendImpl b)
        {
            var crewDb = new LocalCrewDatabase(b);
            return new LocalSaveDatabase(
                b,
                new LocalItemDatabase(b),
                new LocalFacilityDatabase(b, new LocalItemDatabase(b), crewDb),
                new LocalFleetDatabase(b),
                new LocalMailDatabase(b, new LocalItemDatabase(b)));
        }

        private static SQLite.SQLiteConnection OpenRaw()
        {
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

        private static void SetItemAmount(
            SQLite.SQLiteConnection raw, long uid, int itemNo, long amount)
        {
            int updated = raw.Execute(
                "UPDATE items SET amount = ? WHERE user_id = ? AND item_no = ?",
                amount, uid, itemNo);
            if (updated == 0)
            {
                long itemId = 960000L + itemNo;
                raw.Execute(
                    "INSERT INTO items (user_id, item_id, item_no, amount, lv, opt) " +
                    "VALUES (?, ?, ?, ?, 0, '{}')",
                    uid, itemId, itemNo, amount);
            }
        }

        private static async UniTask<long> RawScalar(string sql, params object[] args)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                return raw.ExecuteScalar<long>(sql, args);
            }
        }

        private static async UniTask<string> RawScalarString(string sql, params object[] args)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                return raw.ExecuteScalar<string>(sql, args);
            }
        }
    }
}
#endif
