#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Linq;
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
    // Cargo (선창) localbackend tests — functional coverage for LocalCargoBackend, the localbackend
    // authority for fleet cargo moves (the localbackend twin of the go server's
    // route/item/{load,unload}_cargo.go handlers, validated by go/lobbyd/cargo_test.go +
    // item_avgcost_test.go). Before this runner the localbackend cargo path had NO functional
    // coverage — only compile + the DI smoke. These tests exercise the real backend end-to-end:
    // seed itemstore + a docked fleet's cargo via raw SQLite, run LoadCargo/UnloadCargo/
    // UnloadAllCargo, then assert the in-memory models, the persisted DB rows, AND the published
    // L2C events (ItemLoadCargo / ItemUnloadCargo / ItemUnloadAllCargo + the manual ItemDiffEvent
    // bridge — the LOCALBACKEND.md GOTCHA: localbackend publishing bypasses DispatchResponseEffects, so
    // the backend must publish ItemDiffEvent itself).
    //
    // The harness mirrors RunLocalStorageTests / RunLocalFacilityTests exactly (NewSaveAsync /
    // OpenRaw raw-seed/inspect / the LocalBackendTestSupport drain ordering / the shared-model
    // wiring / a DEDICATED test SteamID). Backends + models are built DIRECTLY (not via
    // VContainer) the same way the facility runner builds its subject: the item model is loaded
    // from the DB and stamped with the active save (so the cross-domain freshness guard passes),
    // the fleet model is loaded by a real LocalFleetBackend.LoadAndPublishAsync (which stamps the
    // save id AND parses the seeded cargo JSON), and the facility model is loaded by a real
    // LocalFacilityBackend.LoadAndPublishAsync (so the unload storage gate observes the placed
    // storage's capacity).
    //
    // Three layers:
    //   1. PURE static unit cases (no SQLite, no scene): CargoCostBlend.Blend boundary/guard
    //      parity with the documented go server blend (online↔localbackend parity sanity, test 6).
    //   2. Load cases: happy path (itemstore decremented, cargo slot appears, cost-0 → 0), source
    //      cost propagation (AC#2).
    //   3. Unload cases: happy + blend (the load-bearing localbackend parity proof), slot emptying +
    //      unloadAll, and the full reject-gate matrix.
    //
    // CMS facts (resolved at runtime, never hard-coded): the goods item_no is the first
    // EItemType.Goods CMS row; a non-goods item_no is the first non-Goods CMS row. The fleet's
    // natural key is its fleet_idx (the New-Game seed's single default fleet); a New-Game fleet is
    // DOCKED (pos == target, move_start NULL), so it may load/unload without any extra seeding.
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run LocalCargo Tests".
    public static class RunLocalCargoTests
    {
        // Distinct from every other runner's TestSteamId so the runners never share a DB file.
        // (RunLocalStorageTests uses 9753108642097531; RunLocalFacilityTests/others use their own.)
        private const ulong TestSteamId = 8642097531086420UL;
        private const string ResultKey = "FS1.Test.RunLocalCargoTests.Result";

        // The default-seeded FirstFleet's computed cargo capacity. LocalCargoBackend now derives
        // capacity per-fleet from CMS = Σ member-ship CargoCapacity (no hardcoded 100). The New-Game
        // seed puts exactly ONE ship (ship_no 1, CmsShipRow.CargoCapacity = 100) in the FirstFleet,
        // so its capacity is 100 — the bound this over-capacity reject test fills to. Update this
        // mirror if the CMS ship data (default ship's CargoCapacity) changes.
        private const long FleetCargoMax = 100;

        // Resolved at runtime in RunAllTestsAsync.
        private static int goodsItemNo;      // first EItemType.Goods CMS row — rides cargo.
        private static int nonGoodsItemNo;   // first non-Goods CMS row — the InvalidParam gate.

        [MenuItem("FS1/Test/Run LocalCargo Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== LocalCargo 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            // CMS is needed by every layer (goods resolution, the backend's IsGoods gate).
            CmsManager.Initialize();
            goodsItemNo = ResolveGoodsItemNo();
            nonGoodsItemNo = ResolveNonGoodsItemNo();
            if (goodsItemNo == 0)
            {
                Debug.LogError("✗ no EItemType.Goods CMS item — cannot run cargo tests");
                PlayerPrefs.SetString(ResultKey, "0 passed, 1 failed");
                PlayerPrefs.Save();
                return;
            }

            PlayerPrefs.DeleteKey(ResultKey);

            // --- Layer 1: PURE static unit cases (no SQLite, no scene) ---
            RunSync("(6) Blend parity: 50/70 + cost-0 short-circuit + guards (server formula)",
                TestBlendParity, ref passed, ref failed);

            // --- Layer 2 + 3: real-DB cases ---
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            await Run("(1) Load happy: itemstore↓ + cargo slot appears + cost-0→0 + L2C/ItemDiff",
                TestLoadHappy, v => passed += v, e => failed += e);
            await Run("(2) Load cost propagate (AC#2): slot AverageCost==C, source cost unchanged",
                TestLoadPropagatesSourceCost, v => passed += v, e => failed += e);
            await Run("(3) Unload happy + blend: itemstore A+B, average_cost==blend (DB read-back)",
                TestUnloadHappyBlend, v => passed += v, e => failed += e);
            await Run("(4) Unload empties slot / unloadAll empties hold / empty-hold no-op",
                TestUnloadEmptyingAndUnloadAll, v => passed += v, e => failed += e);
            await Run("(5) Reject gates: param/goods/moving/full/insufficient/storage",
                TestRejectGates, v => passed += v, e => failed += e);
            await Run("(7) UnloadAll partial fill: 84/100 + cargo 58 → 16 moved/42 left; full→reject",
                TestUnloadAllPartialFill, v => passed += v, e => failed += e);
            await Run("(8) Unload GetItem accumulation: synthetic get_item quest advances + TrackDiffEvent",
                TestUnloadAccumulatesGetItem, v => passed += v, e => failed += e);
            await Run("(9) UnloadAll GetItem accumulation: TWO goods → per-item play_track counters advance",
                TestUnloadAllAccumulatesGetItemPerItem, v => passed += v, e => failed += e);
            await Run("(10) UnloadAll partial-fill GetItem: play_track advances by amount MOVED (not full slot)",
                TestUnloadAllPartialFillAccumulatesMovedAmount, v => passed += v, e => failed += e);
            await Run("(11) Load accumulates NOTHING: no TrackDiffEvent (a load is not an acquisition)",
                TestLoadAccumulatesNothing, v => passed += v, e => failed += e);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            string summary = $"=== LocalCargo 테스트 완료: {passed} passed, {failed} failed ===";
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
        // Layer 1 — PURE static unit cases (online↔localbackend parity sanity, test 6)
        // =====================================================================

        // CargoCostBlend.Blend must return the SAME values as the documented go server blend
        //   blended = (oldAmount*oldCost + addAmount*incomingCost) / (oldAmount + addAmount)
        // with the cost-0 short-circuit applied first. A focused pure-static assertion (no DB) for
        // a few cases — proving the localbackend blend == the go server's two compute sites (MergeCargo /
        // finalizeItemActionInc) at the arithmetic level, independent of the DB plumbing.
        private static void TestBlendParity()
        {
            // Blend(100,100,100,0): (100*100 + 100*0)/200 = 50.
            AssertBlend(100, 100, 100, 0, 50);
            // Blend(100,100,100,40): (100*100 + 100*40)/200 = 70.
            AssertBlend(100, 100, 100, 40, 70);
            // cost-0 short-circuit: both costs 0 → 0 (skips the arithmetic; matches a normal grant).
            AssertBlend(50, 0, 50, 0, 0);
            // The unload happy-path case used by test 3 (A=100,B=100,P=40 → 20): blending a cost-0
            // stack of 100 with 100 incoming at cost 40 → (100*0 + 100*40)/200 = 20.
            AssertBlend(100, 0, 100, 40, 20);
            // Truncating integer division (server int32(blended)): (3*0 + 1*40)/4 = 10.
            AssertBlend(3, 0, 1, 40, 10);
            // div-by-zero guard: a 0-amount blend short-circuits to 0 rather than throwing.
            AssertBlend(0, 0, 0, 0, 0);
        }

        private static void AssertBlend(
            long oldAmount, int oldCost, long addAmount, int incomingCost, int expected)
        {
            int got = CargoCostBlend.Blend(oldAmount, oldCost, addAmount, incomingCost);
            if (got != expected)
            {
                throw new Exception(
                    $"Blend({oldAmount},{oldCost},{addAmount},{incomingCost})={got}, want {expected}");
            }
        }

        // =====================================================================
        // Layer 2 — Load cases
        // =====================================================================

        // (1) Load happy: seed an itemstore goods stack (amount, cost 0) on a docked default fleet
        // with no cargo. LoadCargoAsync(count) →
        //   - the itemstore stack's amount is decremented by count (DB read-back),
        //   - a cargo slot for the goods appears holding `count` (the published Fleet DTO Cargos +
        //     the persisted fleets.cargo JSON),
        //   - the new cargo slot's AverageCost is 0 (source cost 0 → blend 0),
        //   - the published L2C ItemLoadCargo carries the updated Fleet + a NEGATIVE consume
        //     ItemDiff, and the matching ItemDiffEvent reflects the same consume.
        private static async UniTask TestLoadHappy()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long startAmount = 30L;
            const int loadCount = 12;

            // Seed the goods stack (cost 0) and an empty cargo on the default fleet.
            int fleetIdx;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                fleetIdx = FirstFleetIdx(raw, userId);
                SetItemAmountCost(raw, userId, goodsItemNo, startAmount, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx, null); // empty hold.
            }

            (CargoCtx ctx, ItemLoadCargo load, ItemDiffEvent diff) =
                await LoadCargoCapturing(backend, fleetIdx, goodsItemNo, loadCount);

            // itemstore decremented by count.
            long remaining = await ItemAmountFromDb(userId, goodsItemNo);
            if (remaining != startAmount - loadCount)
            {
                throw new Exception(
                    $"after load, itemstore amount={remaining}, want {startAmount - loadCount}");
            }

            // A cargo slot for the goods now holds exactly count, AverageCost 0 (source cost 0).
            FleetCargo slot = FindCargo(load.Fleet, goodsItemNo);
            if (slot == null)
            {
                throw new Exception("published Fleet has no cargo slot for the loaded goods");
            }
            if (slot.Amount != loadCount)
            {
                throw new Exception($"cargo slot Amount={slot.Amount}, want {loadCount}");
            }
            if (slot.AverageCost != 0)
            {
                throw new Exception(
                    $"cargo slot AverageCost={slot.AverageCost}, want 0 (source cost 0 → blend 0)");
            }

            // The persisted fleets.cargo column carries the same slot (NULL→JSON after load).
            long persisted = await CargoAmountFromDb(userId, fleetIdx, goodsItemNo);
            if (persisted != loadCount)
            {
                throw new Exception(
                    $"persisted fleets.cargo amount={persisted}, want {loadCount}");
            }

            // The L2C ItemLoadCargo carries a NEGATIVE consume ItemDiff (the localbackend ItemDiff
            // bridge: a spend → negative delta amount matched by Id).
            Item ld = FindItem(load.ItemDiff, goodsItemNo);
            if (ld == null || (long)ld.Amount != -loadCount)
            {
                throw new Exception(
                    $"ItemLoadCargo.ItemDiff for goods amount=" +
                    $"{(ld == null ? "missing" : ((long)ld.Amount).ToString())}, want {-loadCount}");
            }

            // The matching ItemDiffEvent mirrors the consume (the manual localbackend bridge fired).
            if (diff == null)
            {
                throw new Exception("no ItemDiffEvent published for the load consume");
            }
            Item de = FindItem(new List<Item>(diff.Items), goodsItemNo);
            if (de == null || (long)de.Amount != -loadCount)
            {
                throw new Exception(
                    $"ItemDiffEvent for goods amount=" +
                    $"{(de == null ? "missing" : ((long)de.Amount).ToString())}, want {-loadCount}");
            }
        }

        // (2) Load propagates source cost (AC#2): seed the itemstore stack with a NONZERO
        // average_cost C (raw-seed items.average_cost = C). LoadCargoAsync →
        //   - the new cargo slot's AverageCost == C (the load blends the source cost into the slot:
        //     a fresh slot adopts the source unitPrice verbatim), and
        //   - the consumed itemstore stack's REMAINING average_cost == C (UNCHANGED — a load reads
        //     the source cost as the blend source but never rewrites it).
        private static async UniTask TestLoadPropagatesSourceCost()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long startAmount = 50L;
            const int loadCount = 20;
            const int sourceCost = 37; // a distinctive nonzero average_cost.

            int fleetIdx;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                fleetIdx = FirstFleetIdx(raw, userId);
                SetItemAmountCost(raw, userId, goodsItemNo, startAmount, averageCost: sourceCost);
                SetFleetCargo(raw, userId, fleetIdx, null);
            }

            (CargoCtx ctx, ItemLoadCargo load, ItemDiffEvent diff) =
                await LoadCargoCapturing(backend, fleetIdx, goodsItemNo, loadCount);

            // The new cargo slot adopts the source cost C.
            FleetCargo slot = FindCargo(load.Fleet, goodsItemNo);
            if (slot == null || slot.AverageCost != sourceCost)
            {
                throw new Exception(
                    $"cargo slot AverageCost=" +
                    $"{(slot == null ? "missing" : slot.AverageCost.ToString())}, want {sourceCost} (AC#2)");
            }

            // The consumed itemstore stack's remaining average_cost is unchanged (C, read from DB).
            int remainingCost = await ItemAverageCostFromDb(userId, goodsItemNo);
            if (remainingCost != sourceCost)
            {
                throw new Exception(
                    $"source stack average_cost after load={remainingCost}, want {sourceCost} " +
                    "(a load must NOT rewrite the source cost)");
            }
        }

        // =====================================================================
        // Layer 3 — Unload cases
        // =====================================================================

        // (3) Unload happy + blend (the load-bearing localbackend parity test): seed an itemstore stack
        // {amount A, cost 0} AND a cargo slot {amount B, AverageCost P}. UnloadCargoAsync(B) →
        //   - the itemstore amount becomes A+B, and
        //   - items.average_cost == the server blend (A*0 + B*P)/(A+B), read STRAIGHT BACK from the
        //     DB (the ABSOLUTE write). With A=B=50, P=40 the expected blend is 20.
        // This proves CargoCostBlend == the go server blend localbackend, threaded through the real DB.
        //
        // Storage gate: LocalStorageGuard requires a placed storage for any Goods unload — the
        // localbackend mirror of go's ValidateOptionalDiff storage clause (a capacity of 0 blocks ANY
        // net-positive Goods grant). A level-1 storage (capacity 100) is seeded here so the guard
        // passes: used(A=50) + net(B=50) = 100 ≤ capacity(100). BuildCargoBackend calls
        // facilityBackend.LoadAndPublishAsync() which picks up the seeded row and populates
        // PlacedStorageCapacity on the shared facility model the cargo backend reads.
        private static async UniTask TestUnloadHappyBlend()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            // A=50, B=50: used(50)+net(50)=100 == capacity(100) — the inclusive boundary passes.
            // The blend formula (50*0 + 50*40)/100 = 20 is identical to the A=B=100 case.
            const long A = 50L;   // itemstore stack amount, cost 0.
            const int B = 50;     // cargo slot amount.
            const int P = 40;     // cargo slot AverageCost.
            const int expectedBlend = 20; // (50*0 + 50*40)/100 = 20.

            int storageNo = ResolveStorageFacilityNo();
            if (storageNo == 0)
            {
                throw new Exception("no FacilityType==Storage CMS row — cannot run unload blend test");
            }

            int fleetIdx;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                fleetIdx = FirstFleetIdx(raw, userId);
                // Seed a placed level-1 storage (capacity 100) so the storage gate passes.
                SeedFacilityOpt(raw, userId, 991L, storageNo, state: 1,
                    posX: 3, posY: 3, opt: "{\"level\":1}");
                SetItemAmountCost(raw, userId, goodsItemNo, A, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx, CargoJson(goodsItemNo, B, P));
            }

            (CargoCtx ctx, ItemUnloadCargo unload, ItemDiffEvent diff) =
                await UnloadCargoCapturing(backend, fleetIdx, goodsItemNo, B);

            // itemstore amount becomes A + B.
            long amount = await ItemAmountFromDb(userId, goodsItemNo);
            if (amount != A + B)
            {
                throw new Exception($"after unload itemstore amount={amount}, want {A + B}");
            }

            // items.average_cost == the blend, read straight back from the DB (the absolute write).
            int cost = await ItemAverageCostFromDb(userId, goodsItemNo);
            if (cost != expectedBlend)
            {
                throw new Exception(
                    $"after unload items.average_cost={cost}, want {expectedBlend} " +
                    "(the localbackend CargoCostBlend must equal the server blend)");
            }

            // The published grant ItemDiff carries the POST-STATE amount (A+B) for the goods (the
            // localbackend grant bridge upserts to post-state by Id).
            Item gd = FindItem(unload.ItemDiff, goodsItemNo);
            if (gd == null || (long)gd.Amount != A + B)
            {
                throw new Exception(
                    $"ItemUnloadCargo.ItemDiff post-state amount=" +
                    $"{(gd == null ? "missing" : ((long)gd.Amount).ToString())}, want {A + B}");
            }
            if (diff == null)
            {
                throw new Exception("no ItemDiffEvent published for the unload grant");
            }

            // The cargo slot is gone (the full B unloaded → slot dropped).
            if (FindCargo(unload.Fleet, goodsItemNo) != null)
            {
                throw new Exception("cargo slot still present after unloading the full amount");
            }
        }

        // (4) Unload empties slot / unloadAll empties hold / already-empty hold no-op:
        //   - UnloadCargoAsync over the full slot drops the slot (cargo NULL/empty in DB + DTO);
        //   - two seeded cargo slots → UnloadAllCargoAsync grants BOTH into the itemstore and
        //     empties the hold (DB cargo NULL);
        //   - UnloadAllCargoAsync on an already-empty hold is an idempotent no-op success.
        //
        // Storage gate: all unload sub-cases that actually grant goods require a placed storage —
        // exactly like test 3. A level-1 storage (capacity 100) is seeded in each sub-case that
        // unloads goods (the empty-hold no-op never reaches the gate so it needs no storage).
        private static async UniTask TestUnloadEmptyingAndUnloadAll()
        {
            int storageNo = ResolveStorageFacilityNo();
            if (storageNo == 0)
            {
                throw new Exception(
                    "no FacilityType==Storage CMS row — cannot run unload emptying test");
            }

            // --- single-slot unload empties the slot (cargo column → NULL) ---
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
                (LocalBackendImpl backend, long userId) = await NewSaveAsync();
                int fleetIdx;
                const int B = 8;
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    fleetIdx = FirstFleetIdx(raw, userId);
                    // Placed level-1 storage (capacity 100); used=0, net=B=8 → passes.
                    SeedFacilityOpt(raw, userId, 992L, storageNo, state: 1,
                        posX: 3, posY: 3, opt: "{\"level\":1}");
                    SetItemAmountCost(raw, userId, goodsItemNo, 0, averageCost: 0);
                    SetFleetCargo(raw, userId, fleetIdx, CargoJson(goodsItemNo, B, 0));
                }
                (CargoCtx ctx, ItemUnloadCargo unload, ItemDiffEvent diff) =
                    await UnloadCargoCapturing(backend, fleetIdx, goodsItemNo, B);
                if (FindCargo(unload.Fleet, goodsItemNo) != null)
                {
                    throw new Exception("slot still present in DTO after full unload");
                }
                string cargo = await CargoColumnFromDb(userId, fleetIdx);
                if (!IsEmptyCargo(cargo))
                {
                    throw new Exception($"fleets.cargo='{cargo}' after full unload, want NULL/empty");
                }
            }

            // --- unloadAll grants two slots and empties the hold ---
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
                (LocalBackendImpl backend, long userId) = await NewSaveAsync();

                // A second goods item for the second slot; skip the multi-slot half if CMS has
                // only one goods type (still prove the empty-hold no-op below).
                int secondGoodsNo = ResolveSecondGoodsItemNo(goodsItemNo);

                int fleetIdx;
                const int amt1 = 7;
                const int amt2 = 9;
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    fleetIdx = FirstFleetIdx(raw, userId);
                    // Placed level-1 storage (capacity 100); used=0, net=amt1+amt2=16 → passes.
                    SeedFacilityOpt(raw, userId, 993L, storageNo, state: 1,
                        posX: 4, posY: 4, opt: "{\"level\":1}");
                    SetItemAmountCost(raw, userId, goodsItemNo, 0, averageCost: 0);
                    if (secondGoodsNo != 0)
                    {
                        SetItemAmountCost(raw, userId, secondGoodsNo, 0, averageCost: 0);
                        SetFleetCargo(raw, userId, fleetIdx,
                            CargoJsonMulti((goodsItemNo, amt1, 0), (secondGoodsNo, amt2, 0)));
                    }
                    else
                    {
                        SetFleetCargo(raw, userId, fleetIdx, CargoJson(goodsItemNo, amt1, 0));
                    }
                }

                (CargoCtx ctx, ItemUnloadAllCargo all, ItemDiffEvent diff) =
                    await UnloadAllCargoCapturing(backend, fleetIdx);
                if (all.Fleet == null)
                {
                    throw new Exception("unloadAll published no Fleet");
                }

                // Both grants landed in the itemstore.
                long got1 = await ItemAmountFromDb(userId, goodsItemNo);
                if (got1 != amt1)
                {
                    throw new Exception($"unloadAll: goods1 amount={got1}, want {amt1}");
                }
                if (secondGoodsNo != 0)
                {
                    long got2 = await ItemAmountFromDb(userId, secondGoodsNo);
                    if (got2 != amt2)
                    {
                        throw new Exception($"unloadAll: goods2 amount={got2}, want {amt2}");
                    }
                }

                // The hold is emptied (cargo column NULL/empty + the DTO carries no slots).
                string cargo = await CargoColumnFromDb(userId, fleetIdx);
                if (!IsEmptyCargo(cargo))
                {
                    throw new Exception($"fleets.cargo='{cargo}' after unloadAll, want NULL/empty");
                }
                if (all.Fleet.Cargos != null && all.Fleet.Cargos.Count != 0)
                {
                    throw new Exception(
                        $"unloadAll Fleet still has {all.Fleet.Cargos.Count} cargo slots, want 0");
                }
            }

            // --- already-empty hold → idempotent no-op success ---
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
                (LocalBackendImpl backend, long userId) = await NewSaveAsync();
                int fleetIdx;
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    fleetIdx = FirstFleetIdx(raw, userId);
                    SetFleetCargo(raw, userId, fleetIdx, null); // empty hold.
                }
                CargoCtx ctx = await BuildCargoBackend(backend);
                NetworkResponse<ItemUnloadAllCargo> resp =
                    await ctx.Cargo.UnloadAllCargoAsync((DefaultFleetNo)fleetIdx);
                if (!resp.IsSuccess)
                {
                    throw new Exception(
                        $"unloadAll on an empty hold rejected, Code={CodeOfUnloadAll(resp)} " +
                        "(want idempotent no-op success)");
                }
            }
        }

        // (7) UnloadAll partial fill — "전량 하역" fills the warehouse only up to its remaining
        // capacity instead of rejecting the whole batch on overflow (the server parity change):
        //   - warehouse 84/100 with 58 in cargo → exactly 16 move (the headroom), itemstore → 100,
        //     42 left in the hold;
        //   - a full warehouse (used == capacity, zero headroom) admits nothing → reject
        //     StorageCapacityExceeded with the cargo left untouched (no partial write).
        private static async UniTask TestUnloadAllPartialFill()
        {
            int storageNo = ResolveStorageFacilityNo();
            if (storageNo == 0)
            {
                throw new Exception(
                    "no FacilityType==Storage CMS row — cannot run unloadAll partial-fill test");
            }
            long capacity = new CmsProvider().GetStorageLevel(1).Capacity; // 100

            // --- 84/100 + cargo 58 → 16 moved, 42 left ---
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
                (LocalBackendImpl backend, long userId) = await NewSaveAsync();
                int fleetIdx;
                const int cargoAmt = 58;
                long used = capacity - 16; // 84 → headroom 16.
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    fleetIdx = FirstFleetIdx(raw, userId);
                    SeedFacilityOpt(raw, userId, 994L, storageNo, state: 1,
                        posX: 6, posY: 6, opt: "{\"level\":1}");
                    SetItemAmountCost(raw, userId, goodsItemNo, used, averageCost: 0);
                    SetFleetCargo(raw, userId, fleetIdx, CargoJson(goodsItemNo, cargoAmt, 0));
                }

                (CargoCtx ctx, ItemUnloadAllCargo all, ItemDiffEvent diff) =
                    await UnloadAllCargoCapturing(backend, fleetIdx);

                long itemstore = await ItemAmountFromDb(userId, goodsItemNo);
                if (itemstore != capacity)
                {
                    throw new Exception(
                        $"partial unloadAll itemstore={itemstore}, want {capacity} (84+16)");
                }
                long leftover = await CargoAmountFromDb(userId, fleetIdx, goodsItemNo);
                if (leftover != cargoAmt - 16)
                {
                    throw new Exception(
                        $"partial unloadAll cargo leftover={leftover}, want {cargoAmt - 16}");
                }
                if (all.Fleet?.Cargos == null || all.Fleet.Cargos.Count == 0)
                {
                    throw new Exception("partial unloadAll emptied the hold, want 42 left");
                }
            }

            // --- full warehouse (used == capacity) → reject, cargo untouched ---
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
                (LocalBackendImpl backend, long userId) = await NewSaveAsync();
                int fleetIdx;
                const int cargoAmt = 5;
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    fleetIdx = FirstFleetIdx(raw, userId);
                    SeedFacilityOpt(raw, userId, 995L, storageNo, state: 1,
                        posX: 7, posY: 7, opt: "{\"level\":1}");
                    SetItemAmountCost(raw, userId, goodsItemNo, capacity, averageCost: 0); // 100 == cap.
                    SetFleetCargo(raw, userId, fleetIdx, CargoJson(goodsItemNo, cargoAmt, 0));
                }
                CargoCtx ctx = await BuildCargoBackend(backend);
                NetworkResponse<ItemUnloadAllCargo> resp =
                    await ctx.Cargo.UnloadAllCargoAsync((DefaultFleetNo)fleetIdx);
                if (resp.IsSuccess || CodeOfUnloadAll(resp) != EErrorCode.StorageCapacityExceeded)
                {
                    throw new Exception(
                        $"full-warehouse unloadAll Code={CodeOfUnloadAll(resp)}, " +
                        "want StorageCapacityExceeded");
                }
                long leftover = await CargoAmountFromDb(userId, fleetIdx, goodsItemNo);
                if (leftover != cargoAmt)
                {
                    throw new Exception(
                        $"rejected unloadAll mutated cargo: leftover={leftover}, want {cargoAmt}");
                }
            }
        }

        // (8) Unload GetItem accumulation (the B2 localbackend-parity proof): the go server's unload IS an
        // itemstore acquisition, so it accumulates a GetItem TrackDiff in the SAME tx keyed on the
        // unloaded goods item_no (unload_cargo.go wtrack.AccumulateToDiff). This test fabricates a
        // get_item quest targeting the goods item_no via QuestRowsOverride (CMS has no get_item
        // quest on a goods item, and MainQuest.csv is user-managed — so the fixture is injected at
        // the backend, exactly like RunLocalMailMutationTests does), runs UnloadCargo over a docked
        // fleet's cargo, then asserts: (a) the goods landed in the itemstore (amount A+B), (b) the
        // synthetic quest's accumulated count advanced by the unloaded amount (B) — read both from
        // the published TrackDiffEvent AND the persisted main_quests row (same-tx persistence), and
        // (c) a TrackDiffEvent was published (online/localbackend parity — ApplyAndPublish fired).
        private static async UniTask TestUnloadAccumulatesGetItem()
        {
            int storageNo = ResolveStorageFacilityNo();
            if (storageNo == 0)
            {
                throw new Exception(
                    "no FacilityType==Storage CMS row — cannot run unload GetItem accumulation test");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long A = 5L;   // itemstore goods stack (cost 0).
            const int B = 8;     // cargo slot amount = the amount unloaded = the accumulation delta.

            int fleetIdx;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                fleetIdx = FirstFleetIdx(raw, userId);
                // Placed level-1 storage (capacity 100); used(A=5)+net(B=8)=13 ≤ 100 → passes.
                SeedFacilityOpt(raw, userId, 996L, storageNo, state: 1,
                    posX: 8, posY: 8, opt: "{\"level\":1}");
                SetItemAmountCost(raw, userId, goodsItemNo, A, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx, CargoJson(goodsItemNo, B, 0));
            }

            // Build the cargo backend over the shared graph, then inject the synthetic get_item
            // quest targeting the goods item_no and (re)load the track model so it sees the override.
            // A fresh save is rowless → the model's effective quest is this first override quest,
            // count 0 (the server's lazy default), so the unload of B goods advances it to B.
            CargoCtx ctx = await BuildCargoBackend(backend);
            ctx.Track.QuestRowsOverride = new List<CmsMainQuestRow>
            {
                new CmsMainQuestRow
                {
                    No = 1,
                    TrackingType = ETrackingType.GetItem,
                    ConditionValue1 = goodsItemNo,
                    // A high target so the quest never auto-completes — we only assert progress.
                    QuestCount = 999,
                },
            };
            await ctx.Track.LoadAndPublishAsync();

            // Capture the TrackDiffEvent the unload's ApplyAndPublish emits (online/localbackend parity).
            FS1.Network.TrackDiffEvent capturedTrack = null;
            Action<FS1.Network.TrackDiffEvent> trackHandler = e => capturedTrack = e;
            ctx.Bus.Subscribe(trackHandler);
            NetworkResponse<ItemUnloadCargo> resp;
            try
            {
                resp = await ctx.Cargo.UnloadCargoAsync(
                    (DefaultFleetNo)fleetIdx, (ItemNo)goodsItemNo, B);
            }
            finally
            {
                ctx.Bus.Unsubscribe(trackHandler);
            }
            if (!resp.IsSuccess)
            {
                throw new Exception($"UnloadCargo failed, Code={CodeOfUnload(resp)}");
            }

            // (a) The goods landed in the itemstore (amount A + B).
            long amount = await ItemAmountFromDb(userId, goodsItemNo);
            if (amount != A + B)
            {
                throw new Exception($"after unload itemstore amount={amount}, want {A + B}");
            }

            // (c) A TrackDiffEvent was published, (b) carrying the +B accumulation on the quest.
            if (capturedTrack == null || capturedTrack.TrackDiff?.MainQuest == null)
            {
                throw new Exception(
                    "unload should publish a TrackDiffEvent with a MainQuest accumulation (got none)");
            }
            if (capturedTrack.TrackDiff.MainQuest.Count != B)
            {
                throw new Exception(
                    $"unload should accumulate +{B} on the get_item quest, " +
                    $"TrackDiff count={capturedTrack.TrackDiff.MainQuest.Count}");
            }

            // (b) Same-tx persistence: the main_quests row's count advanced by B in the cargo tx.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                long dbCount = raw.ExecuteScalar<long>(
                    "SELECT count FROM main_quests WHERE user_id = ?", userId);
                if (dbCount != B)
                {
                    throw new Exception(
                        $"main_quests.count after unload={dbCount}, want {B} (same-tx accumulation)");
                }
            }
        }

        // (9) UnloadAll GetItem accumulation — PER-ITEM (the gap case 8 leaves open): case 8 only
        // proves a SINGLE unloadCargo advances the ONE active main_quest. UnloadAll moves the whole
        // hold (multiple goods at once), and the server accumulates a GetItem TrackDiff per moved
        // slot, keyed on each slot's item_no, sized to the amount actually moved
        // (unload_all_cargo.go: per-slot wtrack.AccumulateToDiff over `move`). The localbackend mirror
        // folds the grants into {item_no: moved} and calls PrepareGetItemAccumulation ONCE
        // (LocalCargoBackend.UnloadAllCargoAsync).
        //
        // ACCUMULATION SURFACE — why play_tracks, not main_quests: main_quests holds exactly ONE
        // active quest row, so it can only count ONE item_no (TrackAccumulator only advances the
        // quest whose ConditionValue1 == that single item_no). To prove BOTH goods accumulate their
        // moved amount, the assertion must target the play_tracks PRE-ACCUMULATION map, which keys a
        // counter per "trackingType:cond1:cond2" for EVERY UsePlayTrack GetItem CMS row (future
        // quests included — TrackAccumulator step 2 / SQLITE_SCHEMA play_tracks). So two synthetic
        // UsePlayTrack GetItem quest rows are injected (one per goods item_no); each goods' moved
        // amount lands in its own play_track key "2:itemNo:0" (GetItem == 2). Asserted from BOTH the
        // published TrackDiffEvent.TrackDiff.PlayTracks AND the persisted play_tracks.data JSON
        // (same-tx accumulation), proving unloadAll accumulates the moved amount for EACH goods.
        private static async UniTask TestUnloadAllAccumulatesGetItemPerItem()
        {
            int storageNo = ResolveStorageFacilityNo();
            if (storageNo == 0)
            {
                throw new Exception(
                    "no FacilityType==Storage CMS row — cannot run unloadAll per-item accumulation test");
            }

            int secondGoodsNo = ResolveSecondGoodsItemNo(goodsItemNo);
            if (secondGoodsNo == 0)
            {
                Debug.Log(
                    "[RunLocalCargoTests] unloadAll per-item accumulation skipped " +
                    "(CMS has only one Goods item — cannot seed two distinct goods slots)");
                return;
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const int amtA = 6;   // goods A slot amount = its expected accumulation delta.
            const int amtB = 11;  // goods B slot amount = its expected accumulation delta.

            int fleetIdx;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                fleetIdx = FirstFleetIdx(raw, userId);
                // Placed level-1 storage (capacity 100); used(0)+net(amtA+amtB=17) ≤ 100 → both fit.
                SeedFacilityOpt(raw, userId, 997L, storageNo, state: 1,
                    posX: 9, posY: 9, opt: "{\"level\":1}");
                SetItemAmountCost(raw, userId, goodsItemNo, 0, averageCost: 0);
                SetItemAmountCost(raw, userId, secondGoodsNo, 0, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx,
                    CargoJsonMulti((goodsItemNo, amtA, 0), (secondGoodsNo, amtB, 0)));
            }

            // Inject TWO synthetic UsePlayTrack GetItem quest rows — one per goods item_no — so each
            // goods accumulates into its OWN play_track key (the only surface that tracks multiple
            // item_nos at once). No=1 is the active main quest; its UsePlayTrack=true keeps the
            // accumulation off main_quests entirely (UsePlayTrack rows never advance the quest count
            // in TrackAccumulator step 1), so the proof is purely per-item play_tracks.
            CargoCtx ctx = await BuildCargoBackend(backend);
            ctx.Track.QuestRowsOverride = new List<CmsMainQuestRow>
            {
                new CmsMainQuestRow
                {
                    No = 1,
                    TrackingType = ETrackingType.GetItem,
                    ConditionValue1 = goodsItemNo,
                    QuestCount = 999,
                    UsePlayTrack = true,
                },
                new CmsMainQuestRow
                {
                    No = 2,
                    TrackingType = ETrackingType.GetItem,
                    ConditionValue1 = secondGoodsNo,
                    QuestCount = 999,
                    UsePlayTrack = true,
                },
            };
            await ctx.Track.LoadAndPublishAsync();

            string keyA = $"2:{goodsItemNo}:0";       // PlayTrackKey(GetItem=2, cond1, cond2=0).
            string keyB = $"2:{secondGoodsNo}:0";

            FS1.Network.TrackDiffEvent capturedTrack = null;
            Action<FS1.Network.TrackDiffEvent> trackHandler = e => capturedTrack = e;
            ctx.Bus.Subscribe(trackHandler);
            NetworkResponse<ItemUnloadAllCargo> resp;
            try
            {
                resp = await ctx.Cargo.UnloadAllCargoAsync((DefaultFleetNo)fleetIdx);
            }
            finally
            {
                ctx.Bus.Unsubscribe(trackHandler);
            }
            if (!resp.IsSuccess)
            {
                throw new Exception($"UnloadAllCargo failed, Code={CodeOfUnloadAll(resp)}");
            }

            // Both goods landed in the itemstore (the move succeeded for each).
            long gotA = await ItemAmountFromDb(userId, goodsItemNo);
            long gotB = await ItemAmountFromDb(userId, secondGoodsNo);
            if (gotA != amtA || gotB != amtB)
            {
                throw new Exception(
                    $"unloadAll itemstore amounts A={gotA}/want {amtA}, B={gotB}/want {amtB}");
            }

            // (a) The published TrackDiffEvent carries BOTH play_track counters at their moved value.
            if (capturedTrack == null || capturedTrack.TrackDiff?.PlayTracks == null)
            {
                throw new Exception(
                    "unloadAll should publish a TrackDiffEvent with PlayTracks accumulation (got none)");
            }
            long evA = PlayTrackValue(capturedTrack.TrackDiff.PlayTracks, keyA);
            long evB = PlayTrackValue(capturedTrack.TrackDiff.PlayTracks, keyB);
            if (evA != amtA || evB != amtB)
            {
                throw new Exception(
                    $"TrackDiffEvent play_track A[{keyA}]={evA}/want {amtA}, " +
                    $"B[{keyB}]={evB}/want {amtB} (each goods accumulates its OWN moved amount)");
            }

            // (b) Same-tx persistence: the play_tracks.data JSON holds both counters at their moved
            // amount (the accumulation committed in the cargo tx, not just the in-memory event).
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                string json = raw.ExecuteScalar<string>(
                    "SELECT data FROM play_tracks WHERE user_id = ?", userId);
                long dbA = PlayTrackFromJson(json, keyA);
                long dbB = PlayTrackFromJson(json, keyB);
                if (dbA != amtA || dbB != amtB)
                {
                    throw new Exception(
                        $"persisted play_tracks A[{keyA}]={dbA}/want {amtA}, " +
                        $"B[{keyB}]={dbB}/want {amtB} (same-tx accumulation)");
                }
            }
        }

        // (10) UnloadAll partial-fill GetItem — the accumulation is sized to the amount ACTUALLY
        // MOVED, not the full cargo slot (the server keys AccumulateToDiff on `move`, not slot.Amount
        // — unload_all_cargo.go). Reuses the 84/100 + cargo 58 → 16 moved partial-fill setup from
        // TestUnloadAllPartialFill: with headroom 16 only 16 of the 58 in the slot move, so the
        // GetItem accumulation must advance by 16 (the moved amount), NOT 58 (the slot). One
        // UsePlayTrack GetItem row on the goods → assert the play_track key "2:goodsNo:0" == 16 from
        // both the TrackDiffEvent and the persisted play_tracks row.
        private static async UniTask TestUnloadAllPartialFillAccumulatesMovedAmount()
        {
            int storageNo = ResolveStorageFacilityNo();
            if (storageNo == 0)
            {
                throw new Exception(
                    "no FacilityType==Storage CMS row — cannot run unloadAll partial-fill accumulation test");
            }
            long capacity = new CmsProvider().GetStorageLevel(1).Capacity; // 100

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const int cargoAmt = 58;
            const int moved = 16;       // headroom = capacity − used = 100 − 84 = 16.
            long used = capacity - moved; // 84.

            int fleetIdx;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                fleetIdx = FirstFleetIdx(raw, userId);
                SeedFacilityOpt(raw, userId, 998L, storageNo, state: 1,
                    posX: 10, posY: 10, opt: "{\"level\":1}");
                SetItemAmountCost(raw, userId, goodsItemNo, used, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx, CargoJson(goodsItemNo, cargoAmt, 0));
            }

            CargoCtx ctx = await BuildCargoBackend(backend);
            ctx.Track.QuestRowsOverride = new List<CmsMainQuestRow>
            {
                new CmsMainQuestRow
                {
                    No = 1,
                    TrackingType = ETrackingType.GetItem,
                    ConditionValue1 = goodsItemNo,
                    QuestCount = 999,
                    UsePlayTrack = true,
                },
            };
            await ctx.Track.LoadAndPublishAsync();

            string key = $"2:{goodsItemNo}:0";

            FS1.Network.TrackDiffEvent capturedTrack = null;
            Action<FS1.Network.TrackDiffEvent> trackHandler = e => capturedTrack = e;
            ctx.Bus.Subscribe(trackHandler);
            NetworkResponse<ItemUnloadAllCargo> resp;
            try
            {
                resp = await ctx.Cargo.UnloadAllCargoAsync((DefaultFleetNo)fleetIdx);
            }
            finally
            {
                ctx.Bus.Unsubscribe(trackHandler);
            }
            if (!resp.IsSuccess)
            {
                throw new Exception($"UnloadAllCargo failed, Code={CodeOfUnloadAll(resp)}");
            }

            // The itemstore filled to capacity (84 + 16 moved) — confirms only 16 of the 58 moved.
            long itemstore = await ItemAmountFromDb(userId, goodsItemNo);
            if (itemstore != capacity)
            {
                throw new Exception(
                    $"partial unloadAll itemstore={itemstore}, want {capacity} (84+16 moved)");
            }

            // (a) The TrackDiffEvent accumulated the MOVED amount (16), not the full slot (58).
            if (capturedTrack == null || capturedTrack.TrackDiff?.PlayTracks == null)
            {
                throw new Exception(
                    "partial unloadAll should publish a TrackDiffEvent with PlayTracks (got none)");
            }
            long ev = PlayTrackValue(capturedTrack.TrackDiff.PlayTracks, key);
            if (ev != moved)
            {
                throw new Exception(
                    $"TrackDiffEvent play_track[{key}]={ev}, want {moved} (the amount MOVED, not {cargoAmt})");
            }

            // (b) Same-tx persistence: play_tracks.data holds 16, not 58.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                string json = raw.ExecuteScalar<string>(
                    "SELECT data FROM play_tracks WHERE user_id = ?", userId);
                long db = PlayTrackFromJson(json, key);
                if (db != moved)
                {
                    throw new Exception(
                        $"persisted play_tracks[{key}]={db}, want {moved} (moved, not {cargoAmt})");
                }
            }
        }

        // (11) Load accumulates NOTHING (negative assertion / server parity): a load moves goods
        // FROM the itemstore INTO the hold — it is NOT an inventory acquisition, so the server does
        // NOT emit any GetItem TrackDiff for it (only unload/unloadAll do — load_cargo.go has no
        // wtrack.AccumulateToDiff call, unlike unload_cargo.go). The localbackend LocalCargoBackend
        // matches: LoadCargoAsync never calls PrepareGetItemAccumulation. Even with a synthetic
        // GetItem quest targeting the loaded goods present, a load must publish NO TrackDiffEvent.
        private static async UniTask TestLoadAccumulatesNothing()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long startAmount = 30L;
            const int loadCount = 12;

            int fleetIdx;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                fleetIdx = FirstFleetIdx(raw, userId);
                SetItemAmountCost(raw, userId, goodsItemNo, startAmount, averageCost: 0);
                SetFleetCargo(raw, userId, fleetIdx, null); // empty hold.
            }

            // A GetItem quest targeting the goods IS injected — so the only thing keeping the load
            // from accumulating is the load path itself (not an absent quest). If a load wrongly
            // accumulated, this quest would catch it.
            CargoCtx ctx = await BuildCargoBackend(backend);
            ctx.Track.QuestRowsOverride = new List<CmsMainQuestRow>
            {
                new CmsMainQuestRow
                {
                    No = 1,
                    TrackingType = ETrackingType.GetItem,
                    ConditionValue1 = goodsItemNo,
                    QuestCount = 999,
                    UsePlayTrack = true,
                },
            };
            await ctx.Track.LoadAndPublishAsync();

            FS1.Network.TrackDiffEvent capturedTrack = null;
            Action<FS1.Network.TrackDiffEvent> trackHandler = e => capturedTrack = e;
            ctx.Bus.Subscribe(trackHandler);
            NetworkResponse<ItemLoadCargo> resp;
            try
            {
                resp = await ctx.Cargo.LoadCargoAsync(
                    (DefaultFleetNo)fleetIdx, (ItemNo)goodsItemNo, loadCount);
            }
            finally
            {
                ctx.Bus.Unsubscribe(trackHandler);
            }
            if (!resp.IsSuccess)
            {
                throw new Exception($"LoadCargo failed, Code={CodeOfLoad(resp)}");
            }

            // No TrackDiffEvent fired — a load is not an acquisition (server parity).
            if (capturedTrack != null)
            {
                throw new Exception(
                    "a load must NOT publish a TrackDiffEvent (a load is not an inventory acquisition)");
            }

            // And nothing was persisted to play_tracks (no row, or the key absent) — the negative
            // assertion at the persistence layer too.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                string json = raw.ExecuteScalar<string>(
                    "SELECT data FROM play_tracks WHERE user_id = ?", userId);
                long db = PlayTrackFromJson(json, $"2:{goodsItemNo}:0");
                if (db != 0)
                {
                    throw new Exception(
                        $"a load wrote play_tracks[2:{goodsItemNo}:0]={db}, want 0 (no accumulation)");
                }
            }
        }

        // (5) Reject gates — each asserts the published NetworkResponse error code (mirroring how
        // RunLocalFacilityTests asserts rejects via NetworkResponse.ErrorData.Info.Code):
        //   - count <= 0 → InvalidParam (load);
        //   - non-goods item → InvalidParam (load);
        //   - moving fleet → PortTooFar (load);
        //   - load over FleetCargoMax(100) → FleetCargoFull;
        //   - load insufficient itemstore → InsufficientItem;
        //   - unload missing/short cargo slot → InsufficientItem;
        //   - unload over warehouse storage capacity → StorageCapacityExceeded (a placed storage
        //     at capacity, like RunLocalStorageTests).
        private static async UniTask TestRejectGates()
        {
            // --- count <= 0 → InvalidParam (load) ---
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
                (LocalBackendImpl backend, long userId) = await NewSaveAsync();
                int fleetIdx;
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    fleetIdx = FirstFleetIdx(raw, userId);
                    SetItemAmountCost(raw, userId, goodsItemNo, 100, averageCost: 0);
                }
                CargoCtx ctx = await BuildCargoBackend(backend);
                NetworkResponse<ItemLoadCargo> resp = await ctx.Cargo.LoadCargoAsync(
                    (DefaultFleetNo)fleetIdx, (ItemNo)goodsItemNo, 0);
                AssertLoadReject(resp, EErrorCode.InvalidParam, "count<=0");
            }

            // --- non-goods item → InvalidParam (load) ---
            if (nonGoodsItemNo != 0)
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
                (LocalBackendImpl backend, long userId) = await NewSaveAsync();
                int fleetIdx;
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    fleetIdx = FirstFleetIdx(raw, userId);
                    // Give the non-goods item plenty so only the goods-type gate is under test.
                    SetItemAmountCost(raw, userId, nonGoodsItemNo, 100, averageCost: 0);
                }
                CargoCtx ctx = await BuildCargoBackend(backend);
                NetworkResponse<ItemLoadCargo> resp = await ctx.Cargo.LoadCargoAsync(
                    (DefaultFleetNo)fleetIdx, (ItemNo)nonGoodsItemNo, 1);
                AssertLoadReject(resp, EErrorCode.InvalidParam, "non-goods item");
            }
            else
            {
                Debug.Log("[RunLocalCargoTests] non-goods reject skipped (CMS has no non-Goods item)");
            }

            // --- moving fleet → PortTooFar (load) ---
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
                (LocalBackendImpl backend, long userId) = await NewSaveAsync();
                int fleetIdx;
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    fleetIdx = FirstFleetIdx(raw, userId);
                    SetItemAmountCost(raw, userId, goodsItemNo, 100, averageCost: 0);
                    // A moving fleet = pos != target AND move_start recorded (IsMoving). Push the
                    // target away and stamp a move-start so LocalFleetModel.IsMoving returns true.
                    MakeFleetMoving(raw, userId, fleetIdx);
                }
                CargoCtx ctx = await BuildCargoBackend(backend);
                NetworkResponse<ItemLoadCargo> resp = await ctx.Cargo.LoadCargoAsync(
                    (DefaultFleetNo)fleetIdx, (ItemNo)goodsItemNo, 1);
                AssertLoadReject(resp, EErrorCode.PortTooFar, "moving fleet");
            }

            // --- load over FleetCargoMax(100) → FleetCargoFull ---
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
                (LocalBackendImpl backend, long userId) = await NewSaveAsync();
                int fleetIdx;
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    fleetIdx = FirstFleetIdx(raw, userId);
                    // Plenty of itemstore so only the cargo cap gates. Pre-fill the cargo to the
                    // max so any positive load overflows (cargoTotal + count > FleetCargoMax).
                    SetItemAmountCost(raw, userId, goodsItemNo, 1000, averageCost: 0);
                    SetFleetCargo(raw, userId, fleetIdx, CargoJson(goodsItemNo, (int)FleetCargoMax, 0));
                }
                CargoCtx ctx = await BuildCargoBackend(backend);
                NetworkResponse<ItemLoadCargo> resp = await ctx.Cargo.LoadCargoAsync(
                    (DefaultFleetNo)fleetIdx, (ItemNo)goodsItemNo, 1);
                AssertLoadReject(resp, EErrorCode.FleetCargoFull, "over FleetCargoMax");
            }

            // --- load insufficient itemstore → InsufficientItem ---
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
                (LocalBackendImpl backend, long userId) = await NewSaveAsync();
                int fleetIdx;
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    fleetIdx = FirstFleetIdx(raw, userId);
                    SetItemAmountCost(raw, userId, goodsItemNo, 3, averageCost: 0); // only 3 held.
                    SetFleetCargo(raw, userId, fleetIdx, null);
                }
                CargoCtx ctx = await BuildCargoBackend(backend);
                NetworkResponse<ItemLoadCargo> resp = await ctx.Cargo.LoadCargoAsync(
                    (DefaultFleetNo)fleetIdx, (ItemNo)goodsItemNo, 10); // wants 10.
                AssertLoadReject(resp, EErrorCode.InsufficientItem, "itemstore short");
            }

            // --- unload missing/short cargo slot → InsufficientItem ---
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
                (LocalBackendImpl backend, long userId) = await NewSaveAsync();
                int fleetIdx;
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    fleetIdx = FirstFleetIdx(raw, userId);
                    // The slot holds only 2, but we unload 5 → short.
                    SetFleetCargo(raw, userId, fleetIdx, CargoJson(goodsItemNo, 2, 0));
                }
                CargoCtx ctx = await BuildCargoBackend(backend);
                NetworkResponse<ItemUnloadCargo> resp = await ctx.Cargo.UnloadCargoAsync(
                    (DefaultFleetNo)fleetIdx, (ItemNo)goodsItemNo, 5);
                AssertUnloadReject(resp, EErrorCode.InsufficientItem, "cargo slot short");
            }

            // --- unload over warehouse storage capacity → StorageCapacityExceeded ---
            {
                int storageNo = ResolveStorageFacilityNo();
                if (storageNo == 0)
                {
                    Debug.Log(
                        "[RunLocalCargoTests] storage-capacity unload reject skipped " +
                        "(no FacilityType==Storage CMS row)");
                }
                else
                {
                    long capacity = new CmsProvider().GetStorageLevel(1).Capacity; // 100
                    await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
                    (LocalBackendImpl backend, long userId) = await NewSaveAsync();
                    int fleetIdx;
                    await LocalBackendTestSupport.DrainAndResetPoolAsync();
                    using (var raw = OpenRaw())
                    {
                        fleetIdx = FirstFleetIdx(raw, userId);
                        // A placed level-1 storage (capacity 100). Fill the itemstore goods to
                        // EXACTLY capacity so any unload grant overflows the warehouse.
                        SeedFacilityOpt(raw, userId, 990L, storageNo, state: 1,
                            posX: 2, posY: 2, opt: "{\"level\":1}");
                        SetItemAmountCost(raw, userId, goodsItemNo, capacity, averageCost: 0);
                        // The cargo holds 1 goods to unload — the +1 grant breaks the 100 cap.
                        SetFleetCargo(raw, userId, fleetIdx, CargoJson(goodsItemNo, 1, 0));
                    }
                    CargoCtx ctx = await BuildCargoBackend(backend);
                    NetworkResponse<ItemUnloadCargo> resp = await ctx.Cargo.UnloadCargoAsync(
                        (DefaultFleetNo)fleetIdx, (ItemNo)goodsItemNo, 1);
                    AssertUnloadReject(resp, EErrorCode.StorageCapacityExceeded, "storage at capacity");
                }
            }
        }

        // =====================================================================
        // Harness — backend construction
        // =====================================================================

        // The shared graph one cargo test runs against: the backend handle, the bus the cargo
        // backend publishes on, and the three shared models (item + fleet + facility) loaded for
        // the active save. Mirrors the storage runner's per-test tuple returns.
        private sealed class CargoCtx
        {
            public LocalCargoBackend Cargo;
            public NetworkEventBus Bus;
            public LocalItemModel ItemModel;
            public LocalFleetModel FleetModel;
            public LocalFacilityModel FacilityModel;

            // The shared Track authority the cargo backend hooks for GetItem accumulation on unload.
            // Exposed so the synthetic-fixture test can inject a QuestRowsOverride targeting the
            // unloaded goods item_no and assert the unload advances it (the localbackend parity proof).
            public LocalTrackBackend Track;
        }

        // A null-safe IWorldTilemapProvider used inside the test harness. LocalFleetBackend
        // calls tilemapProvider.GetAsync() when loading a MOVING fleet (HasMovingEntry()=true —
        // the moving-fleet reject test seeds pos!=target + move_start). WorldTilemapProvider
        // requires a non-null IAssetLoader and would NPE with a null one; this stub returns null
        // (the same value a real provider returns when the Addressable is missing) so
        // LocalFleetBackend.LoadAndPublishAsync degrades gracefully: ToWireDto logs a warning
        // and emits eta=0/wc=0 (the "unreachable shape") rather than throwing. The cargo backend
        // itself never calls the tilemap — it hands null to ToWireDto which short-circuits on
        // stationary fleets and degrades to unreachable-shape on moving ones. The moving-fleet
        // reject test only needs the fleet to be flagged moving in the model, not a real path.
        private sealed class NullTilemapProvider : IWorldTilemapProvider
        {
            public UniTask<WorldTilemapData> GetAsync() =>
                UniTask.FromResult<WorldTilemapData>(null);
        }

        // Builds a LocalCargoBackend over a freshly loaded shared graph — the SAME wiring the
        // facility runner uses to construct its subject, extended with the fleet + cargo deps:
        //   - the item model is loaded from the DB and STAMPED with the active save (so the cargo
        //     freshness guard passes — ModelsFresh reads BOTH the item and fleet stamps);
        //   - the fleet model is loaded by a real LocalFleetBackend.LoadAndPublishAsync, which
        //     stamps the save id AND parses the seeded fleets.cargo JSON into the entry;
        //   - the facility model is loaded by a real LocalFacilityBackend.LoadAndPublishAsync, so
        //     the unload storage gate observes any placed storage's capacity.
        // The cargo backend is then constructed directly with its own LocalCargoDatabase + the
        // three shared models + the same bus.
        private static async UniTask<CargoCtx> BuildCargoBackend(LocalBackendImpl backend)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var bus = new NetworkEventBus();
            var cms = new CmsProvider();
            var itemDb = new LocalItemDatabase(backend);

            // Item model — load + stamp the active save (the cross-domain freshness guard source).
            var itemModel = new LocalItemModel();
            List<ItemRow> itemRows = await itemDb.GetActiveSaveItemRowsAsync();
            itemModel.LoadFrom(itemRows, backend.ActiveSaveId.GetValueOrDefault());

            // Fleet model — loaded (and stamped) by a real LocalFleetBackend so the cargo JSON the
            // tests seeded is parsed onto the entry and the freshness stamp is set. Uses
            // NullTilemapProvider: a moving-fleet test seeds pos!=target+move_start, making
            // HasMovingEntry()=true, which causes LoadAndPublishAsync to call GetAsync(). The
            // real WorldTilemapProvider would NPE with a null IAssetLoader — NullTilemapProvider
            // returns null safely, causing ToWireDto to emit eta=0/wc=0 (the unreachable shape,
            // a warning logged). The cargo backend needs IsMoving to be true on the model, not a
            // real computed path — the reject fires before ToWireDto is ever reached.
            var fleetModel = new LocalFleetModel();
            var crewDb = new LocalCrewDatabase(backend);
            var crewModel = new LocalCrewModel();
            var facilityModel = new LocalFacilityModel();
            var rebuilder = new LocalAssignmentRebuilder(
                backend, crewDb, crewModel, facilityModel, fleetModel, cms);
            var fleetBackend = new LocalFleetBackend(
                backend, new LocalFleetDatabase(backend), bus,
                new NullTilemapProvider(), new GameClock(),
                fleetModel, new LocalTrackModel(), crewModel, crewDb, rebuilder, cms, new LocalFleetWorld(fleetModel, cms, rebuilder), new LocalShipyardModel(), new LocalItemModel());
            await fleetBackend.LoadAndPublishAsync();

            // Facility model — loaded by a real LocalFacilityBackend so the unload storage gate
            // sees any placed storage's PlacedStorageCapacity (the same wiring LoadModels uses).
            var trackModel = new LocalTrackModel();
            var trackDb = new LocalTrackDatabase(backend, itemDb);
            var track = new LocalTrackBackend(backend, bus,
                trackDb, cms,
                trackModel, itemModel, facilityModel, new LocalItemWorld(itemModel, cms),
                new LocalTrackWorld(backend, trackDb, cms, trackModel, itemModel, facilityModel, fleetModel, crewModel, new LocalUserModel()));
            var facilityFleetDb = new LocalFleetDatabase(backend);
            var facilityBackend = new LocalFacilityBackend(
                backend, new LocalFacilityDatabase(backend, itemDb, crewDb, facilityFleetDb), bus, cms,
                itemModel, facilityModel, track,
                crewModel, crewDb, rebuilder, fleetModel, facilityFleetDb, new LocalItemWorld(itemModel, cms), new LocalFleetWorld(fleetModel, cms, rebuilder), new LocalFacilityWorld(rebuilder));
            await facilityBackend.LoadAndPublishAsync();

            var cargo = new LocalCargoBackend(
                backend, new LocalCargoDatabase(backend), bus, cms,
                itemModel, fleetModel, facilityModel, track, new LocalItemWorld(itemModel, cms));

            return new CargoCtx
            {
                Cargo = cargo,
                Bus = bus,
                ItemModel = itemModel,
                FleetModel = fleetModel,
                FacilityModel = facilityModel,
                Track = track,
            };
        }

        // Runs LoadCargoAsync while capturing the published L2C ItemLoadCargo + the ItemDiffEvent
        // (the localbackend bridge) on the cargo backend's bus, asserting the call succeeded.
        private static async UniTask<(CargoCtx, ItemLoadCargo, ItemDiffEvent)> LoadCargoCapturing(
            LocalBackendImpl backend, int fleetIdx, int itemNo, int count)
        {
            CargoCtx ctx = await BuildCargoBackend(backend);
            ItemLoadCargo load = null;
            ItemDiffEvent diff = null;
            Action<ItemLoadCargo> loadHandler = e => load = e;
            Action<ItemDiffEvent> diffHandler = e => diff = e;
            ctx.Bus.Subscribe(loadHandler);
            ctx.Bus.Subscribe(diffHandler);
            NetworkResponse<ItemLoadCargo> resp;
            try
            {
                resp = await ctx.Cargo.LoadCargoAsync((DefaultFleetNo)fleetIdx, (ItemNo)itemNo, count);
            }
            finally
            {
                ctx.Bus.Unsubscribe(loadHandler);
                ctx.Bus.Unsubscribe(diffHandler);
            }
            if (!resp.IsSuccess)
            {
                throw new Exception($"LoadCargo failed, Code={CodeOfLoad(resp)}");
            }
            if (load == null)
            {
                throw new Exception("LoadCargo published no ItemLoadCargo event");
            }
            return (ctx, load, diff);
        }

        private static async UniTask<(CargoCtx, ItemUnloadCargo, ItemDiffEvent)> UnloadCargoCapturing(
            LocalBackendImpl backend, int fleetIdx, int itemNo, int count)
        {
            CargoCtx ctx = await BuildCargoBackend(backend);
            ItemUnloadCargo unload = null;
            ItemDiffEvent diff = null;
            Action<ItemUnloadCargo> unloadHandler = e => unload = e;
            Action<ItemDiffEvent> diffHandler = e => diff = e;
            ctx.Bus.Subscribe(unloadHandler);
            ctx.Bus.Subscribe(diffHandler);
            NetworkResponse<ItemUnloadCargo> resp;
            try
            {
                resp = await ctx.Cargo.UnloadCargoAsync((DefaultFleetNo)fleetIdx, (ItemNo)itemNo, count);
            }
            finally
            {
                ctx.Bus.Unsubscribe(unloadHandler);
                ctx.Bus.Unsubscribe(diffHandler);
            }
            if (!resp.IsSuccess)
            {
                throw new Exception($"UnloadCargo failed, Code={CodeOfUnload(resp)}");
            }
            if (unload == null)
            {
                throw new Exception("UnloadCargo published no ItemUnloadCargo event");
            }
            return (ctx, unload, diff);
        }

        private static async UniTask<(CargoCtx, ItemUnloadAllCargo, ItemDiffEvent)> UnloadAllCargoCapturing(
            LocalBackendImpl backend, int fleetIdx)
        {
            CargoCtx ctx = await BuildCargoBackend(backend);
            ItemUnloadAllCargo all = null;
            ItemDiffEvent diff = null;
            Action<ItemUnloadAllCargo> allHandler = e => all = e;
            Action<ItemDiffEvent> diffHandler = e => diff = e;
            ctx.Bus.Subscribe(allHandler);
            ctx.Bus.Subscribe(diffHandler);
            NetworkResponse<ItemUnloadAllCargo> resp;
            try
            {
                resp = await ctx.Cargo.UnloadAllCargoAsync((DefaultFleetNo)fleetIdx);
            }
            finally
            {
                ctx.Bus.Unsubscribe(allHandler);
                ctx.Bus.Unsubscribe(diffHandler);
            }
            if (!resp.IsSuccess)
            {
                throw new Exception($"UnloadAllCargo failed, Code={CodeOfUnloadAll(resp)}");
            }
            if (all == null)
            {
                throw new Exception("UnloadAllCargo published no ItemUnloadAllCargo event");
            }
            return (ctx, all, diff);
        }

        // =====================================================================
        // Harness — save + raw seed/inspect (mirrors RunLocalStorageTests)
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

        // The first fleet's natural index for this save (the single New-Game default fleet).
        private static int FirstFleetIdx(SQLite.SQLiteConnection raw, long userId)
        {
            return raw.ExecuteScalar<int>(
                "SELECT fleet_idx FROM fleets WHERE user_id = ? ORDER BY fleet_idx LIMIT 1", userId);
        }

        // Sets a stack item's amount AND average_cost to exact values — UPDATE-ing the single
        // seeded row, or INSERT-ing one (with the average_cost column) when the New-Game seed
        // didn't grant the item_no (a fresh goods stack the cargo tests introduce). Keeps one row
        // per item_no (the model's by-item_no identity and the cargo DB's WHERE item_no=? UPDATE
        // both assume one folded row per stack no).
        private static void SetItemAmountCost(
            SQLite.SQLiteConnection raw, long userId, int itemNo, long amount, int averageCost)
        {
            int updated = raw.Execute(
                "UPDATE items SET amount = ?, average_cost = ? WHERE user_id = ? AND item_no = ?",
                amount, averageCost, userId, itemNo);
            if (updated == 0)
            {
                long itemId = 980000L + itemNo;
                raw.Execute(
                    "INSERT INTO items (user_id, item_id, item_no, amount, lv, average_cost, opt) " +
                    "VALUES (?, ?, ?, ?, 0, ?, '{}')",
                    userId, itemId, itemNo, amount, averageCost);
            }
        }

        // Writes a fleet's cargo column verbatim (null binds SQL NULL = empty hold). The cargo
        // JSON shape mirrors the go server manifest the load parses tolerantly (quoted item_no).
        private static void SetFleetCargo(
            SQLite.SQLiteConnection raw, long userId, int fleetIdx, string cargoJson)
        {
            raw.Execute(
                "UPDATE fleets SET cargo = ? WHERE user_id = ? AND fleet_idx = ?",
                cargoJson, userId, fleetIdx);
        }

        // Makes the fleet MOVING (LocalFleetModel.IsMoving == true): pos != target AND a recorded
        // move_start. The New-Game seed leaves pos==target, move_start NULL (docked), so push the
        // target one tile away and stamp a positive move_start (Unix seconds, written verbatim —
        // the localbackend path is seconds despite the move_start_unix_sec column name).
        private static void MakeFleetMoving(SQLite.SQLiteConnection raw, long userId, int fleetIdx)
        {
            raw.Execute(
                "UPDATE fleets SET target_pos_x = pos_x + 5, move_start_unix_sec = 1700000000 " +
                "WHERE user_id = ? AND fleet_idx = ?",
                userId, fleetIdx);
        }

        // Inserts one facility row with an explicit opt JSON (the storage-capacity unload reject
        // needs the placed storage to carry {"level":1}). Mirrors RunLocalStorageTests.SeedFacilityOpt.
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

        // A single-slot cargo manifest JSON (go-style quoted item_no string).
        private static string CargoJson(int itemNo, int amount, int averageCost)
        {
            return $"[{{\"item_no\":\"{itemNo}\",\"amount\":{amount},\"average_cost\":{averageCost}}}]";
        }

        // A multi-slot cargo manifest JSON.
        private static string CargoJsonMulti(params (int ItemNo, int Amount, int Cost)[] slots)
        {
            var parts = new List<string>(slots.Length);
            foreach ((int ItemNo, int Amount, int Cost) s in slots)
            {
                parts.Add(
                    $"{{\"item_no\":\"{s.ItemNo}\",\"amount\":{s.Amount},\"average_cost\":{s.Cost}}}");
            }
            return "[" + string.Join(",", parts) + "]";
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
            List<CargoJson> parsed = Newtonsoft.Json.JsonConvert.DeserializeObject<List<CargoJson>>(cargo);
            if (parsed == null)
            {
                return 0;
            }
            foreach (CargoJson c in parsed)
            {
                if (c.ItemNo == itemNo)
                {
                    return c.Amount;
                }
            }
            return 0;
        }

        private static bool IsEmptyCargo(string cargo)
        {
            return string.IsNullOrEmpty(cargo) || cargo == "null" || cargo == "[]";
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

        // The value of a play_track key in a published TrackDiff.PlayTracks list, or 0 when absent.
        // The key is "trackingType:cond1:cond2" (TrackAccumulator.PlayTrackKey; GetItem == 2).
        private static long PlayTrackValue(List<PlayTrack> playTracks, string key)
        {
            if (playTracks == null)
            {
                return 0;
            }
            foreach (PlayTrack pt in playTracks)
            {
                if (pt.Key == key)
                {
                    return pt.Value;
                }
            }
            return 0;
        }

        // The value of a play_track key in the persisted play_tracks.data JSON object
        // ("{\"2:itemNo:0\": count, ...}"), or 0 when the row/key is absent. Parses the same single
        // JSON column LocalTrackBackend serializes (the full post-accumulation map).
        private static long PlayTrackFromJson(string json, string key)
        {
            if (string.IsNullOrEmpty(json))
            {
                return 0;
            }
            Dictionary<string, long> map =
                Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, long>>(json);
            if (map == null)
            {
                return 0;
            }
            return map.TryGetValue(key, out long v) ? v : 0;
        }

        // --- CMS resolution ---

        // The first EItemType.Goods CMS item — the goods that rides cargo. 0 when none (the suite
        // aborts with a clear error).
        private static int ResolveGoodsItemNo()
        {
            foreach (CmsItemRow row in CmsManager.GetAllItemRows())
            {
                if (row != null && row.ItemType == EItemType.Goods)
                {
                    return row.No;
                }
            }
            return 0;
        }

        // A second DISTINCT Goods item_no (for the unloadAll two-slot case), or 0 when CMS has only
        // one goods type (the multi-slot half is then skipped, single-slot proven instead).
        private static int ResolveSecondGoodsItemNo(int firstGoodsNo)
        {
            foreach (CmsItemRow row in CmsManager.GetAllItemRows())
            {
                if (row != null && row.ItemType == EItemType.Goods && row.No != firstGoodsNo)
                {
                    return row.No;
                }
            }
            return 0;
        }

        // The first NON-Goods CMS item — the InvalidParam goods-type gate. 0 when every CMS item
        // is Goods (the non-goods reject case is then skipped with a log).
        private static int ResolveNonGoodsItemNo()
        {
            foreach (CmsItemRow row in CmsManager.GetAllItemRows())
            {
                if (row != null && row.ItemType != EItemType.Goods)
                {
                    return row.No;
                }
            }
            return 0;
        }

        // The single FacilityType==Storage CMS facility no (the storage-capacity unload reject),
        // or 0 when none exists (the case is then skipped).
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

        // --- Reject-code extractors + assertions ---

        private static EErrorCode CodeOfLoad(NetworkResponse<ItemLoadCargo> resp)
        {
            return ErrCode(resp.ErrorData);
        }

        private static EErrorCode CodeOfUnload(NetworkResponse<ItemUnloadCargo> resp)
        {
            return ErrCode(resp.ErrorData);
        }

        private static EErrorCode CodeOfUnloadAll(NetworkResponse<ItemUnloadAllCargo> resp)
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

        private static void AssertLoadReject(
            NetworkResponse<ItemLoadCargo> resp, EErrorCode want, string label)
        {
            if (resp.IsSuccess)
            {
                throw new Exception($"load reject '{label}' succeeded, want {want}");
            }
            if (CodeOfLoad(resp) != want)
            {
                throw new Exception($"load reject '{label}' Code={CodeOfLoad(resp)}, want {want}");
            }
        }

        private static void AssertUnloadReject(
            NetworkResponse<ItemUnloadCargo> resp, EErrorCode want, string label)
        {
            if (resp.IsSuccess)
            {
                throw new Exception($"unload reject '{label}' succeeded, want {want}");
            }
            if (CodeOfUnload(resp) != want)
            {
                throw new Exception($"unload reject '{label}' Code={CodeOfUnload(resp)}, want {want}");
            }
        }

        // --- Raw connection (white-box seed/inspect) ---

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
    }
}
#endif
