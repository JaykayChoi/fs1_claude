#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Backend.Local;
using FS1.Network;
using FS1.Backend;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;
using UnityEditor;
using UnityEngine;
// `LocalBackend` is both a namespace (FS1.Backend.Local) and a type
// (FS1.Backend.Local.LocalBackend); inside this file the unqualified name binds to
// the namespace, so alias the type to use it unambiguously.
using LocalBackendImpl = FS1.Backend.Local.LocalBackend;
using FS1.Backend.Dto;
using FS1.Models;
using FS1.Network.Clients;

namespace FS1.Editor.Diagnostics
{
    // Facility offline load + Move — verifies (a) the facilities table create and the load
    // path that LocalFacilityBackend publishes as a FacilityStatus event, and (b) the Move
    // mutation authority (the go facility.go handleMove mirror): validate against the
    // in-memory Secure* model -> persist in a tx -> mutate the model -> publish FacilityMove.
    //
    // Subject under test: LocalBackend.EnsureSchemaAsync (facilities table),
    // LocalFacilityBackend.LoadAndPublishAsync (rows -> model -> FacilityStatus publish), and
    // LocalFacilityBackend.MoveAsync (the cheat-defense centerpiece — Layer 2/3). These tests
    // construct a REAL LocalBackend keyed to a DEDICATED test SteamID (distinct from every
    // other runner's id) so they never touch a real player's DB or collide with the
    // item/crew/fleet/mail runners' files.
    //
    // White-box note (assembly boundary): LocalBackend.Db is `internal` to Assembly-CSharp
    // with no [InternalsVisibleTo] for this editor assembly, so raw row writes/reads go
    // through our OWN keyed raw SQLite.SQLiteConnection (OpenRaw, mirroring
    // RunLocalFleetLoadTests). The same boundary hides LocalFacilityModel.TryGetEntry / the
    // model itself, so the Move tests drive everything through the PUBLIC surface:
    // CreateNew -> raw-seed a facility row -> LoadAndPublishAsync (loads + stamps
    // LoadedForSaveId) -> MoveAsync -> assert result/event/raw-DB. The "move-before-load"
    // case is that sequence MINUS the load.
    //
    // CMS: Move needs CMS for the IsMovable gate, so RunAllTestsAsync calls
    // CmsManager.Initialize() first and the Move tests use a real CmsProvider. The load
    // tests still do not touch CMS (the model builds the Facility DTO entirely from row
    // values). FACILITY NO CHOICE: all 267 CMS facilities are IsMovable=1 (there is NO
    // non-movable facility in CMS data), so the "reject not-movable" case seeds a facility
    // whose No (NoAbsentFromCms) is ABSENT from CMS -> cms.GetFacility returns null -> the
    // SAME InvalidState branch go takes via `!ok || !cmsRow.IsMovable` (facility.go:159-162).
    // MovableNo (=1, confirmed IsMovable=1) is the movable facility for the reposition case.
    //
    // The Secure* round-trip is exercised throughout: seeded plain state/pos values are
    // wrapped (SecureInt) on load and unwrapped back to plain in the published DTO and the
    // raw DB read, so asserting they match confirms the wrap/unwrap is lossless. Test 2 also
    // seeds one Inventory-state row and asserts it survives the load — proving the loader
    // does NOT filter by state (an Inventory facility must be cache-resident before its first
    // placement Move).
    //
    // direction coverage: direction is a 0/1 cosmetic flipX flag (PLAIN int on the model, not
    // SecureInt — it is not cheat-relevant). Three dedicated cases exercise it:
    // TestMoveDirectionPersistsAndReloads (Move dir=1 → event/DB carry it → fresh reload
    // round-trips it, and the seeded default is 0), TestMovePureRotationPersists (same-tile
    // dir 0→1 MUST persist — the no-op guard compares direction so a pure rotation is NOT
    // short-circuited), and TestMoveRejectBadDirection (out-of-range direction → InvalidParam,
    // DB unchanged).
    //
    // Connection ordering (mirrors the fleet runner): any test that does a raw WRITE/READ
    // around an async backend call MUST DrainAndResetPoolAsync() before OpenRaw() (a bare
    // reset mid-write crashes the editor). Move does a tx write AND awaits BackupVerifiedAsync
    // (more pool activity than the load-only path), so the post-Move DrainAndResetPoolAsync
    // before the raw verification read is mandatory. The SAME backend object is reused across
    // a test's load/move/read — ActiveSaveId survives in memory and backend.Db re-opens lazily
    // after each reset.
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run LocalFacility Tests" 또는
    //   unity-cli exec "FS1.Editor.Diagnostics.RunLocalFacilityTests.RunAllTests();"
    public static class RunLocalFacilityTests
    {
        // Distinct from every other runner's TestSteamId (Item/Save/Auth/Encryption
        // 1234567890123456, Crew 2345678901234567, Fleet 3456789012345678, Mail
        // 4567890123456789) so the runners never share a DB file (each id maps to its own
        // LocalBackend_{id}.db).
        private const ulong TestSteamId = 5678901234567890UL;
        private const string ResultKey = "FS1.Test.RunLocalFacilityTests.Result";

        // A CMS facility No that IS movable (IsMovable=1). No=1 ("Facility_House1") is
        // confirmed movable in CmsFacilityTable.asset. Used by the reposition case.
        private const int MovableNo = 1;

        // A facility No that does NOT exist in CMS. The highest real facility No is 657, so
        // 999999 is guaranteed absent: cms.GetFacility((FacilityNo)999999) returns null,
        // which Move treats exactly like IsMovable=false (go facility.go:159-162). This is
        // how the "reject not-movable" path is covered without editing user-owned CMS data
        // (which has zero non-movable facilities). Buy uses the SAME absent No for its
        // CMS-missing reject (cms.GetFacility null -> InvalidParam, go buy.go:36).
        private const int NoAbsentFromCms = 999999;

        // --- Buy constants (real CMS facilities, confirmed at write time) ---

        // A BUILDABLE facility for the Buy success / insufficient cases: facility No=101 has a
        // non-empty material list — mats=[1] (item_no 1 = Gold), amts=[100] (needs 100 Gold) —
        // and its associated item (ItemNoRow, item 1100) has MaxAmount 100000, an effectively
        // unlimited per-type cap so the cap check never blocks these cases.
        private const int BuyableNo = 101;

        // The single material item_no for BuyableNo and CapNo: item_no 1 = Gold (a Money/stack
        // item the New Game seed already grants ~1000 of). The Buy spends Gold; the tests
        // OVERWRITE the seeded Gold row to a known amount so the assertions are deterministic.
        private const int GoldItemNo = 1;

        // The Gold amount BuyableNo requires (= CMS MaterialItemAmounts[0] for No=101).
        private const long BuyableGoldCost = 100L;

        // A capped facility for the cap-exceeded case: facility No=1 ("Facility_House1") has
        // associated item (ItemNoRow, item 1000) MaxAmount=1, so a player may own only ONE.
        // Pre-seeding one already-owned No=1 facility makes a Buy attempt currentCount+1=2 > 1
        // -> ItemLimitExceeded (go buy.go:42). No=1's material list is mats=[1], amts=[] (empty)
        // — the go `amount := 1` fallback — but the cap check precedes the material check, so
        // the reject fires regardless of Gold.
        private const int CapNo = 1;

        [MenuItem("FS1/Test/Run LocalFacility Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== LocalFacility 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            // Move's IsMovable gate reads CMS; initialize it once up front (editor sync path).
            CmsManager.Initialize();

            PlayerPrefs.DeleteKey(ResultKey);
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            await Run("Schema: CreateNew 후 facilities 테이블 존재",
                TestFacilitiesTableCreated, v => passed += v, e => failed += e);

            await Run("Load: backend 가 facility 행을 FacilityStatus 로 매핑 (Inventory 미필터)",
                TestLoadMapsToFacilityStatus, v => passed += v, e => failed += e);

            await Run("Seed: New Game 이 IsOwned 기본시설을 Placed 로 시드 + 발행",
                TestNewGameSeedsDefaultFacilities, v => passed += v, e => failed += e);

            await Run("Move: Inventory 시설 배치 → 성공 + 이벤트(State=Placed,7,8) + DB 갱신",
                TestMovePlacement, v => passed += v, e => failed += e);

            await Run("Move: Placed 시설 이동 → 성공 + 영속 + 발행",
                TestMoveReposition, v => passed += v, e => failed += e);

            await Run("Move reject: 없는 facility → !IsSuccess, InvalidParam",
                TestMoveRejectNotFound, v => passed += v, e => failed += e);

            await Run("Move reject: 이동불가(IsMovable/CMS無) → !IsSuccess, InvalidState, DB 불변",
                TestMoveRejectNotMovable, v => passed += v, e => failed += e);

            await Run("Move no-op: Placed 동일좌표 → IsSuccess, 동일 시설로 FacilityMove 발행(온라인 동등), DB 불변",
                TestMoveNoOpPlacedSameCoords, v => passed += v, e => failed += e);

            await Run("Move: Inventory 동일좌표도 Placed 로 전이",
                TestMoveInventorySameCoordsTransitions, v => passed += v, e => failed += e);

            await Run("Move reject: 로드 전(모델 미로드) → !IsSuccess, InvalidState, no crash",
                TestMoveBeforeLoad, v => passed += v, e => failed += e);

            await Run("Move dir=1: 시드 기본 0 → 이동(dir=1) → 이벤트/DB dir=1 + 재로드 라운드트립 dir=1",
                TestMoveDirectionPersistsAndReloads, v => passed += v, e => failed += e);

            await Run("Move 순수회전: 동일좌표 dir 0→1 → 영속(no-op 아님) + 이벤트/DB dir=1",
                TestMovePureRotationPersists, v => passed += v, e => failed += e);

            await Run("Move reject: 잘못된 direction(2) → !IsSuccess, InvalidParam, DB 불변",
                TestMoveRejectBadDirection, v => passed += v, e => failed += e);

            await Run("Buy: 자재 충분 → 성공 + facilities 행(Inventory) + Gold 차감 + FacilityBuy(ItemDiff)",
                TestBuySuccess, v => passed += v, e => failed += e);

            await Run("Buy reject: CMS無 facility_no → !IsSuccess, InvalidParam",
                TestBuyRejectCmsMissing, v => passed += v, e => failed += e);

            await Run("Buy reject: 자재 부족 → !IsSuccess, InsufficientItem, facilities 불변 + items 불변",
                TestBuyRejectInsufficient, v => passed += v, e => failed += e);

            await Run("Buy reject: 타입 보유상한 초과 → !IsSuccess, ItemLimitExceeded, facilities 불변",
                TestBuyRejectCapExceeded, v => passed += v, e => failed += e);

            await Run("Buy reject(데이터주도): CMS 유한상한 시설을 상한까지 채운 뒤 → ItemLimitExceeded, 행 미증가",
                TestBuyRejectCapExceededDataDriven, v => passed += v, e => failed += e);

            await Run("Buy 적립훅: 시설의 backing ItemNo 로 GetItem 퀘스트 same-tx 적립",
                TestBuyAccumulatesBackingItemQuest, v => passed += v, e => failed += e);
            await Run("Buy 멀티자재: CMS 에 2자재 이상 시설 존재 시 모두 차감 검증(없으면 스킵)",
                TestBuyMultiMaterialOrSkip, v => passed += v, e => failed += e);

            await Run("Keep: Placed/생산0/Keepable 시설 → 성공 + 이벤트(State=Inventory,0,0) + DB(crew/producing 0)",
                TestKeepSuccess, v => passed += v, e => failed += e);

            await Run("Keep reject: Placed 아님(Inventory) → !IsSuccess, InvalidState, DB 불변",
                TestKeepRejectNotPlaced, v => passed += v, e => failed += e);

            await Run("Keep reject: ProducedCount>0 → !IsSuccess, InvalidState, DB 불변",
                TestKeepRejectHasProduced, v => passed += v, e => failed += e);

            await Run("Keep reject: 보관불가(IsKeepable/CMS無) → !IsSuccess, InvalidState, DB 불변",
                TestKeepRejectNotKeepable, v => passed += v, e => failed += e);

            await Run("Keep reject: 없는 facility → !IsSuccess, InvalidParam",
                TestKeepRejectNotFound, v => passed += v, e => failed += e);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            string summary = $"=== LocalFacility 테스트 완료: {passed} passed, {failed} failed ===";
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

        // --- Load test bodies (unchanged behaviour from 3a; ctor now takes ICmsProvider) ---

        // Test 1 — the facilities table exists after a CreateNewSaveAsync (which runs
        // EnsureSchemaAsync on open). Raw inspection via our own keyed connection.
        private static async UniTask TestFacilitiesTableCreated()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(backend, clock, new CmsProvider(), NewSaveDb(backend));

            NewSaveResult result = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!result.IsSuccess)
            {
                throw new Exception($"CreateNew IsSuccess=false, Error={result.Error}");
            }

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int tableCount = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='facilities'");
                if (tableCount != 1)
                {
                    throw new Exception($"facilities table not found (count={tableCount})");
                }
            }
        }

        // Test 2 — the load path maps facility rows to a FacilityStatus and publishes it on
        // the bus. Seeds TWO rows via OpenRaw: a Placed (state=1) facility at pos (5, 6) and
        // an Inventory (state=0) facility at pos (0, 0). Runs the real LocalFacilityBackend
        // and asserts BOTH facilities come back with the correct Id / State / PosX / PosY —
        // proving (a) the SecureInt wrap/unwrap round-trips state and positions losslessly,
        // and (b) the loader does NOT filter Inventory-state rows (both rows are present).
        private static async UniTask TestLoadMapsToFacilityStatus()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(backend, clock, new CmsProvider(), NewSaveDb(backend));

            NewSaveResult result = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!result.IsSuccess)
            {
                throw new Exception($"CreateNew IsSuccess=false, Error={result.Error}");
            }
            long userId = result.SaveId.Value.Value;

            const long placedId = 101L;
            const int placedNo = 11;
            const int placedState = 1; // EFacilityState.Placed
            const int placedPosX = 5;
            const int placedPosY = 6;

            const long inventoryId = 102L;
            const int inventoryNo = 12;
            const int inventoryState = 0; // EFacilityState.Inventory
            const int inventoryPosX = 0;
            const int inventoryPosY = 0;

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacility(raw, userId, placedId, placedNo, placedState, placedPosX, placedPosY);
                SeedFacility(raw, userId, inventoryId, inventoryNo, inventoryState,
                    inventoryPosX, inventoryPosY);
            }

            var eventBus = new NetworkEventBus();
            FacilityStatus captured = null;
            Action<FacilityStatus> handler = s => captured = s;
            eventBus.Subscribe(handler);
            try
            {
                LocalFacilityBackend facilityBackend = NewFacilityBackend(backend, eventBus);
                await facilityBackend.LoadAndPublishAsync();
            }
            finally
            {
                eventBus.Unsubscribe(handler);
            }

            if (captured == null)
            {
                throw new Exception("backend did not publish a FacilityStatus");
            }
            if (captured.Facilities == null)
            {
                throw new Exception("FacilityStatus.Facilities is null (must be a non-null list)");
            }
            if (captured.Facilities.Count != 2)
            {
                throw new Exception(
                    $"FacilityStatus.Facilities count={captured.Facilities.Count}, want 2 " +
                    "(Placed + Inventory; Inventory must NOT be filtered)");
            }

            Facility placed = FindById(captured, placedId);
            Facility inventory = FindById(captured, inventoryId);

            if ((int)placed.State != placedState)
            {
                throw new Exception($"Placed.State={(int)placed.State}, want {placedState}");
            }
            if (placed.PosX != placedPosX || placed.PosY != placedPosY)
            {
                throw new Exception(
                    $"Placed pos=({placed.PosX},{placed.PosY}), want ({placedPosX},{placedPosY})");
            }
            if ((int)placed.No != placedNo)
            {
                throw new Exception($"Placed.No={(int)placed.No}, want {placedNo}");
            }

            if ((int)inventory.State != inventoryState)
            {
                throw new Exception(
                    $"Inventory.State={(int)inventory.State}, want {inventoryState}");
            }
            if (inventory.PosX != inventoryPosX || inventory.PosY != inventoryPosY)
            {
                throw new Exception(
                    $"Inventory pos=({inventory.PosX},{inventory.PosY}), " +
                    $"want ({inventoryPosX},{inventoryPosY})");
            }
        }

        // New-Game seed: a New Game seeds the IsOwned default facilities as Placed rows
        // (LocalSaveBackend.SeedDefaultFacilities, mirroring lobbyd giveDefaultFacilities).
        // The expected set is computed FROM CMS — only IsOwned default-facility rows, mapped
        // facility_no = CmsDefaultFacilityRow.FacilityNo, state = Placed, pos = CMS pos — so
        // the assertion tracks the real data. For the CURRENT CMS data the single
        // DefaultFacility row is IsOwned=0, so the expected set is EMPTY and this asserts the
        // facilities table is empty after New Game (proving the IsOwned filter drops non-owned
        // rows). A future IsOwned=1 row makes the same test assert that row is seeded + placed.
        //
        // Note the facility_id is a minted instance id, so it cannot be predicted; the
        // assertion keys on facility_no + state + pos (the data the seed derives from CMS).
        private static async UniTask TestNewGameSeedsDefaultFacilities()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            // Expected IsOwned facilities straight from CMS — the mirror of
            // SeedDefaultFacilities. Keyed by facility_no -> (pos, state=Placed).
            var expectedByNo = new Dictionary<int, (int PosX, int PosY)>();
            foreach (CmsDefaultFacilityRow d in CmsManager.GetAllDefaultFacilityRows())
            {
                if (d.IsOwned)
                {
                    expectedByNo[d.FacilityNo] = (d.PosX, d.PosY);
                }
            }

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(backend, clock, new CmsProvider(), NewSaveDb(backend));

            NewSaveResult result = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!result.IsSuccess)
            {
                throw new Exception($"CreateNew IsSuccess=false, Error={result.Error}");
            }
            long userId = result.SaveId.Value.Value;

            // (a) Raw-assert the seeded facility rows match the expected IsOwned set. Drain
            // first (CreateNew's fire-and-forget writes must quiesce).
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int seededCount = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM facilities WHERE user_id = ?", userId);
                if (seededCount != expectedByNo.Count)
                {
                    throw new Exception(
                        $"seeded facility count={seededCount}, want {expectedByNo.Count} " +
                        "(only IsOwned default facilities)");
                }

                foreach (KeyValuePair<int, (int PosX, int PosY)> kv in expectedByNo)
                {
                    List<FacilitySeedRow> rows = raw.Query<FacilitySeedRow>(
                        "SELECT state, pos_x, pos_y FROM facilities " +
                        "WHERE user_id = ? AND facility_no = ?",
                        userId, kv.Key);
                    if (rows.Count != 1)
                    {
                        throw new Exception(
                            $"facility_no {kv.Key}: row count={rows.Count}, want 1");
                    }
                    FacilitySeedRow r = rows[0];
                    if (r.State != (int)EFacilityState.Placed)
                    {
                        throw new Exception(
                            $"facility_no {kv.Key}: state={r.State}, want Placed " +
                            $"({(int)EFacilityState.Placed})");
                    }
                    if (r.PosX != kv.Value.PosX || r.PosY != kv.Value.PosY)
                    {
                        throw new Exception(
                            $"facility_no {kv.Key}: pos=({r.PosX},{r.PosY}), " +
                            $"want ({kv.Value.PosX},{kv.Value.PosY})");
                    }
                }
            }

            // (b) The seeded facilities must reach the Store via a published FacilityStatus.
            // Drain again (the raw handle just closed) before the async backend re-opens.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var eventBus = new NetworkEventBus();
            FacilityStatus captured = null;
            Action<FacilityStatus> handler = s => captured = s;
            eventBus.Subscribe(handler);
            try
            {
                LocalFacilityBackend facilityBackend = NewFacilityBackend(backend, eventBus);
                await facilityBackend.LoadAndPublishAsync();
            }
            finally
            {
                eventBus.Unsubscribe(handler);
            }

            if (captured == null || captured.Facilities == null)
            {
                throw new Exception(
                    "backend did not publish a (non-null) FacilityStatus after New Game");
            }
            if (captured.Facilities.Count != expectedByNo.Count)
            {
                throw new Exception(
                    $"published facility count={captured.Facilities.Count}, want {expectedByNo.Count}");
            }
            foreach (Facility f in captured.Facilities)
            {
                if (!expectedByNo.TryGetValue((int)f.No, out (int PosX, int PosY) want))
                {
                    throw new Exception($"published unexpected facility No={(int)f.No}");
                }
                if ((int)f.State != (int)EFacilityState.Placed ||
                    f.PosX != want.PosX || f.PosY != want.PosY)
                {
                    throw new Exception(
                        $"published facility No={(int)f.No}: state/pos mismatch vs CMS " +
                        $"(Placed,{want.PosX},{want.PosY})");
                }
            }
        }

        // --- Move test bodies ---

        // Move placement: seed an Inventory facility (state=0) at (0,0); load the model;
        // subscribe to FacilityMove; MoveAsync(id, 7, 8). Asserts: IsSuccess, the event fired
        // with State=Placed/PosX=7/PosY=8, AND the raw DB row updated (state=1, pos 7/8).
        private static async UniTask TestMovePlacement()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long facilityId = 201L;
            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend) =
                await SeedAndLoad(backend, userId, facilityId, MovableNo,
                    state: 0, posX: 0, posY: 0);

            FacilityMove published = null;
            Action<FacilityMove> handler = m => published = m;
            eventBus.Subscribe(handler);
            NetworkResponse<FacilityMove> resp;
            try
            {
                resp = await facilityBackend.MoveAsync((FacilityId)(ulong)facilityId, 7, 8, 0);
            }
            finally
            {
                eventBus.Unsubscribe(handler);
            }

            if (!resp.IsSuccess)
            {
                throw new Exception($"Move IsSuccess=false (want true), Code={CodeOf(resp)}");
            }
            if (published == null || published.Facility == null)
            {
                throw new Exception("FacilityMove event not published");
            }
            AssertFacility(published.Facility, expectState: 1, expectPosX: 7, expectPosY: 8, "event");
            AssertRawFacility(userId, facilityId, expectState: 1, expectPosX: 7, expectPosY: 8);
        }

        // Move reposition: seed a Placed facility (state=1) with the movable no at (1,1); load;
        // MoveAsync(id, 3, 4). Asserts success + the event published + the DB persisted (3,4).
        private static async UniTask TestMoveReposition()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long facilityId = 202L;
            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend) =
                await SeedAndLoad(backend, userId, facilityId, MovableNo,
                    state: 1, posX: 1, posY: 1);

            FacilityMove published = null;
            Action<FacilityMove> handler = m => published = m;
            eventBus.Subscribe(handler);
            NetworkResponse<FacilityMove> resp;
            try
            {
                resp = await facilityBackend.MoveAsync((FacilityId)(ulong)facilityId, 3, 4, 0);
            }
            finally
            {
                eventBus.Unsubscribe(handler);
            }

            if (!resp.IsSuccess)
            {
                throw new Exception($"Move IsSuccess=false (want true), Code={CodeOf(resp)}");
            }
            if (published == null || published.Facility == null)
            {
                throw new Exception("FacilityMove event not published");
            }
            AssertFacility(published.Facility, expectState: 1, expectPosX: 3, expectPosY: 4, "event");
            AssertRawFacility(userId, facilityId, expectState: 1, expectPosX: 3, expectPosY: 4);
        }

        // Reject not-found: load an (otherwise valid) model, then MoveAsync(99999, 1, 1) for a
        // facility id that is not in the model. Asserts !IsSuccess and ErrorData.Info.Code ==
        // InvalidParam (go facility.go:143).
        private static async UniTask TestMoveRejectNotFound()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            // Seed one unrelated facility so the model is non-empty and loaded-for-this-save;
            // the Move targets a DIFFERENT, absent id. (eventBus discarded — this case asserts
            // only the rejected response, not a published event.)
            (_, LocalFacilityBackend facilityBackend) =
                await SeedAndLoad(backend, userId, 203L, MovableNo,
                    state: 1, posX: 1, posY: 1);

            NetworkResponse<FacilityMove> resp =
                await facilityBackend.MoveAsync((FacilityId)(ulong)99999L, 1, 1, 0);

            if (resp.IsSuccess)
            {
                throw new Exception("Move IsSuccess=true for a non-existent facility (want false)");
            }
            EErrorCode code = CodeOf(resp);
            if (code != EErrorCode.InvalidParam)
            {
                throw new Exception($"not-found Code={code}, want InvalidParam");
            }
        }

        // Reject not-movable: seed a Placed facility whose No is ABSENT from CMS, load, then
        // MoveAsync(id, 9, 9). cms.GetFacility returns null -> InvalidState (same branch as
        // IsMovable=false, go facility.go:159-162). Asserts !IsSuccess, Code==InvalidState,
        // and the raw DB row is UNCHANGED (still at its seeded coords).
        private static async UniTask TestMoveRejectNotMovable()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long facilityId = 204L;
            const int seedPosX = 2;
            const int seedPosY = 2;
            // (eventBus discarded — this case asserts only the reject + the unchanged DB row.)
            (_, LocalFacilityBackend facilityBackend) =
                await SeedAndLoad(backend, userId, facilityId, NoAbsentFromCms,
                    state: 1, posX: seedPosX, posY: seedPosY);

            NetworkResponse<FacilityMove> resp =
                await facilityBackend.MoveAsync((FacilityId)(ulong)facilityId, 9, 9, 0);

            if (resp.IsSuccess)
            {
                throw new Exception("Move IsSuccess=true for a not-movable facility (want false)");
            }
            EErrorCode code = CodeOf(resp);
            if (code != EErrorCode.InvalidState)
            {
                throw new Exception($"not-movable Code={code}, want InvalidState");
            }
            // The reject must NOT have written: the DB row stays at its seeded coords/state.
            AssertRawFacility(userId, facilityId, expectState: 1,
                expectPosX: seedPosX, expectPosY: seedPosY);
        }

        // No-op (Placed, same coords): seed Placed at (2,2), load, subscribe to FacilityMove,
        // MoveAsync(id, 2, 2). Asserts IsSuccess, the event IS published carrying the UNCHANGED
        // facility (same Id + same state/pos), and the DB is unchanged (no write — go
        // facility.go:155-158, the Placed-only short-circuit). Online go returns the L2C
        // FacilityMove and the client publishes it from the response, so the offline no-op
        // publishes it too (idempotent — FacilityStore upserts by Id); only the DB write is
        // skipped, not the publish.
        private static async UniTask TestMoveNoOpPlacedSameCoords()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long facilityId = 205L;
            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend) =
                await SeedAndLoad(backend, userId, facilityId, MovableNo,
                    state: 1, posX: 2, posY: 2);

            FacilityMove published = null;
            Action<FacilityMove> handler = m => published = m;
            eventBus.Subscribe(handler);
            NetworkResponse<FacilityMove> resp;
            try
            {
                // direction: 0 matches the seeded row's default, so this stays a TRUE no-op
                // (same pos AND same direction) — the short-circuit fires, no DB write. (A
                // direction change at the same tile would instead persist — that is the
                // separate pure-rotation case, TestMovePureRotationPersists.)
                resp = await facilityBackend.MoveAsync((FacilityId)(ulong)facilityId, 2, 2, 0);
            }
            finally
            {
                eventBus.Unsubscribe(handler);
            }

            if (!resp.IsSuccess)
            {
                throw new Exception($"no-op Move IsSuccess=false (want true), Code={CodeOf(resp)}");
            }
            // The no-op now publishes a FacilityMove carrying the UNCHANGED facility (online
            // parity). Assert it fired and carries the same Id + the unchanged state/pos.
            if (published == null || published.Facility == null)
            {
                throw new Exception("no-op Move did not publish a FacilityMove (must publish — online parity)");
            }
            if (published.Facility.Id.Value != (ulong)facilityId)
            {
                throw new Exception(
                    $"no-op Move published Facility.Id={published.Facility.Id.Value}, " +
                    $"want {(ulong)facilityId} (the unchanged facility)");
            }
            AssertFacility(published.Facility, expectState: 1, expectPosX: 2, expectPosY: 2, "no-op event");
            // The response still carries the current facility.
            if (resp.Data == null || resp.Data.Facility == null)
            {
                throw new Exception("no-op Move response is missing the current facility");
            }
            AssertFacility(resp.Data.Facility, expectState: 1, expectPosX: 2, expectPosY: 2, "no-op data");
            // DB unchanged (the no-op skips the write — only the publish happens).
            AssertRawFacility(userId, facilityId, expectState: 1, expectPosX: 2, expectPosY: 2);
        }

        // Inventory same-coords still transitions: seed Inventory (state=0) at (0,0), load,
        // MoveAsync(id, 0, 0). The Placed-only no-op does NOT apply to Inventory, so this
        // succeeds and transitions to Placed (DB state=1) at (0,0).
        private static async UniTask TestMoveInventorySameCoordsTransitions()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long facilityId = 206L;
            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend) =
                await SeedAndLoad(backend, userId, facilityId, MovableNo,
                    state: 0, posX: 0, posY: 0);

            NetworkResponse<FacilityMove> resp;
            FacilityMove published = null;
            Action<FacilityMove> handler = m => published = m;
            eventBus.Subscribe(handler);
            try
            {
                resp = await facilityBackend.MoveAsync((FacilityId)(ulong)facilityId, 0, 0, 0);
            }
            finally
            {
                eventBus.Unsubscribe(handler);
            }

            if (!resp.IsSuccess)
            {
                throw new Exception(
                    $"Inventory same-coords Move IsSuccess=false (want true), Code={CodeOf(resp)}");
            }
            // Inventory transitions -> this is NOT a no-op: the event MUST fire with Placed.
            if (published == null || published.Facility == null)
            {
                throw new Exception("Inventory transition did not publish a FacilityMove");
            }
            AssertFacility(published.Facility, expectState: 1, expectPosX: 0, expectPosY: 0, "event");
            AssertRawFacility(userId, facilityId, expectState: 1, expectPosX: 0, expectPosY: 0);
        }

        // Move-before-load: a fresh LocalFacilityBackend whose model was NEVER loaded
        // (LoadedForSaveId == null). MoveAsync(id, 1, 1) must reject InvalidState (the
        // freshness guard) cleanly — no crash, no NullReferenceException. Seeds the row in the
        // DB but deliberately SKIPS LoadAndPublishAsync.
        private static async UniTask TestMoveBeforeLoad()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long facilityId = 207L;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacility(raw, userId, facilityId, MovableNo, state: 1, posX: 1, posY: 1);
            }

            // Fresh backend — NO LoadAndPublishAsync, so model.LoadedForSaveId stays null.
            var eventBus = new NetworkEventBus();
            LocalFacilityBackend facilityBackend = NewFacilityBackend(backend, eventBus);

            NetworkResponse<FacilityMove> resp =
                await facilityBackend.MoveAsync((FacilityId)(ulong)facilityId, 1, 1, 0);

            if (resp.IsSuccess)
            {
                throw new Exception("Move-before-load IsSuccess=true (want false)");
            }
            EErrorCode code = CodeOf(resp);
            if (code != EErrorCode.InvalidState)
            {
                throw new Exception($"Move-before-load Code={code}, want InvalidState");
            }
        }

        // Move with direction=1: seed an Inventory facility at (0,0) (direction defaults to 0
        // on seed), load, MoveAsync(id, 7, 8, 1). Asserts the published FacilityMove DTO and
        // the raw DB row both carry direction=1 (the orientation threaded model→DB→event), AND
        // a fresh reload of the model round-trips direction=1 (proving the column persisted and
        // the SecureInt-free plain field survives the load). Also confirms the seeded default
        // was 0 (read before the Move).
        private static async UniTask TestMoveDirectionPersistsAndReloads()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long facilityId = 208L;
            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend) =
                await SeedAndLoad(backend, userId, facilityId, MovableNo,
                    state: 0, posX: 0, posY: 0);

            // The seeded default direction must be 0 (SeedFacility writes no direction, so the
            // column DEFAULT 0 applies) — assert it before the Move so the round-trip proves a
            // real 0→1 transition.
            int seededDirection = await ReadRawDirection(userId, facilityId);
            if (seededDirection != 0)
            {
                throw new Exception($"seeded direction={seededDirection}, want 0 (column default)");
            }

            FacilityMove published = null;
            Action<FacilityMove> handler = m => published = m;
            eventBus.Subscribe(handler);
            NetworkResponse<FacilityMove> resp;
            try
            {
                resp = await facilityBackend.MoveAsync((FacilityId)(ulong)facilityId, 7, 8, 1);
            }
            finally
            {
                eventBus.Unsubscribe(handler);
            }

            if (!resp.IsSuccess)
            {
                throw new Exception($"Move IsSuccess=false (want true), Code={CodeOf(resp)}");
            }
            if (published == null || published.Facility == null)
            {
                throw new Exception("FacilityMove event not published");
            }
            // The published DTO carries the new orientation (FacilityStore reads it for flipX).
            if (published.Facility.Direction != 1)
            {
                throw new Exception(
                    $"FacilityMove event Direction={published.Facility.Direction}, want 1");
            }
            // The raw DB row was updated with direction=1 (the Move's UPDATE persisted it).
            int rawDirection = await ReadRawDirection(userId, facilityId);
            if (rawDirection != 1)
            {
                throw new Exception($"raw DB direction={rawDirection}, want 1 (Move must persist it)");
            }

            // Reload round-trip: a FRESH backend + model loads the persisted row and must report
            // direction=1 — proving the column survives the load and the plain int is lossless.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var reloadBus = new NetworkEventBus();
            FacilityStatus reloaded = null;
            Action<FacilityStatus> reloadHandler = s => reloaded = s;
            reloadBus.Subscribe(reloadHandler);
            try
            {
                LocalFacilityBackend reloadBackend = NewFacilityBackend(backend, reloadBus);
                await reloadBackend.LoadAndPublishAsync();
            }
            finally
            {
                reloadBus.Unsubscribe(reloadHandler);
            }
            if (reloaded == null || reloaded.Facilities == null)
            {
                throw new Exception("reload did not publish a FacilityStatus");
            }
            Facility reloadedFacility = FindById(reloaded, facilityId);
            if (reloadedFacility.Direction != 1)
            {
                throw new Exception(
                    $"reloaded Facility.Direction={reloadedFacility.Direction}, want 1 " +
                    "(direction must round-trip through the DB column)");
            }
        }

        // Pure rotation (the riskiest guard): seed a Placed facility with the movable no at
        // (2,2) direction 0, load, MoveAsync(id, 2, 2, 1) — SAME tile, NEW direction. The no-op
        // short-circuit must NOT fire (it compares direction too), so the Move PERSISTS: the
        // event carries direction=1 AND the raw DB row is updated to direction=1 (pos unchanged
        // at 2,2). This is the direct test of the pure-rotation-persists guard — without it the
        // rotation would be returned/published but never written, and a reload would lose it.
        private static async UniTask TestMovePureRotationPersists()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long facilityId = 209L;
            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend) =
                await SeedAndLoad(backend, userId, facilityId, MovableNo,
                    state: 1, posX: 2, posY: 2);

            FacilityMove published = null;
            Action<FacilityMove> handler = m => published = m;
            eventBus.Subscribe(handler);
            NetworkResponse<FacilityMove> resp;
            try
            {
                // Same coords (2,2), direction 0→1: a PURE ROTATION. Must persist, not no-op.
                resp = await facilityBackend.MoveAsync((FacilityId)(ulong)facilityId, 2, 2, 1);
            }
            finally
            {
                eventBus.Unsubscribe(handler);
            }

            if (!resp.IsSuccess)
            {
                throw new Exception(
                    $"pure-rotation Move IsSuccess=false (want true), Code={CodeOf(resp)}");
            }
            if (published == null || published.Facility == null)
            {
                throw new Exception("pure-rotation Move did not publish a FacilityMove");
            }
            // Same tile, new direction — pos unchanged, Direction=1.
            AssertFacility(published.Facility, expectState: 1, expectPosX: 2, expectPosY: 2, "event");
            if (published.Facility.Direction != 1)
            {
                throw new Exception(
                    $"pure-rotation event Direction={published.Facility.Direction}, want 1");
            }
            // The DB MUST have been written despite the unchanged pos (the rotation persists).
            int rawDirection = await ReadRawDirection(userId, facilityId);
            if (rawDirection != 1)
            {
                throw new Exception(
                    $"pure-rotation raw DB direction={rawDirection}, want 1 " +
                    "(a same-tile direction change MUST persist, not short-circuit as a no-op)");
            }
            AssertRawFacility(userId, facilityId, expectState: 1, expectPosX: 2, expectPosY: 2);
        }

        // Move reject (bad direction): seed an Inventory facility, load, MoveAsync(id, 1, 1, 2)
        // with an out-of-range direction (only 0/1 are valid). Asserts !IsSuccess + InvalidParam
        // (the go server's direction is a 0/1 TINYINT), and that NOTHING was written (the row
        // stays at its seeded pos/state — the reject precedes the persist).
        private static async UniTask TestMoveRejectBadDirection()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long facilityId = 210L;
            const int seedPosX = 5;
            const int seedPosY = 5;
            (_, LocalFacilityBackend facilityBackend) =
                await SeedAndLoad(backend, userId, facilityId, MovableNo,
                    state: 0, posX: seedPosX, posY: seedPosY);

            NetworkResponse<FacilityMove> resp =
                await facilityBackend.MoveAsync((FacilityId)(ulong)facilityId, 1, 1, 2);

            if (resp.IsSuccess)
            {
                throw new Exception("Move IsSuccess=true for an out-of-range direction (want false)");
            }
            EErrorCode code = CodeOf(resp);
            if (code != EErrorCode.InvalidParam)
            {
                throw new Exception($"bad-direction Move Code={code}, want InvalidParam");
            }
            // The reject must NOT have written: the row stays Inventory at its seeded coords.
            AssertRawFacility(userId, facilityId, expectState: 0,
                expectPosX: seedPosX, expectPosY: seedPosY);
        }

        // --- Buy test bodies ---

        // Buy success: New Game (seeds ~1000 Gold), OVERWRITE the Gold row to a known 5000 via
        // raw, load BOTH models on the shared instance (items for the spend, facility for the
        // freshness stamp), subscribe to FacilityBuy + ItemDiffEvent, BuyAsync(101). Asserts:
        //   - IsSuccess.
        //   - FacilityBuy fired: facility_no 101, State=Inventory.
        //   - FacilityBuy.ItemDiff[0] is a NEGATIVE DELTA: Amount = -100 (the spend cost),
        //     Id matches the Gold row's item_id (ItemStore.HandleItemDiff matches by Id).
        //   - ItemDiffEvent fired with the SAME delta (Amount = -100), mirroring the online
        //     NetworkClientBase.DispatchResponseEffects bridge so ItemStore deducts exactly
        //     as it would online.
        //   - An ItemStore seeded with the same load + the ItemDiffEvent reports Gold at 4900.
        //   - Raw DB: a new facility_no 101 row at State=Inventory; Gold items.amount = 4900.
        private static async UniTask TestBuySuccess()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long goldBefore = 5000L;
            long goldAfter = goldBefore - BuyableGoldCost; // 4900

            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend) =
                await SeedGoldAndLoadModels(backend, userId, goldBefore);

            // Subscribe to both events before BuyAsync. FacilityBuy carries the new facility;
            // ItemDiffEvent carries the material DELTA (negative amount) that ItemStore ingests.
            FacilityBuy publishedBuy = null;
            ItemDiffEvent publishedDiff = null;
            Action<FacilityBuy> buyHandler = b => publishedBuy = b;
            Action<ItemDiffEvent> diffHandler = d => publishedDiff = d;
            eventBus.Subscribe(buyHandler);
            eventBus.Subscribe(diffHandler);
            NetworkResponse<FacilityBuy> resp;
            try
            {
                resp = await facilityBackend.BuyAsync((FacilityNo)BuyableNo);
            }
            finally
            {
                eventBus.Unsubscribe(buyHandler);
                eventBus.Unsubscribe(diffHandler);
            }

            if (!resp.IsSuccess)
            {
                throw new Exception($"Buy IsSuccess=false (want true), Code={CodeOfBuy(resp)}");
            }

            // --- FacilityBuy assertions ---
            if (publishedBuy == null || publishedBuy.Facility == null)
            {
                throw new Exception("FacilityBuy event not published");
            }
            // The published facility is the brand-new one: facility_no 101, State=Inventory.
            if ((int)publishedBuy.Facility.No != BuyableNo)
            {
                throw new Exception(
                    $"FacilityBuy.Facility.No={(int)publishedBuy.Facility.No}, want {BuyableNo}");
            }
            if ((int)publishedBuy.Facility.State != (int)EFacilityState.Inventory)
            {
                throw new Exception(
                    $"FacilityBuy.Facility.State={(int)publishedBuy.Facility.State}, want Inventory " +
                    $"({(int)EFacilityState.Inventory})");
            }
            // ItemDiff on the FacilityBuy packet is a NEGATIVE DELTA (not a post-state balance).
            // This matches the server's witem.DiffToProtoDiffWithoutState output — consumed items
            // carry a negative Amount. The online bridge extracts this list → ItemDiffEvent;
            // offline we emit both events from the same list.
            if (publishedBuy.ItemDiff == null || publishedBuy.ItemDiff.Count != 1)
            {
                throw new Exception(
                    $"FacilityBuy.ItemDiff count={(publishedBuy.ItemDiff?.Count ?? -1)}, want 1 (Gold)");
            }
            Item buyDiffGold = publishedBuy.ItemDiff[0];
            if ((int)buyDiffGold.No != GoldItemNo)
            {
                throw new Exception(
                    $"FacilityBuy.ItemDiff[0].No={(int)buyDiffGold.No}, want {GoldItemNo} (Gold)");
            }
            // Amount must be the NEGATIVE spend amount (-100), not the post-balance (4900).
            if ((long)buyDiffGold.Amount != -BuyableGoldCost)
            {
                throw new Exception(
                    $"FacilityBuy.ItemDiff[0].Amount={(long)buyDiffGold.Amount}, " +
                    $"want {-BuyableGoldCost} (negative delta — consumed amount)");
            }

            // --- ItemDiffEvent assertions ---
            // The same negative delta must arrive on ItemDiffEvent so ItemStore.HandleItemDiff
            // applies it (existing.Amount + d.Amount = 5000 + (-100) = 4900). This is exactly
            // what the online NetworkClientBase.DispatchResponseEffects bridge does — offline
            // we emit it explicitly so the Store behaves identically in both modes.
            if (publishedDiff == null)
            {
                throw new Exception(
                    "ItemDiffEvent not published — inventory would stay stale offline " +
                    "(ItemStore ignores FacilityBuy; it needs a separate ItemDiffEvent)");
            }
            if (publishedDiff.Items == null || publishedDiff.Items.Count != 1)
            {
                throw new Exception(
                    $"ItemDiffEvent.Items count={(publishedDiff.Items?.Count ?? -1)}, want 1");
            }
            Item diffGold = publishedDiff.Items[0];
            if ((int)diffGold.No != GoldItemNo)
            {
                throw new Exception(
                    $"ItemDiffEvent.Items[0].No={(int)diffGold.No}, want {GoldItemNo} (Gold)");
            }
            if ((long)diffGold.Amount != -BuyableGoldCost)
            {
                throw new Exception(
                    $"ItemDiffEvent.Items[0].Amount={(long)diffGold.Amount}, " +
                    $"want {-BuyableGoldCost} (negative delta — consumed amount)");
            }
            // Id must be set (non-zero) so ItemStore.HandleItemDiff can match the cache entry
            // by Id (FindIndex(x => x.Id.Equals(d.Id))). A zero Id would never match → no deduct.
            if (diffGold.Id.Value == 0)
            {
                throw new Exception(
                    "ItemDiffEvent.Items[0].Id is 0 — ItemStore.HandleItemDiff matches by Id; " +
                    "a zero Id will never match the cache entry and the deduction won't apply");
            }

            // --- ItemStore end-to-end assertion ---
            // Construct a real ItemStore wired to the same eventBus. Re-publish the load event
            // (ItemStatus with goldBefore=5000) then the ItemDiffEvent captured above, and assert
            // the store reports Gold at 4900 — proving the offline Buy drives the inventory
            // exactly like the online DispatchResponseEffects bridge does.
            var itemStore = new ItemStore(eventBus, new StubLobbyClient(), new CmsProvider());
            try
            {
                // Seed the ItemStore with the pre-buy item state (Gold = 5000, same item_id
                // as the diff entry so HandleItemDiff can match it). We reuse the same
                // ItemDiffEvent.Items[0].Id as the store entry's Id so the lookup succeeds.
                var seedStatus = new ItemStatus
                {
                    Items = new List<Item>
                    {
                        new Item
                        {
                            Id = diffGold.Id,
                            No = (ItemNo)GoldItemNo,
                            Amount = (I64Id)goldBefore,
                            Lv = diffGold.Lv,
                            Opt = diffGold.Opt,
                        },
                    },
                    DpTransformedItems = new List<ItemNo>(),
                };
                eventBus.Publish<ItemStatus>(seedStatus);

                // Now re-publish the captured ItemDiffEvent (same object the backend emitted).
                eventBus.Publish(publishedDiff);

                long storeGold = itemStore.GetItemAmount((ItemNo)GoldItemNo);
                if (storeGold != goldAfter)
                {
                    throw new Exception(
                        $"ItemStore Gold after Buy = {storeGold}, want {goldAfter} " +
                        "(offline Buy must drive ItemStore exactly like the online bridge)");
                }
            }
            finally
            {
                itemStore.Dispose();
            }

            // --- Raw DB assertions ---
            // Drain first — Buy ran a tx write AND awaited BackupVerifiedAsync (heavier pool
            // activity), so a bare OpenRaw mid-write crashes the editor.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                List<FacilitySeedRow> rows = raw.Query<FacilitySeedRow>(
                    "SELECT state, pos_x, pos_y FROM facilities " +
                    "WHERE user_id = ? AND facility_no = ?",
                    userId, BuyableNo);
                if (rows.Count != 1)
                {
                    throw new Exception(
                        $"facilities rows for facility_no {BuyableNo}: count={rows.Count}, want 1");
                }
                if (rows[0].State != (int)EFacilityState.Inventory)
                {
                    throw new Exception(
                        $"bought facility state={rows[0].State}, want Inventory " +
                        $"({(int)EFacilityState.Inventory})");
                }

                long rawGold = raw.ExecuteScalar<long>(
                    "SELECT amount FROM items WHERE user_id = ? AND item_no = ?",
                    userId, GoldItemNo);
                if (rawGold != goldAfter)
                {
                    throw new Exception(
                        $"raw Gold amount={rawGold}, want {goldAfter} (deducted {BuyableGoldCost})");
                }
            }
        }

        // Buy reject (CMS missing): New Game, load the facility model (so the freshness guard
        // — which runs BEFORE the CMS check — passes), BuyAsync(absent No). The reject must be
        // InvalidParam (cms.GetFacility null, go buy.go:36), NOT the InvalidState a missing load
        // would produce. No raw access (the reject precedes any write), so no drain needed.
        private static async UniTask TestBuyRejectCmsMissing()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            // After New Game the facilities table is empty (the single DefaultFacility is
            // IsOwned=0), so this load gives an empty-but-stamped model — enough to clear the
            // freshness guard so the CMS check is reached.
            var eventBus = new NetworkEventBus();
            LocalFacilityBackend facilityBackend = NewFacilityBackend(backend, eventBus);
            await facilityBackend.LoadAndPublishAsync();

            NetworkResponse<FacilityBuy> resp =
                await facilityBackend.BuyAsync((FacilityNo)NoAbsentFromCms);

            if (resp.IsSuccess)
            {
                throw new Exception("Buy IsSuccess=true for a CMS-missing facility_no (want false)");
            }
            EErrorCode code = CodeOfBuy(resp);
            if (code != EErrorCode.InvalidParam)
            {
                throw new Exception($"CMS-missing Buy Code={code}, want InvalidParam");
            }
        }

        // Buy reject (insufficient material): New Game, OVERWRITE Gold BELOW the cost (10 < 100)
        // via raw, load both models, BuyAsync(101). Asserts !IsSuccess, InsufficientItem (go
        // buy.go:54), and that NOTHING was written — no facilities row for No=101 was added and
        // the Gold amount is unchanged (the reject precedes the tx).
        private static async UniTask TestBuyRejectInsufficient()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long goldBelowCost = 10L; // < BuyableGoldCost (100)

            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend) =
                await SeedGoldAndLoadModels(backend, userId, goldBelowCost);

            bool eventFired = false;
            Action<FacilityBuy> handler = b => eventFired = true;
            eventBus.Subscribe(handler);
            NetworkResponse<FacilityBuy> resp;
            try
            {
                resp = await facilityBackend.BuyAsync((FacilityNo)BuyableNo);
            }
            finally
            {
                eventBus.Unsubscribe(handler);
            }

            if (resp.IsSuccess)
            {
                throw new Exception("Buy IsSuccess=true with insufficient Gold (want false)");
            }
            EErrorCode code = CodeOfBuy(resp);
            if (code != EErrorCode.InsufficientItem)
            {
                throw new Exception($"insufficient Buy Code={code}, want InsufficientItem");
            }
            if (eventFired)
            {
                throw new Exception("insufficient Buy published a FacilityBuy (must NOT publish)");
            }

            // Nothing persisted: no No=101 facility row added, Gold unchanged.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int facCount = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM facilities WHERE user_id = ? AND facility_no = ?",
                    userId, BuyableNo);
                if (facCount != 0)
                {
                    throw new Exception(
                        $"insufficient Buy added a facilities row for No={BuyableNo} " +
                        $"(count={facCount}, want 0)");
                }
                long rawGold = raw.ExecuteScalar<long>(
                    "SELECT amount FROM items WHERE user_id = ? AND item_no = ?",
                    userId, GoldItemNo);
                if (rawGold != goldBelowCost)
                {
                    throw new Exception(
                        $"insufficient Buy changed Gold: amount={rawGold}, want {goldBelowCost}");
                }
            }
        }

        // Buy reject (cap exceeded): New Game, raw-seed ONE already-owned No=1 facility (its
        // associated item MaxAmount=1), give plenty of Gold, load both models, BuyAsync(1).
        // currentCount(1)+1=2 > 1 -> ItemLimitExceeded (go buy.go:42). Asserts !IsSuccess,
        // ItemLimitExceeded, and that NO second No=1 facility row was added (the cap blocks the
        // write; still exactly one No=1 row — the pre-seeded one).
        private static async UniTask TestBuyRejectCapExceeded()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long plentyGold = 100000L;
            const long preOwnedFacilityId = 301L;

            // Raw-seed one already-owned No=1 facility AND overwrite Gold up front, then load.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacility(raw, userId, preOwnedFacilityId, CapNo, state: 1, posX: 3, posY: 3);
                SetItemAmount(raw, userId, GoldItemNo, plentyGold);
            }

            LocalItemModel itemModel = await LoadItemModel(backend);
            var eventBus = new NetworkEventBus();
            LocalFacilityBackend facilityBackend = NewFacilityBackend(backend, eventBus, itemModel);
            await facilityBackend.LoadAndPublishAsync();

            NetworkResponse<FacilityBuy> resp =
                await facilityBackend.BuyAsync((FacilityNo)CapNo);

            if (resp.IsSuccess)
            {
                throw new Exception("Buy IsSuccess=true past the per-type cap (want false)");
            }
            EErrorCode code = CodeOfBuy(resp);
            if (code != EErrorCode.ItemLimitExceeded)
            {
                throw new Exception($"cap-exceeded Buy Code={code}, want ItemLimitExceeded");
            }

            // Still exactly one No=1 facility (the pre-seeded one) — the cap blocked the INSERT.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int capCount = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM facilities WHERE user_id = ? AND facility_no = ?",
                    userId, CapNo);
                if (capCount != 1)
                {
                    throw new Exception(
                        $"cap-exceeded Buy changed the No={CapNo} count: {capCount}, want 1 " +
                        "(only the pre-seeded facility)");
                }
            }
        }

        // Buy reject (cap exceeded — DATA-DRIVEN): the scan-driven generalization of
        // TestBuyRejectCapExceeded. Instead of trusting a hard-coded No=1/MaxAmount=1, this
        // SCANS live CMS (cms.GetAllFacilityRows) at runtime for a facility whose ASSOCIATED
        // ITEM has a FINITE per-type cap (ItemNoRow.MaxAmount > 0) AND whose every material is
        // seedable into the items table (its CMS item BelongsInItemsTable — Buy's step-4 spend
        // reads the items model). Among those it picks the SMALLEST cap so the seed loop stays
        // tiny — the max finite cap in CMS is 100000 (facility_no 101), and seeding 100000 rows
        // would be absurd; the smallest is facility_no 1 (MaxAmount 1), so this seeds exactly
        // ONE pre-owned row. It then seeds MaxAmount existing `facilities` rows of that no (the
        // player is AT the cap), gives plenty of Gold (the material check at step 4 is moot
        // here — the cap check at step 3 fires first — but Gold is seeded so the ONLY reason a
        // reject can fire is the cap, not insufficient material), loads both models, and
        // BuyAsync(thatNo). Asserts !IsSuccess + ItemLimitExceeded (go buy.go:42) AND that the
        // raw facilities row count for that no is UNCHANGED (currentCount+1 > MaxAmount blocks
        // the INSERT — no extra row written).
        //
        // If CMS ever has NO finite-cap facility (all MaxAmount == 0 / unlimited), the scan
        // yields none and this asserts the unlimited fact + Debug.Logs an explicit skip note so
        // the cap-exceeded branch's data-unreachability is visible (no faked cap).
        private static async UniTask TestBuyRejectCapExceededDataDriven()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            // Scan live CMS for the SMALLEST finite-cap facility whose materials are all
            // seedable into the items table (so the only possible reject is the cap, and the
            // seed loop count = MaxAmount stays small). 0 = none found.
            int capFacilityNo = 0;
            long capMaxAmount = 0L;
            long maxFiniteCapSeen = 0L; // the largest finite cap (for the skip-note / report).
            int maxFiniteCapNo = 0;
            foreach (CmsFacilityRow facRow in CmsManager.GetAllFacilityRows())
            {
                long max = facRow.ItemNoRow != null ? facRow.ItemNoRow.MaxAmount : 0L;
                if (max <= 0)
                {
                    continue;
                }
                if (max > maxFiniteCapSeen)
                {
                    maxFiniteCapSeen = max;
                    maxFiniteCapNo = facRow.No;
                }
                if (!MaterialsSeedable(facRow))
                {
                    continue;
                }
                // Pick the smallest seedable finite cap so the seed loop is tiny.
                if (capFacilityNo == 0 || max < capMaxAmount)
                {
                    capFacilityNo = facRow.No;
                    capMaxAmount = max;
                }
            }

            // No finite-cap facility at all → do NOT fake it. Assert the unlimited fact and
            // log an explicit skip note so the branch's data-unreachability is visible.
            if (capFacilityNo == 0)
            {
                if (maxFiniteCapSeen != 0L)
                {
                    throw new Exception(
                        "no SEEDABLE finite-cap facility found, but a finite cap exists " +
                        $"(max {maxFiniteCapSeen} at facility_no {maxFiniteCapNo}) — the scan's " +
                        "seedable-material filter rejected every finite-cap facility; the " +
                        "cap-exceeded branch is data-reachable but not via a seedable material");
                }
                Debug.Log(
                    "[RunLocalFacilityTests] no finite-cap facility in CMS — cap-exceeded " +
                    "branch not data-reachable (all facilities MaxAmount=0 / unlimited)");
                return;
            }

            // Seed MaxAmount existing facility rows of the chosen no (player is AT the cap),
            // with distinct facility_ids, AND give plenty of Gold so a material shortfall can't
            // be the reject cause. capMaxAmount is small (smallest finite cap; 1 for the current
            // data), so this loop is cheap. The seed id base (400000) is distinct from every
            // other test's seeded facility_id so it never collides.
            const long plentyGold = 1000000L;
            const long seedIdBase = 400000L;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                for (long i = 0; i < capMaxAmount; i++)
                {
                    SeedFacility(raw, userId, seedIdBase + i, capFacilityNo,
                        state: 1, posX: 3, posY: 3);
                }
                SetItemAmount(raw, userId, GoldItemNo, plentyGold);
            }

            // Count the chosen-no rows BEFORE the Buy (= capMaxAmount) so we can assert the
            // reject wrote nothing. Read on the same raw handle we just used.
            int countBefore;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                countBefore = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM facilities WHERE user_id = ? AND facility_no = ?",
                    userId, capFacilityNo);
            }
            if (countBefore != (int)capMaxAmount)
            {
                throw new Exception(
                    $"pre-Buy count for facility_no {capFacilityNo} = {countBefore}, " +
                    $"want {capMaxAmount} (the seeded at-cap rows)");
            }

            LocalItemModel itemModel = await LoadItemModel(backend);
            var eventBus = new NetworkEventBus();
            LocalFacilityBackend facilityBackend = NewFacilityBackend(backend, eventBus, itemModel);
            await facilityBackend.LoadAndPublishAsync();

            NetworkResponse<FacilityBuy> resp =
                await facilityBackend.BuyAsync((FacilityNo)capFacilityNo);

            if (resp.IsSuccess)
            {
                throw new Exception(
                    $"Buy IsSuccess=true past the per-type cap (facility_no {capFacilityNo}, " +
                    $"MaxAmount {capMaxAmount}) — want false");
            }
            EErrorCode code = CodeOfBuy(resp);
            if (code != EErrorCode.ItemLimitExceeded)
            {
                throw new Exception(
                    $"cap-exceeded Buy Code={code}, want ItemLimitExceeded " +
                    $"(facility_no {capFacilityNo}, MaxAmount {capMaxAmount})");
            }

            // The cap blocked the INSERT — the row count for the chosen no is UNCHANGED.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int countAfter = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM facilities WHERE user_id = ? AND facility_no = ?",
                    userId, capFacilityNo);
                if (countAfter != countBefore)
                {
                    throw new Exception(
                        $"cap-exceeded Buy changed the facility_no {capFacilityNo} count: " +
                        $"{countAfter}, want {countBefore} (the cap must block the INSERT)");
                }
            }

            Debug.Log(
                $"[RunLocalFacilityTests] cap-exceeded data-driven: chose facility_no " +
                $"{capFacilityNo} (smallest finite cap MaxAmount={capMaxAmount}; max finite cap " +
                $"in CMS = {maxFiniteCapSeen} at facility_no {maxFiniteCapNo})");
        }

        // Buy multi-material (the material loop deducts ALL materials): SCANS live CMS for a
        // facility whose MaterialItemNos.Count >= 2 (with every material seedable into the
        // items table). If found, it would seed ALL required materials, load the model,
        // subscribe to ItemDiffEvent, BuyAsync, and assert each material's items.amount
        // decreased by its required amount AND the published ItemDiffEvent carries one
        // negative-delta entry per material.
        //
        // For the CURRENT CMS data EVERY one of the 267 facilities has exactly ONE material
        // (max materials per facility = 1), so no facility needs >= 2 materials: the multi-
        // material loop is NOT data-reachable. Per the task this is a SKIP — assert the scan
        // found zero such facilities (data-justified, and self-alerting if CMS ever adds a
        // multi-material facility) and Debug.Log that single-material Buy is already covered by
        // TestBuySuccess (which asserts the Gold deduction + the negative-delta ItemDiffEvent
        // for its one material). The unreachable "if found" deduction body is intentionally NOT
        // written — it cannot be verified against current data and would rot.
        private static UniTask TestBuyMultiMaterialOrSkip()
        {
            int multiMaterialNo = 0;
            int maxMaterialCount = 0;
            foreach (CmsFacilityRow facRow in CmsManager.GetAllFacilityRows())
            {
                int matCount = facRow.MaterialItemNos != null ? facRow.MaterialItemNos.Count : 0;
                if (matCount > maxMaterialCount)
                {
                    maxMaterialCount = matCount;
                }
                if (matCount >= 2 && MaterialsSeedable(facRow) && multiMaterialNo == 0)
                {
                    multiMaterialNo = facRow.No;
                }
            }

            if (multiMaterialNo != 0)
            {
                // CMS gained a multi-material facility since this test was written. The
                // deduct-all-materials path is now data-reachable but this test only covers the
                // single-material case (TestBuySuccess); fail loudly so the multi-material
                // assertion body gets written against the real data rather than silently
                // passing on an unexercised path.
                throw new Exception(
                    $"CMS now has a facility needing >= 2 materials (facility_no {multiMaterialNo}, " +
                    $"max materials per facility = {maxMaterialCount}) — the multi-material Buy " +
                    "deduction path is data-reachable; add the deduct-all-materials assertions " +
                    "(seed all materials, assert each items.amount decreased + one negative-delta " +
                    "ItemDiffEvent entry per material) instead of this skip");
            }

            Debug.Log(
                "[RunLocalFacilityTests] no facility needs >= 2 materials (max materials per " +
                $"facility = {maxMaterialCount}; all 267 are single-material) — multi-material " +
                "Buy not data-reachable; single-material Buy is already covered by TestBuySuccess " +
                "(Gold deduction + one negative-delta ItemDiffEvent entry)");
            return UniTask.CompletedTask;
        }

        // --- Helpers ---

        // True when EVERY material of the facility resolves to a CMS item that lives in the
        // offline `items` table (ItemTypeEx.BelongsInItemsTable — i.e. not a facility/crew-type
        // item). Buy's material spend (step 4) reads/deducts the items model, so a material that
        // is NOT an items-table item could never be seeded there and the test could not satisfy
        // sufficiency. A facility with NO materials is trivially seedable (the loop is vacuous).
        // Used by the data-driven cap + multi-material scans so they only pick facilities they
        // can actually seed materials for.
        private static bool MaterialsSeedable(CmsFacilityRow facRow)
        {
            if (facRow.MaterialItemNos == null)
            {
                return true;
            }
            foreach (int materialNo in facRow.MaterialItemNos)
            {
                CmsItemRow itemRow = CmsManager.GetItem(materialNo);
                if (itemRow == null || !ItemTypeEx.BelongsInItemsTable(itemRow.ItemType))
                {
                    return false;
                }
            }
            return true;
        }

        // Creates a fresh keyed save and returns the backend + the active user_id.
        // CreateNew sets the active context, so a subsequent LoadAndPublishAsync / MoveAsync
        // on this backend operates on THIS save.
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

        // Raw-seeds ONE facility row, then runs the real backend's LoadAndPublishAsync so the
        // in-memory model is populated and LoadedForSaveId is stamped for the active save —
        // the precondition every positive Move case needs. Returns the bus + backend (the bus
        // is fresh so the caller can subscribe to FacilityMove around its own MoveAsync call).
        // DrainAndResetPoolAsync runs before the raw write (the post-CreateNew fire-and-forget
        // writes must quiesce first), and the SAME backend is reused for the load (backend.Db
        // re-opens lazily after the reset).
        // (async methods cannot take `out` parameters, so the bus + backend are returned as
        // a tuple.)
        private static async UniTask<(NetworkEventBus, LocalFacilityBackend)> SeedAndLoad(
            LocalBackendImpl backend, long userId, long facilityId, int facilityNo,
            int state, int posX, int posY)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacility(raw, userId, facilityId, facilityNo, state, posX, posY);
            }

            var eventBus = new NetworkEventBus();
            LocalFacilityBackend facilityBackend = NewFacilityBackend(backend, eventBus);
            await facilityBackend.LoadAndPublishAsync();
            return (eventBus, facilityBackend);
        }

        // Buy precondition: OVERWRITE the seeded Gold row to a known amount, then load BOTH
        // in-memory models on ONE shared items instance (items for the material spend, facility
        // for the freshness stamp) and return the bus + the facility backend wired to that same
        // items model. The Gold UPDATE happens BEFORE the load so HasStack reads the known
        // amount (load-then-UPDATE would leave HasStack seeing the ~1000 seed). New Game already
        // seeds one Gold (item_no 1) stack row, so SetItemAmount UPDATEs that single row — never
        // a second item_no=1 row (which the model + the `WHERE item_no=?` UPDATE would diverge
        // on). Returns the SAME LocalItemModel via the backend so the cross-domain spend hits
        // the populated model, exactly as the DI singleton does in production.
        // Buy 의 GetItem 적립 훅: 시설 구매가 시설의 backing ItemNo(FacilityNo 아님)로
        // 현재 GetItem 퀘스트에 same-tx 적립되는지 검증 (서버 D4 규칙의 오프라인 미러).
        // 이 러너의 다른 Buy 테스트들은 track 모델이 미로드인 LocalTrackBackend 를 와이어링만
        // 하므로 적립이 no-op — 여기서만 로드된 track backend + fake 퀘스트로 검증한다.
        private static async UniTask TestBuyAccumulatesBackingItemQuest()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SetItemAmount(raw, userId, GoldItemNo, 5000L);
            }

            LocalItemModel itemModel = await LoadItemModel(backend);
            var eventBus = new NetworkEventBus();
            var cms = new CmsProvider();

            // 구매할 시설(101)의 backing ItemNo 를 조건으로 하는 fake GetItem 퀘스트
            // (PrevStartDialogueNo==0 → 로드 시 in_progress 파생 — 최초 INSERT 보존 확인).
            CmsFacilityRow facRow = cms.GetFacility(BuyableNo);
            if (facRow == null || facRow.ItemNo <= 0)
            {
                throw new Exception($"facility {BuyableNo} has no backing ItemNo in CMS");
            }
            int backingItemNo = facRow.ItemNo;

            var itemDb = new LocalItemDatabase(backend);
            // Shared facility model — the facility backend loads it AND the track/storage gate
            // reads its placed-storage capacity, so both must reference the same instance.
            var facilityModel = new LocalFacilityModel();
            var trackBackend = new LocalTrackBackend(backend, eventBus,
                new LocalTrackDatabase(backend, itemDb), cms,
                new LocalTrackModel(), itemModel, facilityModel);
            trackBackend.QuestRowsOverride = new List<CmsMainQuestRow>
            {
                new CmsMainQuestRow
                {
                    No = 1,
                    TrackingType = ETrackingType.GetItem,
                    ConditionValue1 = backingItemNo,
                    QuestCount = 99,
                },
            };
            await trackBackend.LoadAndPublishAsync();

            var crewDb = new LocalCrewDatabase(backend); // satisfies the new assignCrew ctor deps
            var crewModel = new LocalCrewModel();
            var fleetModel = new LocalFleetModel();
            var rebuilder = new LocalAssignmentRebuilder(backend, crewDb, crewModel, facilityModel, fleetModel, cms);
            var facilityBackend = new LocalFacilityBackend(
                backend, new LocalFacilityDatabase(backend, itemDb, crewDb),
                eventBus, cms, itemModel, facilityModel, trackBackend,
                crewModel, crewDb, rebuilder);
            await facilityBackend.LoadAndPublishAsync();

            TrackStatus captured = null;
            Action<TrackStatus> handler = s => captured = s;
            eventBus.Subscribe(handler);
            NetworkResponse<FacilityBuy> resp;
            try
            {
                resp = await facilityBackend.BuyAsync((FacilityNo)BuyableNo);
            }
            finally
            {
                eventBus.Unsubscribe(handler);
            }
            if (!resp.IsSuccess)
            {
                throw new Exception($"Buy IsSuccess=false, Code={CodeOfBuy(resp)}");
            }

            // (a) TrackStatus 재발행 + backing item 으로 +1 적립.
            if (captured == null || captured.MainQuest.No.Value != 1 ||
                captured.MainQuest.Count != 1)
            {
                throw new Exception($"buy should accumulate +1 on backing item " +
                    $"{backingItemNo}, got count={captured?.MainQuest?.Count}");
            }

            // (b) same-tx 영속화 + rowless 최초 INSERT 가 파생 in_progress 를 보존.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                long dbCount = raw.ExecuteScalar<long>(
                    "SELECT count FROM main_quests WHERE user_id = ?", userId);
                int dbState = raw.ExecuteScalar<int>(
                    "SELECT state FROM main_quests WHERE user_id = ?", userId);
                if (dbCount != 1 || dbState != (int)EQuestState.InProgress)
                {
                    throw new Exception(
                        $"main_quests expected (count:1, state:in_progress), got " +
                        $"({dbCount}, {dbState})");
                }
            }
        }

        private static async UniTask<(NetworkEventBus, LocalFacilityBackend)> SeedGoldAndLoadModels(
            LocalBackendImpl backend, long userId, long goldAmount)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SetItemAmount(raw, userId, GoldItemNo, goldAmount);
            }

            LocalItemModel itemModel = await LoadItemModel(backend);

            var eventBus = new NetworkEventBus();
            LocalFacilityBackend facilityBackend = NewFacilityBackend(backend, eventBus, itemModel);
            await facilityBackend.LoadAndPublishAsync();
            return (eventBus, facilityBackend);
        }

        // Loads the active save's items into a FRESH LocalItemModel via the real
        // LocalItemBackend load path (LoadFrom on the shared instance), and returns that model
        // so a Buy test can hand the SAME instance to the facility backend. A throwaway event
        // bus captures the published ItemStatus (the load publishes one; the Buy test doesn't
        // care about it). The SAME backend is reused so backend.Db re-opens lazily after the
        // preceding reset.
        private static async UniTask<LocalItemModel> LoadItemModel(LocalBackendImpl backend)
        {
            var itemModel = new LocalItemModel();
            var loaderBus = new NetworkEventBus();
            var itemBackend = new LocalItemBackend(
                backend, loaderBus, new LocalItemDatabase(backend), itemModel);
            await itemBackend.LoadAndPublishAsync();
            return itemModel;
        }

        // Sets a stack item's amount to an exact value via a raw keyed connection. New Game
        // seeds exactly one row per stack item_no (folded), so this UPDATE targets that single
        // row — keeping the items table at one row per item_no (the model's by-item_no identity
        // and Buy's `WHERE item_no=?` UPDATE both assume one row per stack no).
        private static void SetItemAmount(
            SQLite.SQLiteConnection raw, long userId, int itemNo, long amount)
        {
            int updated = raw.Execute(
                "UPDATE items SET amount = ? WHERE user_id = ? AND item_no = ?",
                amount, userId, itemNo);
            if (updated != 1)
            {
                throw new Exception(
                    $"SetItemAmount: UPDATE item_no {itemNo} affected {updated} rows, want 1 " +
                    "(New Game must have seeded exactly one Gold stack row)");
            }
        }

        // The reject code carried by a failed Buy response (ErrorData.Info.Code). Mirrors CodeOf
        // for the FacilityBuy payload; returns NoError when the response has no ErrorData/Info.
        private static EErrorCode CodeOfBuy(NetworkResponse<FacilityBuy> resp)
        {
            if (resp.ErrorData == null || resp.ErrorData.Info == null)
            {
                return EErrorCode.NoError;
            }
            return resp.ErrorData.Info.Code;
        }

        // Constructs the real LocalFacilityBackend under test with a real CmsProvider (Move's
        // IsMovable gate + Buy's CMS row both need CMS). One place so the ctor shape lives in a
        // single spot. itemModel is the SHARED items model Buy spends against; load/Move tests
        // don't touch items, so they pass null and a fresh empty model is created here. Buy
        // tests pass the SAME LocalItemModel they loaded the items into (the cross-domain spend
        // must hit the populated model, mirroring the DI singleton).
        private static LocalFacilityBackend NewFacilityBackend(
            LocalBackendImpl backend, NetworkEventBus eventBus, LocalItemModel itemModel = null)
        {
            LocalItemModel sharedItemModel = itemModel ?? new LocalItemModel();
            // Shared facility model — the facility backend loads/mutates it AND the track backend's
            // storage gate reads its placed-storage capacity, so both reference one instance.
            var sharedFacilityModel = new LocalFacilityModel();
            var sharedCms = new CmsProvider();
            var sharedCrewDb = new LocalCrewDatabase(backend); // satisfies the new assignCrew ctor deps
            var sharedCrewModel = new LocalCrewModel();
            var sharedFleetModel = new LocalFleetModel();
            var sharedRebuilder = new LocalAssignmentRebuilder(backend, sharedCrewDb, sharedCrewModel, sharedFacilityModel, sharedFleetModel, sharedCms);
            return new LocalFacilityBackend(
                backend, new LocalFacilityDatabase(backend, new LocalItemDatabase(backend), sharedCrewDb),
                eventBus, sharedCms,
                sharedItemModel, sharedFacilityModel,
                new LocalTrackBackend(backend, eventBus,
                    new LocalTrackDatabase(backend, new LocalItemDatabase(backend)),
                    sharedCms, new LocalTrackModel(), sharedItemModel,
                    sharedFacilityModel),
                sharedCrewModel, sharedCrewDb, sharedRebuilder);
        }

        // Inserts one facility row via a raw keyed connection. `null` binds SQL NULL for the
        // nullable producing_start_us column; '{}' is the opt JSON blob (NOT NULL with a
        // default, supplied explicitly). The live schema has no save_version column
        // (Migration #2), so the INSERT omits it.
        private static void SeedFacility(
            SQLite.SQLiteConnection raw, long userId, long facilityId, int facilityNo,
            int state, int posX, int posY)
        {
            raw.Execute(
                "INSERT INTO facilities (user_id, facility_id, facility_no, state, pos_x, " +
                "pos_y, producing_item_no, produced_count, producing_start_us, opt) " +
                "VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)",
                userId, facilityId, facilityNo, state, posX, posY,
                0, 0, null, "{}");
        }

        // Reads the raw facility row (state/pos_x/pos_y) via our own keyed connection and
        // asserts it matches expectations. DrainAndResetPoolAsync FIRST — the preceding Move
        // ran a tx write AND awaited BackupVerifiedAsync on the shared async pool, and a bare
        // OpenRaw mid-write crashes the editor.
        private static void AssertRawFacility(
            long userId, long facilityId, int expectState, int expectPosX, int expectPosY)
        {
            int state;
            int posX;
            int posY;
            using (var raw = OpenRaw())
            {
                state = raw.ExecuteScalar<int>(
                    "SELECT state FROM facilities WHERE user_id = ? AND facility_id = ?",
                    userId, facilityId);
                posX = raw.ExecuteScalar<int>(
                    "SELECT pos_x FROM facilities WHERE user_id = ? AND facility_id = ?",
                    userId, facilityId);
                posY = raw.ExecuteScalar<int>(
                    "SELECT pos_y FROM facilities WHERE user_id = ? AND facility_id = ?",
                    userId, facilityId);
            }
            if (state != expectState || posX != expectPosX || posY != expectPosY)
            {
                throw new Exception(
                    $"raw DB facility id={facilityId}: (state={state},pos=({posX},{posY})), " +
                    $"want (state={expectState},pos=({expectPosX},{expectPosY}))");
            }
        }

        // Reads the raw `direction` column for one facility via our own keyed connection.
        // DrainAndResetPoolAsync FIRST — a preceding Move ran a tx write AND awaited
        // BackupVerifiedAsync on the shared async pool, and a bare OpenRaw mid-write crashes the
        // editor. Returns the value so the direction tests can assert it without threading a
        // direction param through the shared AssertRawFacility (which has 7+ callers — keeping
        // the direction check local to the new tests keeps the diff minimal).
        private static async UniTask<int> ReadRawDirection(long userId, long facilityId)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                return raw.ExecuteScalar<int>(
                    "SELECT direction FROM facilities WHERE user_id = ? AND facility_id = ?",
                    userId, facilityId);
            }
        }

        // Asserts a published/returned Facility DTO's State/PosX/PosY. `where` tags the
        // failure (event vs no-op data) so a mismatch is unambiguous.
        private static void AssertFacility(
            Facility f, int expectState, int expectPosX, int expectPosY, string where)
        {
            if ((int)f.State != expectState)
            {
                throw new Exception($"{where} Facility.State={(int)f.State}, want {expectState}");
            }
            if (f.PosX != expectPosX || f.PosY != expectPosY)
            {
                throw new Exception(
                    $"{where} Facility pos=({f.PosX},{f.PosY}), want ({expectPosX},{expectPosY})");
            }
        }

        // The reject code carried by a failed Move response (ErrorData.Info.Code). Returns
        // NoError when the response has no ErrorData/Info so an assertion fails clearly rather
        // than NREs.
        private static EErrorCode CodeOf(NetworkResponse<FacilityMove> resp)
        {
            if (resp.ErrorData == null || resp.ErrorData.Info == null)
            {
                return EErrorCode.NoError;
            }
            return resp.ErrorData.Info.Code;
        }

        // Finds the published facility with the given id (the FacilityId wraps a ulong; the
        // seeded long id round-trips through ulong). Throws when absent so a missing row is a
        // clear test failure rather than a NullReferenceException downstream.
        private static Facility FindById(FacilityStatus status, long facilityId)
        {
            ulong want = (ulong)facilityId;
            foreach (Facility f in status.Facilities)
            {
                if (f.Id.Value == want)
                {
                    return f;
                }
            }
            throw new Exception($"facility id={facilityId} not found in published FacilityStatus");
        }

        // Row POCO for the raw facility-seed read in the New-Game seed test. sqlite-net maps
        // the columns onto these settable properties (the production FacilityRow lives in
        // Assembly-CSharp and is not reachable from this editor assembly).
        private sealed class FacilitySeedRow
        {
            [SQLite.Column("state")]
            public int State { get; set; }

            [SQLite.Column("pos_x")]
            public int PosX { get; set; }

            [SQLite.Column("pos_y")]
            public int PosY { get; set; }
        }

        // Opens our OWN keyed raw (synchronous) connection to the test DB, mirroring
        // LocalBackend.OpenKeyedAsync. Used only for white-box row seeding/inspection;
        // the caller must DrainAndResetPoolAsync() first so the file is unlocked.
        private static SQLite.SQLiteConnection OpenRaw()
        {
            byte[] key = SaveKeyDerivation.DeriveKey(TestSteamId);
            var connString = new SQLite.SQLiteConnectionString(
                TestDbPath(),
                SQLite.SQLiteOpenFlags.Create | SQLite.SQLiteOpenFlags.ReadWrite | SQLite.SQLiteOpenFlags.FullMutex,
                storeDateTimeAsTicks: false,
                key: key);
            return new SQLite.SQLiteConnection(connString);
        }

        private static string TestDbPath()
        {
            return System.IO.Path.Combine(
                Application.persistentDataPath, $"LocalBackend_{TestSteamId}.db");
        }

        // Minimal ILobbyClient stub for constructing an ItemStore in TestBuySuccess. ItemStore
        // wires OnSessionExpired in its ctor (via the ILobbyClient.OnSessionExpired event) and
        // unsubscribes in Dispose, so a real-but-do-nothing implementation is required. All Req*
        // methods throw NotImplementedException — none are called during the test (we drive the
        // Store exclusively through NetworkEventBus events, mirroring production). Mirrors the
        // StubLobbyClient pattern in RunItemStoreBusinessTests.
        private sealed class StubLobbyClient : ILobbyClient
        {
            public NetworkSession Session => null;
            public event Action OnSessionExpired;
            public event Action<string> OnNetworkError;
            public event Action<Proto> OnServerError;

            // Suppress "event never used" warnings — the events exist to satisfy ILobbyClient
            // and are wired by ItemStore; the test never raises them.
            private void UnusedTouch()
            {
                OnSessionExpired?.Invoke();
                OnNetworkError?.Invoke(string.Empty);
                OnServerError?.Invoke(null);
            }

            public void On<T>(Action<T> handler) { }
            public void Off<T>(Action<T> handler) { }

            public UniTask<NetworkResponse<Login>> ReqDevLogin(
                string a, string p,
                Action<Login> s = null, Action<Proto> e = null)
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
                FacilityNo no, Action<FacilityBuy> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<FacilityLevelUpStorage>> ReqFacilityLevelUpStorage(
                FacilityId id, Action<FacilityLevelUpStorage> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatStorageLevel>> ReqCheatStorageLevel(
                int level, Action<CheatStorageLevel> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CrewStatus>> ReqCrewStatus(
                Action<CrewStatus> s = null, Action<Proto> e = null)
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
            public UniTask<NetworkResponse<FleetAssignCrew>> ReqFleetAssignCrew(
                ShipId shipId, List<CrewNo> crewNos,
                Action<FleetAssignCrew> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatItem>> ReqCheatItem(
                ItemNo no, long amt, int lv = 0,
                Action<CheatItem> s = null, Action<Proto> e = null)
                => throw new NotImplementedException();
            public UniTask<NetworkResponse<CheatNewUniqueItem>> ReqCheatNewUniqueItem(
                ItemNo no, Action<CheatNewUniqueItem> s = null, Action<Proto> e = null)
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
        }

        // --- Keep test bodies (Phase 4, the go facility.go handleKeep mirror) ---

        // Keep success: find a CMS facility No that is IsKeepable (data-driven — no hard-coded
        // No), seed it Placed WITH crew/producing set (proving Keep zeroes them) and
        // produced_count=0 (the gate requires it), load the model, subscribe to FacilityKeep,
        // KeepAsync(id). Asserts: IsSuccess, the event fired with State=Inventory at (0,0) and
        // crew/producing zeroed, AND the raw DB row updated (state=Inventory, pos 0/0,
        // assigned_crew_no=0, producing_item_no=0). The inverse of TestMovePlacement.
        private static async UniTask TestKeepSuccess()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            int keepableNo = FindKeepableFacilityNo();
            if (keepableNo == 0)
            {
                Debug.Log(
                    "[RunLocalFacilityTests] no IsKeepable facility in CMS — Keep success branch " +
                    "not data-reachable");
                return;
            }

            const long facilityId = 501L;
            // Seed Placed at (5,6) WITH a crew + producing item set so the Keep is proven to
            // zero them; produced_count=0 so the produced-count gate passes.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, facilityId, keepableNo, state: 1,
                    posX: 5, posY: 6, producedCount: 0, producingItemNo: 9);
                // Assign a Facility-type crew (crew_no=2) to this facility so the Keep
                // clears-crew branch is exercised via the derived assignment path
                // (crews.assigned_id, not facilities.assigned_crew_no which was dropped in
                // Migration_0006). New-game seed already inserted a row for crew_no=2, so
                // UPDATE rather than INSERT to avoid a UNIQUE constraint failure.
                raw.Execute(
                    "UPDATE crews SET assigned_id = ?, ship_cabin_idx = 0 " +
                    "WHERE user_id = ? AND crew_no = 2",
                    facilityId, userId);
            }

            var eventBus = new NetworkEventBus();
            LocalFacilityBackend facilityBackend = NewFacilityBackend(backend, eventBus);
            await facilityBackend.LoadAndPublishAsync();

            FacilityKeep published = null;
            Action<FacilityKeep> handler = k => published = k;
            eventBus.Subscribe(handler);
            NetworkResponse<FacilityKeep> resp;
            try
            {
                resp = await facilityBackend.KeepAsync((FacilityId)(ulong)facilityId);
            }
            finally
            {
                eventBus.Unsubscribe(handler);
            }

            if (!resp.IsSuccess)
            {
                throw new Exception($"Keep IsSuccess=false (want true), Code={CodeOfKeep(resp)}");
            }
            if (published == null || published.Facility == null)
            {
                throw new Exception("FacilityKeep event not published");
            }
            // State→Inventory(0), pos zeroed.
            AssertFacility(published.Facility, expectState: 0, expectPosX: 0, expectPosY: 0, "event");
            if ((int)published.Facility.AssignedCrewNo != 0)
            {
                throw new Exception(
                    $"Keep event AssignedCrewNo={(int)published.Facility.AssignedCrewNo}, want 0");
            }
            if ((int)published.Facility.ProducingItemNo != 0)
            {
                throw new Exception(
                    $"Keep event ProducingItemNo={(int)published.Facility.ProducingItemNo}, want 0");
            }

            // Raw DB: state=Inventory, pos 0/0, producing zeroed; crew cleared via derived path
            // (crews.assigned_id = 0, not a facility column — dropped in Migration_0006).
            // Drain first — Keep ran a tx write AND awaited BackupVerifiedAsync (heavier pool
            // activity).
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                List<FacilityKeepRow> rows = raw.Query<FacilityKeepRow>(
                    "SELECT state, pos_x, pos_y, producing_item_no " +
                    "FROM facilities WHERE user_id = ? AND facility_id = ?",
                    userId, facilityId);
                if (rows.Count != 1)
                {
                    throw new Exception($"kept facility row count={rows.Count}, want 1");
                }
                FacilityKeepRow r = rows[0];
                if (r.State != (int)EFacilityState.Inventory)
                {
                    throw new Exception(
                        $"kept facility state={r.State}, want Inventory " +
                        $"({(int)EFacilityState.Inventory})");
                }
                if (r.PosX != 0 || r.PosY != 0)
                {
                    throw new Exception($"kept facility pos=({r.PosX},{r.PosY}), want (0,0)");
                }
                if (r.ProducingItemNo != 0)
                {
                    throw new Exception(
                        $"kept facility producing_item_no={r.ProducingItemNo}, want 0");
                }

                // Verify the derived crew assignment was cleared: Keep must set
                // crews.assigned_id = 0 for any crew that was assigned to this facility.
                var assignedIdRows = raw.Query<CrewAssignedIdRow>(
                    "SELECT assigned_id FROM crews WHERE user_id = ? AND crew_no = 2",
                    userId);
                if (assignedIdRows.Count != 1)
                {
                    throw new Exception(
                        $"crew row count after Keep={assignedIdRows.Count}, want 1");
                }
                if (assignedIdRows[0].AssignedId != 0)
                {
                    throw new Exception(
                        $"crew assigned_id after Keep={assignedIdRows[0].AssignedId}, want 0");
                }
            }
        }

        // Keep reject (not Placed): seed an Inventory facility (state=0) with a keepable No,
        // load, KeepAsync(id). The state gate (only Placed may Keep) rejects InvalidState; the
        // DB row stays Inventory (no write).
        private static async UniTask TestKeepRejectNotPlaced()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            int keepableNo = FindKeepableFacilityNo();
            if (keepableNo == 0)
            {
                Debug.Log(
                    "[RunLocalFacilityTests] no IsKeepable facility in CMS — not-Placed Keep not " +
                    "reachable");
                return;
            }

            const long facilityId = 502L;
            (_, LocalFacilityBackend facilityBackend) =
                await SeedAndLoad(backend, userId, facilityId, keepableNo,
                    state: 0, posX: 0, posY: 0);

            NetworkResponse<FacilityKeep> resp =
                await facilityBackend.KeepAsync((FacilityId)(ulong)facilityId);

            if (resp.IsSuccess)
            {
                throw new Exception("Keep IsSuccess=true for a non-Placed facility (want false)");
            }
            EErrorCode code = CodeOfKeep(resp);
            if (code != EErrorCode.InvalidState)
            {
                throw new Exception($"not-Placed Keep Code={code}, want InvalidState");
            }
            // The reject must NOT have written: still Inventory at its seeded coords.
            AssertRawFacility(userId, facilityId, expectState: 0, expectPosX: 0, expectPosY: 0);
        }

        // Keep reject (ProducedCount>0): seed a Placed, keepable facility WITH produced_count>0,
        // load, KeepAsync(id). The produced-count gate rejects InvalidState (collect first); the
        // DB row stays Placed (no write).
        private static async UniTask TestKeepRejectHasProduced()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            int keepableNo = FindKeepableFacilityNo();
            if (keepableNo == 0)
            {
                Debug.Log(
                    "[RunLocalFacilityTests] no IsKeepable facility in CMS — produced>0 Keep not " +
                    "reachable");
                return;
            }

            const long facilityId = 503L;
            const int seedPosX = 3;
            const int seedPosY = 4;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, facilityId, keepableNo, state: 1,
                    posX: seedPosX, posY: seedPosY, producedCount: 5, producingItemNo: 0);
            }

            var eventBus = new NetworkEventBus();
            LocalFacilityBackend facilityBackend = NewFacilityBackend(backend, eventBus);
            await facilityBackend.LoadAndPublishAsync();

            NetworkResponse<FacilityKeep> resp =
                await facilityBackend.KeepAsync((FacilityId)(ulong)facilityId);

            if (resp.IsSuccess)
            {
                throw new Exception("Keep IsSuccess=true with ProducedCount>0 (want false)");
            }
            EErrorCode code = CodeOfKeep(resp);
            if (code != EErrorCode.InvalidState)
            {
                throw new Exception($"produced>0 Keep Code={code}, want InvalidState");
            }
            // The reject must NOT have written: still Placed at its seeded coords.
            AssertRawFacility(userId, facilityId, expectState: 1,
                expectPosX: seedPosX, expectPosY: seedPosY);
        }

        // Keep reject (not keepable): seed a Placed facility whose No is ABSENT from CMS (the
        // same NoAbsentFromCms the Move not-movable case uses), load, KeepAsync(id).
        // cms.GetFacility returns null -> InvalidState (same branch as IsKeepable=false). The DB
        // row stays Placed (no write). (CMS data has no IsKeepable=0 facility to seed directly,
        // so the CMS-absent No exercises the same `row == null || !row.IsKeepable` branch — the
        // same technique the Move not-movable case uses for the all-IsMovable=1 data.)
        private static async UniTask TestKeepRejectNotKeepable()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long facilityId = 504L;
            const int seedPosX = 2;
            const int seedPosY = 2;
            (_, LocalFacilityBackend facilityBackend) =
                await SeedAndLoad(backend, userId, facilityId, NoAbsentFromCms,
                    state: 1, posX: seedPosX, posY: seedPosY);

            NetworkResponse<FacilityKeep> resp =
                await facilityBackend.KeepAsync((FacilityId)(ulong)facilityId);

            if (resp.IsSuccess)
            {
                throw new Exception("Keep IsSuccess=true for a not-keepable facility (want false)");
            }
            EErrorCode code = CodeOfKeep(resp);
            if (code != EErrorCode.InvalidState)
            {
                throw new Exception($"not-keepable Keep Code={code}, want InvalidState");
            }
            // The reject must NOT have written: the DB row stays at its seeded coords/state.
            AssertRawFacility(userId, facilityId, expectState: 1,
                expectPosX: seedPosX, expectPosY: seedPosY);
        }

        // Keep reject (not-found): load an (otherwise valid) model, then KeepAsync(99999) for a
        // facility id absent from the model. Asserts !IsSuccess and InvalidParam (mirror Move's
        // not-found).
        private static async UniTask TestKeepRejectNotFound()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            // Seed one unrelated facility so the model is non-empty and loaded-for-this-save;
            // the Keep targets a DIFFERENT, absent id.
            (_, LocalFacilityBackend facilityBackend) =
                await SeedAndLoad(backend, userId, 505L, MovableNo,
                    state: 1, posX: 1, posY: 1);

            NetworkResponse<FacilityKeep> resp =
                await facilityBackend.KeepAsync((FacilityId)(ulong)99999L);

            if (resp.IsSuccess)
            {
                throw new Exception("Keep IsSuccess=true for a non-existent facility (want false)");
            }
            EErrorCode code = CodeOfKeep(resp);
            if (code != EErrorCode.InvalidParam)
            {
                throw new Exception($"not-found Keep Code={code}, want InvalidParam");
            }
        }

        // --- Keep helpers ---

        // Scans live CMS for the first facility No whose CMS row is IsKeepable, so the Keep
        // success / state / produced gates can be exercised against real data (not a hard-coded
        // No). Returns 0 when no keepable facility exists (the Keep success/state/produced cases
        // then skip with a note — the not-keepable + not-found cases do not need a keepable No).
        private static int FindKeepableFacilityNo()
        {
            foreach (CmsFacilityRow facRow in CmsManager.GetAllFacilityRows())
            {
                if (facRow.IsKeepable)
                {
                    return facRow.No;
                }
            }
            return 0;
        }

        // Raw-seeds a facility row with explicit produced_count / producing_item_no — the Keep
        // tests need to control these (Keep is gated on produced_count==0 and proves it zeroes
        // producing). The plain SeedFacility leaves both 0, so this is the richer variant for
        // the Keep cases. assigned_crew_no was dropped in Migration_0006; crew assignment now
        // lives in crews.assigned_id (see TestKeepClearsAssignedCrew). `null` binds SQL NULL for
        // producing_start_us; '{}' is the opt JSON blob.
        private static void SeedFacilityFull(
            SQLite.SQLiteConnection raw, long userId, long facilityId, int facilityNo,
            int state, int posX, int posY, int producedCount, int producingItemNo)
        {
            raw.Execute(
                "INSERT INTO facilities (user_id, facility_id, facility_no, state, pos_x, " +
                "pos_y, producing_item_no, produced_count, producing_start_us, opt) " +
                "VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)",
                userId, facilityId, facilityNo, state, posX, posY,
                producingItemNo, producedCount, null, "{}");
        }

        // The reject code carried by a failed Keep response (ErrorData.Info.Code). Mirrors
        // CodeOf / CodeOfBuy for the FacilityKeep payload; returns NoError when the response has
        // no ErrorData/Info so an assertion fails clearly rather than NREs.
        private static EErrorCode CodeOfKeep(NetworkResponse<FacilityKeep> resp)
        {
            if (resp.ErrorData == null || resp.ErrorData.Info == null)
            {
                return EErrorCode.NoError;
            }
            return resp.ErrorData.Info.Code;
        }

        // Row POCO for the Keep raw row read — reads state/pos/producing_item_no to verify Keep
        // zeroed them. assigned_crew_no was dropped in Migration_0006; crew clearing is now
        // verified via the crews table (see CrewAssignedIdRow below).
        private sealed class FacilityKeepRow
        {
            [SQLite.Column("state")]
            public int State { get; set; }

            [SQLite.Column("pos_x")]
            public int PosX { get; set; }

            [SQLite.Column("pos_y")]
            public int PosY { get; set; }

            [SQLite.Column("producing_item_no")]
            public int ProducingItemNo { get; set; }
        }

        // Row POCO for verifying crews.assigned_id after Keep — Keep must clear the crew's
        // assignment by setting assigned_id = 0 (the derived crew-assignment path, post-
        // Migration_0006).
        private sealed class CrewAssignedIdRow
        {
            [SQLite.Column("assigned_id")]
            public long AssignedId { get; set; }
        }

        // Constructs a real LocalSaveDatabase (the Save domain's DB half) over the test
        // LocalBackend, wired with the 5 domain DBs its New-Game seed composite needs — the
        // same nested graph VContainer builds in production. Routed through one helper so the
        // nested construction is not copy-pasted at every LocalSaveBackend test site.
        private static LocalSaveDatabase NewSaveDb(LocalBackendImpl backend)
        {
            var crewDb = new LocalCrewDatabase(backend); // satisfies the new assignCrew ctor deps
            return new LocalSaveDatabase(
                backend,
                new LocalItemDatabase(backend),
                new LocalFacilityDatabase(backend, new LocalItemDatabase(backend), crewDb),
                new LocalFleetDatabase(backend),
                new LocalMailDatabase(backend, new LocalItemDatabase(backend)),
                crewDb);
        }

    }
}
#endif
