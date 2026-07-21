#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Backend.Local;
using FS1.Backend.Local.World;
using FS1.Backend.Dto;
using FS1.Core.Ocean;
using FS1.Models;
using FS1.Network;
using FS1.Network.Clients;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;
using FS1.ViewModels.Common;
using UnityEditor;
using UnityEngine;
// `LocalBackend` is both a namespace (FS1.Backend.Local) and a type
// (FS1.Backend.Local.LocalBackend); inside this file the unqualified name binds to the
// namespace, so alias the type to use it unambiguously (the established runner idiom).
using LocalBackendImpl = FS1.Backend.Local.LocalBackend;

namespace FS1.Editor.Diagnostics
{
    // Storage-system localbackend tests (Phase 9) — the diagnostics for the settlement storage
    // feature added across phases 1-8: the Facility Buy storage-opt init, the
    // LevelUpStorage / CheatStorageLevel mutations, the LocalStorageGuard Goods-capacity gate,
    // the LocalFacilityModel / FacilityStore opt parse, CmsEx.UserLevelFromExp, and the
    // TopBarViewModel capacity formatting. Three layers, mirroring RunLocalTrackTests:
    //   1. PURE static unit cases (no SQLite / no scene): LocalStorageGuard math, both
    //      ParseStorageLevel edge tables, CmsEx.UserLevelFromExp boundaries, and
    //      TopBarViewModel formatting against stub Stores.
    //   2. Real-DB Facility-storage mutation cases (a REAL LocalBackend keyed to a DEDICATED
    //      test SteamID, raw-seed/inspect via OpenRaw, the LocalBackendTestSupport drain
    //      ordering): Buy opt init, LevelUpStorage success/failures, CheatStorageLevel.
    //   3. Cross-domain capacity cases: a placed storage caps Goods grants (cheat item) at its
    //      level's CmsStorageLevel.Capacity, grandfathers an over-capacity load, and a mixed /
    //      receiveAll mail set received per-mail.
    //
    // The harness mirrors RunLocalFacilityTests (NewSaveAsync / SeedFacility / OpenRaw / the
    // shared-model wiring) — the storage mutations are part of the SAME LocalFacilityBackend.
    // White-box note: the production model/DTO types live in Assembly-CSharp; this editor
    // assembly reaches the storage state through the PUBLIC backend surface + its own keyed raw
    // SQLite connection, exactly as the facility runner does.
    //
    // CMS facts (confirmed at write time, asserted by the tests where load-bearing): the storage
    // Facility No is the single FacilityType==Storage row (resolved at runtime, no hard-coded No);
    // CmsStorageLevel rows are 1..N with lv1 UnlockLevel=1 (capacity read live from CMS, not hard-coded), lv2 UnlockLevel=4
    // materials wood(3122 Goods) x4, and a LAST row that is the max level (no next). The Exp item
    // (ItemType==Exp) is vault-type, so a grant of it nets 0 through the storage gate and is given
    // freely to satisfy the user-level unlock; wood(3122) is Goods, so it both fills the storage
    // and is the level-up material.
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run LocalStorage Tests".
    public static class RunLocalStorageTests
    {
        // Distinct from every other runner's TestSteamId so the runners never share a DB file.
        private const ulong TestSteamId = 9753108642097531UL;
        private const string ResultKey = "FS1.Test.RunLocalStorageTests.Result";

        // The Money/Gold item_no the storage facility's Buy spends (item_no 1 = Gold). New Game
        // seeds it; the Buy tests OVERWRITE it to a known amount for determinism.
        private const int GoldItemNo = 1;

        // wood(3122) = a Goods-type material item — both the storage lv2 level-up material AND a
        // Goods item the capacity gate counts. Used to fill storage to its boundary and to fail
        // the over-by-one grant.
        private const int WoodGoodsItemNo = 3122;

        // Resolved at runtime in RunAllTestsAsync (the single FacilityType==Storage CMS row).
        private static int storageFacilityNo;

        // The Exp item_no (ItemType==Exp), resolved from CmsEx.ExpItemNo. 0 when CMS has none —
        // the LevelUpStorage user-level gate is then skipped (mirroring go's ExpItemNo guard).
        private static int expItemNo;

        [MenuItem("FS1/Test/Run LocalStorage Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== LocalStorage 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            // CMS is needed by every layer (storage No resolution, capacity rows, the level gate).
            CmsManager.Initialize();
            expItemNo = CmsEx.ExpItemNo;
            storageFacilityNo = ResolveStorageFacilityNo();
            if (storageFacilityNo == 0)
            {
                Debug.LogError(
                    "✗ no FacilityType==Storage CMS facility — cannot run storage tests");
                PlayerPrefs.SetString(ResultKey, "0 passed, 1 failed");
                PlayerPrefs.Save();
                return;
            }

            PlayerPrefs.DeleteKey(ResultKey);

            // --- Layer 1: PURE static unit cases (no SQLite, no scene) ---
            RunSync("Guard math: UsedGoods Goods-only, NetGoodsDelta, boundary/over/net<=0",
                TestGuardMath, ref passed, ref failed);
            RunSync("Parse edges: FacilityStore.PlacedStorageLevel opt parse (AC4 tolerance)",
                TestStoreParseStorageLevelEdges, ref passed, ref failed);
            RunSync("CmsEx.UserLevelFromExp: below-first/at-threshold/between/beyond-top/>int32",
                TestUserLevelFromExpBoundaries, ref passed, ref failed);
            RunSync("TopBar formatting: 50/0, 30/100, 120/100 + IsStorageOver only on over",
                TestTopBarFormatting, ref passed, ref failed);

            // --- Layer 2 + 3: real-DB cases ---
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            await Run("(a) Buy: storage 구매 → opt {\"level\":1}; 비-storage 구매 → {}",
                TestBuyWritesStorageOpt, v => passed += v, e => failed += e);
            await Run("(b) Buy reject: 두 번째 storage → ItemLimitExceeded, 개수 1 유지",
                TestSecondStorageBuyRejected, v => passed += v, e => failed += e);
            await Run("(c) Storage Keep 거부(keepable=false) + cheat 3 후 Move 재배치 opt 보존",
                TestStorageNotKeepableAndMovePreservesLevel, v => passed += v, e => failed += e);
            await Run("(d) LevelUpStorage 성공: level 2 + 자재 차감 + L2C 발행 + opt 영속",
                TestLevelUpSuccess, v => passed += v, e => failed += e);
            await Run("(e) LevelUpStorage 실패: 자재부족/레벨미달/최대/비-storage (무변경)",
                TestLevelUpFailures, v => passed += v, e => failed += e);
            await Run("(f) CheatStorageLevel: 1→5 강제, 무효 레벨(0,31) 거부",
                TestCheatStorageLevel, v => passed += v, e => failed += e);
            await Run("(g) Capacity: 경계 100 성공, +1 실패; 무-storage Goods실패/Money성공; 유예",
                TestCapacityGate, v => passed += v, e => failed += e);
            await Run("(h) Mail: 혼합 메일 전체실패 미수령; receiveAll 일부수령(맞는것+gold)",
                TestMailCapacityMixed, v => passed += v, e => failed += e);
            await Run("(i) Client: FacilityStatus opt='{\"level\":3}' 수신 → PlacedStorageLevel==3",
                TestClientStoreOptParse, v => passed += v, e => failed += e);
            await Run("(k) Model parse: opt {level:N}/{}/malformed → 백엔드 capacity 관측 (parse 미러)",
                TestModelParseViaCapacity, v => passed += v, e => failed += e);
            await Run("(j) Fleet cargo: migration 적용 + unknown key 포함 JSON 파싱 + NULL→빈",
                TestFleetCargoMigrationAndParse, v => passed += v, e => failed += e);
            await Run("(l) GrantAttachments cap: at-cap +1 grant dropped (go MaxAmount mirror)",
                TestGrantAttachmentsCapDrop, v => passed += v, e => failed += e);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            string summary = $"=== LocalStorage 테스트 완료: {passed} passed, {failed} failed ===";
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
        // Layer 1 — PURE static unit cases
        // =====================================================================

        // LocalStorageGuard pure math: UsedGoods counts only Goods-typed amounts (Money/Exp
        // excluded), NetGoodsDelta sums only the Goods portion of a grant dict, and Check
        // enforces the inclusive boundary (used+net==capacity passes), the over-by-one failure,
        // and the net<=0 grandfather. Drives the guard through a tiny in-memory items model so
        // no SQLite is touched.
        private static void TestGuardMath()
        {
            var cms = new CmsProvider();

            // A model holding Goods (wood) + a vault item (Gold/Money) + Exp. Only the Goods
            // amount must count toward UsedGoods. Built via the public LoadFrom(rows) so no
            // Secure* field is left default.
            var itemModel = new LocalItemModel();
            itemModel.LoadFrom(new List<ItemRow>
            {
                ItemRowOf(itemId: 1, itemNo: WoodGoodsItemNo, amount: 40),
                ItemRowOf(itemId: 2, itemNo: GoldItemNo, amount: 9999),
                ItemRowOf(itemId: 3, itemNo: expItemNo == 0 ? 999999 : expItemNo, amount: 500),
            });

            long used = LocalStorageGuard.UsedGoods(itemModel, cms);
            if (used != 40)
            {
                throw new Exception($"UsedGoods={used}, want 40 (Goods-only; Money/Exp excluded)");
            }

            // NetGoodsDelta: a mixed grant nets only its Goods portion. Gold(+1000) is Money so
            // contributes 0; wood(+10) is Goods so net=10.
            var mixedGrant = new Dictionary<int, long>
            {
                { GoldItemNo, 1000 },
                { WoodGoodsItemNo, 10 },
            };
            long net = LocalStorageGuard.NetGoodsDelta(mixedGrant, cms);
            if (net != 10)
            {
                throw new Exception($"NetGoodsDelta={net}, want 10 (Goods portion only)");
            }

            // Check: inclusive boundary used+net==capacity passes.
            if (!LocalStorageGuard.Check(used: 90, net: 10, capacity: 100))
            {
                throw new Exception("Check(90,10,100) returned false, want true (==capacity passes)");
            }
            // Over by one fails.
            if (LocalStorageGuard.Check(used: 91, net: 10, capacity: 100))
            {
                throw new Exception("Check(91,10,100) returned true, want false (over by one)");
            }
            // net <= 0 is always grandfathered, even when already over capacity.
            if (!LocalStorageGuard.Check(used: 200, net: 0, capacity: 100))
            {
                throw new Exception("Check(200,0,100) returned false, want true (net==0 grandfather)");
            }
            if (!LocalStorageGuard.Check(used: 200, net: -5, capacity: 100))
            {
                throw new Exception("Check(200,-5,100) returned false, want true (net<0 grandfather)");
            }
            // A balanced exchange nets 0 through NetGoodsDelta even with a Goods key present
            // (localbackend grant dicts are increments only, but a zero entry must net 0).
            long zeroNet = LocalStorageGuard.NetGoodsDelta(
                new Dictionary<int, long> { { WoodGoodsItemNo, 0 } }, cms);
            if (zeroNet != 0)
            {
                throw new Exception($"NetGoodsDelta(wood:0)={zeroNet}, want 0");
            }
        }

        // FacilityStore.PlacedStorageLevel opt parse (AC4 client tolerance) — the Store mirror
        // of ParseStorageLevel: {"level":N} on a Placed storage -> N; "{}" / malformed / missing
        // -> null (no storage level); an Inventory-state storage is ignored. Driven entirely
        // through the Store's PUBLIC ingestion (a published FacilityStatus), no internals.
        private static void TestStoreParseStorageLevelEdges()
        {
            AssertStoreLevel("{\"level\":1}", EFacilityState.Placed, 1);
            AssertStoreLevel("{\"level\":3}", EFacilityState.Placed, 3);
            AssertStoreLevel("{\"level\":2,\"extra\":1}", EFacilityState.Placed, 2);
            AssertStoreLevel("{}", EFacilityState.Placed, null);
            AssertStoreLevel("", EFacilityState.Placed, null);
            AssertStoreLevel("garbage", EFacilityState.Placed, null);
            AssertStoreLevel("{\"other\":5}", EFacilityState.Placed, null);
            // An Inventory-state storage (positive level in opt) is NOT counted — only Placed.
            AssertStoreLevel("{\"level\":4}", EFacilityState.Inventory, null);
        }

        // Publishes a single-facility FacilityStatus carrying the given opt/state into a real
        // FacilityStore, then asserts PlacedStorageLevel matches. Uses a real NetworkEventBus +
        // a do-nothing ILobbyClient stub (the Store wires OnSessionExpired in its ctor).
        private static void AssertStoreLevel(string opt, EFacilityState state, int? expectLevel)
        {
            var bus = new NetworkEventBus();
            var store = new FacilityStore(
                bus, new StubLobbyClient(), new CmsProvider());
            try
            {
                bus.Publish(new FacilityStatus
                {
                    Facilities = new List<Facility>
                    {
                        new Facility
                        {
                            Id = (FacilityId)1UL,
                            No = (FacilityNo)storageFacilityNo,
                            State = state,
                            PosX = 1,
                            PosY = 1,
                            Opt = opt,
                        },
                    },
                });
                int? level = store.PlacedStorageLevel;
                if (level != expectLevel)
                {
                    throw new Exception(
                        $"opt='{opt}' state={state}: PlacedStorageLevel={(level?.ToString() ?? "null")}, " +
                        $"want {(expectLevel?.ToString() ?? "null")}");
                }
            }
            finally
            {
                store.Dispose();
            }
        }

        // CmsEx.UserLevelFromExp boundary table mirroring go's UserLevelFromExp. With the live
        // CMS thresholds (lv1 req 0, lv2 req 50, lv3 req 102, lv4 req 156, ..., lv100 req
        // 995960): below the first real threshold clamps to the lowest level; exactly at a
        // threshold yields that level; between thresholds yields the lower; beyond the top
        // clamps to the max level; a total beyond int32 still resolves (long arithmetic).
        // The thresholds are READ from CMS (not hard-coded) so the test tracks the data.
        private static void TestUserLevelFromExpBoundaries()
        {
            List<CmsUserLevelRow> rows = CmsManager.GetAllUserLevelRows()
                .OrderBy(r => r.RequiredTotalExp)
                .ToList();
            if (rows.Count < 2)
            {
                throw new Exception("CMS UserLevel table needs >= 2 rows for boundary coverage");
            }

            CmsUserLevelRow first = rows[0];
            CmsUserLevelRow second = rows[1];
            CmsUserLevelRow top = rows[rows.Count - 1];

            // Below the first threshold clamps to the lowest level (go's idx==0 clamp). The
            // first threshold's RequiredTotalExp is 0, so use a negative total to be strictly
            // below it.
            int belowFirst = CmsEx.UserLevelFromExp(first.RequiredTotalExp - 1);
            if (belowFirst != first.No)
            {
                throw new Exception(
                    $"UserLevelFromExp(below first)={belowFirst}, want {first.No} (lowest clamp)");
            }

            // Exactly at the second threshold yields the second level (inclusive: the level
            // whose RequiredTotalExp does not EXCEED total).
            int atSecond = CmsEx.UserLevelFromExp(second.RequiredTotalExp);
            if (atSecond != second.No)
            {
                throw new Exception(
                    $"UserLevelFromExp(at second {second.RequiredTotalExp})={atSecond}, want {second.No}");
            }

            // Between the first and second thresholds yields the first level.
            if (second.RequiredTotalExp - first.RequiredTotalExp > 1)
            {
                int between = CmsEx.UserLevelFromExp(second.RequiredTotalExp - 1);
                if (between != first.No)
                {
                    throw new Exception(
                        $"UserLevelFromExp(between)={between}, want {first.No} (lower of the pair)");
                }
            }

            // Beyond the top threshold clamps to the max (last) level.
            int beyondTop = CmsEx.UserLevelFromExp(top.RequiredTotalExp + 1000);
            if (beyondTop != top.No)
            {
                throw new Exception(
                    $"UserLevelFromExp(beyond top)={beyondTop}, want {top.No} (max clamp)");
            }

            // A total beyond int32.MaxValue still resolves (long arithmetic, no truncation) —
            // clamps to the top level.
            long huge = (long)int.MaxValue + 1_000_000L;
            int beyondInt32 = CmsEx.UserLevelFromExp(huge);
            if (beyondInt32 != top.No)
            {
                throw new Exception(
                    $"UserLevelFromExp(>int32 {huge})={beyondInt32}, want {top.No} (no truncation)");
            }
        }

        // TopBarViewModel storage-capacity formatting against stub Stores: "used/total" plain
        // integers (no thousand separators) and IsStorageOver only when used > total. The TARGET
        // behavior is the formatting + over-gate, NOT any specific capacity number, so the "/total"
        // cases read the LIVE lv1 capacity from CMS and build their expectations from it — staying
        // cap-agnostic instead of hard-coding the stale magic 100.
        //   - no storage placed (PlacedStorageLevel null) + used 50 -> "50/0", over (50 > 0).
        //   - placed lv1 (live cap) + used (cap-1) -> "{cap-1}/{cap}", not over.
        //   - placed lv1 (live cap) + used (cap+1) -> "{cap+1}/{cap}", over.
        private static void TestTopBarFormatting()
        {
            // Resolve the real placed-storage lv1 row so the "/total" cases use a true CMS row, and
            // read its LIVE Capacity (never hard-code it) so the formatting assertions track the data.
            CmsStorageLevelRow lv1 = new CmsProvider().GetStorageLevel(1);
            if (lv1 == null)
            {
                throw new Exception("expected a CmsStorageLevel[1] row, got null");
            }
            long cap = lv1.Capacity;

            // "50/0": no storage placed, used 50 -> over (50 > 0).
            AssertTopBar(goodsSum: 50, placedLevel: null, expectText: "50/0", expectOver: true);
            // not over: used one BELOW the live cap -> "{cap-1}/{cap}".
            AssertTopBar(goodsSum: cap - 1, placedLevel: 1,
                expectText: $"{cap - 1}/{cap}", expectOver: false);
            // over: used one ABOVE the live cap -> "{cap+1}/{cap}".
            AssertTopBar(goodsSum: cap + 1, placedLevel: 1,
                expectText: $"{cap + 1}/{cap}", expectOver: true);
        }

        private static void AssertTopBar(
            long goodsSum, int? placedLevel, string expectText, bool expectOver)
        {
            var itemStore = new StubItemStore { GoodsSum = goodsSum };
            var facilityStore = new StubFacilityStore { PlacedLevel = placedLevel };
            var vm = new TopBarViewModel(itemStore, facilityStore, new CmsProvider());
            try
            {
                if (vm.StorageCapacity.Value != expectText)
                {
                    throw new Exception(
                        $"StorageCapacity='{vm.StorageCapacity.Value}', want '{expectText}'");
                }
                if (vm.IsStorageOver.Value != expectOver)
                {
                    throw new Exception(
                        $"IsStorageOver={vm.IsStorageOver.Value}, want {expectOver} " +
                        $"(used {goodsSum}, '{expectText}')");
                }
            }
            finally
            {
                vm.Dispose();
            }
        }

        // =====================================================================
        // Layer 2 + 3 — real-DB cases
        // =====================================================================

        // (a) A storage Buy writes opt {"level":1} (the InitialOpt mirror); a non-storage Buy
        // writes "{}". Asserts both via the raw facilities.opt column after the buy.
        private static async UniTask TestBuyWritesStorageOpt()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            // Give plenty of every material both facilities need so only the opt is under test.
            await SeedMaterialsFor(backend, userId, storageFacilityNo);

            (NetworkEventBus bus, LocalFacilityBackend fac, LocalItemModel itemModel) =
                await LoadModels(backend);

            NetworkResponse<FacilityBuy> storageBuy =
                await fac.BuyAsync((FacilityNo)storageFacilityNo);
            if (!storageBuy.IsSuccess)
            {
                throw new Exception($"storage Buy failed, Code={CodeOfBuy(storageBuy)}");
            }
            string storageOpt = await ReadFacilityOpt(userId, storageFacilityNo);
            if (storageOpt != "{\"level\":1}")
            {
                throw new Exception(
                    $"storage Buy opt='{storageOpt}', want '{{\"level\":1}}'");
            }

            // A non-storage buildable facility writes "{}". Find one whose materials are all
            // seedable into items and give plenty; reuse the SAME loaded backend (its item model
            // already holds the seeded materials).
            int nonStorageNo = ResolveNonStorageBuyableNo();
            if (nonStorageNo == 0)
            {
                throw new Exception("no non-storage buyable facility found for the {} opt check");
            }
            await SeedMaterialsFor(backend, userId, nonStorageNo);
            // Reload the item model so the freshly seeded non-storage materials are visible.
            (bus, fac, itemModel) = await LoadModels(backend);
            NetworkResponse<FacilityBuy> otherBuy = await fac.BuyAsync((FacilityNo)nonStorageNo);
            if (!otherBuy.IsSuccess)
            {
                throw new Exception(
                    $"non-storage Buy (No={nonStorageNo}) failed, Code={CodeOfBuy(otherBuy)}");
            }
            string otherOpt = await ReadFacilityOpt(userId, nonStorageNo);
            if (otherOpt != "{}")
            {
                throw new Exception(
                    $"non-storage Buy opt='{otherOpt}', want '{{}}' (No={nonStorageNo})");
            }
        }

        // (b) A SECOND storage Buy is rejected ItemLimitExceeded (storage backing item
        // MaxAmount=1, the strict per-type cap), and the facilities count for the storage no
        // stays 1 (the cap blocks the INSERT).
        private static async UniTask TestSecondStorageBuyRejected()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();
            await SeedMaterialsFor(backend, userId, storageFacilityNo);

            (NetworkEventBus bus, LocalFacilityBackend fac, LocalItemModel itemModel) =
                await LoadModels(backend);

            NetworkResponse<FacilityBuy> first = await fac.BuyAsync((FacilityNo)storageFacilityNo);
            if (!first.IsSuccess)
            {
                throw new Exception($"first storage Buy failed, Code={CodeOfBuy(first)}");
            }

            // Re-seed materials (the first buy spent them) and try a second buy on the SAME
            // loaded backend (its model now counts one storage of this no).
            await SeedMaterialsFor(backend, userId, storageFacilityNo);
            NetworkResponse<FacilityBuy> second = await fac.BuyAsync((FacilityNo)storageFacilityNo);
            if (second.IsSuccess)
            {
                throw new Exception("second storage Buy succeeded, want ItemLimitExceeded reject");
            }
            if (CodeOfBuy(second) != EErrorCode.ItemLimitExceeded)
            {
                throw new Exception(
                    $"second storage Buy Code={CodeOfBuy(second)}, want ItemLimitExceeded");
            }

            int count = await CountFacilities(userId, storageFacilityNo);
            if (count != 1)
            {
                throw new Exception(
                    $"storage facility count={count}, want 1 (strict cap blocks the second)");
            }
        }

        // (c) Keep then re-place preserves the storage opt level. Cheat the storage to level 3
        // first, Keep it (Inventory), then Move it back to Placed — its opt {"level":3} must
        // survive (Keep/Move never touch opt), so PlacedStorageLevel == 3 after re-placement and
        // the raw opt column is still {"level":3}.
        private static async UniTask TestStorageNotKeepableAndMovePreservesLevel()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long storageId = 700L;
            // Seed a PLACED storage at (5,5) directly (level 1), load.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityOpt(raw, userId, storageId, storageFacilityNo, state: 1,
                    posX: 5, posY: 5, opt: "{\"level\":1}");
            }

            (NetworkEventBus bus, LocalFacilityBackend fac, LocalItemModel itemModel) =
                await LoadModels(backend);

            // Cheat to level 3 (no materials needed).
            NetworkResponse<CheatStorageLevel> cheat = await fac.CheatStorageLevelAsync(3);
            if (!cheat.IsSuccess)
            {
                throw new Exception($"cheat to level 3 failed, Code={CodeOfCheat(cheat)}");
            }

            // Storage is NOT keepable in CMS (IsKeepable=false), so Keep MUST reject with
            // FacilityNotKeepable — a storage can never be sent back to inventory. This
            // mirrors the go server, which gates handleKeep on cmsRow.IsKeepable.
            NetworkResponse<FacilityKeep> keep =
                await fac.KeepAsync((FacilityId)(ulong)storageId);
            if (keep.IsSuccess || CodeOfKeep(keep) != EErrorCode.FacilityNotKeepable)
            {
                throw new Exception(
                    "Keep of a non-keepable storage should reject FacilityNotKeepable, got " +
                    $"IsSuccess={keep.IsSuccess}, Code={CodeOfKeep(keep)}");
            }

            // The rejected Keep mutated nothing — the cheated level is still persisted.
            string optAfterKeep = await ReadFacilityOptById(userId, storageId);
            if (optAfterKeep != "{\"level\":3}")
            {
                throw new Exception(
                    $"after rejected Keep opt='{optAfterKeep}', want '{{\"level\":3}}'");
            }

            // The opt (level) must survive a re-placement. The storage is still placed, so
            // Move it to a new free cell and confirm the cheated level persisted through the
            // position change (the opt blob is carried by Move, not reset).
            NetworkResponse<FacilityMove> move =
                await fac.MoveAsync((FacilityId)(ulong)storageId, 6, 7, 0);
            if (!move.IsSuccess)
            {
                throw new Exception($"Move failed, Code={CodeOfMove(move)}");
            }

            // The opt level survived the Move: raw opt still {"level":3}.
            string opt = await ReadFacilityOptById(userId, storageId);
            if (opt != "{\"level\":3}")
            {
                throw new Exception($"after Move opt='{opt}', want '{{\"level\":3}}'");
            }
        }

        // (d) LevelUpStorage success (level 1 -> 2): place a storage (level 1), grant wood x4
        // (fits the lv1 capacity 100) + enough Exp for user level >= the lv2 UnlockLevel, call
        // LevelUpStorageAsync. Asserts: level 2, materials deducted, L2C FacilityLevelUpStorage
        // published (NetworkEventBus subscription), and the opt persisted to {"level":2}.
        private static async UniTask TestLevelUpSuccess()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            CmsStorageLevelRow lv2 = new CmsProvider().GetStorageLevel(2);
            if (lv2 == null)
            {
                throw new Exception("CMS has no StorageLevel row 2 — cannot test level-up");
            }

            const long storageId = 710L;
            // Seed a PLACED storage (level 1) at (3,3).
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityOpt(raw, userId, storageId, storageFacilityNo, state: 1,
                    posX: 3, posY: 3, opt: "{\"level\":1}");
                // Grant the lv2 materials (folded) into items so sufficiency passes. These fit
                // the lv1 capacity 100 (wood x4). Seeded directly into items (the New-Game seed
                // path is gate-exempt; raw seeding is too).
                SeedLevelUpMaterials(raw, userId, lv2);
                // Grant enough Exp to reach user level >= lv2.UnlockLevel (Exp is vault-type, so
                // it nets 0 through the storage gate and is unbounded by capacity). Skipped when
                // no Exp item exists (the gate is then bypassed in the backend).
                if (expItemNo != 0)
                {
                    long expNeeded = ExpForLevel(lv2.UnlockLevel);
                    SetItemAmount(raw, userId, expItemNo, expNeeded);
                }
            }

            (NetworkEventBus bus, LocalFacilityBackend fac, LocalItemModel itemModel) =
                await LoadModels(backend);

            // Pre-state material amounts for the deduction assertion.
            Dictionary<int, long> need = FoldMaterials(lv2);
            var before = new Dictionary<int, long>();
            foreach (int matNo in need.Keys)
            {
                before[matNo] = await ItemAmountFromDb(userId, matNo);
            }

            FacilityLevelUpStorage published = null;
            Action<FacilityLevelUpStorage> handler = e => published = e;
            bus.Subscribe(handler);
            NetworkResponse<FacilityLevelUpStorage> resp;
            try
            {
                resp = await fac.LevelUpStorageAsync((FacilityId)(ulong)storageId);
            }
            finally
            {
                bus.Unsubscribe(handler);
            }

            if (!resp.IsSuccess)
            {
                throw new Exception($"LevelUpStorage failed, Code={CodeOfLevelUp(resp)}");
            }
            if (published == null || published.Facility == null)
            {
                throw new Exception("FacilityLevelUpStorage event not published");
            }
            // The published facility carries the upgraded storage (its DTO No matches; the new
            // opt level is asserted via the persisted column below — the DTO has no Opt field).
            if ((int)published.Facility.No != storageFacilityNo)
            {
                throw new Exception(
                    $"published FacilityLevelUpStorage No={(int)published.Facility.No}, " +
                    $"want {storageFacilityNo}");
            }

            // opt persisted to {"level":2}.
            string opt = await ReadFacilityOptById(userId, storageId);
            if (opt != "{\"level\":2}")
            {
                throw new Exception($"after level-up opt='{opt}', want '{{\"level\":2}}'");
            }

            // Materials deducted by their folded requirement.
            foreach (KeyValuePair<int, long> kv in need)
            {
                long after = await ItemAmountFromDb(userId, kv.Key);
                if (after != before[kv.Key] - kv.Value)
                {
                    throw new Exception(
                        $"material {kv.Key}: after={after}, want before({before[kv.Key]})-{kv.Value}");
                }
            }
        }

        // (e) LevelUpStorage failures (each leaves the facility unmutated):
        //   - insufficient materials -> InsufficientItem;
        //   - user level below the next level's UnlockLevel -> InvalidState;
        //   - at max level (cheat to the last row) -> StorageMaxLevel (no next row);
        //   - non-storage facilityId -> InvalidParam.
        private static async UniTask TestLevelUpFailures()
        {
            var cms = new CmsProvider();
            CmsStorageLevelRow lv2 = cms.GetStorageLevel(2);
            if (lv2 == null)
            {
                throw new Exception("CMS has no StorageLevel row 2 — cannot test level-up fails");
            }

            // --- insufficient materials: placed lv1, NO materials granted ---
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
                (LocalBackendImpl backend, long userId) = await NewSaveAsync();
                const long storageId = 720L;
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    SeedFacilityOpt(raw, userId, storageId, storageFacilityNo, state: 1,
                        posX: 2, posY: 2, opt: "{\"level\":1}");
                    // Grant Exp so the user-level gate passes (isolate the material failure).
                    if (expItemNo != 0)
                    {
                        SetItemAmount(raw, userId, expItemNo, ExpForLevel(lv2.UnlockLevel));
                    }
                    // Zero out the lv2 materials so sufficiency fails.
                    foreach (int matNo in FoldMaterials(lv2).Keys)
                    {
                        SetItemAmount(raw, userId, matNo, 0);
                    }
                }
                (NetworkEventBus bus, LocalFacilityBackend fac, LocalItemModel itemModel) =
                    await LoadModels(backend);
                NetworkResponse<FacilityLevelUpStorage> resp =
                    await fac.LevelUpStorageAsync((FacilityId)(ulong)storageId);
                if (resp.IsSuccess || CodeOfLevelUp(resp) != EErrorCode.InsufficientItem)
                {
                    throw new Exception(
                        $"insufficient-material level-up Code={CodeOfLevelUp(resp)}, want InsufficientItem");
                }
                if (await ReadFacilityOptById(userId, storageId) != "{\"level\":1}")
                {
                    throw new Exception("insufficient level-up mutated the opt (want unchanged)");
                }
            }

            // --- user level below unlock: placed lv1, materials granted, but NO/low Exp ---
            // Only meaningful when an Exp item exists AND lv2.UnlockLevel > 1 (else the gate is
            // skipped / trivially met). Skip with a log otherwise.
            if (expItemNo != 0 && lv2.UnlockLevel > 1)
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
                (LocalBackendImpl backend, long userId) = await NewSaveAsync();
                const long storageId = 721L;
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    SeedFacilityOpt(raw, userId, storageId, storageFacilityNo, state: 1,
                        posX: 2, posY: 2, opt: "{\"level\":1}");
                    SeedLevelUpMaterials(raw, userId, lv2);
                    // Exp 0 -> user level 1 < lv2.UnlockLevel (4).
                    SetItemAmount(raw, userId, expItemNo, 0);
                }
                (NetworkEventBus bus, LocalFacilityBackend fac, LocalItemModel itemModel) =
                    await LoadModels(backend);
                NetworkResponse<FacilityLevelUpStorage> resp =
                    await fac.LevelUpStorageAsync((FacilityId)(ulong)storageId);
                if (resp.IsSuccess || CodeOfLevelUp(resp) != EErrorCode.StorageUnlockRequired)
                {
                    throw new Exception(
                        $"below-unlock level-up Code={CodeOfLevelUp(resp)}, want StorageUnlockRequired");
                }
                if (await ReadFacilityOptById(userId, storageId) != "{\"level\":1}")
                {
                    throw new Exception("below-unlock level-up mutated the opt (want unchanged)");
                }
            }
            else
            {
                Debug.Log(
                    "[RunLocalStorageTests] below-unlock level-up case skipped " +
                    "(no Exp item or lv2 UnlockLevel<=1)");
            }

            // --- at max level: cheat to the LAST storage level, then level-up has no next row ---
            {
                int maxLevel = ResolveMaxStorageLevel();
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
                (LocalBackendImpl backend, long userId) = await NewSaveAsync();
                const long storageId = 722L;
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    SeedFacilityOpt(raw, userId, storageId, storageFacilityNo, state: 1,
                        posX: 2, posY: 2, opt: "{\"level\":1}");
                }
                (NetworkEventBus bus, LocalFacilityBackend fac, LocalItemModel itemModel) =
                    await LoadModels(backend);
                NetworkResponse<CheatStorageLevel> toMax = await fac.CheatStorageLevelAsync(maxLevel);
                if (!toMax.IsSuccess)
                {
                    throw new Exception($"cheat to max level {maxLevel} failed, Code={CodeOfCheat(toMax)}");
                }
                NetworkResponse<FacilityLevelUpStorage> resp =
                    await fac.LevelUpStorageAsync((FacilityId)(ulong)storageId);
                if (resp.IsSuccess || CodeOfLevelUp(resp) != EErrorCode.StorageMaxLevel)
                {
                    throw new Exception(
                        $"max-level level-up Code={CodeOfLevelUp(resp)}, want StorageMaxLevel");
                }
                if (await ReadFacilityOptById(userId, storageId) != $"{{\"level\":{maxLevel}}}")
                {
                    throw new Exception("max-level level-up mutated the opt (want unchanged)");
                }
            }

            // --- non-storage facilityId: a non-storage facility -> InvalidParam ---
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
                (LocalBackendImpl backend, long userId) = await NewSaveAsync();
                const long facilityId = 723L;
                int nonStorageNo = ResolveNonStorageBuyableNo();
                if (nonStorageNo == 0)
                {
                    throw new Exception("no non-storage facility for the non-storage level-up case");
                }
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    SeedFacilityOpt(raw, userId, facilityId, nonStorageNo, state: 1,
                        posX: 2, posY: 2, opt: "{}");
                }
                (NetworkEventBus bus, LocalFacilityBackend fac, LocalItemModel itemModel) =
                    await LoadModels(backend);
                NetworkResponse<FacilityLevelUpStorage> resp =
                    await fac.LevelUpStorageAsync((FacilityId)(ulong)facilityId);
                if (resp.IsSuccess || CodeOfLevelUp(resp) != EErrorCode.InvalidParam)
                {
                    throw new Exception(
                        $"non-storage level-up Code={CodeOfLevelUp(resp)}, want InvalidParam");
                }
            }
        }

        // (f) CheatStorageLevelAsync force-sets 1 -> 5 (no materials), and rejects an invalid
        // level (0 and one beyond the last row) with InvalidParam.
        private static async UniTask TestCheatStorageLevel()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long storageId = 730L;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityOpt(raw, userId, storageId, storageFacilityNo, state: 1,
                    posX: 2, posY: 2, opt: "{\"level\":1}");
            }
            (NetworkEventBus bus, LocalFacilityBackend fac, LocalItemModel itemModel) =
                await LoadModels(backend);

            // Force 1 -> 5 (no materials, no user-level gate).
            NetworkResponse<CheatStorageLevel> ok = await fac.CheatStorageLevelAsync(5);
            if (!ok.IsSuccess)
            {
                throw new Exception($"cheat to 5 failed, Code={CodeOfCheat(ok)}");
            }
            if (await ReadFacilityOptById(userId, storageId) != "{\"level\":5}")
            {
                throw new Exception("cheat to 5 did not persist opt {\"level\":5}");
            }

            // Invalid level 0 (no CmsStorageLevel row) -> InvalidParam.
            NetworkResponse<CheatStorageLevel> zero = await fac.CheatStorageLevelAsync(0);
            if (zero.IsSuccess || CodeOfCheat(zero) != EErrorCode.InvalidParam)
            {
                throw new Exception($"cheat level 0 Code={CodeOfCheat(zero)}, want InvalidParam");
            }

            // Invalid level beyond the last row -> InvalidParam.
            int beyond = ResolveMaxStorageLevel() + 1;
            NetworkResponse<CheatStorageLevel> over = await fac.CheatStorageLevelAsync(beyond);
            if (over.IsSuccess || CodeOfCheat(over) != EErrorCode.InvalidParam)
            {
                throw new Exception(
                    $"cheat level {beyond} Code={CodeOfCheat(over)}, want InvalidParam");
            }
            // Neither reject mutated the opt (still level 5).
            if (await ReadFacilityOptById(userId, storageId) != "{\"level\":5}")
            {
                throw new Exception("an invalid cheat level mutated the opt (want still 5)");
            }
        }

        // (g) Capacity gate end-to-end through cheat item grants (a Goods-granting backend that
        // calls LocalStorageGuard):
        //   - placed lv1 (cap 100): fill Goods to EXACTLY 100 (boundary grant SUCCEEDS), then a
        //     +1 Goods grant fails StorageCapacityExceeded.
        //   - no storage placed: a Goods grant fails, but a Money grant succeeds (net=0).
        //   - seed an OVER-capacity Goods amount directly into the items table -> load -> the
        //     amount is untouched AND a new Goods grant is blocked (grandfathering).
        private static async UniTask TestCapacityGate()
        {
            var cms = new CmsProvider();

            // --- placed lv1 boundary + over-by-one ---
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
                (LocalBackendImpl backend, long userId) = await NewSaveAsync();
                const long storageId = 740L;
                // Placed lv1 storage (capacity 100). Ensure the save starts with 0 wood so the
                // boundary math is exact.
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    SeedFacilityOpt(raw, userId, storageId, storageFacilityNo, state: 1,
                        posX: 2, posY: 2, opt: "{\"level\":1}");
                    DeleteItem(raw, userId, WoodGoodsItemNo);
                }

                long capacity = cms.GetStorageLevel(1).Capacity; // 100
                LocalCheatBackend cheat = await BuildCheatBackend(backend);

                // Fill to EXACTLY capacity (boundary grant succeeds).
                NetworkResponse<CheatItem> boundary =
                    await cheat.CheatItemAsync((ItemNo)WoodGoodsItemNo, capacity);
                if (!boundary.IsSuccess)
                {
                    throw new Exception(
                        $"boundary Goods grant to capacity {capacity} failed " +
                        $"(== capacity must pass), Code={CodeOfItem(boundary)}");
                }
                // +1 more Goods fails StorageCapacityExceeded.
                NetworkResponse<CheatItem> overByOne =
                    await cheat.CheatItemAsync((ItemNo)WoodGoodsItemNo, 1);
                if (overByOne.IsSuccess ||
                    CodeOfItem(overByOne) != EErrorCode.StorageCapacityExceeded)
                {
                    throw new Exception(
                        $"over-by-one Goods grant Code={CodeOfItem(overByOne)}, " +
                        "want StorageCapacityExceeded");
                }
                // The items table still holds exactly capacity (the reject granted nothing).
                long owned = await ItemAmountFromDb(userId, WoodGoodsItemNo);
                if (owned != capacity)
                {
                    throw new Exception(
                        $"after over-by-one reject, wood amount={owned}, want {capacity}");
                }
            }

            // --- no storage placed: Goods fails, Money succeeds ---
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
                (LocalBackendImpl backend, long userId) = await NewSaveAsync();
                // No storage placed -> capacity 0. Zero out any seeded wood so net would be +.
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    DeleteItem(raw, userId, WoodGoodsItemNo);
                }
                LocalCheatBackend cheat = await BuildCheatBackend(backend);

                NetworkResponse<CheatItem> goods =
                    await cheat.CheatItemAsync((ItemNo)WoodGoodsItemNo, 5);
                if (goods.IsSuccess || CodeOfItem(goods) != EErrorCode.StorageCapacityExceeded)
                {
                    throw new Exception(
                        $"no-storage Goods grant Code={CodeOfItem(goods)}, " +
                        "want StorageCapacityExceeded");
                }
                // Money (Gold) is vault-type -> net 0 -> grant succeeds regardless of capacity.
                NetworkResponse<CheatItem> money =
                    await cheat.CheatItemAsync((ItemNo)GoldItemNo, 100);
                if (!money.IsSuccess)
                {
                    throw new Exception(
                        $"no-storage Money grant failed, Code={CodeOfItem(money)} " +
                        "(Money nets 0 through the gate, must pass)");
                }
            }

            // --- grandfathering: seed over-capacity Goods directly, load, assert untouched +
            // a new Goods grant blocked ---
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
                (LocalBackendImpl backend, long userId) = await NewSaveAsync();
                const long storageId = 741L;
                long capacity = cms.GetStorageLevel(1).Capacity; // 100
                long overAmount = capacity + 50; // 150, above cap
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    SeedFacilityOpt(raw, userId, storageId, storageFacilityNo, state: 1,
                        posX: 2, posY: 2, opt: "{\"level\":1}");
                    DeleteItem(raw, userId, WoodGoodsItemNo);
                    InsertItem(raw, userId, itemId: 950000L, itemNo: WoodGoodsItemNo,
                        amount: overAmount);
                }
                LocalCheatBackend cheat = await BuildCheatBackend(backend);

                // The over-capacity amount loaded untouched.
                long loaded = await ItemAmountFromDb(userId, WoodGoodsItemNo);
                if (loaded != overAmount)
                {
                    throw new Exception(
                        $"seeded over-capacity wood loaded as {loaded}, want {overAmount}");
                }
                // A new net-positive Goods grant is blocked (used already > capacity).
                NetworkResponse<CheatItem> blocked =
                    await cheat.CheatItemAsync((ItemNo)WoodGoodsItemNo, 1);
                if (blocked.IsSuccess ||
                    CodeOfItem(blocked) != EErrorCode.StorageCapacityExceeded)
                {
                    throw new Exception(
                        $"grandfathered over-capacity +1 Code={CodeOfItem(blocked)}, " +
                        "want StorageCapacityExceeded");
                }
                // A net<=0 Goods change (a consume) is still allowed for the over-capacity user.
                NetworkResponse<CheatItem> consume =
                    await cheat.CheatItemAsync((ItemNo)WoodGoodsItemNo, -10);
                if (!consume.IsSuccess)
                {
                    throw new Exception(
                        $"grandfathered consume Code={CodeOfItem(consume)}, want success (net<=0)");
                }
            }
        }

        // (h) Mail capacity, per-mail receiveAll (go-parity):
        //   - a single mixed mail (gold + overflowing goods) WHOLE-fails (the mail's net Goods
        //     overflow rejects the whole mail), so it stays unreceived.
        //   - receiveAll over [fitting-goods mail, overflowing-goods mail, gold-only mail] ->
        //     the fitting + gold mails are received, the overflowing mail stays unreceived.
        private static async UniTask TestMailCapacityMixed()
        {
            var cms = new CmsProvider();
            long capacity = cms.GetStorageLevel(1).Capacity; // 100

            // --- single mixed mail whole-fails ---
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
                (LocalBackendImpl backend, long userId, LocalMailBackend mail) =
                    await NewMailBackendWithPlacedStorage();
                // The save's default mails carry their own grants; drain them first so the test
                // mail is isolated.
                await DrainDefaultMails(mail);

                int mailCms = FirstMailNo();
                const long mailId = 800L;
                // A mixed mail: gold (Money, net 0) + wood (Goods) > capacity. The Goods overflow
                // rejects the whole mail.
                string attachment = AttachmentJson(
                    (GoldItemNo, 10L), (WoodGoodsItemNo, capacity + 1));
                await SeedMail(userId, mailId, mailCms, (int)EMailState.Unread, 0, attachment);
                await DrainAndReloadMail(mail);

                EErrorCode? code = null;
                NetworkResponse<MailReceive> res = await mail.ReceiveAsync(
                    (MailId)(ulong)mailId, null, p => code = p.Code);
                if (res.IsSuccess || code != EErrorCode.StorageCapacityExceeded)
                {
                    throw new Exception(
                        $"mixed overflowing mail Receive code={code}, want StorageCapacityExceeded");
                }
                // It stays unreceived (no state flip to RewardReceived).
                MailStatus status = await ReloadMailStatus(mail);
                Mail m = status.Mails.First(x => (ulong)x.MailId == (ulong)mailId);
                if (m.State == EMailState.RewardReceived)
                {
                    throw new Exception("overflowing mail must NOT flip to RewardReceived");
                }
            }

            // --- receiveAll: fitting + gold received, overflowing unreceived ---
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
                (LocalBackendImpl backend, long userId, LocalMailBackend mail) =
                    await NewMailBackendWithPlacedStorage();
                await DrainDefaultMails(mail);

                int mailCms = FirstMailNo();
                const long fittingId = 810L;
                const long overflowId = 811L;
                const long goldId = 812L;
                // Fitting goods mail: wood within capacity (capacity-1 so a later goods mail can't
                // also fit — keeps the overflow mail's rejection unambiguous).
                long fittingGoods = capacity - 1; // 99
                await SeedMail(userId, fittingId, mailCms, (int)EMailState.Unread, 0,
                    AttachmentJson((WoodGoodsItemNo, fittingGoods)));
                // Overflowing goods mail: more wood than the REMAINING capacity (after the fitting
                // mail there is room for only 1 more, this asks for capacity).
                await SeedMail(userId, overflowId, mailCms, (int)EMailState.Unread, 0,
                    AttachmentJson((WoodGoodsItemNo, capacity)));
                // Gold-only mail (Money, net 0 — always fits).
                await SeedMail(userId, goldId, mailCms, (int)EMailState.Unread, 0,
                    AttachmentJson((GoldItemNo, 25L)));
                await DrainAndReloadMail(mail);

                NetworkResponse<MailReceiveAll> all = await mail.ReceiveAllAsync();
                if (!all.IsSuccess)
                {
                    throw new Exception("receiveAll over the mixed set should be a success");
                }

                MailStatus status = await ReloadMailStatus(mail);
                EMailState fitting = status.Mails.First(x => (ulong)x.MailId == (ulong)fittingId).State;
                EMailState overflow = status.Mails.First(x => (ulong)x.MailId == (ulong)overflowId).State;
                EMailState gold = status.Mails.First(x => (ulong)x.MailId == (ulong)goldId).State;

                if (fitting != EMailState.RewardReceived)
                {
                    throw new Exception($"fitting goods mail state={fitting}, want RewardReceived");
                }
                if (gold != EMailState.RewardReceived)
                {
                    throw new Exception($"gold-only mail state={gold}, want RewardReceived");
                }
                if (overflow == EMailState.RewardReceived)
                {
                    throw new Exception(
                        "overflowing goods mail was received, want unreceived (per-mail gate)");
                }
                // The received wood is exactly the fitting amount (the overflow mail granted none).
                long wood = await ItemAmountFromDb(userId, WoodGoodsItemNo);
                if (wood != fittingGoods)
                {
                    throw new Exception(
                        $"after receiveAll wood={wood}, want {fittingGoods} (only the fitting mail)");
                }
            }
        }

        // (i) Client AC4: publishing a FacilityStatus carrying opt='{"level":3}' on a Placed
        // storage through the FacilityStore's ingestion makes PlacedStorageLevel == 3 (the
        // upsert path / status path both tolerate the opt). Pure Store-level (no SQLite).
        private static UniTask TestClientStoreOptParse()
        {
            var bus = new NetworkEventBus();
            var store = new FacilityStore(
                bus, new StubLobbyClient(), new CmsProvider());
            try
            {
                // Status path.
                bus.Publish(new FacilityStatus
                {
                    Facilities = new List<Facility>
                    {
                        new Facility
                        {
                            Id = (FacilityId)42UL,
                            No = (FacilityNo)storageFacilityNo,
                            State = EFacilityState.Placed,
                            Opt = "{\"level\":3}",
                        },
                    },
                });
                if (store.PlacedStorageLevel != 3)
                {
                    throw new Exception(
                        $"after FacilityStatus opt level 3, PlacedStorageLevel=" +
                        $"{(store.PlacedStorageLevel?.ToString() ?? "null")}, want 3");
                }

                // Upsert path (a CheatStorageLevel L2C carrying a new level updates the same id).
                bus.Publish(new CheatStorageLevel
                {
                    Facility = new Facility
                    {
                        Id = (FacilityId)42UL,
                        No = (FacilityNo)storageFacilityNo,
                        State = EFacilityState.Placed,
                        Opt = "{\"level\":3}",
                    },
                });
                if (store.PlacedStorageLevel != 3)
                {
                    throw new Exception(
                        $"after CheatStorageLevel upsert, PlacedStorageLevel=" +
                        $"{(store.PlacedStorageLevel?.ToString() ?? "null")}, want 3");
                }
            }
            finally
            {
                store.Dispose();
            }
            return UniTask.CompletedTask;
        }

        // (k) LocalFacilityModel.ParseStorageLevel edge table — observed through the backend's
        // capacity gate (ParseStorageLevel and the StorageLevel field are internal to
        // Assembly-CSharp, so the editor assembly proves the parse by its EFFECT: a placed
        // storage whose opt parses to level N has PlacedStorageCapacity == CmsStorageLevel[N]
        // .Capacity, which the cheat-item Goods gate enforces). {"level":N}/extra-key -> N;
        // {}/malformed/missing-key -> 0. Each case seeds one placed storage with the test opt,
        // loads, then probes the gate: capacity C means a Goods grant of C succeeds and C+1
        // fails; capacity 0 means any positive Goods grant fails. None throws on a bad opt.
        //
        // The null / empty-string opt cases are NOT seeded here: facilities.opt is NOT NULL
        // (DEFAULT '{}'), so an opt can never be null/empty in the DB — ParseStorageLevel's
        // null/empty branch is exercised at the model level only, and is covered identically by
        // the FacilityStore.PlacedStorageLevel parse test (same logic, null/empty -> null).
        private static async UniTask TestModelParseViaCapacity()
        {
            var cms = new CmsProvider();
            // (opt, expected parsed level). Level 0 = no capacity (gate blocks any Goods). Only
            // opts that the NOT NULL opt column can actually hold (non-null strings).
            (string Opt, int Level)[] cases =
            {
                ("{\"level\":1}", 1),
                ("{\"level\":2,\"extra\":\"ignored\"}", 2),
                ("{}", 0),
                ("not json at all", 0),
                ("{\"other\":5}", 0),
            };

            foreach ((string opt, int level) in cases)
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
                (LocalBackendImpl backend, long userId) = await NewSaveAsync();
                const long storageId = 760L;
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    SeedFacilityOpt(raw, userId, storageId, storageFacilityNo, state: 1,
                        posX: 2, posY: 2, opt: opt);
                    DeleteItem(raw, userId, WoodGoodsItemNo);
                }
                LocalCheatBackend cheat = await BuildCheatBackend(backend);

                long capacity = 0;
                CmsStorageLevelRow row = level > 0 ? cms.GetStorageLevel(level) : null;
                if (row != null)
                {
                    capacity = row.Capacity;
                }

                if (capacity > 0)
                {
                    // Grant exactly capacity (boundary succeeds).
                    NetworkResponse<CheatItem> boundary =
                        await cheat.CheatItemAsync((ItemNo)WoodGoodsItemNo, capacity);
                    if (!boundary.IsSuccess)
                    {
                        throw new Exception(
                            $"opt='{opt}' (level {level}, cap {capacity}): boundary grant failed, " +
                            $"Code={CodeOfItem(boundary)} — parse/capacity mismatch");
                    }
                    NetworkResponse<CheatItem> over =
                        await cheat.CheatItemAsync((ItemNo)WoodGoodsItemNo, 1);
                    if (over.IsSuccess ||
                        CodeOfItem(over) != EErrorCode.StorageCapacityExceeded)
                    {
                        throw new Exception(
                            $"opt='{opt}' (level {level}, cap {capacity}): over-by-one Code=" +
                            $"{CodeOfItem(over)}, want StorageCapacityExceeded");
                    }
                }
                else
                {
                    // Capacity 0 (parsed level 0): any positive Goods grant is blocked.
                    NetworkResponse<CheatItem> any =
                        await cheat.CheatItemAsync((ItemNo)WoodGoodsItemNo, 1);
                    if (any.IsSuccess ||
                        CodeOfItem(any) != EErrorCode.StorageCapacityExceeded)
                    {
                        throw new Exception(
                            $"opt='{opt}' (parsed level 0): Goods grant Code={CodeOfItem(any)}, " +
                            "want StorageCapacityExceeded (no capacity)");
                    }
                }
            }
        }

        // (j) Fleet cargo (Migration_0004): the fleets.cargo column exists; a NULL cargo (the
        // New-Game seed) loads as an EMPTY list; a seeded cargo JSON INCLUDING an UNKNOWN extra
        // key loads into the parsed Fleet DTO Cargos list correctly (Newtonsoft ignores the
        // unknown key, and the go-style QUOTED item_no string parses). With a single default
        // fleet, both facts are proven on the SAME fleet across two loads: first NULL->empty,
        // then UPDATE the cargo + reload->parsed.
        private static async UniTask TestFleetCargoMigrationAndParse()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            int fleetIdx;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                // (1) The cargo column exists (Migration_0004 applied at open).
                int hasCargo = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM pragma_table_info('fleets') WHERE name = 'cargo'");
                if (hasCargo != 1)
                {
                    throw new Exception("fleets.cargo column missing (Migration_0004 not applied)");
                }
                // The New-Game seed writes cargo NULL; confirm so the empty-load case is genuine.
                fleetIdx = raw.ExecuteScalar<int>(
                    "SELECT fleet_idx FROM fleets WHERE user_id = ? ORDER BY fleet_idx LIMIT 1",
                    userId);
                int nullCargoCount = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM fleets WHERE user_id = ? AND cargo IS NULL", userId);
                if (nullCargoCount < 1)
                {
                    throw new Exception("New-Game seed did not write a NULL cargo (the empty case)");
                }
            }

            // (2) NULL cargo loads as an EMPTY (non-null) list.
            (NetworkEventBus bus1, FleetStatus nullStatus) = await LoadFleetStatus(backend);
            if (nullStatus == null || nullStatus.Fleets == null || nullStatus.Fleets.Count == 0)
            {
                throw new Exception("Fleet load published no fleets");
            }
            foreach (Fleet f in nullStatus.Fleets)
            {
                if (f.Cargos == null)
                {
                    throw new Exception("NULL cargo parsed to a null Cargos list, want empty (non-null)");
                }
                if (f.Cargos.Count != 0)
                {
                    throw new Exception(
                        $"NULL cargo parsed to a non-empty list (count={f.Cargos.Count}), want empty");
                }
            }

            // (3) Seed a cargo JSON WITH an unknown extra key (go serializes item_no as a quoted
            // string), reload, and assert the parsed Cargos ignore the unknown key.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                string cargoJson =
                    "[{\"item_no\":\"3122\",\"amount\":7,\"average_cost\":10,\"future_field\":99}]";
                raw.Execute(
                    "UPDATE fleets SET cargo = ? WHERE user_id = ? AND fleet_idx = ?",
                    cargoJson, userId, fleetIdx);
            }

            (NetworkEventBus bus2, FleetStatus cargoStatus) = await LoadFleetStatus(backend);
            Fleet seeded = cargoStatus.Fleets.First(x => (int)x.No == fleetIdx);
            if (seeded.Cargos == null || seeded.Cargos.Count != 1)
            {
                throw new Exception(
                    $"seeded cargo parsed to count={(seeded.Cargos?.Count.ToString() ?? "null")}, want 1");
            }
            FleetCargo c = seeded.Cargos[0];
            if ((int)c.ItemNo != WoodGoodsItemNo || (long)c.Amount != 7 || c.AverageCost != 10)
            {
                throw new Exception(
                    $"parsed cargo ItemNo={(int)c.ItemNo} Amount={(long)c.Amount} " +
                    $"AverageCost={c.AverageCost}, want {WoodGoodsItemNo}/7/10 " +
                    "(unknown key must be ignored)");
            }
        }

        // GrantAttachments per-item MaxAmount cap (the localbackend chokepoint mirroring go's
        // finalizeItemActionInc -> cms.CanIncItemAmount): seed a finite-cap stackable item AT its
        // cap, then grant +1 through GrantItemsAsync (the tx-owning GrantAttachments wrapper). The
        // over-cap grant must be DROPPED WHOLE — the DB amount stays AT the cap (no INSERT/UPDATE)
        // and the returned `granted` list contains NO row for that item_no (so a caller's model
        // mirror + response auto-exclude it). Then prove the gate is not a blanket reject: from an
        // EMPTY slate a grant of exactly `cap` lands fully (owned+amount == cap PASSES, the go
        // boundary). Data-reachable scan (mirrors TestBuyRejectCapExceeded): pick the smallest
        // finite-cap (MaxAmount > 0) NON-unique item so seeding `cap` rows is one folded row; if
        // CMS has none (all stackable items uncapped), the branch is unreachable and the test
        // passes vacuously with a Debug.Log (never a fabricated pass).
        private static async UniTask TestGrantAttachmentsCapDrop()
        {
            // Find the smallest finite-cap stackable (non-unique) item — a small cap keeps the
            // at-cap seed a single folded row (stack items are one row per item_no).
            int cappedItemNo = 0;
            long cap = 0L;
            foreach (CmsItemRow row in CmsManager.GetAllItemRows())
            {
                if (row == null || row.IsInvalid())
                {
                    continue;
                }
                if (ItemTypeEx.IsUniqueType(row.ItemType))
                {
                    continue; // stackable only (one folded row makes the at-cap seed trivial)
                }
                // Facility/crew-type grants are routed by GrantAttachments to the facilities/crews
                // tables (GrantFacility/GrantCrew), NOT the items-table `granted` list — exactly as
                // the go server routes them to FacilitiesFromDiff/CrewsFromDiff. The boundary this
                // test asserts (owned+amount==max lands in `granted`) only exists on the items path,
                // so the scan must pick a genuine items-table stackable (Goods/Material). Excluding
                // these is equivalent to ItemTypeEx.BelongsInItemsTable.
                if (ItemTypeEx.IsFacilityType(row.ItemType) || ItemTypeEx.IsCrewType(row.ItemType))
                {
                    continue;
                }
                if (row.MaxAmount <= 0)
                {
                    continue; // MaxAmount == 0 is unlimited (go GetItemMaxAmount) — skip
                }
                if (cappedItemNo == 0 || row.MaxAmount < cap)
                {
                    cappedItemNo = row.No;
                    cap = row.MaxAmount;
                }
            }

            if (cappedItemNo == 0)
            {
                Debug.Log(
                    "[GrantCap] no finite-cap stackable CMS item — cap-drop branch not " +
                    "data-reachable (all stackable items MaxAmount=0 / unlimited)");
                return;
            }

            var cms = new CmsProvider();

            // --- Case 1: at-cap +1 is dropped whole ---
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                // Seed the player AT the cap (one folded stack row holding `cap`).
                SetItemAmount(raw, userId, cappedItemNo, cap);
            }

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var itemDb = new LocalItemDatabase(backend);
            var overGrant = new Dictionary<int, long> { { cappedItemNo, 1L } };
            List<ItemRow> overGranted = await itemDb.GrantItemsAsync(userId, overGrant, cms);

            // The returned granted list must carry NO row for the dropped item_no.
            if (overGranted != null)
            {
                foreach (ItemRow gr in overGranted)
                {
                    if (gr.ItemNo == cappedItemNo)
                    {
                        throw new Exception(
                            $"over-cap grant of item_no {cappedItemNo} returned a granted row " +
                            "(want dropped — not in granted list)");
                    }
                }
            }

            // The DB amount must be UNCHANGED (still exactly the cap — no INSERT/UPDATE happened).
            long afterOver = await ItemAmountFromDb(userId, cappedItemNo);
            if (afterOver != cap)
            {
                throw new Exception(
                    $"over-cap grant changed the DB amount to {afterOver}, want {cap} " +
                    "(the whole grant must be dropped, the row left at the cap)");
            }

            // --- Case 2: a grant landing exactly AT the cap from empty PASSES (the go boundary
            // owned+amount == max). Proves the gate is a cap, not a blanket reject. ---
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend2, long userId2) = await NewSaveAsync();

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                // Empty slate for the capped item_no (the New-Game seed may or may not grant it).
                DeleteItem(raw, userId2, cappedItemNo);
            }

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var itemDb2 = new LocalItemDatabase(backend2);
            var atCapGrant = new Dictionary<int, long> { { cappedItemNo, cap } };
            List<ItemRow> atCapGranted = await itemDb2.GrantItemsAsync(userId2, atCapGrant, cms);

            bool found = false;
            if (atCapGranted != null)
            {
                foreach (ItemRow gr in atCapGranted)
                {
                    if (gr.ItemNo == cappedItemNo)
                    {
                        found = true;
                    }
                }
            }
            if (!found)
            {
                throw new Exception(
                    $"at-cap grant (0 + {cap} == cap) was dropped, want granted " +
                    "(owned+amount == max must PASS — the go CanIncItemAmount boundary)");
            }
            long afterAtCap = await ItemAmountFromDb(userId2, cappedItemNo);
            if (afterAtCap != cap)
            {
                throw new Exception(
                    $"at-cap grant landed {afterAtCap}, want {cap} (exact-cap grant must persist)");
            }

            Debug.Log(
                $"[GrantCap] item_no {cappedItemNo} (MaxAmount {cap}): at-cap +1 dropped, " +
                "exact-cap grant landed");
        }

        // =====================================================================
        // Harness helpers
        // =====================================================================

        // Creates a fresh keyed save and returns the backend + active user_id.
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

        // Loads the shared item + facility models on ONE LocalFacilityBackend (the same wiring
        // the facility runner uses) and returns the bus + backend + items model. The items model
        // is stamped with the active save so cross-domain mutations pass the freshness guard.
        private static async UniTask<(NetworkEventBus, LocalFacilityBackend, LocalItemModel)>
            LoadModels(LocalBackendImpl backend)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var bus = new NetworkEventBus();
            var cms = new CmsProvider();
            var itemDb = new LocalItemDatabase(backend);
            var itemModel = new LocalItemModel();
            List<ItemRow> itemRows = await itemDb.GetActiveSaveItemRowsAsync();
            itemModel.LoadFrom(itemRows, backend.ActiveSaveId.GetValueOrDefault());

            var facilityModel = new LocalFacilityModel();
            var crewDb = new LocalCrewDatabase(backend); // satisfies the new assignCrew ctor deps
            var crewModel = new LocalCrewModel();
            var fleetModel = new LocalFleetModel();
            var rebuilder = new LocalAssignmentRebuilder(backend, crewDb, crewModel, facilityModel, fleetModel, cms);
            var trackModel = new LocalTrackModel();
            var trackDb = new LocalTrackDatabase(backend, itemDb);
            var track = new LocalTrackBackend(backend, bus,
                trackDb, cms,
                trackModel, itemModel, facilityModel, new LocalItemWorld(itemModel, cms),
                new LocalTrackWorld(backend, trackDb, cms, trackModel, itemModel, facilityModel, fleetModel, crewModel, new LocalUserModel()));
            var facFleetDb = new LocalFleetDatabase(backend);
            var fac = new LocalFacilityBackend(
                backend, new LocalFacilityDatabase(backend, itemDb, crewDb, facFleetDb), bus, cms,
                itemModel, facilityModel, track,
                crewModel, crewDb, rebuilder, fleetModel, facFleetDb, new LocalItemWorld(itemModel, cms), new LocalFleetWorld(fleetModel, cms, rebuilder), new LocalFacilityWorld(rebuilder));
            await fac.LoadAndPublishAsync();
            return (bus, fac, itemModel);
        }

        // Builds a LocalCheatBackend over a freshly loaded shared graph (item + facility models
        // loaded for the active save) — the cheat-item grant path that calls the storage gate.
        private static async UniTask<LocalCheatBackend> BuildCheatBackend(LocalBackendImpl backend)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var bus = new NetworkEventBus();
            var cms = new CmsProvider();
            var itemDb = new LocalItemDatabase(backend);
            var itemModel = new LocalItemModel();
            List<ItemRow> itemRows = await itemDb.GetActiveSaveItemRowsAsync();
            itemModel.LoadFrom(itemRows, backend.ActiveSaveId.GetValueOrDefault());

            var facilityModel = new LocalFacilityModel();
            var crewDb2 = new LocalCrewDatabase(backend); // satisfies the new assignCrew ctor deps
            var crewModel2 = new LocalCrewModel();
            var fleetModel2 = new LocalFleetModel();
            var rebuilder2 = new LocalAssignmentRebuilder(backend, crewDb2, crewModel2, facilityModel, fleetModel2, cms);
            var facilityFleetDb2 = new LocalFleetDatabase(backend);
            var facilityDb = new LocalFacilityDatabase(backend, itemDb, crewDb2, facilityFleetDb2);
            var trackModel = new LocalTrackModel();
            var trackDb = new LocalTrackDatabase(backend, itemDb);
            var track = new LocalTrackBackend(backend, bus,
                trackDb, cms,
                trackModel, itemModel, facilityModel, new LocalItemWorld(itemModel, cms),
                new LocalTrackWorld(backend, trackDb, cms, trackModel, itemModel, facilityModel, fleetModel2, crewModel2, new LocalUserModel()));
            var mailDb = new LocalMailDatabase(backend, itemDb);
            var mailModel = new LocalMailModel();
            var mail = new LocalMailBackend(
                backend, bus, mailDb, cms, mailModel, facilityModel, crewModel2, track, new LocalItemWorld(itemModel, cms), new LocalMailWorld(mailModel, cms));
            var facilityBackend = new LocalFacilityBackend(
                backend, facilityDb, bus, cms, itemModel, facilityModel, track,
                crewModel2, crewDb2, rebuilder2, fleetModel2, facilityFleetDb2, new LocalItemWorld(itemModel, cms), new LocalFleetWorld(fleetModel2, cms, rebuilder2), new LocalFacilityWorld(rebuilder2));
            // Load the facility model so the placed storage's capacity is visible to the gate.
            await facilityBackend.LoadAndPublishAsync();
            return new LocalCheatBackend(
                backend, bus, cms, itemModel, facilityModel, crewModel2, itemDb, mailDb, mail,
                track, facilityBackend, new LocalItemWorld(itemModel, cms));
        }

        // Builds a real LocalMailBackend over a save that already has a PLACED level-1 storage
        // (so the capacity gate has a 100 cap), with the shared item + facility models loaded.
        private static async UniTask<(LocalBackendImpl, long, LocalMailBackend)>
            NewMailBackendWithPlacedStorage()
        {
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                // A placed level-1 storage (capacity 100) and a clean wood slate.
                SeedFacilityOpt(raw, userId, 790L, storageFacilityNo, state: 1,
                    posX: 2, posY: 2, opt: "{\"level\":1}");
                DeleteItem(raw, userId, WoodGoodsItemNo);
            }

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var bus = new NetworkEventBus();
            var cms = new CmsProvider();
            var itemDb = new LocalItemDatabase(backend);
            var itemModel = new LocalItemModel();
            List<ItemRow> itemRows = await itemDb.GetActiveSaveItemRowsAsync();
            itemModel.LoadFrom(itemRows, backend.ActiveSaveId.GetValueOrDefault());

            var facilityModel = new LocalFacilityModel();
            var crewDb3 = new LocalCrewDatabase(backend); // satisfies the new assignCrew ctor deps
            var crewModel3 = new LocalCrewModel();
            var fleetModel3 = new LocalFleetModel();
            var rebuilder3 = new LocalAssignmentRebuilder(backend, crewDb3, crewModel3, facilityModel, fleetModel3, cms);
            var trackModel = new LocalTrackModel();
            var trackDb = new LocalTrackDatabase(backend, itemDb);
            var track = new LocalTrackBackend(backend, bus,
                trackDb, cms,
                trackModel, itemModel, facilityModel, new LocalItemWorld(itemModel, cms),
                new LocalTrackWorld(backend, trackDb, cms, trackModel, itemModel, facilityModel, fleetModel3, crewModel3, new LocalUserModel()));
            // Load the facility model so the placed storage's capacity is live for the gate.
            var facilityFleetDb3 = new LocalFleetDatabase(backend);
            var facilityBackend = new LocalFacilityBackend(
                backend, new LocalFacilityDatabase(backend, itemDb, crewDb3, facilityFleetDb3), bus, cms,
                itemModel, facilityModel, track,
                crewModel3, crewDb3, rebuilder3, fleetModel3, facilityFleetDb3, new LocalItemWorld(itemModel, cms), new LocalFleetWorld(fleetModel3, cms, rebuilder3), new LocalFacilityWorld(rebuilder3));
            await facilityBackend.LoadAndPublishAsync();

            var mailModel = new LocalMailModel();
            var mail = new LocalMailBackend(
                backend, bus, new LocalMailDatabase(backend, itemDb), cms,
                mailModel, facilityModel, crewModel3, track, new LocalItemWorld(itemModel, cms), new LocalMailWorld(mailModel, cms));
            await mail.LoadAndPublishAsync();
            // Stash the backend's bus so ReloadMailStatus can capture the MailStatus the backend
            // re-publishes via RefreshStatusAsync (the mail backend exposes no bus accessor).
            lastMailBus = bus;
            return (backend, userId, mail);
        }

        // Drains the default-seeded mails so the test mails are isolated (mirrors the mail
        // mutation runner's drain). receiveAll claims everything eligible; ignore the result.
        private static async UniTask DrainDefaultMails(LocalMailBackend mail)
        {
            await mail.ReceiveAllAsync();
        }

        private static async UniTask DrainAndReloadMail(LocalMailBackend mail)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            await mail.LoadAndPublishAsync();
        }

        private static async UniTask<MailStatus> ReloadMailStatus(LocalMailBackend mail)
        {
            MailStatus captured = null;
            // The backend re-publishes MailStatus via RefreshStatusAsync; capture it on the same
            // bus the backend uses (stashed by NewMailBackendWithPlacedStorage) via a throwaway
            // handler.
            NetworkEventBus bus = lastMailBus;
            Action<MailStatus> handler = s => captured = s;
            bus.Subscribe(handler);
            try
            {
                await mail.RefreshStatusAsync();
            }
            finally
            {
                bus.Unsubscribe(handler);
            }
            if (captured == null)
            {
                throw new Exception("RefreshStatusAsync published no MailStatus");
            }
            return captured;
        }

        // The bus the most-recently-built mail backend publishes on (set by
        // NewMailBackendWithPlacedStorage; the mail backend exposes no bus accessor).
        // ReloadMailStatus reads it to capture the MailStatus re-published via RefreshStatusAsync.
        private static NetworkEventBus lastMailBus;

        // Loads the active save's Fleet rows via the real LocalFleetBackend and returns the
        // published FleetStatus. The fleet backend needs an IWorldTilemapProvider only when a
        // fleet is mid-leg; at-rest seeds (the New-Game default) skip the tilemap, so a null
        // provider is safe here.
        private static async UniTask<(NetworkEventBus, FleetStatus)> LoadFleetStatus(
            LocalBackendImpl backend)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var bus = new NetworkEventBus();
            // LocalFleetBackend's model (LocalFleetModel, which also owns the ship entries) is
            // injected and shared with the rebuilder. The at-rest New-Game seed (pos==target,
            // move_start NULL) skips the tilemap, so a null-assetLoader provider is never queried.
            var cms4 = new CmsProvider(); // satisfies the new assignCrew ctor deps
            var fleetModel4 = new LocalFleetModel();
            var crewDb4 = new LocalCrewDatabase(backend);
            var crewModel4 = new LocalCrewModel();
            var rebuilder4 = new LocalAssignmentRebuilder(backend, crewDb4, crewModel4, new LocalFacilityModel(), fleetModel4, cms4);
            var fleet = new LocalFleetBackend(
                backend, new LocalFleetDatabase(backend), bus,
                new NullTilemapProvider(), new GameClock(),
                fleetModel4, new LocalTrackModel(), crewModel4, crewDb4, rebuilder4, cms4,
                new LocalFleetWorld(fleetModel4, cms4, rebuilder4), new LocalShipyardModel(), new LocalItemModel());
            FleetStatus captured = null;
            Action<FleetStatus> handler = s => captured = s;
            bus.Subscribe(handler);
            try
            {
                await fleet.LoadAndPublishAsync();
            }
            finally
            {
                bus.Unsubscribe(handler);
            }
            return (bus, captured);
        }

        // A null-safe IWorldTilemapProvider for the test harness. LocalFleetBackend.LoadAndPublishAsync
        // ALWAYS calls tilemapProvider.GetAsync() when a fleet exists (Decision 1 — on-load
        // stuck-position repair parity with the go server). The real WorldTilemapProvider requires a
        // non-null IAssetLoader and would NPE with a null one; this stub returns null (the same value a
        // real provider returns when the Addressable is missing) so the load degrades gracefully
        // (ToWireDto emits the unreachable shape / skips repair) instead of throwing. Mirrors the
        // identical stub in RunLocalCargoTests.
        private sealed class NullTilemapProvider : IWorldTilemapProvider
        {
            public UniTask<WorldTilemapData> GetAsync() =>
                UniTask.FromResult<WorldTilemapData>(null);
        }

        // --- Material / item seeding ---

        // Seeds plenty of EVERY material a facility's CMS row requires into the items table (so a
        // Buy never fails on materials). Each material is set to a large amount; non-items-table
        // materials are skipped (a facility with such a material can't be bought in localbackend, but the
        // resolvers only pick seedable ones).
        private static async UniTask SeedMaterialsFor(
            LocalBackendImpl backend, long userId, int facilityNo)
        {
            CmsFacilityRow facRow = new CmsProvider().GetFacility(facilityNo);
            if (facRow == null)
            {
                throw new Exception($"facility {facilityNo} has no CMS row");
            }
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                if (facRow.MaterialItemNos != null)
                {
                    for (int i = 0; i < facRow.MaterialItemNos.Count; i++)
                    {
                        int matNo = facRow.MaterialItemNos[i];
                        // A generous amount well above any single-buy cost.
                        SetItemAmount(raw, userId, matNo, 1_000_000L);
                    }
                }
                // Gold is the common material; ensure it too.
                SetItemAmount(raw, userId, GoldItemNo, 1_000_000L);
            }
        }

        // Seeds the lv2 level-up materials (folded per distinct item_no) into items so the
        // sufficiency check passes; the amounts FIT the lv1 capacity (wood x4 << 100).
        private static void SeedLevelUpMaterials(
            SQLite.SQLiteConnection raw, long userId, CmsStorageLevelRow lv)
        {
            foreach (KeyValuePair<int, long> kv in FoldMaterials(lv))
            {
                SetItemAmount(raw, userId, kv.Key, kv.Value);
            }
        }

        // Folds a storage level's parallel MaterialItemNos / MaterialItemAmounts into per-item_no
        // totals (amount[i] when present, else 1 — the go fallback), mirroring the backend's fold.
        private static Dictionary<int, long> FoldMaterials(CmsStorageLevelRow lv)
        {
            var need = new Dictionary<int, long>();
            List<int> nos = lv.MaterialItemNos;
            List<int> amts = lv.MaterialItemAmounts;
            int count = nos != null ? nos.Count : 0;
            for (int i = 0; i < count; i++)
            {
                int matNo = nos[i];
                long req = (amts != null && i < amts.Count) ? amts[i] : 1L;
                need.TryGetValue(matNo, out long running);
                need[matNo] = running + req;
            }
            return need;
        }

        // The exact cumulative Exp needed to reach the given user level (the RequiredTotalExp of
        // that level's CMS row). Used to grant just enough Exp to pass the level-up unlock gate.
        private static long ExpForLevel(int level)
        {
            foreach (CmsUserLevelRow row in CmsManager.GetAllUserLevelRows())
            {
                if (row.No == level)
                {
                    return row.RequiredTotalExp;
                }
            }
            // No exact row: grant a large amount so the gate passes regardless.
            return 100_000_000L;
        }

        // Sets a stack item's amount to an exact value, UPDATE-ing the single seeded row or
        // INSERT-ing one when the New-Game seed didn't grant it (storage materials like wood may
        // not be in the default seed). Keeps one row per item_no (the model's by-item_no identity
        // and the backend's WHERE item_no=? UPDATE both assume one row per stack no).
        private static void SetItemAmount(
            SQLite.SQLiteConnection raw, long userId, int itemNo, long amount)
        {
            int updated = raw.Execute(
                "UPDATE items SET amount = ? WHERE user_id = ? AND item_no = ?",
                amount, userId, itemNo);
            if (updated == 0)
            {
                // Mint a high item_id unlikely to collide with the minted defaults.
                long itemId = 960000L + itemNo;
                raw.Execute(
                    "INSERT INTO items (user_id, item_id, item_no, amount, lv, opt) " +
                    "VALUES (?, ?, ?, ?, 0, '{}')",
                    userId, itemId, itemNo, amount);
            }
        }

        private static void DeleteItem(SQLite.SQLiteConnection raw, long userId, int itemNo)
        {
            raw.Execute("DELETE FROM items WHERE user_id = ? AND item_no = ?", userId, itemNo);
        }

        private static void InsertItem(
            SQLite.SQLiteConnection raw, long userId, long itemId, int itemNo, long amount)
        {
            raw.Execute(
                "INSERT INTO items (user_id, item_id, item_no, amount, lv, opt) " +
                "VALUES (?, ?, ?, ?, 0, '{}')",
                userId, itemId, itemNo, amount);
        }

        // Inserts one facility row with an explicit opt JSON (the storage tests need the opt to
        // carry {"level":N}). `null` binds SQL NULL for producing_start_unix_sec; direction defaults 0.
        private static void SeedFacilityOpt(
            SQLite.SQLiteConnection raw, long userId, long facilityId, int facilityNo,
            int state, int posX, int posY, string opt)
        {
            raw.Execute(
                "INSERT INTO facilities (user_id, facility_id, facility_no, state, pos_x, " +
                "pos_y, production_no, produced_count, producing_start_unix_sec, opt) " +
                "VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)",
                userId, facilityId, facilityNo, state, posX, posY,
                0, 0, null, opt);
        }

        private static void SeedFacility(
            SQLite.SQLiteConnection raw, long userId, long facilityId, int facilityNo,
            int state, int posX, int posY)
        {
            SeedFacilityOpt(raw, userId, facilityId, facilityNo, state, posX, posY, "{}");
        }

        // Raw-seeds one mail row (DrainAndResetPoolAsync before/after, the editor-crash guard).
        private static async UniTask SeedMail(
            long userId, long mailId, int cmsId, int state, long expireUnixSec, string attachment)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                raw.Execute(
                    "INSERT INTO mails (user_id, mail_id, cms_id, state, created_unix_sec, expire_unix_sec, " +
                    "attachment) VALUES (?, ?, ?, ?, ?, ?, ?)",
                    userId, mailId, cmsId, state, 1700000000L, expireUnixSec, attachment);
            }
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
        }

        // Builds an attachment JSON array string for one-or-more item rewards
        // ([{"No":n,"Amount":a}, ...]).
        private static string AttachmentJson(params (int No, long Amount)[] items)
        {
            var parts = new List<string>(items.Length);
            foreach ((int No, long Amount) it in items)
            {
                parts.Add($"{{\"No\":{it.No},\"Amount\":{it.Amount}}}");
            }
            return "[" + string.Join(",", parts) + "]";
        }

        // --- Raw reads ---

        private static async UniTask<string> ReadFacilityOpt(long userId, int facilityNo)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                List<string> opts = raw.QueryScalars<string>(
                    "SELECT opt FROM facilities WHERE user_id = ? AND facility_no = ?",
                    userId, facilityNo);
                if (opts.Count != 1)
                {
                    throw new Exception(
                        $"facility_no {facilityNo}: opt row count={opts.Count}, want 1");
                }
                return opts[0];
            }
        }

        private static async UniTask<string> ReadFacilityOptById(long userId, long facilityId)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                return raw.ExecuteScalar<string>(
                    "SELECT opt FROM facilities WHERE user_id = ? AND facility_id = ?",
                    userId, facilityId);
            }
        }

        private static async UniTask<int> CountFacilities(long userId, int facilityNo)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                return raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM facilities WHERE user_id = ? AND facility_no = ?",
                    userId, facilityNo);
            }
        }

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

        // --- CMS resolution ---

        // The single FacilityType==Storage CMS facility no (the storage feature has exactly one).
        // 0 when none exists (the suite then aborts with a clear error).
        private static int ResolveStorageFacilityNo()
        {
            foreach (CmsFacilityRow facRow in CmsManager.GetAllFacilityRows())
            {
                if (facRow.FacilityType == EFacilityType.Storage)
                {
                    return facRow.No;
                }
            }
            return 0;
        }

        // A buildable NON-storage facility whose materials are all seedable into items (so the
        // Buy can succeed) — for the "{}" opt case and the non-storage level-up reject. 0 when
        // none found.
        private static int ResolveNonStorageBuyableNo()
        {
            var cms = new CmsProvider();
            foreach (CmsFacilityRow facRow in CmsManager.GetAllFacilityRows())
            {
                if (facRow.FacilityType == EFacilityType.Storage)
                {
                    continue;
                }
                // Materials all items-table seedable.
                bool seedable = true;
                if (facRow.MaterialItemNos != null)
                {
                    foreach (int matNo in facRow.MaterialItemNos)
                    {
                        CmsItemRow itemRow = CmsManager.GetItem(matNo);
                        if (itemRow == null || !ItemTypeEx.BelongsInItemsTable(itemRow.ItemType))
                        {
                            seedable = false;
                            break;
                        }
                    }
                }
                // The backing item must have a high enough cap that one buy is allowed
                // (MaxAmount 0 = unlimited, or > 0).
                if (seedable && facRow.ItemNoRow != null && facRow.ItemNoRow.MaxAmount != 1)
                {
                    return facRow.No;
                }
            }
            return 0;
        }

        // The last (max) StorageLevel row's level number — the generic max, no hard-coded cap.
        private static int ResolveMaxStorageLevel()
        {
            int max = 0;
            int level = 1;
            while (true)
            {
                CmsStorageLevelRow row = new CmsProvider().GetStorageLevel(level);
                if (row == null)
                {
                    break;
                }
                max = level;
                level++;
                if (level > 10000)
                {
                    break; // safety
                }
            }
            return max;
        }

        private static int FirstMailNo()
        {
            foreach (CmsMailRow row in CmsManager.GetAllMailRows())
            {
                return row.No;
            }
            throw new Exception("CMS has no mail rows");
        }

        // --- Reject-code extractors ---

        private static EErrorCode CodeOfBuy(NetworkResponse<FacilityBuy> resp)
        {
            return ErrCode(resp.ErrorData);
        }

        private static EErrorCode CodeOfMove(NetworkResponse<FacilityMove> resp)
        {
            return ErrCode(resp.ErrorData);
        }

        private static EErrorCode CodeOfKeep(NetworkResponse<FacilityKeep> resp)
        {
            return ErrCode(resp.ErrorData);
        }

        private static EErrorCode CodeOfLevelUp(NetworkResponse<FacilityLevelUpStorage> resp)
        {
            return ErrCode(resp.ErrorData);
        }

        private static EErrorCode CodeOfCheat(NetworkResponse<CheatStorageLevel> resp)
        {
            return ErrCode(resp.ErrorData);
        }

        private static EErrorCode CodeOfItem(NetworkResponse<CheatItem> resp)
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

        // --- Item row factory (PURE guard test) ---

        // Builds a settable ItemRow POCO for the pure guard test's in-memory model (sqlite-net
        // maps the same shape; here we construct it directly).
        private static ItemRow ItemRowOf(long itemId, int itemNo, long amount)
        {
            return new ItemRow
            {
                ItemId = itemId,
                ItemNo = itemNo,
                Amount = amount,
                Lv = 0,
                Opt = "{}",
            };
        }

        // Constructs the New-Game save DB composite (the same nested graph VContainer builds).
        private static LocalSaveDatabase NewSaveDb(LocalBackendImpl backend)
        {
            var crewDb = new LocalCrewDatabase(backend); // satisfies the new assignCrew ctor deps
            return new LocalSaveDatabase(
                backend,
                new LocalItemDatabase(backend),
                new LocalFacilityDatabase(backend, new LocalItemDatabase(backend), crewDb),
                new LocalFleetDatabase(backend),
                new LocalMailDatabase(backend, new LocalItemDatabase(backend)));
        }

        // Opens our OWN raw connection to the test DB (white-box seeding/inspection).
        private static SQLite.SQLiteConnection OpenRaw()
        {
            // Backend default (editor) mode is plaintext (see LocalBackend.encrypt), so white-box inspection opens the same unencrypted .editor.db with no key.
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

        // Minimal ILobbyClient stub for constructing a FacilityStore in the Store parse tests.
        // FacilityStore wires OnSessionExpired in its ctor and unsubscribes in Dispose, so a
        // real-but-do-nothing implementation is required. All Req* throw — none are called (the
        // Store is driven exclusively through NetworkEventBus events, mirroring production).
        private sealed class StubLobbyClient : ILobbyClient
        {
            public NetworkSession Session => null;
            public event Action OnSessionExpired;
            public event Action<string> OnNetworkError;
            public event Action<Proto> OnServerError;

            private void UnusedTouch()
            {
                OnSessionExpired?.Invoke();
                OnNetworkError?.Invoke(string.Empty);
                OnServerError?.Invoke(null);
            }

            public void On<T>(Action<T> handler) { }
            public void Off<T>(Action<T> handler) { }

            public UniTask<NetworkResponse<Login>> ReqDevLogin(
                string a, string p, Action<Login> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<Pong>> ReqPing()
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<ItemStatus>> ReqItemStatus(
                Action<ItemStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityStatus>> ReqFacilityStatus(
                Action<FacilityStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityKeep>> ReqFacilityKeep(
                FacilityId id, Action<FacilityKeep> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityMove>> ReqFacilityMove(
                FacilityId id, int x, int y, int dir,
                Action<FacilityMove> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityBuy>> ReqFacilityBuy(
                FacilityNo no, int posX, int posY, int direction, EFacilityState state,
                Action<FacilityBuy> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<TradePortStatus>> ReqTradePortStatus(
                PortNo portNo, Action<TradePortStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<TradeBuy>> ReqTradeBuy(
                PortNo portNo, GoodsNo goodsNo, int price, int count, Action<TradeBuy> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<TradeSell>> ReqTradeSell(
                PortNo portNo, GoodsNo goodsNo, int price, int count, Action<TradeSell> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<TownInvest>> ReqTownInvest(
                PortNo portNo, long goldCount, Action<TownInvest> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<ItemLoadCargo>> ReqItemLoadCargo(DefaultFleetNo f, ItemNo n, int c, Action<ItemLoadCargo> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<ItemUnloadCargo>> ReqItemUnloadCargo(DefaultFleetNo f, ItemNo n, int c, Action<ItemUnloadCargo> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<ItemUnloadAllCargo>> ReqItemUnloadAllCargo(DefaultFleetNo f, Action<ItemUnloadAllCargo> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityLevelUpStorage>> ReqFacilityLevelUpStorage(
                FacilityId id, Action<FacilityLevelUpStorage> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatStorageLevel>> ReqCheatStorageLevel(
                int level, Action<CheatStorageLevel> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatFacilityProducingStart>> ReqCheatFacilityProducingStart(
                FacilityId id, int elapsedSec, Action<CheatFacilityProducingStart> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CrewStatus>> ReqCrewStatus(
                Action<CrewStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<PortStatus>> ReqPortStatus(
                Action<PortStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CrewPortStatus>> ReqCrewPortStatus(
                PortNo portNo, Action<CrewPortStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CrewHire>> ReqCrewHire(
                PortNo portNo, CrewNo crewNo, Action<CrewHire> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FleetStatus>> ReqFleetStatus(
                Action<FleetStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FleetTarget>> ReqFleetTarget(
                int tx, int ty, Action<FleetTarget> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FleetPath>> ReqFleetPath(
                DefaultFleetNo idx, Action<FleetPath> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FleetArrive>> ReqFleetArrive(
                Action<FleetArrive> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityAssignCrew>> ReqFacilityAssignCrew(
                FacilityId id, CrewNo crewNo,
                Action<FacilityAssignCrew> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityChangeProduction>> ReqFacilityChangeProduction(
                FacilityId id, ProductionNo productionNo,
                Action<FacilityChangeProduction> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityAddProducedCount>> ReqFacilityAddProducedCount(
                FacilityId id,
                Action<FacilityAddProducedCount> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityGetProducedItems>> ReqFacilityGetProducedItems(
                FacilityId id,
                Action<FacilityGetProducedItems> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityGetAllProducedItems>> ReqFacilityGetAllProducedItems(
                Action<FacilityGetAllProducedItems> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public Cysharp.Threading.Tasks.UniTask<FS1.Network.Core.NetworkResponse<FS1.Network.L2C.FleetBuildShip>> ReqFleetBuildShip(FS1.Cms.ShipNo shipNo, System.Action<FS1.Network.L2C.FleetBuildShip> s = null, System.Action<FS1.Network.Errors.Proto> e = null)
                => throw new System.NotImplementedException();
            public Cysharp.Threading.Tasks.UniTask<FS1.Network.Core.NetworkResponse<FS1.Network.L2C.FleetGetShip>> ReqFleetGetShip(System.Action<FS1.Network.L2C.FleetGetShip> s = null, System.Action<FS1.Network.Errors.Proto> e = null)
                => throw new System.NotImplementedException();
            public Cysharp.Threading.Tasks.UniTask<FS1.Network.Core.NetworkResponse<FS1.Network.L2C.AuctionStatus>> ReqAuctionStatus(System.Action<FS1.Network.L2C.AuctionStatus> s = null, System.Action<FS1.Network.Errors.Proto> e = null)
                => throw new System.NotImplementedException();
            public Cysharp.Threading.Tasks.UniTask<FS1.Network.Core.NetworkResponse<FS1.Network.L2C.AuctionRegister>> ReqAuctionRegister(FS1.Cms.EAuctionCategory category, FS1.Cms.ItemNo productNo, FS1.Cms.ItemId itemId, long price, int count, System.Action<FS1.Network.L2C.AuctionRegister> s = null, System.Action<FS1.Network.Errors.Proto> e = null)
                => throw new System.NotImplementedException();
            public Cysharp.Threading.Tasks.UniTask<FS1.Network.Core.NetworkResponse<FS1.Network.L2C.AuctionQueryProducts>> ReqAuctionQueryProducts(FS1.Cms.EAuctionCategory category, FS1.Cms.EAuctionSortPolicy sortPolicy, int page, System.Collections.Generic.IReadOnlyList<FS1.Cms.ItemNo> productNos = null, System.Action<FS1.Network.L2C.AuctionQueryProducts> s = null, System.Action<FS1.Network.Errors.Proto> e = null)
                => throw new System.NotImplementedException();
            public Cysharp.Threading.Tasks.UniTask<FS1.Network.Core.NetworkResponse<FS1.Network.L2C.AuctionQuerySalePrices>> ReqAuctionQuerySalePrices(FS1.Cms.EAuctionCategory category, FS1.Cms.ItemNo productNo, System.Action<FS1.Network.L2C.AuctionQuerySalePrices> s = null, System.Action<FS1.Network.Errors.Proto> e = null)
                => throw new System.NotImplementedException();
            public Cysharp.Threading.Tasks.UniTask<FS1.Network.Core.NetworkResponse<FS1.Network.L2C.AuctionBuy>> ReqAuctionBuy(FS1.Cms.AuctionProductId id, System.Action<FS1.Network.L2C.AuctionBuy> s = null, System.Action<FS1.Network.Errors.Proto> e = null)
                => throw new System.NotImplementedException();
            public Cysharp.Threading.Tasks.UniTask<FS1.Network.Core.NetworkResponse<FS1.Network.L2C.AuctionCancel>> ReqAuctionCancel(FS1.Cms.AuctionProductId id, System.Action<FS1.Network.L2C.AuctionCancel> s = null, System.Action<FS1.Network.Errors.Proto> e = null)
                => throw new System.NotImplementedException();
            public Cysharp.Threading.Tasks.UniTask<FS1.Network.Core.NetworkResponse<FS1.Network.L2C.AuctionReceiveProceeds>> ReqAuctionReceiveProceeds(System.Collections.Generic.List<FS1.Cms.AuctionProductId> ids, System.Action<FS1.Network.L2C.AuctionReceiveProceeds> s = null, System.Action<FS1.Network.Errors.Proto> e = null)
                => throw new System.NotImplementedException();
            public Cysharp.Threading.Tasks.UniTask<FS1.Network.Core.NetworkResponse<FS1.Network.L2C.AuctionReregister>> ReqAuctionReregister(FS1.Cms.AuctionProductId id, long price, System.Action<FS1.Network.L2C.AuctionReregister> s = null, System.Action<FS1.Network.Errors.Proto> e = null)
                => throw new System.NotImplementedException();
            public UniTask<NetworkResponse<FleetAssignCrew>> ReqFleetAssignCrew(
                ShipId shipId, List<CrewNo> crewNos,
                Action<FleetAssignCrew> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FleetChangeFleet>> ReqFleetChangeFleet(
                DefaultFleetNo fleetIdx, int formationIdx, ShipId shipId, List<CrewNo> crewNos,
                Action<FleetChangeFleet> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatItem>> ReqCheatItem(
                ItemNo no, long amt, int lv = 0,
                Action<CheatItem> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatNewUniqueItem>> ReqCheatNewUniqueItem(
                ItemNo no, Action<CheatNewUniqueItem> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatDelUniqueItem>> ReqCheatDelUniqueItem(
                ItemId id, Action<CheatDelUniqueItem> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<RegisterChat>> ReqRegisterChat(
                Action<RegisterChat> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<MailStatus>> ReqMailStatus(
                Action<MailStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<TrackStatus>> ReqTrackStatus(
                Action<TrackStatus> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<TrackMainQuestAccept>> ReqTrackMainQuestAccept(
                MainQuestNo mainQuestNo, Action<TrackMainQuestAccept> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<TrackMainQuestReward>> ReqTrackMainQuestReward(
                Action<TrackMainQuestReward> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<TrackMainQuestComplete>> ReqTrackMainQuestComplete(
                MainQuestNo mainQuestNo, Action<TrackMainQuestComplete> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatMainQuestGoTo>> ReqCheatMainQuestGoTo(
                MainQuestNo no, Action<CheatMainQuestGoTo> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<MailRead>> ReqMailRead(
                List<MailId> ids, Action<MailRead> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<MailReceive>> ReqMailReceive(
                MailId id, Action<MailReceive> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<MailReceiveAll>> ReqMailReceiveAll(
                Action<MailReceiveAll> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<MailDelete>> ReqMailDelete(
                List<MailId> ids, Action<MailDelete> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatMail>> ReqCheatMail(
                MailNo cmsId, string title, string body, string attachment,
                int expirationSec, Action<CheatMail> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatMail>> ReqCheatPendingMail(
                MailNo cmsId, string title, string body, string attachment,
                int expirationSec, Action<CheatMail> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<PrologueCompleted>> ReqPrologueCompleted(
                Action<PrologueCompleted> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<ExpandTile>> ReqExpandTile(
                Action<ExpandTile> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<RegisterNickname>> ReqRegisterNickname(
                string nickname, Action<RegisterNickname> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();

            // Guild (길드) — throwing stubs (US-009): these tests do not exercise the guild port.
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildCreate>> ReqGuildCreate(string name, FS1.Cms.EGuildJoinPolicy joinPolicy, int emblemNo, Action<FS1.Network.L2C.GuildCreate> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildJoin>> ReqGuildJoin(FS1.Cms.GuildId guildId, string message, Action<FS1.Network.L2C.GuildJoin> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildApplicants>> ReqGuildApplicants(FS1.Cms.GuildId guildId, Action<FS1.Network.L2C.GuildApplicants> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildNoticesGet>> ReqGuildNoticesGet(Action<FS1.Network.L2C.GuildNoticesGet> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildNoticesMarkRead>> ReqGuildNoticesMarkRead(Action<FS1.Network.L2C.GuildNoticesMarkRead> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildApprove>> ReqGuildApprove(FS1.Cms.GuildId guildId, FS1.Cms.UserId userId, Action<FS1.Network.L2C.GuildApprove> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildReject>> ReqGuildReject(FS1.Cms.GuildId guildId, FS1.Cms.UserId userId, Action<FS1.Network.L2C.GuildReject> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildLeave>> ReqGuildLeave(Action<FS1.Network.L2C.GuildLeave> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildKick>> ReqGuildKick(FS1.Cms.UserId userId, Action<FS1.Network.L2C.GuildKick> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildTransferMaster>> ReqGuildTransferMaster(FS1.Cms.UserId userId, Action<FS1.Network.L2C.GuildTransferMaster> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildAppointVice>> ReqGuildAppointVice(FS1.Cms.UserId userId, Action<FS1.Network.L2C.GuildAppointVice> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildRemoveVice>> ReqGuildRemoveVice(FS1.Cms.UserId userId, Action<FS1.Network.L2C.GuildRemoveVice> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildDisband>> ReqGuildDisband(Action<FS1.Network.L2C.GuildDisband> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildStatus>> ReqGuildStatus(Action<FS1.Network.L2C.GuildStatus> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildMembers>> ReqGuildMembers(FS1.Cms.GuildId guildId, Action<FS1.Network.L2C.GuildMembers> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildSearch>> ReqGuildSearch(string text, Action<FS1.Network.L2C.GuildSearch> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildSetEmblem>> ReqGuildSetEmblem(int emblemNo, Action<FS1.Network.L2C.GuildSetEmblem> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildSetNotice>> ReqGuildSetNotice(string notice, Action<FS1.Network.L2C.GuildSetNotice> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildStorageGet>> ReqGuildStorageGet(Action<FS1.Network.L2C.GuildStorageGet> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildStorageDeposit>> ReqGuildStorageDeposit(FS1.Cms.ItemNo itemNo, long amount, Action<FS1.Network.L2C.GuildStorageDeposit> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuildStorageWithdraw>> ReqGuildStorageWithdraw(FS1.Cms.ItemNo itemNo, long amount, Action<FS1.Network.L2C.GuildStorageWithdraw> s = null, Action<Proto> e = null) => throw new NotImplementedException();
public UniTask<NetworkResponse<FS1.Network.L2C.FriendRecommend>> ReqFriendRecommend(Action<FS1.Network.L2C.FriendRecommend> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.FriendSearch>> ReqFriendSearch(string text, Action<FS1.Network.L2C.FriendSearch> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.FriendList>> ReqFriendList(Action<FS1.Network.L2C.FriendList> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.FriendPresence>> ReqFriendPresence(Action<FS1.Network.L2C.FriendPresence> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.FriendAddRequest>> ReqFriendAddRequest(FS1.Cms.UserId targetUserId, Action<FS1.Network.L2C.FriendAddRequest> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.FriendRespond>> ReqFriendRespond(FS1.Cms.UserId userId, bool accept, Action<FS1.Network.L2C.FriendRespond> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.FriendDelete>> ReqFriendDelete(FS1.Cms.UserId userId, Action<FS1.Network.L2C.FriendDelete> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.FriendVisit>> ReqFriendVisit(FS1.Cms.UserId userId, Action<FS1.Network.L2C.FriendVisit> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.FriendHelpFacility>> ReqFriendHelpFacility(FS1.Cms.UserId friendUserId, FS1.Cms.FacilityId facilityId, Action<FS1.Network.L2C.FriendHelpFacility> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.FriendBlock>> ReqFriendBlock(FS1.Cms.UserId userId, Action<FS1.Network.L2C.FriendBlock> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.FriendUnblock>> ReqFriendUnblock(FS1.Cms.UserId userId, Action<FS1.Network.L2C.FriendUnblock> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuestbookWrite>> ReqGuestbookWrite(FS1.Cms.UserId ownerUserId, string text, Action<FS1.Network.L2C.GuestbookWrite> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuestbookDelete>> ReqGuestbookDelete(FS1.Cms.UserId ownerUserId, FS1.Cms.GuestbookId entryId, Action<FS1.Network.L2C.GuestbookDelete> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.GuestbookList>> ReqGuestbookList(FS1.Cms.UserId ownerUserId, Action<FS1.Network.L2C.GuestbookList> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.ProfileSetImage>> ReqProfileSetImage(FS1.Cms.CrewNo crewNo, Action<FS1.Network.L2C.ProfileSetImage> s = null, Action<Proto> e = null) => throw new NotImplementedException();
            public UniTask<NetworkResponse<FS1.Network.L2C.ProfileSetIntro>> ReqProfileSetIntro(string intro, Action<FS1.Network.L2C.ProfileSetIntro> s = null, Action<Proto> e = null) => throw new NotImplementedException();
        }

        // Minimal IItemStore stub for the TopBar formatting test: only GoodsAmountSum +
        // GetItemAmount + ItemsChanged are read by TopBarViewModel. The rest are inert.
        private sealed class StubItemStore : IItemStore
        {
            public long GoodsSum { get; set; }

            public IReadOnlyList<Item> Items => new List<Item>();
            public IReadOnlyList<ItemNo> DpTransformedItems => new List<ItemNo>();
            public event Action ItemsChanged;
            public bool HasEnoughMaterials(CmsFacilityRow facility) => false;
            public bool HasEnoughMaterials(CmsProductionRow production) => false;
            public long GetItemAmount(ItemNo no) => 0;
            public long GoodsAmountSum => GoodsSum;
            public void Clear() { }

            private void UnusedTouch() => ItemsChanged?.Invoke();
        }

        // Minimal IFacilityStore stub for the TopBar formatting test: only PlacedStorageLevel +
        // the change events are read.
        private sealed class StubFacilityStore : IFacilityStore
        {
            public int? PlacedLevel { get; set; }

            public IReadOnlyList<Facility> Facilities => new List<Facility>();
            public bool IsLoaded => true;
            public int? PlacedStorageLevel => PlacedLevel;
            public FacilityId? PlacedStorageFacilityId => null;
            public bool IsProducing(Facility facility) => false;
            public int CountByNo(FacilityNo no) => 0;
            public event Action Loaded;
            public event Action FacilityUpdated;
            public void Clear() { }

            private void UnusedTouch()
            {
                Loaded?.Invoke();
                FacilityUpdated?.Invoke();
            }
        }
    }
}
#endif
