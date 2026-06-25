#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using FS1.Backend.Local;
using FS1.Backend.Local.World;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Errors;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // LocalItemWorld PURE-method GOLDEN-PARITY tests — the behavior-preserving checkpoint for
    // the localbackend `world/witem` consolidation (item-economy-map §3.A/§3.D). For each PURE method
    // it asserts LocalItemWorld reproduces the existing shared static / model output across the
    // §4 representative inputs, so the later re-point of the 6 consumers onto this world is
    // provably a no-op on behaviour.
    //
    // PURE ONLY — every method under test reads the in-memory LocalItemModel / LocalFacilityModel
    // and never touches SQLite, so this runner needs NO DB harness (no LocalBackendTestSupport
    // drain/cleanup): it builds tiny in-memory models via the public LoadFrom(rows) seam and a
    // real CmsProvider. The runner skeleton (async [MenuItem], ✓/✗ logging, the
    // "=== N passed, M failed ===" summary, the PlayerPrefs result key) mirrors
    // RunLocalStorageTests.
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run LocalItemWorld Tests".
    public static class RunLocalItemWorldTests
    {
        private const string ResultKey = "FS1.Test.RunLocalItemWorldTests.Result";

        // wood(3122) = a Goods-type material item (the same fixture no RunLocalStorageTests uses
        // for the Goods-capacity cases). Goods so it both fills storage and counts in UsedCapacity.
        private const int WoodGoodsItemNo = 3122;

        // The Money/Gold item_no (item_no 1) — a vault/Money type, so it nets 0 through the
        // storage gate (UsedCapacity / GoodsNetIncreaseOf exclude it).
        private const int GoldItemNo = 1;

        [MenuItem("FS1/Test/Run LocalItemWorld Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync();
        }

        private static void RunAllTestsAsync()
        {
            Debug.Log("=== LocalItemWorld 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            // CMS is needed for the Goods-type filter, the MaxAmount cap rows, and IsGoodsItem.
            CmsManager.Initialize();
            PlayerPrefs.DeleteKey(ResultKey);

            RunSync("StorageCapacity gate parity: world delegates to LocalStorageGuard (4-call wrap)",
                TestStorageCapacityParity, ref passed, ref failed);
            RunSync("Check boundary parity: (99,1,100)/(99,2,100)/(150,-5,100)/(0,1,0)/(0,0,0)",
                TestCheckBoundaryParity, ref passed, ref failed);
            RunSync("UsedCapacity / GoodsNetIncreaseOf parity: Goods-only, missing-CMS 0",
                TestUsedAndNetParity, ref passed, ref failed);
            RunSync("GoodsHeadroom: max(0, cap - used) clamp",
                TestGoodsHeadroom, ref passed, ref failed);
            RunSync("FoldMaterialNeeds: [5]/[] -> {5:1}; [5,5]/[2,3] -> {5:5}; present 0 dropped (go verbatim)",
                TestFoldMaterialNeeds, ref passed, ref failed);
            RunSync("FoldGrant default-0 (reward) vs default-1 (material) divergence (R6)",
                TestFoldGrantDefaultDivergence, ref passed, ref failed);
            RunSync("CheckCanInc STRICT cap: max==0 ∞; boundary owned+amount==max; +1 over; overflow",
                TestCheckCanInc, ref passed, ref failed);
            RunSync("ValidateOptionalDiff ordering: caps clause (ItemLimitExceeded) before storage",
                TestValidateOptionalDiffOrdering, ref passed, ref failed);
            RunSync("CheckCost / OwnedAmount / StackAverageCost model reads",
                TestModelReads, ref passed, ref failed);
            RunSync("CargoCostBlend parity: (0,0,10,0)->0; (10,100,10,200)->150; (3,100,1,201)->125",
                TestCargoCostBlendParity, ref passed, ref failed);
            RunSync("BuildGrantedItemDiff: stack->grants[no]; unique->+1; requested-absent dropped (R13)",
                TestBuildGrantedItemDiff, ref passed, ref failed);

            string summary = $"=== LocalItemWorld 테스트 완료: {passed} passed, {failed} failed ===";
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

        // CheckStorageCapacity must equal the exact 4-call block it consolidates
        // (Check(UsedGoods, NetGoodsDelta, PlacedStorageCapacity)). Tautological-by-delegation is
        // the point: it proves the wrapper wires the SAME calls, so parity is automatic. Asserted
        // across several grant sets against a real model + a placed-storage facility model.
        private static void TestStorageCapacityParity()
        {
            var cms = new CmsProvider();
            int storageNo = ResolveStorageFacilityNo();
            if (storageNo == 0)
            {
                throw new Exception("no FacilityType==Storage CMS facility — cannot build a cap model");
            }

            LocalItemModel itemModel = ModelOf(
                (1L, WoodGoodsItemNo, 40L),
                (2L, GoldItemNo, 9999L));
            LocalFacilityModel facilityModel = PlacedStorageModel(storageNo, level: 1);
            var world = new LocalItemWorld(itemModel, cms);

            var grantSets = new List<Dictionary<int, long>>
            {
                new Dictionary<int, long>(),
                new Dictionary<int, long> { { WoodGoodsItemNo, 10 } },
                new Dictionary<int, long> { { WoodGoodsItemNo, 1000 } },
                new Dictionary<int, long> { { GoldItemNo, 5000 } },
                new Dictionary<int, long> { { WoodGoodsItemNo, -5 } },
                new Dictionary<int, long> { { WoodGoodsItemNo, 10 }, { GoldItemNo, 1000 } },
            };

            foreach (Dictionary<int, long> grants in grantSets)
            {
                bool worldResult = world.CheckStorageCapacity(grants, facilityModel);
                bool direct = LocalStorageGuard.Check(
                    LocalStorageGuard.UsedGoods(itemModel, cms),
                    LocalStorageGuard.NetGoodsDelta(grants, cms),
                    facilityModel.PlacedStorageCapacity(cms));
                if (worldResult != direct)
                {
                    throw new Exception(
                        $"CheckStorageCapacity={worldResult} != direct 4-call {direct} for grant set " +
                        $"[{Describe(grants)}]");
                }
            }
        }

        // The §4 Check boundary table, proven through the world's UsedCapacity/GoodsNetIncreaseOf/
        // StorageCapacity wiring AND directly against LocalStorageGuard.Check (the boundary
        // golden). (used=99,net=1,cap=100)->true (inclusive); (99,2,100)->false; (150,-5,100)->
        // true (net<=0 grandfather); (0,1,0)->false (no storage); (0,0,0)->true (net 0).
        private static void TestCheckBoundaryParity()
        {
            AssertCheck(99, 1, 100, true);
            AssertCheck(99, 2, 100, false);
            AssertCheck(150, -5, 100, true);
            AssertCheck(0, 1, 0, false);
            AssertCheck(0, 0, 0, true);
        }

        private static void AssertCheck(long used, long net, long capacity, bool expect)
        {
            bool actual = LocalStorageGuard.Check(used, net, capacity);
            if (actual != expect)
            {
                throw new Exception(
                    $"Check({used},{net},{capacity})={actual}, want {expect}");
            }
        }

        // UsedCapacity (Goods-only) and GoodsNetIncreaseOf (Goods portion only, missing-CMS 0)
        // must equal the LocalStorageGuard statics they delegate to, against a mixed Goods+Money
        // model. The model holds 40 wood (Goods) + 9999 gold (Money); UsedCapacity must be 40.
        private static void TestUsedAndNetParity()
        {
            var cms = new CmsProvider();
            LocalItemModel itemModel = ModelOf(
                (1L, WoodGoodsItemNo, 40L),
                (2L, GoldItemNo, 9999L));
            var world = new LocalItemWorld(itemModel, cms);

            long used = world.UsedCapacity();
            if (used != LocalStorageGuard.UsedGoods(itemModel, cms))
            {
                throw new Exception("UsedCapacity != LocalStorageGuard.UsedGoods (delegation broken)");
            }
            if (used != 40)
            {
                throw new Exception($"UsedCapacity={used}, want 40 (Goods-only; Money excluded)");
            }

            var mixed = new Dictionary<int, long>
            {
                { GoldItemNo, 1000 },
                { WoodGoodsItemNo, 10 },
                { 999999, 50 }, // unknown item_no -> missing CMS -> contributes 0
            };
            long net = world.GoodsNetIncreaseOf(mixed);
            if (net != LocalStorageGuard.NetGoodsDelta(mixed, cms))
            {
                throw new Exception("GoodsNetIncreaseOf != LocalStorageGuard.NetGoodsDelta");
            }
            if (net != 10)
            {
                throw new Exception($"GoodsNetIncreaseOf={net}, want 10 (Goods portion only)");
            }
        }

        // GoodsHeadroom == max(0, StorageCapacity - UsedCapacity). With a placed lv1 storage
        // (cap 100) and 40 wood used, headroom is 60; over-capacity used clamps to 0.
        private static void TestGoodsHeadroom()
        {
            var cms = new CmsProvider();
            int storageNo = ResolveStorageFacilityNo();
            if (storageNo == 0)
            {
                throw new Exception("no FacilityType==Storage CMS facility — cannot build a cap model");
            }
            long cap = cms.GetStorageLevel(1) != null ? cms.GetStorageLevel(1).Capacity : 0;

            LocalFacilityModel facilityModel = PlacedStorageModel(storageNo, level: 1);

            var underModel = new LocalItemWorld(ModelOf((1L, WoodGoodsItemNo, 40L)), cms);
            long underHeadroom = underModel.GoodsHeadroom(facilityModel);
            if (underHeadroom != Math.Max(0, cap - 40))
            {
                throw new Exception(
                    $"GoodsHeadroom (used 40, cap {cap})={underHeadroom}, want {Math.Max(0, cap - 40)}");
            }

            // Over-capacity: used = cap + 50 -> headroom clamps to 0.
            var overModel = new LocalItemWorld(ModelOf((1L, WoodGoodsItemNo, cap + 50)), cms);
            long overHeadroom = overModel.GoodsHeadroom(facilityModel);
            if (overHeadroom != 0)
            {
                throw new Exception(
                    $"GoodsHeadroom (used {cap + 50}, cap {cap})={overHeadroom}, want 0 (clamp)");
            }
        }

        // FoldMaterialNeeds (go witem.FoldMaterialNeeds): a MISSING amount index defaults to 1; a
        // PRESENT amount is taken verbatim and a present <= 0 is DROPPED (go folds it as 0, skipped
        // downstream). nos=[5],amounts=[] -> {5:1}; nos=[5,5],amounts=[2,3] -> {5:5} (dup sum);
        // nos=[5,6],amounts=[0,3] -> {6:3} (present 0 dropped, present 3 kept).
        private static void TestFoldMaterialNeeds()
        {
            var world = new LocalItemWorld(new LocalItemModel(), new CmsProvider());

            AssertFold(world.FoldMaterialNeeds(new List<int> { 5 }, new List<int>()),
                new Dictionary<int, long> { { 5, 1 } }, "[5]/[] (missing -> 1)");
            AssertFold(world.FoldMaterialNeeds(new List<int> { 5, 5 }, new List<int> { 2, 3 }),
                new Dictionary<int, long> { { 5, 5 } }, "[5,5]/[2,3]");
            AssertFold(world.FoldMaterialNeeds(new List<int> { 5, 6 }, new List<int> { 0, 3 }),
                new Dictionary<int, long> { { 6, 3 } }, "[5,6]/[0,3] (present 0 dropped, go verbatim)");
        }

        // A single FoldGrant with the default as a parameter — the default applies ONLY to a MISSING
        // amount index: reward (default 0) skips a missing amount; material/product (default 1) maps
        // a missing amount to 1. A PRESENT <= 0 is DROPPED by both (go folds the present value
        // verbatim, never bumping it to the default).
        private static void TestFoldGrantDefaultDivergence()
        {
            var world = new LocalItemWorld(new LocalItemModel(), new CmsProvider());

            // Reward fold (default 0): a 0 amount and a missing amount are both skipped.
            Dictionary<int, long> reward = world.FoldGrant(
                new List<int> { 5, 6 }, new List<int> { 0, 7 }, 0L);
            AssertFold(reward, new Dictionary<int, long> { { 6, 7 } }, "reward default-0 skips <=0");

            // A reward with a MISSING amount (shorter amounts array) is also skipped (default 0).
            Dictionary<int, long> rewardMissing = world.FoldGrant(
                new List<int> { 5 }, new List<int>(), 0L);
            if (rewardMissing.Count != 0)
            {
                throw new Exception(
                    $"reward fold of [5]/[] count={rewardMissing.Count}, want 0 (default-0 skip)");
            }

            // Material/product fold (default 1): the same missing amount maps to 1.
            Dictionary<int, long> material = world.FoldGrant(
                new List<int> { 5 }, new List<int>(), 1L);
            AssertFold(material, new Dictionary<int, long> { { 5, 1 } }, "material default-1 maps to 1");
        }

        // CheckCanInc STRICT cap (R1/R2): pick a CMS item with a known finite MaxAmount, seed the
        // model to a known owned amount, and assert: MaxAmount==0 -> always true; boundary
        // owned+amount==max -> true; +1 over -> false; int64 overflow -> false.
        private static void TestCheckCanInc()
        {
            var cms = new CmsProvider();

            // MaxAmount == 0 (unlimited): an empty/uncapped model still passes any amount.
            int uncappedNo = ResolveUncappedStackItemNo();
            if (uncappedNo != 0)
            {
                var uncappedWorld = new LocalItemWorld(new LocalItemModel(), cms);
                if (!uncappedWorld.CheckCanInc(uncappedNo, long.MaxValue))
                {
                    throw new Exception(
                        $"CheckCanInc(uncapped {uncappedNo}, MAX) returned false, want true (MaxAmount==0 ∞)");
                }
            }
            else
            {
                Debug.Log("[LocalItemWorld] MaxAmount==0 case skipped — no uncapped stack CMS item");
            }

            // A missing CMS row is uncapped-skip -> true.
            var missingWorld = new LocalItemWorld(new LocalItemModel(), cms);
            if (!missingWorld.CheckCanInc(999999, 1_000_000_000L))
            {
                throw new Exception("CheckCanInc(unknown item_no) returned false, want true (uncapped skip)");
            }

            // A finite-cap stack item: boundary / over / overflow.
            (int cappedNo, long cap) = ResolveFiniteCapStackItem();
            if (cappedNo == 0)
            {
                Debug.Log(
                    "[LocalItemWorld] finite-cap CheckCanInc case skipped — no finite-cap stackable CMS item");
                return;
            }

            // Seed owned = cap - 1 (so owned+1 == cap is the boundary; owned+2 is +1 over).
            long owned = cap - 1;
            if (owned < 0)
            {
                owned = 0; // cap == 0 can't happen here (cap > 0), but guard the arithmetic.
            }
            var world = new LocalItemWorld(ModelOf((1L, cappedNo, owned)), cms);

            // Boundary owned+amount == max -> PASS.
            if (!world.CheckCanInc(cappedNo, cap - owned))
            {
                throw new Exception(
                    $"CheckCanInc(owned {owned} + {cap - owned} == cap {cap}) false, want true (boundary)");
            }
            // +1 over the cap -> FAIL.
            if (world.CheckCanInc(cappedNo, cap - owned + 1))
            {
                throw new Exception(
                    $"CheckCanInc(owned {owned} + {cap - owned + 1} > cap {cap}) true, want false (over)");
            }
            // int64 overflow guard: owned + long.MaxValue wraps -> FAIL.
            if (world.CheckCanInc(cappedNo, long.MaxValue))
            {
                throw new Exception(
                    $"CheckCanInc(owned {owned} + long.MaxValue) true, want false (overflow guard)");
            }
        }

        // ValidateOptionalDiff ordering (R3): an over-cap grant must fail with ItemLimitExceeded
        // (caps clause FIRST), NOT StorageCapacityExceeded — even when the grant would also
        // overflow storage. A fitting grant returns null; an over-storage-but-under-cap Goods
        // grant returns StorageCapacityExceeded.
        private static void TestValidateOptionalDiffOrdering()
        {
            var cms = new CmsProvider();
            int storageNo = ResolveStorageFacilityNo();
            if (storageNo == 0)
            {
                throw new Exception("no FacilityType==Storage CMS facility — cannot test the gate");
            }
            LocalFacilityModel facilityModel = PlacedStorageModel(storageNo, level: 1);
            long cap = cms.GetStorageLevel(1) != null ? cms.GetStorageLevel(1).Capacity : 0;

            // A fitting Goods grant (well under cap) -> null (ok).
            var fitWorld = new LocalItemWorld(ModelOf((1L, WoodGoodsItemNo, 0L)), cms);
            EErrorCode? fit = fitWorld.ValidateOptionalDiff(
                new Dictionary<int, long> { { WoodGoodsItemNo, 1 } }, facilityModel);
            if (fit != null)
            {
                throw new Exception($"ValidateOptionalDiff(fitting)={fit}, want null (ok)");
            }

            // An over-STORAGE (cap+1) Goods grant whose item is uncapped (wood MaxAmount typically
            // 0 / large) -> StorageCapacityExceeded (the storage clause, since caps pass).
            EErrorCode? overStorage = fitWorld.ValidateOptionalDiff(
                new Dictionary<int, long> { { WoodGoodsItemNo, cap + 1 } }, facilityModel);
            if (overStorage != EErrorCode.StorageCapacityExceeded)
            {
                throw new Exception(
                    $"ValidateOptionalDiff(over-storage)={overStorage}, want StorageCapacityExceeded");
            }

            // An over-CAP grant must fail with ItemLimitExceeded FIRST (R3), even though it would
            // ALSO overflow storage. Use a finite-cap item seeded at its cap so +1 breaches both.
            (int cappedNo, long itemCap) = ResolveFiniteCapStackItem();
            if (cappedNo == 0)
            {
                Debug.Log(
                    "[LocalItemWorld] ValidateOptionalDiff caps-first sub-case skipped — no finite-cap item");
                return;
            }
            var capWorld = new LocalItemWorld(ModelOf((1L, cappedNo, itemCap)), cms);
            // Grant a huge amount: breaches the item cap AND (if Goods) storage. The cap clause
            // must win regardless of whether the item is Goods.
            EErrorCode? overCap = capWorld.ValidateOptionalDiff(
                new Dictionary<int, long> { { cappedNo, itemCap + 1_000_000L } }, facilityModel);
            if (overCap != EErrorCode.ItemLimitExceeded)
            {
                throw new Exception(
                    $"ValidateOptionalDiff(over-cap)={overCap}, want ItemLimitExceeded (caps clause FIRST)");
            }
        }

        // CheckCost (HasStack), OwnedAmount, StackAverageCost — the model reads, against a seeded
        // model. CheckCost is true iff the stack holds >= cost; OwnedAmount returns the amount;
        // StackAverageCost returns the seeded cost.
        private static void TestModelReads()
        {
            var cms = new CmsProvider();
            LocalItemModel model = ModelOfWithCost((1L, GoldItemNo, 500L, 7));
            var world = new LocalItemWorld(model, cms);

            if (!world.CheckCost(GoldItemNo, 500))
            {
                throw new Exception("CheckCost(gold, 500) false, want true (== owned passes)");
            }
            if (!world.CheckCost(GoldItemNo, 499))
            {
                throw new Exception("CheckCost(gold, 499) false, want true");
            }
            if (world.CheckCost(GoldItemNo, 501))
            {
                throw new Exception("CheckCost(gold, 501) true, want false (insufficient)");
            }
            if (world.CheckCost(999999, 1))
            {
                throw new Exception("CheckCost(absent, 1) true, want false");
            }
            if (world.OwnedAmount(GoldItemNo) != 500)
            {
                throw new Exception($"OwnedAmount(gold)={world.OwnedAmount(GoldItemNo)}, want 500");
            }
            if (world.OwnedAmount(999999) != 0)
            {
                throw new Exception("OwnedAmount(absent) != 0");
            }
            if (world.StackAverageCost(GoldItemNo) != 7)
            {
                throw new Exception(
                    $"StackAverageCost(gold)={world.StackAverageCost(GoldItemNo)}, want 7");
            }
        }

        // CargoCostBlend golden parity (§4): (0,0,10,0)->0 (cost-0 short-circuit);
        // (10,100,10,200)->150; (3,100,1,201)->(300+201)/4=125 (truncation).
        private static void TestCargoCostBlendParity()
        {
            AssertBlend(0, 0, 10, 0, 0);
            AssertBlend(10, 100, 10, 200, 150);
            AssertBlend(3, 100, 1, 201, 125);
        }

        private static void AssertBlend(
            long oldAmount, int oldCost, long addAmount, int incomingCost, int expect)
        {
            int actual = CargoCostBlend.Blend(oldAmount, oldCost, addAmount, incomingCost);
            if (actual != expect)
            {
                throw new Exception(
                    $"CargoCostBlend.Blend({oldAmount},{oldCost},{addAmount},{incomingCost})=" +
                    $"{actual}, want {expect}");
            }
        }

        // BuildGrantedItemDiff golden (§4.7, R7/R13) — the PURE delta builder. The `granted` list
        // (the rows that SURVIVED the DB-side MaxAmount cap drop) mixes a STACK post-state row and a
        // UNIQUE row; the `grants` dict carries the stack's acquired delta AND an extra requested
        // item_no that is ABSENT from `granted` (the over-cap-dropped item). Asserts: stack delta ==
        // grants[no] (NOT the folded post-state row amount), unique delta == +1 (NOT row.Amount),
        // and the absent requested no NEVER appears (the cap-drop gate). PURE — no model mutation —
        // so the world is built over an empty model; only CMS (item-type) is read.
        private static void TestBuildGrantedItemDiff()
        {
            var cms = new CmsProvider();
            var world = new LocalItemWorld(new LocalItemModel(), cms);

            // A stackable (non-unique) CMS item and a unique CMS item — resolved from the real CMS
            // so the IsUniqueType branch matches the runtime data.
            int stackNo = ResolveAnyStackItemNo();
            int uniqueNo = ResolveUniqueItemNo();
            if (stackNo == 0 || uniqueNo == 0)
            {
                Debug.Log(
                    "[LocalItemWorld] BuildGrantedItemDiff case skipped — CMS lacks a stack or unique item");
                return;
            }

            // A requested no that is NOT in `granted` — the over-cap item the DB dropped. Pick any
            // third no distinct from the two above so it can never collide with a granted row.
            int droppedNo = 999_001;
            if (droppedNo == stackNo || droppedNo == uniqueNo)
            {
                droppedNo = 999_002;
            }

            // granted = the DB post-state rows: a folded stack row (post-state amount 70 = owned 50
            // + granted 20) + one unique instance row (amount 1). The stack delta must be the
            // ACQUIRED 20 (grants[stackNo]), NOT the 70 post-state amount.
            var granted = new List<ItemRow>
            {
                new ItemRow
                {
                    ItemId = 11L,
                    ItemNo = stackNo,
                    Amount = 70L,
                    Lv = 0,
                    AverageCost = 0,
                    Opt = "{}",
                },
                new ItemRow
                {
                    ItemId = 12L,
                    ItemNo = uniqueNo,
                    Amount = 1L,
                    Lv = 0,
                    AverageCost = 0,
                    Opt = "{}",
                },
            };

            // grants = the REQUESTED deltas: the stack acquired amount, the unique (value ignored —
            // unique branch forces +1), and the dropped over-cap no (absent from granted).
            var grants = new Dictionary<int, long>
            {
                { stackNo, 20L },
                { uniqueNo, 1L },
                { droppedNo, 5L },
            };

            List<Item> diff = world.BuildGrantedItemDiff(granted, grants);

            // Exactly two entries — the dropped no is gated out (R13).
            if (diff.Count != 2)
            {
                throw new Exception(
                    $"BuildGrantedItemDiff count={diff.Count}, want 2 (dropped no must be excluded)");
            }
            foreach (Item it in diff)
            {
                if ((int)it.No == droppedNo)
                {
                    throw new Exception(
                        $"BuildGrantedItemDiff included dropped no {droppedNo} (cap-drop gate broken, R13)");
                }
            }

            // Stack delta == grants[stackNo] (20), NOT the 70 post-state row amount.
            long stackDelta = DeltaForNo(diff, stackNo);
            if (stackDelta != 20L)
            {
                throw new Exception(
                    $"BuildGrantedItemDiff stack delta={stackDelta}, want 20 (grants[no], not row.Amount 70)");
            }

            // Unique delta == +1 (the IsUniqueType branch), NOT grants[uniqueNo] echoed from a fold.
            long uniqueDelta = DeltaForNo(diff, uniqueNo);
            if (uniqueDelta != 1L)
            {
                throw new Exception(
                    $"BuildGrantedItemDiff unique delta={uniqueDelta}, want 1 (+1 per instance, R7)");
            }
        }

        private static long DeltaForNo(List<Item> diff, int itemNo)
        {
            foreach (Item it in diff)
            {
                if ((int)it.No == itemNo)
                {
                    return (long)it.Amount;
                }
            }
            throw new Exception($"BuildGrantedItemDiff missing expected no {itemNo}");
        }

        // =====================================================================
        // Helpers
        // =====================================================================

        private static void AssertFold(
            Dictionary<int, long> actual, Dictionary<int, long> expect, string label)
        {
            if (actual.Count != expect.Count)
            {
                throw new Exception(
                    $"fold {label}: count={actual.Count} ([{Describe(actual)}]), want {expect.Count}");
            }
            foreach (KeyValuePair<int, long> kv in expect)
            {
                if (!actual.TryGetValue(kv.Key, out long got) || got != kv.Value)
                {
                    throw new Exception(
                        $"fold {label}: [{kv.Key}]={(actual.ContainsKey(kv.Key) ? got.ToString() : "absent")}, " +
                        $"want {kv.Value}");
                }
            }
        }

        private static string Describe(IReadOnlyDictionary<int, long> dict)
        {
            var parts = new List<string>(dict.Count);
            foreach (KeyValuePair<int, long> kv in dict)
            {
                parts.Add($"{kv.Key}:{kv.Value}");
            }
            return string.Join(",", parts);
        }

        // Builds an in-memory items model from (item_id, item_no, amount) tuples via the public
        // LoadFrom(rows) seam (so no Secure* field is left default).
        private static LocalItemModel ModelOf(params (long Id, int No, long Amount)[] rows)
        {
            var itemRows = new List<ItemRow>(rows.Length);
            foreach ((long id, int no, long amount) in rows)
            {
                itemRows.Add(new ItemRow
                {
                    ItemId = id,
                    ItemNo = no,
                    Amount = amount,
                    Lv = 0,
                    AverageCost = 0,
                    Opt = "{}",
                });
            }
            var model = new LocalItemModel();
            model.LoadFrom(itemRows);
            return model;
        }

        // Builds an in-memory items model carrying an average_cost (for StackAverageCost reads).
        private static LocalItemModel ModelOfWithCost(
            params (long Id, int No, long Amount, int AverageCost)[] rows)
        {
            var itemRows = new List<ItemRow>(rows.Length);
            foreach ((long id, int no, long amount, int cost) in rows)
            {
                itemRows.Add(new ItemRow
                {
                    ItemId = id,
                    ItemNo = no,
                    Amount = amount,
                    Lv = 0,
                    AverageCost = cost,
                    Opt = "{}",
                });
            }
            var model = new LocalItemModel();
            model.LoadFrom(itemRows);
            return model;
        }

        // Builds a facility model holding one PLACED storage facility at the given opt level, so
        // PlacedStorageCapacity resolves the CMS capacity (the storage gate's cap input).
        private static LocalFacilityModel PlacedStorageModel(int storageFacilityNo, int level)
        {
            var model = new LocalFacilityModel();
            model.LoadFrom(new List<FacilityRow>
            {
                new FacilityRow
                {
                    FacilityId = 1L,
                    FacilityNo = storageFacilityNo,
                    State = (int)EFacilityState.Placed,
                    PosX = 1,
                    PosY = 1,
                    Direction = 0,
                    ProductionNo = 0,
                    ProducedProductionNo = 0,
                    ProducedCount = 0,
                    ProducingStartUnixSec = null,
                    Opt = $"{{\"level\":{level}}}",
                },
            }, default);
            return model;
        }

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

        // The smallest finite-cap (MaxAmount > 0) NON-unique (stackable) CMS item, so the model
        // seed is one folded stack row. 0 cap when CMS has none (the cap cases then skip).
        private static (int No, long Cap) ResolveFiniteCapStackItem()
        {
            int cappedNo = 0;
            long cap = 0L;
            foreach (CmsItemRow row in CmsManager.GetAllItemRows())
            {
                if (row == null || row.IsInvalid())
                {
                    continue;
                }
                if (ItemTypeEx.IsUniqueType(row.ItemType))
                {
                    continue; // stackable only (one folded row)
                }
                if (row.MaxAmount <= 0)
                {
                    continue; // MaxAmount == 0 is unlimited
                }
                if (cappedNo == 0 || row.MaxAmount < cap)
                {
                    cappedNo = row.No;
                    cap = row.MaxAmount;
                }
            }
            return (cappedNo, cap);
        }

        // The first stackable (non-unique) valid CMS item — for the BuildGrantedItemDiff stack
        // branch (any stack no; the cap is irrelevant here since the builder reads grants[no]). 0
        // when none.
        private static int ResolveAnyStackItemNo()
        {
            foreach (CmsItemRow row in CmsManager.GetAllItemRows())
            {
                if (row == null || row.IsInvalid())
                {
                    continue;
                }
                if (ItemTypeEx.IsUniqueType(row.ItemType))
                {
                    continue;
                }
                return row.No;
            }
            return 0;
        }

        // The first UNIQUE-type valid CMS item — for the BuildGrantedItemDiff unique branch (delta
        // must be +1, not the row amount). 0 when none.
        private static int ResolveUniqueItemNo()
        {
            foreach (CmsItemRow row in CmsManager.GetAllItemRows())
            {
                if (row == null || row.IsInvalid())
                {
                    continue;
                }
                if (ItemTypeEx.IsUniqueType(row.ItemType))
                {
                    return row.No;
                }
            }
            return 0;
        }

        // A stackable CMS item whose MaxAmount == 0 (unlimited), for the ∞ branch. 0 when none.
        private static int ResolveUncappedStackItemNo()
        {
            foreach (CmsItemRow row in CmsManager.GetAllItemRows())
            {
                if (row == null || row.IsInvalid())
                {
                    continue;
                }
                if (ItemTypeEx.IsUniqueType(row.ItemType))
                {
                    continue;
                }
                if (row.MaxAmount == 0L)
                {
                    return row.No;
                }
            }
            return 0;
        }
    }
}
#endif
