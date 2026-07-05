#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Backend.Dto;
using FS1.Backend.Local;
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
    // Shipyard localbackend MUTATION tests — exercise LocalShipyardBackend's IShipyardBackend
    // authority (BuildShipAsync / GetShipAsync) against a settable FakeGameClock and a
    // materials-seeded LocalItemModel. The localbackend mirror of go/lobbyd/shipyard_test.go
    // (fleet/buildShip + fleet/getShip route tests). Mirrors RunLocalFleetMutationTests' harness.
    //
    // Each test builds a REAL LocalBackend keyed to a DEDICATED test SteamID (distinct from every
    // other runner's id so the DB files never collide), CreateNewSaveAsync (which seeds the CMS
    // default items — including the default 골드 stack), OPTIONALLY seeds the ship's build materials
    // straight into the items table, loads them into a fresh LocalItemModel via the real item
    // loader, then constructs the real LocalShipyardBackend over that shared items model + a
    // FakeGameClock and drives its public surface.
    //
    // Materials note (go parity): buildShip validates + deducts ALL materials against the shared
    // LocalItemModel / items table (the localbackend has no separate vaults table — Money-typed
    // materials like 골드 also live in `items`), so the seed helper folds shipRow.MaterialItemNos
    // by item_no and UPSERTs each folded total. A fresh account already holds a 골드 stack, so the
    // Goods material (e.g. 목재) is the one that is absent — which is exactly why the
    // materialless-build case rejects InsufficientItem.
    //
    // Part D (users.level shadow) is intentionally NOT covered here: shipyard/getShip advances the
    // shipyard's OWN exp/level (the `shipyards` table, CmsEx.ShipyardLevelFromExp), never the user
    // Exp ITEM, so it never touches LocalUserLevel / the users.level write-only shadow. There is no
    // shipyard code path that crosses a UserLevel threshold, so a Part-D assertion would test
    // nothing about this domain (that shadow is covered by the facility/cheat/mail grant runners).
    //
    // Connection ordering (mirrors the fleet runners): a raw WRITE then an async backend call in
    // the same test requires DrainAndResetPoolAsync() before OpenRaw() (a bare reset mid-write
    // crashes the editor); the SAME backend object is reused — ActiveSaveId survives in memory and
    // backend.Db re-opens lazily after the reset.
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run LocalShipyard Tests".
    public static class RunLocalShipyardTests
    {
        // Distinct from every other runner's TestSteamId so the DB files never collide.
        private const ulong TestSteamId = 6789012345678901UL;
        private const string ResultKey = "FS1.Test.RunLocalShipyardTests.Result";

        // ship_no 1 (바르카) — the primary build fixture, resolved from CMS once per run (materials,
        // ShipyardLevelLimit, ShipyardExp, ShipbuildingTimeSec). Mirrors shipyard_test.go's
        // cms.Ship[FShipNo(1)].
        private static CmsShipRow ship1Row;

        [MenuItem("FS1/Test/Run LocalShipyard Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== LocalShipyard 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            // CreateNewSaveAsync only seeds when CMS is initialized; the material/ship rows come
            // from CMS. Initialize once up front (idempotent).
            CmsManager.Initialize();
            ship1Row = CmsManager.GetShip(1);

            PlayerPrefs.DeleteKey(ResultKey);

            // ship_no 1 is the go fixture; without it every case is vacuous, so fail loudly rather
            // than silently pass (mirrors shipyard_test.go's t.Skip, but a runner has no skip verb).
            if (ship1Row == null)
            {
                failed++;
                Debug.LogError("✗ ship_no 1 missing in CMS — LocalShipyard tests cannot run");
                Debug.Log("=== LocalShipyard 테스트 완료: 0 passed, 1 failed ===");
                PlayerPrefs.SetString(ResultKey, "0 passed, 1 failed");
                PlayerPrefs.Save();
                return;
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            await Run("buildShip: 재료 시드 후 성공 + building slot/start 영속화 + 음수 ItemDiff",
                TestBuildShipHappy, v => passed += v, e => failed += e);
            await Run("buildShip: 이미 건조 중 -> ShipyardBusy",
                TestBuildShipRejectBusy, v => passed += v, e => failed += e);
            await Run("buildShip: shipyard 레벨 부족 -> ShipyardLevelTooLow (data-driven)",
                TestBuildShipRejectLevelTooLow, v => passed += v, e => failed += e);
            await Run("buildShip: 재료 부족 -> InsufficientItem",
                TestBuildShipRejectInsufficient, v => passed += v, e => failed += e);
            await Run("buildShip: 미존재 ship_no -> InvalidParam",
                TestBuildShipRejectUnknown, v => passed += v, e => failed += e);
            await Run("getShip: 건조 중 아님 -> ShipNotBuilding",
                TestGetShipRejectNotBuilding, v => passed += v, e => failed += e);
            await Run("getShip: 시간 미경과 -> ShipStillBuilding",
                TestGetShipRejectStillBuilding, v => passed += v, e => failed += e);
            await Run("getShip: 시간 경과 후 수령 -> 성공 + ship 발주 + slot 해제 + exp/level 증가",
                TestGetShipHappy, v => passed += v, e => failed += e);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            string summary = $"=== LocalShipyard 테스트 완료: {passed} passed, {failed} failed ===";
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

        // --- Test bodies ---

        // buildShip happy path (shipyard_test.go TestShipyardBuildShip): seed one build's materials,
        // BuildShipAsync(ship_no 1) succeeds; the reply + the Secure* model both stamp the build
        // slot (BuildingShipNo == 1, BuildingStartUnixSec == now), and the reply's ItemDiff (plus
        // the localbackend ItemDiffEvent bridge) carries a strictly-negative delta per material.
        private static async UniTask TestBuildShipHappy()
        {
            const long now = 1000L;
            ShipyardTestContext ctx = await FreshLoadedShipyardAsync(now, seedMaterials: true);

            FleetBuildShip publishedBuild = null;
            ItemDiffEvent publishedDiff = null;
            Action<FleetBuildShip> buildHandler = b => publishedBuild = b;
            Action<ItemDiffEvent> diffHandler = d => publishedDiff = d;
            ctx.Bus.Subscribe(buildHandler);
            ctx.Bus.Subscribe(diffHandler);
            NetworkResponse<FleetBuildShip> resp;
            try
            {
                resp = await ctx.Shipyard.BuildShipAsync((ShipNo)ship1Row.No);
            }
            finally
            {
                ctx.Bus.Unsubscribe(buildHandler);
                ctx.Bus.Unsubscribe(diffHandler);
            }

            if (!resp.IsSuccess)
            {
                throw new Exception($"buildShip rejected: {resp.ErrorData?.Info?.Code}");
            }

            // Reply shipyard slot: building_ship_no == 1, building_start != 0 (== now).
            if ((int)resp.Data.Shipyard.BuildingShipNo != ship1Row.No)
            {
                throw new Exception(
                    $"reply BuildingShipNo={(int)resp.Data.Shipyard.BuildingShipNo}, want {ship1Row.No}");
            }
            if ((long)resp.Data.Shipyard.BuildingStartUnixSec != now)
            {
                throw new Exception(
                    $"reply BuildingStartUnixSec={(long)resp.Data.Shipyard.BuildingStartUnixSec}, want {now}");
            }

            // The Secure* model was mutated post-commit to match.
            if ((int)ctx.Shipyard.Model.BuildingShipNo != ship1Row.No)
            {
                throw new Exception(
                    $"model.BuildingShipNo={(int)ctx.Shipyard.Model.BuildingShipNo}, want {ship1Row.No}");
            }
            if ((long)ctx.Shipyard.Model.BuildingStartUnixSec != now)
            {
                throw new Exception(
                    $"model.BuildingStartUnixSec={(long)ctx.Shipyard.Model.BuildingStartUnixSec}, want {now}");
            }
            if (!ctx.Shipyard.Model.IsBuilding())
            {
                throw new Exception("model.IsBuilding() == false after a successful build");
            }

            // Materials deducted: every folded material carries a strictly-negative delta on both
            // the reply ItemDiff and the ItemDiffEvent (the localbackend bridge that drives ItemStore).
            Dictionary<int, long> folded = FoldMaterials(ship1Row);
            if (publishedBuild == null || publishedBuild.ItemDiff == null)
            {
                throw new Exception("FleetBuildShip / ItemDiff not published");
            }
            if (publishedDiff == null || publishedDiff.Items == null)
            {
                throw new Exception(
                    "ItemDiffEvent not published — inventory would stay stale in localbackend");
            }
            foreach (KeyValuePair<int, long> kv in folded)
            {
                if (!TryFindDelta(publishedBuild.ItemDiff, kv.Key, out long replyDelta) ||
                    replyDelta != -kv.Value)
                {
                    throw new Exception(
                        $"reply ItemDiff material {kv.Key}: got {replyDelta}, want {-kv.Value}");
                }
                if (!TryFindDelta(publishedDiff.Items, kv.Key, out long eventDelta) ||
                    eventDelta != -kv.Value)
                {
                    throw new Exception(
                        $"ItemDiffEvent material {kv.Key}: got {eventDelta}, want {-kv.Value}");
                }
            }
        }

        // A second buildShip while a build is in progress rejects ShipyardBusy (the busy gate runs
        // BEFORE the material check, so no extra materials are needed for the second call).
        private static async UniTask TestBuildShipRejectBusy()
        {
            ShipyardTestContext ctx = await FreshLoadedShipyardAsync(1000L, seedMaterials: true);

            NetworkResponse<FleetBuildShip> setup = await ctx.Shipyard.BuildShipAsync((ShipNo)ship1Row.No);
            if (!setup.IsSuccess)
            {
                throw new Exception($"setup build rejected: {setup.ErrorData?.Info?.Code}");
            }

            NetworkResponse<FleetBuildShip> resp = await ctx.Shipyard.BuildShipAsync((ShipNo)ship1Row.No);
            AssertReject(resp.IsSuccess, resp.ErrorData?.Info?.Code, EErrorCode.ShipyardBusy, "second build");
        }

        // A ship whose ShipyardLevelLimit exceeds the default shipyard level (1) rejects
        // ShipyardLevelTooLow. The level check runs before the material check, so no materials are
        // needed. Data-driven (mirror of shipyard_test.go findLevelGatedShip): if CMS has no such
        // ship, log and pass — the case is vacuous rather than a failure.
        private static async UniTask TestBuildShipRejectLevelTooLow()
        {
            CmsShipRow gated = FindLevelGatedShip();
            if (gated == null)
            {
                Debug.Log("  (skip level-too-low: no ship with ShipyardLevelLimit > 1 in CMS)");
                return;
            }

            ShipyardTestContext ctx = await FreshLoadedShipyardAsync(1000L, seedMaterials: false);
            NetworkResponse<FleetBuildShip> resp = await ctx.Shipyard.BuildShipAsync((ShipNo)gated.No);
            AssertReject(resp.IsSuccess, resp.ErrorData?.Info?.Code, EErrorCode.ShipyardLevelTooLow,
                $"level-gated build (ship {gated.No}, limit {gated.ShipyardLevelLimit})");
        }

        // A fresh account lacks the Goods build material (only a default 골드 stack), so building
        // ship_no 1 short-circuits on the missing material -> InsufficientItem.
        private static async UniTask TestBuildShipRejectInsufficient()
        {
            ShipyardTestContext ctx = await FreshLoadedShipyardAsync(1000L, seedMaterials: false);
            NetworkResponse<FleetBuildShip> resp = await ctx.Shipyard.BuildShipAsync((ShipNo)ship1Row.No);
            AssertReject(resp.IsSuccess, resp.ErrorData?.Info?.Code, EErrorCode.InsufficientItem,
                "materialless build");
        }

        // An unknown ship_no misses the CMS lookup -> InvalidParam (buildShip's unvalidated-arg path).
        private static async UniTask TestBuildShipRejectUnknown()
        {
            ShipyardTestContext ctx = await FreshLoadedShipyardAsync(1000L, seedMaterials: false);
            NetworkResponse<FleetBuildShip> resp = await ctx.Shipyard.BuildShipAsync((ShipNo)99999);
            AssertReject(resp.IsSuccess, resp.ErrorData?.Info?.Code, EErrorCode.InvalidParam, "unknown ship build");
        }

        // getShip with nothing building rejects ShipNotBuilding.
        private static async UniTask TestGetShipRejectNotBuilding()
        {
            ShipyardTestContext ctx = await FreshLoadedShipyardAsync(1000L, seedMaterials: false);
            NetworkResponse<FleetGetShip> resp = await ctx.Shipyard.GetShipAsync();
            AssertReject(resp.IsSuccess, resp.ErrorData?.Info?.Code, EErrorCode.ShipNotBuilding,
                "getShip with nothing building");
        }

        // getShip before the build time elapses rejects ShipStillBuilding. Build at now=1000 with
        // the clock UN-advanced (elapsed 0 < ShipbuildingTimeSec).
        private static async UniTask TestGetShipRejectStillBuilding()
        {
            const long now = 1000L;
            ShipyardTestContext ctx = await FreshLoadedShipyardAsync(now, seedMaterials: true);

            NetworkResponse<FleetBuildShip> setup = await ctx.Shipyard.BuildShipAsync((ShipNo)ship1Row.No);
            if (!setup.IsSuccess)
            {
                throw new Exception($"setup build rejected: {setup.ErrorData?.Info?.Code}");
            }

            // clock unchanged (elapsed = 0 < ShipbuildingTimeSec).
            NetworkResponse<FleetGetShip> resp = await ctx.Shipyard.GetShipAsync();
            AssertReject(resp.IsSuccess, resp.ErrorData?.Info?.Code, EErrorCode.ShipStillBuilding,
                "immediate getShip");
        }

        // getShip after the build time elapses succeeds: a ship mints into the shared fleet model at
        // fleet_idx 0, the build slot frees (BuildingShipNo == 0), and the shipyard exp/level advance
        // by ShipyardExp / ShipyardLevelFromExp. Mirrors shipyard_test.go TestShipyardGetShip's
        // happy collect.
        private static async UniTask TestGetShipHappy()
        {
            const long now = 1000L;
            ShipyardTestContext ctx = await FreshLoadedShipyardAsync(now, seedMaterials: true);

            NetworkResponse<FleetBuildShip> setup = await ctx.Shipyard.BuildShipAsync((ShipNo)ship1Row.No);
            if (!setup.IsSuccess)
            {
                throw new Exception($"setup build rejected: {setup.ErrorData?.Info?.Code}");
            }
            int prevExp = setup.Data.Shipyard.Exp;

            // Advance the clock past ShipbuildingTimeSec so the build reads as finished.
            ctx.Clock.NowSec = now + ship1Row.ShipbuildingTimeSec + 10;

            NetworkResponse<FleetGetShip> resp = await ctx.Shipyard.GetShipAsync();
            if (!resp.IsSuccess)
            {
                throw new Exception($"getShip after elapsed rejected: {resp.ErrorData?.Info?.Code}");
            }

            // (a) The collected ship rides the fleet domain at fleet_idx 0.
            if (resp.Data.Ship == null)
            {
                throw new Exception("FleetGetShip.Ship is null");
            }
            if ((int)resp.Data.Ship.No != ship1Row.No)
            {
                throw new Exception($"collected ship No={(int)resp.Data.Ship.No}, want {ship1Row.No}");
            }
            if (resp.Data.Ship.FleetIdx != 0)
            {
                throw new Exception($"collected ship FleetIdx={resp.Data.Ship.FleetIdx}, want 0");
            }

            // (b) Build slot freed + exp/level advanced (recomputed from CMS so it tracks the data).
            if ((int)resp.Data.Shipyard.BuildingShipNo != 0)
            {
                throw new Exception(
                    $"build slot not freed: BuildingShipNo={(int)resp.Data.Shipyard.BuildingShipNo}, want 0");
            }
            int expectedExp = prevExp + ship1Row.ShipyardExp;
            if (resp.Data.Shipyard.Exp != expectedExp)
            {
                throw new Exception(
                    $"shipyard Exp={resp.Data.Shipyard.Exp}, want {expectedExp} " +
                    $"(prev {prevExp} + ShipyardExp {ship1Row.ShipyardExp})");
            }
            int expectedLevel = CmsEx.ShipyardLevelFromExp(expectedExp);
            if (resp.Data.Shipyard.Level != expectedLevel)
            {
                throw new Exception(
                    $"shipyard Level={resp.Data.Shipyard.Level}, want {expectedLevel} " +
                    $"(ShipyardLevelFromExp({expectedExp}))");
            }

            // (c) The Secure* model matches the reply (slot cleared, exp advanced).
            if ((int)ctx.Shipyard.Model.BuildingShipNo != 0 ||
                (int)ctx.Shipyard.Model.Exp != expectedExp)
            {
                throw new Exception(
                    $"model post-getShip BuildingShipNo={(int)ctx.Shipyard.Model.BuildingShipNo} " +
                    $"Exp={(int)ctx.Shipyard.Model.Exp}, want (0, {expectedExp})");
            }

            // (d) The minted ship is persisted into the ships table at fleet_idx 0.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int count = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM ships WHERE user_id = ? AND ship_no = ? AND fleet_idx = 0",
                    ctx.UserId, ship1Row.No);
                if (count < 1)
                {
                    throw new Exception(
                        $"ships table has no ship_no {ship1Row.No} at fleet_idx 0 after getShip");
                }
            }
        }

        // --- Helpers ---

        // Wraps a fully-loaded shipyard test fixture so a test reaches the mutation surface + the
        // shared models through one object.
        private sealed class ShipyardTestContext
        {
            public LocalBackendImpl Backend { get; }
            public LocalShipyardBackend Shipyard { get; }
            public LocalItemModel ItemModel { get; }
            public LocalFleetModel FleetModel { get; }
            public FakeGameClock Clock { get; }
            public NetworkEventBus Bus { get; }
            public long UserId { get; }

            public ShipyardTestContext(
                LocalBackendImpl backend, LocalShipyardBackend shipyard, LocalItemModel itemModel,
                LocalFleetModel fleetModel, FakeGameClock clock, NetworkEventBus bus, long userId)
            {
                Backend = backend;
                Shipyard = shipyard;
                ItemModel = itemModel;
                FleetModel = fleetModel;
                Clock = clock;
                Bus = bus;
                UserId = userId;
            }
        }

        // Creates a fresh save, optionally seeds ship_no 1's build materials into the items table,
        // loads them into a fresh LocalItemModel via the real item loader, then constructs + loads a
        // real LocalShipyardBackend over that shared items model + a FakeGameClock seeded to `now`.
        private static async UniTask<ShipyardTestContext> FreshLoadedShipyardAsync(
            long now, bool seedMaterials)
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = new LocalBackendImpl();
            var saveBackend = new LocalSaveBackend(
                backend, new GameClock(), new CmsProvider(), NewSaveDb(backend));
            NewSaveResult result =
                await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!result.IsSuccess)
            {
                throw new Exception($"CreateNew IsSuccess=false, Error={result.Error}");
            }
            long userId = result.SaveId.Value.Value;

            if (seedMaterials)
            {
                // Drain first — CreateNew ran fire-and-forget writes (schema + .bak refresh) on the
                // shared async pool, and a bare OpenRaw mid-write crashes the editor.
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    SeedShipMaterials(raw, userId, ship1Row, 1);
                }
            }

            // Load the (possibly seeded) items into a fresh model via the real item loader so
            // HasStack/SpendStack read the seeded materials — the SAME backend is reused (backend.Db
            // re-opens lazily after the preceding reset).
            LocalItemModel itemModel = await LoadItemModel(backend);

            var clock = new FakeGameClock(now);
            var eventBus = new NetworkEventBus();
            var fleetModel = new LocalFleetModel();
            var shipyardModel = new LocalShipyardModel();
            var itemDb = new LocalItemDatabase(backend);
            var shipyardBackend = new LocalShipyardBackend(
                backend, new LocalShipyardDatabase(backend, itemDb), eventBus, clock,
                shipyardModel, itemModel, fleetModel, new CmsProvider());
            await shipyardBackend.LoadAndPublishAsync();

            return new ShipyardTestContext(
                backend, shipyardBackend, itemModel, fleetModel, clock, eventBus, userId);
        }

        // Loads the active save's items into a FRESH LocalItemModel via the real LocalItemBackend
        // load path so a build test hands the SAME instance to the shipyard backend (the cross-domain
        // spend must hit the populated model, mirroring the DI singleton). A throwaway bus captures
        // the load's ItemStatus (the build test doesn't care about it).
        private static async UniTask<LocalItemModel> LoadItemModel(LocalBackendImpl backend)
        {
            var itemModel = new LocalItemModel();
            var loaderBus = new NetworkEventBus();
            var itemBackend = new LocalItemBackend(
                backend, loaderBus, new LocalItemDatabase(backend), itemModel);
            await itemBackend.LoadAndPublishAsync();
            return itemModel;
        }

        // Folds a ship row's parallel material arrays by item_no (a ship may list the same item_no
        // twice), mirroring LocalShipyardBackend's own fold. Amounts <= 0 are ignored.
        private static Dictionary<int, long> FoldMaterials(CmsShipRow shipRow)
        {
            var spends = new Dictionary<int, long>();
            if (shipRow.MaterialItemNos != null && shipRow.MaterialItemAmounts != null)
            {
                int count = Math.Min(shipRow.MaterialItemNos.Count, shipRow.MaterialItemAmounts.Count);
                for (int i = 0; i < count; i++)
                {
                    int itemNo = shipRow.MaterialItemNos[i];
                    long amount = shipRow.MaterialItemAmounts[i];
                    if (amount <= 0)
                    {
                        continue;
                    }
                    spends.TryGetValue(itemNo, out long running);
                    spends[itemNo] = running + amount;
                }
            }
            return spends;
        }

        // Seeds `builds` batches of a ship's folded build materials into the items table (mirror of
        // shipyard_test.go seedShipMaterials — but the localbackend has one `items` table for both
        // Goods and Money materials, so every material routes there).
        private static void SeedShipMaterials(
            SQLite.SQLiteConnection raw, long userId, CmsShipRow shipRow, long builds)
        {
            foreach (KeyValuePair<int, long> kv in FoldMaterials(shipRow))
            {
                SeedMaterial(raw, userId, kv.Key, kv.Value * builds);
            }
        }

        // UPSERTs a material stack by item_no: New Game already seeds Money-typed materials (e.g. 골드
        // item_no 1) as one folded row, so ADD onto it; a Goods material (e.g. 목재) has no seed row,
        // so INSERT a fresh one with a minted item_id (MAX(item_id)+1 per user — the localbackend
        // minter). Keeps ONE row per item_no (the model's by-item_no identity + DeductStack's
        // `WHERE item_no=?` both assume it).
        private static void SeedMaterial(
            SQLite.SQLiteConnection raw, long userId, int itemNo, long amount)
        {
            int updated = raw.Execute(
                "UPDATE items SET amount = amount + ? WHERE user_id = ? AND item_no = ?",
                amount, userId, itemNo);
            if (updated == 0)
            {
                long itemId = raw.ExecuteScalar<long>(
                    "SELECT COALESCE(MAX(item_id), 0) + 1 FROM items WHERE user_id = ?", userId);
                raw.Execute(
                    "INSERT INTO items (user_id, item_id, item_no, amount, lv, average_cost, opt) " +
                    "VALUES (?, ?, ?, ?, ?, ?, ?)",
                    userId, itemId, itemNo, amount, 0, 0, "{}");
            }
        }

        // Finds the signed delta reported for itemNo in an ItemDiff list (false if absent).
        private static bool TryFindDelta(IReadOnlyList<Item> diff, int itemNo, out long delta)
        {
            delta = 0;
            if (diff == null)
            {
                return false;
            }
            foreach (Item it in diff)
            {
                if ((int)it.No == itemNo)
                {
                    delta = (long)it.Amount;
                    return true;
                }
            }
            return false;
        }

        // Returns a ship whose ShipyardLevelLimit exceeds the default shipyard level (1), or null
        // when CMS has none (mirror of shipyard_test.go findLevelGatedShip).
        private static CmsShipRow FindLevelGatedShip()
        {
            foreach (CmsShipRow row in CmsManager.GetAllShipRows())
            {
                if (row != null && row.ShipyardLevelLimit > 1)
                {
                    return row;
                }
            }
            return null;
        }

        private static void AssertReject(
            bool isSuccess, EErrorCode? actual, EErrorCode expected, string label)
        {
            if (isSuccess)
            {
                throw new Exception($"{label}: expected reject {expected}, got success");
            }
            if (actual != expected)
            {
                throw new Exception($"{label}: reject code {actual}, want {expected}");
            }
        }

        // Opens our OWN raw (synchronous) connection to the test DB for white-box row seeding/
        // inspection; the caller must DrainAndResetPoolAsync() first so the file is unlocked.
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

        // Constructs a real LocalSaveDatabase (the Save domain's DB half) over the test LocalBackend,
        // wired with the domain DBs its New-Game seed composite needs — the same nested graph
        // VContainer builds in production.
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
    }
}
#endif
