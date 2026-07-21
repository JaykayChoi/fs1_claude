#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Backend.Local;
using FS1.Backend.Local.World;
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
    // Facility localbackend load + Move — verifies (a) the facilities table create and the load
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

        // --- Production constants (real CMS rows, confirmed against the localbackend Production /
        // Facility / Item / Crew / StorageLevel CSVs at write time) ---

        // FacilityNo 101 = a buyable PRODUCTION facility. Its production recipes No 1..7 are
        // material-FREE (MaterialItemNos empty), so an addProducedCount on No 101 settles
        // produced = timeCount with NO material consumption (the empty-materials branch).
        private const int ProductionFacilityNo = 101;

        // Production recipe No 1 (FacilityNo 101): product 3000 (Wheat, a Goods item) x1,
        // material-FREE, DurationSec 120. The happy-flow + empty-materials recipe.
        private const int FreeRecipeNo = 1;
        private const int FreeRecipeProductNo = 3000;
        private const int FreeRecipeDurationSec = 120;

        // Production recipe No 2 (FacilityNo 101): a DIFFERENT material-free recipe (product
        // 3001), used by the same-recipe / change-to cases that need a second valid No on 101.
        private const int FreeRecipeNo2 = 2;

        // FacilityNo 123 = a production facility whose recipes consume materials. Seeded
        // directly (not bought) — these tests drive its production flow, not its purchase.
        private const int MaterialFacilityNo = 123;

        // Production recipe No 30 (FacilityNo 123): material 3000 (Wheat) x1 → product 3029
        // (Flour) x1, DurationSec 168. The single-material recipe for the material-sufficient /
        // material-limited branches.
        private const int MaterialRecipeNo = 30;
        private const int MaterialRecipeMaterialNo = 3000;
        private const int MaterialRecipeProductNo = 3029;
        private const int MaterialRecipeDurationSec = 168;

        // Production recipe No 31 (FacilityNo 123): materials 3001 (Bean) + 3002 (Corn) x(1,1)
        // → product 3030, DurationSec 108. The MULTI-material recipe (consumes both).
        private const int MultiMaterialRecipeNo = 31;
        private const int MultiMaterialNoA = 3001;
        private const int MultiMaterialNoB = 3002;
        private const int MultiMaterialDurationSec = 108;

        // FacilityNo 30 = the only Storage-type facility (FacilityType=Storage), opt
        // {"level":N}. A Placed storage is REQUIRED for any Goods grant (getProducedItems products
        // are Goods) to pass the LocalStorageGuard — every getProducedItems success case seeds one.
        private const int StorageFacilityNo = 30;

        // The level-1 storage Goods capacity, READ LIVE from CMS (CmsStorageLevel No 1) — never a
        // hard-coded constant. This is the SAME authority the production gate reads
        // (LocalFacilityModel.PlacedStorageCapacity → cms.GetStorageLevel(level).Capacity), so the
        // overflow / headroom scenarios below stay cap-agnostic and track the data instead of a
        // stale magic number. CmsManager.Initialize() runs in RunAllTestsAsync before any case.
        private static int StorageLevel1Capacity => CmsManager.GetStorageLevel(1).Capacity;

        // A higher storage level for the harvest-all ResponseDelta case, which seeds a prior stack
        // (100) PLUS a fresh harvest (3). A higher CMS StorageLevel gives ample headroom so the
        // post-state (103) fits and the case exercises the delta-vs-post-state distinction rather
        // than a storage reject.
        private const int HighStorageLevel = 5;

        // Facility-type crew No 2 (CrewAssignType=Facility — may work any facility) —
        // seeded by New Game (item 5001 routes into crews). Used by every production test
        // that needs a crew (production only ticks WITH a crew assigned).
        private const int FacilityCrewNo = 2;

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

            await Run("Move reject: 이동불가(IsMovable/CMS無) → !IsSuccess, FacilityNotMovable, DB 불변",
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

            await Run("L-8/L-9 Buy 라우터: 공용 primitive 로 facility 생성 + id parity(이벤트==DB) + " +
                "items 0행(라우터가 facility 를 items 에 쓰지 않음)",
                TestBuyViaRouterNoItemsRow, v => passed += v, e => failed += e);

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

            await Run("BuyPlace: State=Placed → facilities 행 Placed at (x,y,dir) + Gold 차감(1tx) + " +
                "FacilityBuy(Placed)+ItemDiffEvent 만 publish(ItemStatusEvent 無)",
                TestBuyPlaceSuccess, v => passed += v, e => failed += e);

            await Run("BuyKeep: State=Inventory → facilities 행 Inventory at (0,0) + Gold 차감",
                TestBuyKeepInventory, v => passed += v, e => failed += e);

            await Run("BuyPlace reject: 잘못된 direction(2) Placed buy → InvalidParam, items 불변 + " +
                "facilities 행 無 (atomic)",
                TestBuyPlaceRejectBadDirection, v => passed += v, e => failed += e);

            await Run("Keep: Placed/생산0/Keepable 시설 → 성공 + 이벤트(State=Inventory,0,0) + DB(crew/producing 0)",
                TestKeepSuccess, v => passed += v, e => failed += e);

            await Run("Keep reject: Placed 아님(Inventory) → !IsSuccess, FacilityNotPlaced, DB 불변",
                TestKeepRejectNotPlaced, v => passed += v, e => failed += e);

            await Run("Keep reject: ProducedCount>0 → !IsSuccess, FacilityOutputUncollected, DB 불변",
                TestKeepRejectHasProduced, v => passed += v, e => failed += e);

            await Run("Keep reject: 보관불가(IsKeepable/CMS無) → !IsSuccess, FacilityNotKeepable, DB 불변",
                TestKeepRejectNotKeepable, v => passed += v, e => failed += e);

            await Run("Keep reject: 없는 facility → !IsSuccess, InvalidParam",
                TestKeepRejectNotFound, v => passed += v, e => failed += e);

            // --- Production flow (changeProduction / addProducedCount / getProducedItems /
            // assignCrew-clock + the producingStart cheat) — the go integration matrix mirror. ---

            await Run("Production HAPPY: buy/seed→assignCrew→changeProduction→cheat backdate k*dur" +
                "→addProducedCount(+k,materials-,start advanced)→getProducedItems(grant,produced→0)",
                TestProductionHappyFlow, v => passed += v, e => failed += e);

            await Run("changeProduction reject: 같은 production_no → FacilityAlreadyProducing, DB 불변",
                TestChangeProductionRejectSameRecipe, v => passed += v, e => failed += e);

            await Run("changeProduction: with crew → producing_start 설정(non-null)",
                TestChangeProductionWithCrewSetsStart, v => passed += v, e => failed += e);

            await Run("changeProduction: without crew → producing_start null",
                TestChangeProductionWithoutCrewNullStart, v => passed += v, e => failed += e);

            await Run("changeProduction reject: CMS無 production_no → InvalidParam",
                TestChangeProductionRejectInvalidProductionNo, v => passed += v, e => failed += e);

            await Run("changeProduction STOP(0): production_no→0, clock NULL, sticky/crew 유지",
                TestChangeProductionStop, v => passed += v, e => failed += e);

            await Run("changeProduction reject: FacilityNo 불일치 production → InvalidParam",
                TestChangeProductionRejectFacilityNoMismatch, v => passed += v, e => failed += e);

            await Run("changeProduction reject: produced_count>0 → FacilityOutputUncollected, DB 불변",
                TestChangeProductionRejectHasProduced, v => passed += v, e => failed += e);

            await Run("changeProduction reject: ≥1 collectable cycle accrued → FacilityOutputUncollected",
                TestChangeProductionRejectCollectableCycle, v => passed += v, e => failed += e);

            await Run("changeProduction reject: not Placed(Inventory) → FacilityNotPlaced, DB 불변",
                TestChangeProductionRejectNotPlaced, v => passed += v, e => failed += e);

            await Run("changeProduction reject: 없는 facility → InvalidParam",
                TestChangeProductionRejectNotFound, v => passed += v, e => failed += e);

            await Run("addProducedCount reject: production_no==0 → FacilityNoRecipe, DB 불변",
                TestAddProducedCountRejectNoRecipe, v => passed += v, e => failed += e);

            await Run("addProducedCount reject: no crew → FacilityNoCrew, DB 불변",
                TestAddProducedCountRejectNoCrew, v => passed += v, e => failed += e);

            await Run("addProducedCount reject: <1 duration elapsed → FacilityNotReady, DB 불변",
                TestAddProducedCountRejectNotElapsed, v => passed += v, e => failed += e);

            await Run("addProducedCount material-SUFFICIENT: produced=timeCount, start advanced, " +
                "production_no 유지", TestAddProducedCountMaterialSufficient,
                v => passed += v, e => failed += e);

            await Run("addProducedCount material-LIMITED: produced<timeCount, production_no→0, " +
                "start+produced_production_no PRESERVED, crew KEPT", TestAddProducedCountMaterialLimited,
                v => passed += v, e => failed += e);

            await Run("STICKY FLOW: changeProduction→addProducedCount material-exhaust→" +
                "getProducedItems still grants from produced_production_no",
                TestStickyRecipeStopThenCollect, v => passed += v, e => failed += e);

            await Run("addProducedCount zero-materials + elapsed → InsufficientItem, DB 불변",
                TestAddProducedCountZeroMaterialsRejects, v => passed += v, e => failed += e);

            await Run("addProducedCount empty-materials: produced=timeCount, no consumption",
                TestAddProducedCountEmptyMaterials, v => passed += v, e => failed += e);

            await Run("addProducedCount multi-material: 모든 자재 소모(3001,3002)",
                TestAddProducedCountMultiMaterial, v => passed += v, e => failed += e);

            await Run("getProducedItems reject: produced_count==0 → FacilityNothingToCollect, DB 불변",
                TestGetProducedItemsRejectNothing, v => passed += v, e => failed += e);

            await Run("getProducedItems: grant=amount*produced_count, produced_count→0, " +
                "production_no/start preserved", TestGetProducedItemsGrantsAndPreserves,
                v => passed += v, e => failed += e);

            await Run("getProducedItems PARTIAL FILL: storage-cap overflow → grant whole cycles that " +
                "fit, integer leftover kept", TestGetProducedItemsPartialFill,
                v => passed += v, e => failed += e);

            await Run("getProducedItems ZeroFit: storage 가득 → StorageCapacityExceeded, produced 불변",
                TestGetProducedItemsZeroFit, v => passed += v, e => failed += e);

            // --- Harvest-all (getAllProducedItems) — the batch "모두 획득" collect; the go
            // facility_get_all_test.go (TestFacilityGetAll_*) localbackend mirror. ---

            await Run("getAllProducedItems reject: 수확할 시설 없음 → FacilityNothingToCollect, 불변",
                TestGetAllNothingToCollect, v => passed += v, e => failed += e);

            await Run("getAllProducedItems FullFit: 2시설 produced>0 + MAX storage → 둘 다 수확" +
                "(produced→0), 합산 지급, ItemDiff=합산", TestGetAllFullFitMultipleFacilities,
                v => passed += v, e => failed += e);

            await Run("getAllProducedItems Frontier: 제한 headroom, A 전량/B 프론티어(정수잔여)/C 미수확" +
                ", 지급=용량", TestGetAllFrontierPartialFill, v => passed += v, e => failed += e);

            await Run("getAllProducedItems ResponseDelta: 선재고 + 수확 → ItemDiff=수확델타, DB=선재고+델타",
                TestGetAllResponseDiffIsHarvestedDelta, v => passed += v, e => failed += e);

            await Run("getAllProducedItems ZeroFit: storage 가득 → StorageCapacityExceeded, produced 불변",
                TestGetAllZeroFit, v => passed += v, e => failed += e);

            await Run("EXP golden vector (go 병렬): dur120×cyc5→60, dur125×cyc2→24(unit floor), " +
                "집계 (120,5)+(120,3)→96", TestFacilityExpGoldenVector, v => passed += v, e => failed += e);

            await Run("assignCrew clock: assign to crewless w/ production_no → producing_start=now",
                TestAssignCrewClockAssignStampsStart, v => passed += v, e => failed += e);

            await Run("assignCrew unassign(produced==0): 생산 대기 → production_no/start/sticky UNCHANGED, crew 제거",
                TestAssignCrewUnassignKeepsRecipeZeroProduced,
                v => passed += v, e => failed += e);

            await Run("assignCrew unassign(produced>0): 생산 대기 → production_no/start/sticky UNCHANGED, crew 제거",
                TestAssignCrewUnassignKeepsRecipeHasProduced,
                v => passed += v, e => failed += e);

            await Run("cheat facilityProducingStart reject: not producing(no recipe) → FacilityNoRecipe",
                TestCheatProducingStartRejectNotProducing, v => passed += v, e => failed += e);

            await Run("cheat facilityProducingStart reject: 없는 facility → InvalidParam",
                TestCheatProducingStartRejectNotFound, v => passed += v, e => failed += e);

            // --- facility/status BATCH settlement (the go settleAllFacilities localbackend mirror) ---

            await Run("status batch contested: wheat=10, mill A(낮은id)+B 각 ≥10cycle → A 우선 소진, " +
                "총 10, ItemDiffEvent net -10",
                TestStatusBatchContestedMaterial, v => passed += v, e => failed += e);

            await Run("status batch partial: wheat=10, mill A 9cycle → A 9 소진, B owned 1 → B 1 소진, 총 10",
                TestStatusBatchContestedMaterialPartial, v => passed += v, e => failed += e);

            await Run("status batch material-limited STOP: wheat=2, mill 5cycle → produced 2, " +
                "production_no→0(STOP), produced_production_no STICKY, start PRESERVED, ItemDiff -2, DB 0",
                TestStatusBatchMaterialLimitedStop, v => passed += v, e => failed += e);

            await Run("status batch skip non-settleable: settleable mill 1개만 정산, crew無/recipe無는 0, " +
                "무에러 통과",
                TestStatusBatchSkipsNonSettleable, v => passed += v, e => failed += e);

            await Run("status batch idempotent reload: 1차 정산 후 2차 LoadAndPublish 는 무정산 " +
                "(produced_count 불변, 2차 ItemDiffEvent 미발행/빈)",
                TestStatusBatchIdempotentReload, v => passed += v, e => failed += e);

            // --- 선창 (cargo) fallback: docked facility consume draws the itemstore shortfall from
            //     the FirstFleet's cargo (the go ConsumeWithCargoFallback localbackend mirror) ---

            await Run("cargo fallback Buy docked: Gold 부족 + 선창 보충 → 성공, items=invPart 차감, " +
                "cargo 차감, ItemUnloadAllCargo(Fleet) 발행",
                TestBuyCargoFallbackDocked, v => passed += v, e => failed += e);

            await Run("cargo fallback Buy NOT docked: Gold 부족 + 선창 있어도 미집계 → InsufficientItem, " +
                "items/cargo 불변",
                TestBuyCargoFallbackNotDockedRejects, v => passed += v, e => failed += e);

            await Run("cargo fallback addProducedCount docked: 자재 전량 선창 → 정산(produced≥1), " +
                "items 불변, cargo 차감",
                TestAddProducedCountCargoFallbackDocked, v => passed += v, e => failed += e);

            await Run("cargo fallback settle two-facility/one-slot: itemstore=0, cargo wheat=10, " +
                "mill A 전량 / mill B 기아 → 더블스펜드 없음, cargo 비움",
                TestStatusBatchCargoNoDoubleSpend, v => passed += v, e => failed += e);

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
            if (code != EErrorCode.FacilityNotMovable)
            {
                throw new Exception($"not-movable Code={code}, want FacilityNotMovable");
            }
            // The reject must NOT have written: the DB row stays at its seeded coords/state.
            AssertRawFacility(userId, facilityId, expectState: 1,
                expectPosX: seedPosX, expectPosY: seedPosY);
        }

        // No-op (Placed, same coords): seed Placed at (2,2), load, subscribe to FacilityMove,
        // MoveAsync(id, 2, 2). Asserts IsSuccess, the event IS published carrying the UNCHANGED
        // facility (same Id + same state/pos), and the DB is unchanged (no write — go
        // facility.go:155-158, the Placed-only short-circuit). Online go returns the L2C
        // FacilityMove and the client publishes it from the response, so the localbackend no-op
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
            // localbackend we emit both events from the same list.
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
            // what the online NetworkClientBase.DispatchResponseEffects bridge does — localbackend
            // we emit it explicitly so the Store behaves identically in both modes.
            if (publishedDiff == null)
            {
                throw new Exception(
                    "ItemDiffEvent not published — inventory would stay stale in localbackend " +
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
            // the store reports Gold at 4900 — proving the localbackend Buy drives the inventory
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
                        "(localbackend Buy must drive ItemStore exactly like the online bridge)");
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

        // L-8 + L-9: facility/buy goes through the SHARED grant primitive (the localbackend mirror of
        // the go buy→saveFacilitiesBatch unification — buy now mints + writes the facility row via
        // the same InsertFacilityForGrant the L1 router uses), so a bought facility lands in the
        // facilities table with a minted id that EQUALS the published FacilityBuy DTO id (L-8 id
        // parity, single id source), and the router NEVER writes a facility into the items table
        // (L-9: 0 items rows for the facility's backing ItemNo). This is the buy-path complement of
        // the cheat/mail router coverage (RunLocalCheat/Mail), proving all three grant entry points
        // share the one primitive. Materials (Gold) are still deducted — asserted minimally here
        // (TestBuySuccess covers the full material/cargo delta); this case focuses on the
        // facilities-vs-items routing + id parity.
        private static async UniTask TestBuyViaRouterNoItemsRow()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long goldBefore = 5000L;
            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend) =
                await SeedGoldAndLoadModels(backend, userId, goldBefore);

            // The facility's backing ItemNo — the item_no a facility grant must NOT land in items
            // under (the L-9 0-items-rows assertion). cms.GetFacility(BuyableNo).ItemNo is the
            // facility's associated item (used by the per-type cap), mirroring the go server.
            var cms = new CmsProvider();
            CmsFacilityRow facRow = cms.GetFacility(BuyableNo);
            if (facRow == null || facRow.ItemNo <= 0)
            {
                throw new Exception($"facility {BuyableNo} has no backing ItemNo in CMS");
            }
            int backingItemNo = facRow.ItemNo;

            FacilityBuy publishedBuy = null;
            Action<FacilityBuy> buyHandler = b => publishedBuy = b;
            eventBus.Subscribe(buyHandler);
            NetworkResponse<FacilityBuy> resp;
            try
            {
                resp = await facilityBackend.BuyAsync((FacilityNo)BuyableNo);
            }
            finally
            {
                eventBus.Unsubscribe(buyHandler);
            }

            if (!resp.IsSuccess)
            {
                throw new Exception($"Buy IsSuccess=false, Code={CodeOfBuy(resp)}");
            }
            if (publishedBuy == null || publishedBuy.Facility == null)
            {
                throw new Exception("Buy did not publish a FacilityBuy event");
            }
            long eventFacilityId = (long)(ulong)publishedBuy.Facility.Id;
            if (eventFacilityId == 0)
            {
                throw new Exception("FacilityBuy.Facility.Id is 0 (the minted id must be non-zero)");
            }

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                // L-8 id parity: exactly one facilities row for BuyableNo, and its facility_id
                // equals the published DTO id (the single minted id — DB == event == model).
                List<long> facilityIds = raw.QueryScalars<long>(
                    "SELECT facility_id FROM facilities WHERE user_id = ? AND facility_no = ?",
                    userId, BuyableNo);
                if (facilityIds.Count != 1)
                {
                    throw new Exception(
                        $"facilities rows for facility_no {BuyableNo}: {facilityIds.Count}, want 1");
                }
                if (facilityIds[0] != eventFacilityId)
                {
                    throw new Exception(
                        $"L-8 id parity: raw facilities.facility_id={facilityIds[0]}, " +
                        $"FacilityBuy.Facility.Id={eventFacilityId} (must be equal)");
                }

                // L-9: the facility's backing ItemNo must have ZERO items rows — the shared grant
                // primitive writes the facility into the facilities table, never into items. (Gold
                // is item_no 1; the backing item_no differs from Gold, so a 0 count is meaningful.)
                int backingItemRows = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM items WHERE user_id = ? AND item_no = ?",
                    userId, backingItemNo);
                if (backingItemRows != 0)
                {
                    throw new Exception(
                        $"L-9: buy created {backingItemRows} items rows for the facility's backing " +
                        $"item_no {backingItemNo}, want 0 (the router must not write a facility into items)");
                }

                // Materials were spent (the buy still deducts Gold) — a minimal sanity check.
                long rawGold = raw.ExecuteScalar<long>(
                    "SELECT amount FROM items WHERE user_id = ? AND item_no = ?",
                    userId, GoldItemNo);
                if (rawGold != goldBefore - BuyableGoldCost)
                {
                    throw new Exception(
                        $"raw Gold amount={rawGold}, want {goldBefore - BuyableGoldCost} (materials spent)");
                }
            }
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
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
        // localbackend `items` table (ItemTypeEx.BelongsInItemsTable — i.e. not a facility/crew-type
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
        // 현재 GetItem 퀘스트에 same-tx 적립되는지 검증 (서버 D4 규칙의 localbackend 미러).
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
            var trackModel = new LocalTrackModel();
            var trackDb = new LocalTrackDatabase(backend, itemDb);
            var trackFleetModel = new LocalFleetModel();
            var trackCrewModel = new LocalCrewModel();
            var trackBackend = new LocalTrackBackend(backend, eventBus,
                trackDb, cms,
                trackModel, itemModel, facilityModel, new LocalItemWorld(itemModel, cms),
                new LocalTrackWorld(backend, trackDb, cms, trackModel, itemModel, facilityModel,
                    trackFleetModel, trackCrewModel, new LocalUserModel()));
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
            var fleetDb = new LocalFleetDatabase(backend);
            var rebuilder = new LocalAssignmentRebuilder(backend, crewDb, crewModel, facilityModel, fleetModel, cms);
            var facilityBackend = new LocalFacilityBackend(
                backend, new LocalFacilityDatabase(backend, itemDb, crewDb, fleetDb),
                eventBus, cms, itemModel, facilityModel, trackBackend,
                crewModel, crewDb, rebuilder, fleetModel, fleetDb, new LocalItemWorld(itemModel, cms), new LocalFleetWorld(fleetModel, cms, rebuilder), new LocalFacilityWorld(rebuilder));
            await facilityBackend.LoadAndPublishAsync();

            // 적립 경로(ApplyAndPublish)는 온라인 패리티로 TrackDiffEvent 를 publish 한다.
            FS1.Network.TrackDiffEvent captured = null;
            Action<FS1.Network.TrackDiffEvent> handler = e => captured = e;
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

            // (a) TrackDiffEvent 발행 + backing item 으로 +1 적립 delta.
            if (captured == null || captured.TrackDiff?.MainQuest == null ||
                captured.TrackDiff.MainQuest.No.Value != 1 ||
                captured.TrackDiff.MainQuest.Count != 1)
            {
                throw new Exception($"buy should accumulate +1 on backing item " +
                    $"{backingItemNo}, got count={captured?.TrackDiff?.MainQuest?.Count}");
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
            var sharedFleetDb = new LocalFleetDatabase(backend);
            var sharedRebuilder = new LocalAssignmentRebuilder(backend, sharedCrewDb, sharedCrewModel, sharedFacilityModel, sharedFleetModel, sharedCms);
            var sharedTrackModel = new LocalTrackModel();
            var sharedTrackDb = new LocalTrackDatabase(backend, new LocalItemDatabase(backend));
            return new LocalFacilityBackend(
                backend, new LocalFacilityDatabase(backend, new LocalItemDatabase(backend), sharedCrewDb, sharedFleetDb),
                eventBus, sharedCms,
                sharedItemModel, sharedFacilityModel,
                new LocalTrackBackend(backend, eventBus,
                    sharedTrackDb,
                    sharedCms, sharedTrackModel, sharedItemModel,
                    sharedFacilityModel, new LocalItemWorld(sharedItemModel, sharedCms),
                    new LocalTrackWorld(backend, sharedTrackDb, sharedCms, sharedTrackModel, sharedItemModel,
                        sharedFacilityModel, sharedFleetModel, sharedCrewModel, new LocalUserModel())),
                sharedCrewModel, sharedCrewDb, sharedRebuilder,
                sharedFleetModel, sharedFleetDb,
                new LocalItemWorld(sharedItemModel, sharedCms),
                new LocalFleetWorld(sharedFleetModel, sharedCms, sharedRebuilder),
                new LocalFacilityWorld(sharedRebuilder));
        }

        // Inserts one facility row via a raw keyed connection. `null` binds SQL NULL for the
        // nullable producing_start_unix_sec column; '{}' is the opt JSON blob (NOT NULL with a
        // default, supplied explicitly). The live schema has no save_version column
        // (Migration #2), so the INSERT omits it.
        private static void SeedFacility(
            SQLite.SQLiteConnection raw, long userId, long facilityId, int facilityNo,
            int state, int posX, int posY)
        {
            raw.Execute(
                "INSERT INTO facilities (user_id, facility_id, facility_no, state, pos_x, " +
                "pos_y, production_no, produced_count, producing_start_unix_sec, opt) " +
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

        // Opens our OWN raw (synchronous) connection to the test DB for white-box row seeding/inspection;
        // the caller must DrainAndResetPoolAsync() first so the file is unlocked.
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
                FacilityId id, int elapsedSec,
                Action<CheatFacilityProducingStart> s = null, Action<Proto> e = null)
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

        // --- Buy-place (B2) test bodies — the go buy.go State/placement mirror ---

        // BuyPlace success (State=Placed): New Game, overwrite Gold to 5000, load both models,
        // BuyAsync(101, posX=7, posY=8, direction=1, state=Placed). Asserts (in ONE buy tx):
        //   - IsSuccess.
        //   - The published FacilityBuy.Facility is born Placed at (7,8) direction 1.
        //   - Gold deducted by the cost (negative-delta ItemDiffEvent fires).
        //   - ONLY FacilityBuy + ItemDiffEvent publish — NO ItemStatusEvent (the online buy path
        //     emits only those two; the localbackend must match exactly).
        //   - Raw DB: a new facility_no 101 row at State=Placed, pos (7,8), direction 1; Gold
        //     deducted. Proves the placement threaded through model + DB INSERT in the buy tx.
        private static async UniTask TestBuyPlaceSuccess()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long goldBefore = 5000L;
            long goldAfter = goldBefore - BuyableGoldCost; // 4900
            const int placePosX = 7;
            const int placePosY = 8;
            const int placeDir = 1;

            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend) =
                await SeedGoldAndLoadModels(backend, userId, goldBefore);

            FacilityBuy publishedBuy = null;
            ItemDiffEvent publishedDiff = null;
            bool itemStatusFired = false;
            Action<FacilityBuy> buyHandler = b => publishedBuy = b;
            Action<ItemDiffEvent> diffHandler = d => publishedDiff = d;
            Action<ItemStatusEvent> statusHandler = _ => itemStatusFired = true;
            eventBus.Subscribe(buyHandler);
            eventBus.Subscribe(diffHandler);
            eventBus.Subscribe(statusHandler);
            NetworkResponse<FacilityBuy> resp;
            try
            {
                resp = await facilityBackend.BuyAsync(
                    (FacilityNo)BuyableNo, placePosX, placePosY, placeDir,
                    EFacilityState.Placed);
            }
            finally
            {
                eventBus.Unsubscribe(buyHandler);
                eventBus.Unsubscribe(diffHandler);
                eventBus.Unsubscribe(statusHandler);
            }

            if (!resp.IsSuccess)
            {
                throw new Exception(
                    $"BuyPlace IsSuccess=false (want true), Code={CodeOfBuy(resp)}");
            }
            if (publishedBuy == null || publishedBuy.Facility == null)
            {
                throw new Exception("BuyPlace did not publish a FacilityBuy event");
            }
            // The published facility is born PLACED at the requested coords/direction.
            AssertFacility(publishedBuy.Facility, expectState: (int)EFacilityState.Placed,
                expectPosX: placePosX, expectPosY: placePosY, where: "BuyPlace event");
            if ((int)publishedBuy.Facility.Direction != placeDir)
            {
                throw new Exception(
                    $"BuyPlace event Direction={(int)publishedBuy.Facility.Direction}, want {placeDir}");
            }

            // The material deduction still rides ItemDiffEvent (negative delta) exactly as the
            // Inventory buy — buy-place changes ONLY the facility row's placement, not the spend.
            if (publishedDiff == null || publishedDiff.Items == null
                || publishedDiff.Items.Count != 1)
            {
                throw new Exception(
                    "BuyPlace must publish an ItemDiffEvent with the Gold deduction (1 item)");
            }
            if ((long)publishedDiff.Items[0].Amount != -BuyableGoldCost)
            {
                throw new Exception(
                    $"BuyPlace ItemDiffEvent Amount={(long)publishedDiff.Items[0].Amount}, " +
                    $"want {-BuyableGoldCost} (negative spend delta)");
            }
            // Events-only invariant: the online buy path emits FacilityBuy + ItemDiffEvent ONLY.
            // An ItemStatusEvent here would diverge from the online bridge (which buys via
            // DispatchResponseEffects emitting only ItemDiff for a spend).
            if (itemStatusFired)
            {
                throw new Exception(
                    "BuyPlace published an ItemStatusEvent — the online buy path emits ONLY " +
                    "FacilityBuy + ItemDiffEvent; localbackend must not emit ItemStatusEvent");
            }

            // --- Raw DB: the row is born Placed at (7,8) direction 1 + Gold deducted (one tx) ---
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
                        $"BuyPlace facilities rows for No={BuyableNo}: count={rows.Count}, want 1");
                }
                if (rows[0].State != (int)EFacilityState.Placed
                    || rows[0].PosX != placePosX || rows[0].PosY != placePosY)
                {
                    throw new Exception(
                        $"BuyPlace row (state={rows[0].State},pos=({rows[0].PosX},{rows[0].PosY})), " +
                        $"want (Placed,{placePosX},{placePosY})");
                }
                int rawDir = raw.ExecuteScalar<int>(
                    "SELECT direction FROM facilities WHERE user_id = ? AND facility_no = ?",
                    userId, BuyableNo);
                if (rawDir != placeDir)
                {
                    throw new Exception(
                        $"BuyPlace row direction={rawDir}, want {placeDir}");
                }
                long rawGold = raw.ExecuteScalar<long>(
                    "SELECT amount FROM items WHERE user_id = ? AND item_no = ?",
                    userId, GoldItemNo);
                if (rawGold != goldAfter)
                {
                    throw new Exception(
                        $"BuyPlace Gold amount={rawGold}, want {goldAfter}");
                }
            }
        }

        // BuyKeep (State=Inventory, the default keep-to-storage intent): New Game, overwrite Gold,
        // BuyAsync(101, 0, 0, 0, Inventory). Asserts the facility lands Inventory at origin
        // (pos 0/0, the legacy buy-to-inventory result) + Gold deducted. The contrast case to
        // TestBuyPlaceSuccess — proving State drives whether the row is born Placed or Inventory.
        private static async UniTask TestBuyKeepInventory()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long goldBefore = 5000L;
            long goldAfter = goldBefore - BuyableGoldCost;

            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend) =
                await SeedGoldAndLoadModels(backend, userId, goldBefore);

            FacilityBuy publishedBuy = null;
            Action<FacilityBuy> buyHandler = b => publishedBuy = b;
            eventBus.Subscribe(buyHandler);
            NetworkResponse<FacilityBuy> resp;
            try
            {
                resp = await facilityBackend.BuyAsync(
                    (FacilityNo)BuyableNo, 0, 0, 0, EFacilityState.Inventory);
            }
            finally
            {
                eventBus.Unsubscribe(buyHandler);
            }

            if (!resp.IsSuccess)
            {
                throw new Exception(
                    $"BuyKeep IsSuccess=false (want true), Code={CodeOfBuy(resp)}");
            }
            if (publishedBuy == null || publishedBuy.Facility == null)
            {
                throw new Exception("BuyKeep did not publish a FacilityBuy event");
            }
            AssertFacility(publishedBuy.Facility, expectState: (int)EFacilityState.Inventory,
                expectPosX: 0, expectPosY: 0, where: "BuyKeep event");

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
                        $"BuyKeep facilities rows for No={BuyableNo}: count={rows.Count}, want 1");
                }
                if (rows[0].State != (int)EFacilityState.Inventory
                    || rows[0].PosX != 0 || rows[0].PosY != 0)
                {
                    throw new Exception(
                        $"BuyKeep row (state={rows[0].State},pos=({rows[0].PosX},{rows[0].PosY})), " +
                        "want (Inventory,0,0)");
                }
                long rawGold = raw.ExecuteScalar<long>(
                    "SELECT amount FROM items WHERE user_id = ? AND item_no = ?",
                    userId, GoldItemNo);
                if (rawGold != goldAfter)
                {
                    throw new Exception($"BuyKeep Gold amount={rawGold}, want {goldAfter}");
                }
            }
        }

        // BuyPlace atomic reject (bad direction): New Game, plenty Gold, BuyAsync(101, 1, 1, 2,
        // Placed) — direction 2 is out of the {0,1} range the authority validates. Asserts the
        // reject is ATOMIC: !IsSuccess + InvalidParam, NO FacilityBuy published, and NOTHING
        // persisted — no facilities row for No=101 AND Gold unchanged (the range check precedes
        // the tx, so a malformed placement never spends or creates a row). Mirrors go buy.go's
        // pre-tx Direction range check.
        private static async UniTask TestBuyPlaceRejectBadDirection()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long goldBefore = 5000L;

            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend) =
                await SeedGoldAndLoadModels(backend, userId, goldBefore);

            bool eventFired = false;
            Action<FacilityBuy> handler = _ => eventFired = true;
            eventBus.Subscribe(handler);
            NetworkResponse<FacilityBuy> resp;
            try
            {
                resp = await facilityBackend.BuyAsync(
                    (FacilityNo)BuyableNo, 1, 1, 2, EFacilityState.Placed);
            }
            finally
            {
                eventBus.Unsubscribe(handler);
            }

            if (resp.IsSuccess)
            {
                throw new Exception(
                    "BuyPlace IsSuccess=true for an out-of-range direction (want false)");
            }
            EErrorCode code = CodeOfBuy(resp);
            if (code != EErrorCode.InvalidParam)
            {
                throw new Exception($"bad-direction BuyPlace Code={code}, want InvalidParam");
            }
            if (eventFired)
            {
                throw new Exception(
                    "bad-direction BuyPlace published a FacilityBuy (must NOT publish)");
            }

            // Atomic: no facility row, no Gold spent (the range check is pre-tx).
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int facCount = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM facilities WHERE user_id = ? AND facility_no = ?",
                    userId, BuyableNo);
                if (facCount != 0)
                {
                    throw new Exception(
                        $"bad-direction BuyPlace added a facilities row for No={BuyableNo} " +
                        $"(count={facCount}, want 0)");
                }
                long rawGold = raw.ExecuteScalar<long>(
                    "SELECT amount FROM items WHERE user_id = ? AND item_no = ?",
                    userId, GoldItemNo);
                if (rawGold != goldBefore)
                {
                    throw new Exception(
                        $"bad-direction BuyPlace changed Gold: amount={rawGold}, want {goldBefore}");
                }
            }
        }

        // --- Keep test bodies (Phase 4, the go facility.go handleKeep mirror) ---

        // Keep success: find a CMS facility No that is IsKeepable (data-driven — no hard-coded
        // No), seed it Placed WITH crew/producing set (proving Keep zeroes them) and
        // produced_count=0 (the gate requires it), load the model, subscribe to FacilityKeep,
        // KeepAsync(id). Asserts: IsSuccess, the event fired with State=Inventory at (0,0) and
        // crew/producing zeroed, AND the raw DB row updated (state=Inventory, pos 0/0,
        // assigned_crew_no=0, production_no=0). The inverse of TestMovePlacement.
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
                    posX: 5, posY: 6, producedCount: 0, productionNo: 9);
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
            if ((int)published.Facility.ProductionNo != 0)
            {
                throw new Exception(
                    $"Keep event ProductionNo={(int)published.Facility.ProductionNo}, want 0");
            }
            // Keep clears produced_production_no too (a kept facility is a clean slate).
            if ((int)published.Facility.ProducedProductionNo != 0)
            {
                throw new Exception(
                    $"Keep event ProducedProductionNo={(int)published.Facility.ProducedProductionNo}, " +
                    "want 0");
            }

            // Raw DB: state=Inventory, pos 0/0, producing zeroed; crew cleared via derived path
            // (crews.assigned_id = 0, not a facility column — dropped in Migration_0006).
            // Drain first — Keep ran a tx write AND awaited BackupVerifiedAsync (heavier pool
            // activity).
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                List<FacilityKeepRow> rows = raw.Query<FacilityKeepRow>(
                    "SELECT state, pos_x, pos_y, production_no, produced_production_no " +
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
                if (r.ProductionNo != 0)
                {
                    throw new Exception(
                        $"kept facility production_no={r.ProductionNo}, want 0");
                }
                if (r.ProducedProductionNo != 0)
                {
                    throw new Exception(
                        $"kept facility produced_production_no={r.ProducedProductionNo}, want 0");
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
            if (code != EErrorCode.FacilityNotPlaced)
            {
                throw new Exception($"not-Placed Keep Code={code}, want FacilityNotPlaced");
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
                    posX: seedPosX, posY: seedPosY, producedCount: 5, productionNo: 0);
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
            if (code != EErrorCode.FacilityOutputUncollected)
            {
                throw new Exception($"produced>0 Keep Code={code}, want FacilityOutputUncollected");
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
            if (code != EErrorCode.FacilityNotKeepable)
            {
                throw new Exception($"not-keepable Keep Code={code}, want FacilityNotKeepable");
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

        // Raw-seeds a facility row with explicit produced_count / production_no — the Keep
        // tests need to control these (Keep is gated on produced_count==0 and proves it zeroes
        // producing). The plain SeedFacility leaves both 0, so this is the richer variant for
        // the Keep cases. assigned_crew_no was dropped in Migration_0006; crew assignment now
        // lives in crews.assigned_id (see TestKeepClearsAssignedCrew). `null` binds SQL NULL for
        // producing_start_unix_sec; '{}' is the opt JSON blob.
        // Seeds produced_production_no = production_no — a producing facility's accumulated
        // output belongs to its active recipe (the changeProduction invariant), which is the
        // realistic at-rest state a test loads. The material-limited / unassign stop tests then
        // assert produced_production_no SURVIVES production_no → 0.
        private static void SeedFacilityFull(
            SQLite.SQLiteConnection raw, long userId, long facilityId, int facilityNo,
            int state, int posX, int posY, int producedCount, int productionNo)
        {
            raw.Execute(
                "INSERT INTO facilities (user_id, facility_id, facility_no, state, pos_x, " +
                "pos_y, production_no, produced_production_no, produced_count, " +
                "producing_start_unix_sec, opt) " +
                "VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)",
                userId, facilityId, facilityNo, state, posX, posY,
                productionNo, productionNo, producedCount, null, "{}");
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

        // Row POCO for the Keep raw row read — reads state/pos/production_no/produced_production_no
        // to verify Keep zeroed them. assigned_crew_no was dropped in Migration_0006; crew clearing
        // is now verified via the crews table (see CrewAssignedIdRow below).
        private sealed class FacilityKeepRow
        {
            [SQLite.Column("state")]
            public int State { get; set; }

            [SQLite.Column("pos_x")]
            public int PosX { get; set; }

            [SQLite.Column("pos_y")]
            public int PosY { get; set; }

            [SQLite.Column("production_no")]
            public int ProductionNo { get; set; }

            [SQLite.Column("produced_production_no")]
            public int ProducedProductionNo { get; set; }
        }

        // Row POCO for verifying crews.assigned_id after Keep — Keep must clear the crew's
        // assignment by setting assigned_id = 0 (the derived crew-assignment path, post-
        // Migration_0006).
        private sealed class CrewAssignedIdRow
        {
            [SQLite.Column("assigned_id")]
            public long AssignedId { get; set; }
        }

        // =====================================================================================
        // Production-flow test bodies (changeProduction / addProducedCount / getProducedItems /
        // assignCrew-clock + the producingStart cheat). The full go integration matrix mirror.
        //
        // The core invariant (produced_production_no model) is asserted after EVERY mutating step
        // via AssertCoreInvariantRaw: a facility must NEVER hold produced_production_no==0 while
        // produced_count>0 — the accumulated output must always be attributable to a recipe so
        // getProducedItems can grant it. (production_no MAY be 0 while produced_count>0 — that is
        // exactly the material-exhaust / unassign STOP.)
        // =====================================================================================

        // HAPPY FLOW: seed a Placed production facility (No 101) + a Placed storage (No 30, cap
        // 100 so the Goods product grant fits) → assignCrew(2) (the producing clock starts) →
        // changeProduction(recipe 1, material-free, 120s) → cheat-backdate the clock by
        // k*duration → addProducedCount (produced_count += k, producing_start advanced, recipe
        // kept) → getProducedItems (product 3000 granted = 1*produced_count, produced_count→0,
        // production_no/producing_start preserved). Asserts the published DTO, the raw facilities
        // DB row, AND the raw items row at each step, plus AC-INV throughout.
        private static async UniTask TestProductionHappyFlow()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 600L;
            const long storageId = 601L;
            const int k = 3; // collect 3 full cycles.

            // Seed a Placed production facility (No 101) and a Placed storage (No 30, level 1 →
            // capacity 100) so the later Goods grant fits. The storage opt must be {"level":1}
            // or its capacity parses to 0 and the grant is rejected.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 1,
                    posX: 5, posY: 5, producedCount: 0, productionNo: 0);
                SeedStorageFacility(raw, userId, storageId, level: 1, posX: 8, posY: 8);
            }

            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend,
                LocalItemModel itemModel, LocalFacilityModel facilityModel) =
                await NewProductionBackend(backend);

            // (a) assignCrew(2) — crew 2 is a Facility-type wildcard crew seeded by New Game. The
            // facility has no recipe yet, so this does NOT stamp the clock (no production_no), but
            // it makes the facility crewed for the upcoming changeProduction.
            NetworkResponse<FacilityAssignCrew> assignResp =
                await facilityBackend.AssignCrewAsync((FacilityId)(ulong)prodId, (CrewNo)FacilityCrewNo);
            if (!assignResp.IsSuccess)
            {
                throw new Exception($"assignCrew IsSuccess=false, Code={CodeOfAssign(assignResp)}");
            }
            AssertCoreInvariantRaw(userId, prodId);

            // (b) changeProduction(recipe 1) — with a crew assigned, the producing clock is
            // stamped to now (non-null). production_no = 1.
            FacilityChangeProduction cpEvent = null;
            Action<FacilityChangeProduction> cpHandler = e => cpEvent = e;
            eventBus.Subscribe(cpHandler);
            NetworkResponse<FacilityChangeProduction> cpResp;
            try
            {
                cpResp = await facilityBackend.ChangeProductionAsync(
                    (FacilityId)(ulong)prodId, (ProductionNo)FreeRecipeNo);
            }
            finally
            {
                eventBus.Unsubscribe(cpHandler);
            }
            if (!cpResp.IsSuccess)
            {
                throw new Exception(
                    $"changeProduction IsSuccess=false, Code={CodeOfChangeProduction(cpResp)}");
            }
            if (cpEvent == null || cpEvent.Facility == null)
            {
                throw new Exception("FacilityChangeProduction event not published");
            }
            if ((int)cpEvent.Facility.ProductionNo != FreeRecipeNo)
            {
                throw new Exception(
                    $"changeProduction event ProductionNo={(int)cpEvent.Facility.ProductionNo}, " +
                    $"want {FreeRecipeNo}");
            }
            // With a crew, producing_start_unix_sec must be set (non-zero in the DTO / non-null in DB).
            if ((long)cpEvent.Facility.ProducingStartUnixSec == 0)
            {
                throw new Exception(
                    "changeProduction with crew must stamp producing_start_unix_sec (got 0 in DTO)");
            }
            AssertRawProductionNo(userId, prodId, FreeRecipeNo);
            // changeProduction sets BOTH the active recipe AND the produced-output recipe.
            AssertRawProducedProductionNo(userId, prodId, FreeRecipeNo);
            AssertRawProducingStartNotNull(userId, prodId);
            AssertCoreInvariantRaw(userId, prodId);

            // (c) cheat-backdate the producing clock by k*duration so k full cycles are elapsed.
            NetworkResponse<CheatFacilityProducingStart> cheatResp =
                await facilityBackend.CheatFacilityProducingStartAsync(
                    (FacilityId)(ulong)prodId, k * FreeRecipeDurationSec);
            if (!cheatResp.IsSuccess)
            {
                throw new Exception(
                    $"cheat backdate IsSuccess=false, Code={CodeOfCheatProducing(cheatResp)}");
            }

            // (d) addProducedCount — material-free recipe, so produced = timeCount = k. The clock
            // advances (carry leftover sub-cycle time), production_no stays. produced_count = k.
            FacilityAddProducedCount apEvent = null;
            Action<FacilityAddProducedCount> apHandler = e => apEvent = e;
            eventBus.Subscribe(apHandler);
            NetworkResponse<FacilityAddProducedCount> apResp;
            try
            {
                apResp = await facilityBackend.AddProducedCountAsync((FacilityId)(ulong)prodId);
            }
            finally
            {
                eventBus.Unsubscribe(apHandler);
            }
            if (!apResp.IsSuccess)
            {
                throw new Exception(
                    $"addProducedCount IsSuccess=false, Code={CodeOfAddProduced(apResp)}");
            }
            if (apEvent == null || apEvent.Facility == null)
            {
                throw new Exception("FacilityAddProducedCount event not published");
            }
            if ((int)apEvent.Facility.ProducedCount != k)
            {
                throw new Exception(
                    $"addProducedCount produced_count={(int)apEvent.Facility.ProducedCount}, want {k}");
            }
            if ((int)apEvent.Facility.ProductionNo != FreeRecipeNo)
            {
                throw new Exception(
                    "addProducedCount (material-free, sufficient) must KEEP production_no, got " +
                    $"{(int)apEvent.Facility.ProductionNo}");
            }
            // Material-free: producing_start advanced (still non-null).
            if ((long)apEvent.Facility.ProducingStartUnixSec == 0)
            {
                throw new Exception(
                    "addProducedCount (sufficient) must advance (not clear) producing_start_unix_sec");
            }
            AssertRawProducedCount(userId, prodId, k);
            AssertRawProductionNo(userId, prodId, FreeRecipeNo);
            AssertRawProducingStartNotNull(userId, prodId);
            AssertCoreInvariantRaw(userId, prodId);

            // (e) getProducedItems — grants product 3000 = amount(1) * producedCount(k) = k,
            // zeroes produced_count, preserves production_no + producing_start_unix_sec.
            FacilityGetProducedItems gpEvent = null;
            Action<FacilityGetProducedItems> gpHandler = e => gpEvent = e;
            eventBus.Subscribe(gpHandler);
            NetworkResponse<FacilityGetProducedItems> gpResp;
            try
            {
                gpResp = await facilityBackend.GetProducedItemsAsync((FacilityId)(ulong)prodId);
            }
            finally
            {
                eventBus.Unsubscribe(gpHandler);
            }
            if (!gpResp.IsSuccess)
            {
                throw new Exception(
                    $"getProducedItems IsSuccess=false, Code={CodeOfGetProduced(gpResp)}");
            }
            if (gpEvent == null || gpEvent.Facility == null)
            {
                throw new Exception("FacilityGetProducedItems event not published");
            }
            if ((int)gpEvent.Facility.ProducedCount != 0)
            {
                throw new Exception(
                    $"getProducedItems must zero produced_count, got " +
                    $"{(int)gpEvent.Facility.ProducedCount}");
            }
            if ((int)gpEvent.Facility.ProductionNo != FreeRecipeNo)
            {
                throw new Exception(
                    "getProducedItems must PRESERVE production_no, got " +
                    $"{(int)gpEvent.Facility.ProductionNo}");
            }
            if ((long)gpEvent.Facility.ProducingStartUnixSec == 0)
            {
                throw new Exception(
                    "getProducedItems must PRESERVE producing_start_unix_sec (got 0 — was cleared)");
            }

            // Raw DB: produced_count=0, production_no preserved, the granted product row = k.
            AssertRawProducedCount(userId, prodId, 0);
            AssertRawProductionNo(userId, prodId, FreeRecipeNo);
            // getProducedItems resyncs produced_production_no = production_no (still FreeRecipeNo,
            // the facility kept running).
            AssertRawProducedProductionNo(userId, prodId, FreeRecipeNo);
            AssertRawProducingStartNotNull(userId, prodId);
            AssertCoreInvariantRaw(userId, prodId);
            await AssertRawItemAmount(userId, FreeRecipeProductNo, k);
        }

        // STICKY-RECIPE FLOW: the produced_production_no model's whole reason to exist —
        // getProducedItems must still grant the right products AFTER the active recipe stopped.
        // Seed a material facility (No 123) running recipe 30 (material 3000 → product 3029),
        // crewed, clock backdated 5 cycles, but only 2 of material 3000 + a Placed storage so the
        // grant fits. Run addProducedCount → material-EXHAUST stop: produced_count=2,
        // production_no=0, produced_production_no STAYS 30. Then run getProducedItems → it grants
        // product 3029 (= 1 * 2) FROM produced_production_no even though production_no is 0, zeroes
        // produced_count, and resyncs produced_production_no = production_no = 0.
        private static async UniTask TestStickyRecipeStopThenCollect()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 660L;
            const long storageId = 661L;
            const int k = 5;
            const long material3000Start = 2L; // < k → material-limited stop.

            await SeedProducingFacilityWithMaterial(
                backend, userId, prodId, MaterialFacilityNo, MaterialRecipeNo,
                MaterialRecipeMaterialNo, material3000Start, elapsedCycles: k,
                durationSec: MaterialRecipeDurationSec);
            // Add a Placed storage so the later product grant has capacity.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedStorageFacility(raw, userId, storageId, level: 1, posX: 8, posY: 8);
            }

            // (a) addProducedCount → material-exhaust STOP. production_no → 0, produced_count = 2,
            // produced_production_no STAYS MaterialRecipeNo.
            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend, _, _) =
                await NewProductionBackend(backend);

            NetworkResponse<FacilityAddProducedCount> apResp =
                await facilityBackend.AddProducedCountAsync((FacilityId)(ulong)prodId);
            if (!apResp.IsSuccess)
            {
                throw new Exception(
                    $"flow addProducedCount IsSuccess=false, Code={CodeOfAddProduced(apResp)}");
            }
            AssertRawProducedCount(userId, prodId, 2);
            AssertRawProductionNo(userId, prodId, 0);
            AssertRawProducedProductionNo(userId, prodId, MaterialRecipeNo);
            AssertCoreInvariantRaw(userId, prodId);

            // (b) getProducedItems → grants product 3029 = 1 * 2 FROM produced_production_no even
            // though production_no is now 0. Reload so the model reflects the committed stop.
            (NetworkEventBus eventBus2, LocalFacilityBackend collectBackend, _, _) =
                await NewProductionBackend(backend);

            FacilityGetProducedItems gpEvent = null;
            Action<FacilityGetProducedItems> gpHandler = e => gpEvent = e;
            eventBus2.Subscribe(gpHandler);
            NetworkResponse<FacilityGetProducedItems> gpResp;
            try
            {
                gpResp = await collectBackend.GetProducedItemsAsync((FacilityId)(ulong)prodId);
            }
            finally
            {
                eventBus2.Unsubscribe(gpHandler);
            }
            if (!gpResp.IsSuccess)
            {
                throw new Exception(
                    $"flow getProducedItems IsSuccess=false, Code={CodeOfGetProduced(gpResp)} " +
                    "(must grant from produced_production_no after production_no=0)");
            }
            if (gpEvent == null || gpEvent.Facility == null)
            {
                throw new Exception("flow getProducedItems event not published");
            }
            // produced_count zeroed; production_no stays 0; produced_production_no resyncs to 0.
            AssertRawProducedCount(userId, prodId, 0);
            AssertRawProductionNo(userId, prodId, 0);
            AssertRawProducedProductionNo(userId, prodId, 0);
            // The product 3029 was granted = 1 * 2 = 2 (proving the grant keyed off the sticky
            // recipe, not the now-zero active production_no).
            await AssertRawItemAmount(userId, MaterialRecipeProductNo, 2);
            AssertCoreInvariantRaw(userId, prodId);
        }

        // changeProduction reject (same production_no): seed a Placed facility already running
        // recipe 1, load, ChangeProductionAsync(recipe 1). Same-recipe → InvalidState, DB unchanged.
        private static async UniTask TestChangeProductionRejectSameRecipe()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 610L;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: 0, productionNo: FreeRecipeNo);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<FacilityChangeProduction> resp =
                await facilityBackend.ChangeProductionAsync(
                    (FacilityId)(ulong)prodId, (ProductionNo)FreeRecipeNo);

            AssertRejected(resp.IsSuccess, CodeOfChangeProduction(resp), EErrorCode.FacilityAlreadyProducing,
                "same-recipe changeProduction");
            AssertRawProductionNo(userId, prodId, FreeRecipeNo);
        }

        // changeProduction with crew: seed a Placed facility with NO recipe, assign crew 2, then
        // changeProduction(recipe 1). With a crew, producing_start_unix_sec is stamped (non-null).
        private static async UniTask TestChangeProductionWithCrewSetsStart()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 611L;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: 0, productionNo: 0);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<FacilityAssignCrew> assignResp =
                await facilityBackend.AssignCrewAsync((FacilityId)(ulong)prodId, (CrewNo)FacilityCrewNo);
            if (!assignResp.IsSuccess)
            {
                throw new Exception($"assignCrew IsSuccess=false, Code={CodeOfAssign(assignResp)}");
            }

            NetworkResponse<FacilityChangeProduction> resp =
                await facilityBackend.ChangeProductionAsync(
                    (FacilityId)(ulong)prodId, (ProductionNo)FreeRecipeNo);
            if (!resp.IsSuccess)
            {
                throw new Exception(
                    $"changeProduction IsSuccess=false, Code={CodeOfChangeProduction(resp)}");
            }
            AssertRawProducingStartNotNull(userId, prodId);
            AssertRawProductionNo(userId, prodId, FreeRecipeNo);
            // changeProduction sets produced_production_no = production_no too.
            AssertRawProducedProductionNo(userId, prodId, FreeRecipeNo);
            AssertCoreInvariantRaw(userId, prodId);
        }

        // changeProduction without crew: seed a Placed facility with NO recipe and NO crew, then
        // changeProduction(recipe 1). Without a crew, producing_start_unix_sec stays NULL (the recipe
        // is set but the facility does not tick).
        private static async UniTask TestChangeProductionWithoutCrewNullStart()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 612L;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: 0, productionNo: 0);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<FacilityChangeProduction> resp =
                await facilityBackend.ChangeProductionAsync(
                    (FacilityId)(ulong)prodId, (ProductionNo)FreeRecipeNo);
            if (!resp.IsSuccess)
            {
                throw new Exception(
                    $"changeProduction IsSuccess=false, Code={CodeOfChangeProduction(resp)}");
            }
            // No crew → producing_start_unix_sec NULL.
            AssertRawProducingStartNull(userId, prodId);
            AssertRawProductionNo(userId, prodId, FreeRecipeNo);
            // changeProduction sets produced_production_no = production_no too.
            AssertRawProducedProductionNo(userId, prodId, FreeRecipeNo);
        }

        // changeProduction reject (invalid production_no): a production_no absent from CMS →
        // InvalidParam.
        private static async UniTask TestChangeProductionRejectInvalidProductionNo()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 613L;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: 0, productionNo: 0);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            // 999999 is absent from the Production table → InvalidParam.
            NetworkResponse<FacilityChangeProduction> resp =
                await facilityBackend.ChangeProductionAsync(
                    (FacilityId)(ulong)prodId, (ProductionNo)999999);

            AssertRejected(resp.IsSuccess, CodeOfChangeProduction(resp), EErrorCode.InvalidParam,
                "invalid-production_no changeProduction");
            AssertRawProductionNo(userId, prodId, 0);
        }

        // changeProduction STOP (production_no = 0): an actively-producing facility's recipe is
        // cleared — production_no → 0, producing_start → NULL — but produced_production_no stays
        // STICKY and the crew is left assigned. The 생산 중단 path the popup's button sends.
        private static async UniTask TestChangeProductionStop()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 660L;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 1,
                    posX: 3, posY: 3, producedCount: 0, productionNo: 0);
            }

            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend, _, _) =
                await NewProductionBackend(backend);

            // Assign a crew + set a recipe → producing (production_no = FreeRecipeNo, clock set).
            NetworkResponse<FacilityAssignCrew> assignResp =
                await facilityBackend.AssignCrewAsync((FacilityId)(ulong)prodId, (CrewNo)FacilityCrewNo);
            if (!assignResp.IsSuccess)
            {
                throw new Exception($"assignCrew IsSuccess=false, Code={CodeOfAssign(assignResp)}");
            }
            NetworkResponse<FacilityChangeProduction> cpResp =
                await facilityBackend.ChangeProductionAsync(
                    (FacilityId)(ulong)prodId, (ProductionNo)FreeRecipeNo);
            if (!cpResp.IsSuccess)
            {
                throw new Exception(
                    $"changeProduction IsSuccess=false, Code={CodeOfChangeProduction(cpResp)}");
            }
            AssertRawProducingStartNotNull(userId, prodId);

            // STOP: changeProduction(0). Publishes FacilityChangeProduction with production_no=0.
            FacilityChangeProduction stopEvent = null;
            Action<FacilityChangeProduction> handler = e => stopEvent = e;
            eventBus.Subscribe(handler);
            NetworkResponse<FacilityChangeProduction> stopResp;
            try
            {
                stopResp = await facilityBackend.ChangeProductionAsync(
                    (FacilityId)(ulong)prodId, (ProductionNo)0);
            }
            finally
            {
                eventBus.Unsubscribe(handler);
            }
            if (!stopResp.IsSuccess)
            {
                throw new Exception(
                    $"stop changeProduction(0) IsSuccess=false, Code={CodeOfChangeProduction(stopResp)}");
            }
            if (stopEvent == null || stopEvent.Facility == null)
            {
                throw new Exception("stop did not publish FacilityChangeProduction");
            }
            if ((int)stopEvent.Facility.ProductionNo != 0)
            {
                throw new Exception(
                    $"stop event ProductionNo={(int)stopEvent.Facility.ProductionNo}, want 0");
            }

            // DB: production_no 0, clock NULL, produced_production_no STICKY (FreeRecipeNo),
            // crew still assigned to this facility.
            AssertRawProductionNo(userId, prodId, 0);
            AssertRawProducingStartNull(userId, prodId);
            AssertRawProducedProductionNo(userId, prodId, FreeRecipeNo);
            AssertRawCrewAssignedId(userId, FacilityCrewNo, prodId);
            AssertCoreInvariantRaw(userId, prodId);
        }

        // changeProduction reject (FacilityNo mismatch): recipe 30 belongs to FacilityNo 123, but
        // the facility is No 101 → the new production's FacilityNo != the facility's type →
        // InvalidParam.
        private static async UniTask TestChangeProductionRejectFacilityNoMismatch()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 614L;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: 0, productionNo: 0);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            // recipe 30 is for FacilityNo 123, not 101 → FacilityNo mismatch → InvalidParam.
            NetworkResponse<FacilityChangeProduction> resp =
                await facilityBackend.ChangeProductionAsync(
                    (FacilityId)(ulong)prodId, (ProductionNo)MaterialRecipeNo);

            AssertRejected(resp.IsSuccess, CodeOfChangeProduction(resp), EErrorCode.InvalidParam,
                "FacilityNo-mismatch changeProduction");
            AssertRawProductionNo(userId, prodId, 0);
        }

        // changeProduction reject (produced_count>0): seed a Placed facility running recipe 1 with
        // produced_count>0, then changeProduction(recipe 2). Uncollected output → InvalidState.
        private static async UniTask TestChangeProductionRejectHasProduced()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 615L;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: 5, productionNo: FreeRecipeNo);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<FacilityChangeProduction> resp =
                await facilityBackend.ChangeProductionAsync(
                    (FacilityId)(ulong)prodId, (ProductionNo)FreeRecipeNo2);

            AssertRejected(resp.IsSuccess, CodeOfChangeProduction(resp), EErrorCode.FacilityOutputUncollected,
                "produced>0 changeProduction");
            // Unchanged: still recipe 1, produced_count 5.
            AssertRawProductionNo(userId, prodId, FreeRecipeNo);
            AssertRawProducedCount(userId, prodId, 5);
            AssertCoreInvariantRaw(userId, prodId);
        }

        // changeProduction reject (≥1 collectable cycle accrued): seed a Placed facility running
        // recipe 1 with a crew and a backdated clock so ≥1 full cycle has elapsed but
        // produced_count is still 0 (un-settled). Changing now would discard that cycle →
        // InvalidState (full-loss prevention).
        private static async UniTask TestChangeProductionRejectCollectableCycle()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 616L;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: 0, productionNo: FreeRecipeNo);
                // Assign crew 2 so the facility is crewed (the cheat requires producing).
                raw.Execute(
                    "UPDATE crews SET assigned_id = ?, ship_cabin_idx = 0 " +
                    "WHERE user_id = ? AND crew_no = ?",
                    prodId, userId, FacilityCrewNo);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            // Backdate the clock by 2 full durations (≥1 collectable cycle, produced_count still 0).
            // The facility must have a clock to backdate — set producing_start_unix_sec via cheat (it is
            // crewed + has a recipe, so the cheat preconditions hold once a start exists). Seed the
            // start first via a direct UPDATE so the cheat has a non-null clock to move.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                raw.Execute(
                    "UPDATE facilities SET producing_start_unix_sec = ? " +
                    "WHERE user_id = ? AND facility_id = ?",
                    nowSec - 2 * FreeRecipeDurationSec, userId, prodId);
            }

            // Reload so the model picks up the backdated clock.
            (_, LocalFacilityBackend reloadBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<FacilityChangeProduction> resp =
                await reloadBackend.ChangeProductionAsync(
                    (FacilityId)(ulong)prodId, (ProductionNo)FreeRecipeNo2);

            AssertRejected(resp.IsSuccess, CodeOfChangeProduction(resp), EErrorCode.FacilityOutputUncollected,
                "collectable-cycle changeProduction");
            AssertRawProductionNo(userId, prodId, FreeRecipeNo);
        }

        // changeProduction reject (not Placed): seed an Inventory facility, changeProduction →
        // InvalidState.
        private static async UniTask TestChangeProductionRejectNotPlaced()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 617L;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 0,
                    posX: 0, posY: 0, producedCount: 0, productionNo: 0);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<FacilityChangeProduction> resp =
                await facilityBackend.ChangeProductionAsync(
                    (FacilityId)(ulong)prodId, (ProductionNo)FreeRecipeNo);

            AssertRejected(resp.IsSuccess, CodeOfChangeProduction(resp), EErrorCode.FacilityNotPlaced,
                "not-Placed changeProduction");
            AssertRawProductionNo(userId, prodId, 0);
        }

        // changeProduction reject (unknown id): load a model, changeProduction(absent id) →
        // InvalidParam.
        private static async UniTask TestChangeProductionRejectNotFound()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 618L;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: 0, productionNo: 0);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<FacilityChangeProduction> resp =
                await facilityBackend.ChangeProductionAsync(
                    (FacilityId)(ulong)99999L, (ProductionNo)FreeRecipeNo);

            AssertRejected(resp.IsSuccess, CodeOfChangeProduction(resp), EErrorCode.InvalidParam,
                "not-found changeProduction");
        }

        // addProducedCount reject (production_no==0): a Placed facility with no recipe → InvalidState.
        private static async UniTask TestAddProducedCountRejectNoRecipe()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 620L;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: 0, productionNo: 0);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<FacilityAddProducedCount> resp =
                await facilityBackend.AddProducedCountAsync((FacilityId)(ulong)prodId);

            AssertRejected(resp.IsSuccess, CodeOfAddProduced(resp), EErrorCode.FacilityNoRecipe,
                "no-recipe addProducedCount");
        }

        // addProducedCount reject (no crew): a Placed facility with a recipe but NO crew (so the
        // clock is null / never ticks) → InvalidState.
        private static async UniTask TestAddProducedCountRejectNoCrew()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 621L;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                // Recipe set, but NO crew (assigned_id stays 0) and producing_start NULL.
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: 0, productionNo: FreeRecipeNo);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<FacilityAddProducedCount> resp =
                await facilityBackend.AddProducedCountAsync((FacilityId)(ulong)prodId);

            AssertRejected(resp.IsSuccess, CodeOfAddProduced(resp), EErrorCode.FacilityNoCrew,
                "no-crew addProducedCount");
            AssertCoreInvariantRaw(userId, prodId);
        }

        // addProducedCount reject (<1 duration elapsed): crewed facility with a recipe and a clock
        // set to NOW (no time elapsed) → timeCount 0 → InvalidState.
        private static async UniTask TestAddProducedCountRejectNotElapsed()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 622L;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: 0, productionNo: FreeRecipeNo);
                raw.Execute(
                    "UPDATE crews SET assigned_id = ?, ship_cabin_idx = 0 " +
                    "WHERE user_id = ? AND crew_no = ?",
                    prodId, userId, FacilityCrewNo);
                // Clock = NOW (no full cycle elapsed yet).
                raw.Execute(
                    "UPDATE facilities SET producing_start_unix_sec = ? " +
                    "WHERE user_id = ? AND facility_id = ?",
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds(), userId, prodId);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<FacilityAddProducedCount> resp =
                await facilityBackend.AddProducedCountAsync((FacilityId)(ulong)prodId);

            AssertRejected(resp.IsSuccess, CodeOfAddProduced(resp), EErrorCode.FacilityNotReady,
                "not-elapsed addProducedCount");
            AssertRawProducedCount(userId, prodId, 0);
        }

        // addProducedCount material-SUFFICIENT: facility No 123 running recipe 30 (material 3000
        // x1), crewed, clock backdated k cycles, with ENOUGH 3000 in inventory → produced =
        // timeCount = k, materials consumed (k*1), producing_start advanced (not null),
        // production_no unchanged.
        private static async UniTask TestAddProducedCountMaterialSufficient()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 623L;
            const int k = 2;
            const long material3000Start = 10L; // >= k*1, plenty.

            await SeedProducingFacilityWithMaterial(
                backend, userId, prodId, MaterialFacilityNo, MaterialRecipeNo,
                MaterialRecipeMaterialNo, material3000Start, elapsedCycles: k,
                durationSec: MaterialRecipeDurationSec);

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<FacilityAddProducedCount> resp =
                await facilityBackend.AddProducedCountAsync((FacilityId)(ulong)prodId);
            if (!resp.IsSuccess)
            {
                throw new Exception(
                    $"addProducedCount IsSuccess=false, Code={CodeOfAddProduced(resp)}");
            }
            if ((int)resp.Data.Facility.ProducedCount != k)
            {
                throw new Exception(
                    $"sufficient produced_count={(int)resp.Data.Facility.ProducedCount}, want {k}");
            }
            if ((int)resp.Data.Facility.ProductionNo != MaterialRecipeNo)
            {
                throw new Exception("sufficient must KEEP production_no");
            }
            if ((long)resp.Data.Facility.ProducingStartUnixSec == 0)
            {
                throw new Exception("sufficient must advance (not clear) producing_start_unix_sec");
            }
            AssertRawProducedCount(userId, prodId, k);
            AssertRawProductionNo(userId, prodId, MaterialRecipeNo);
            AssertRawProducingStartNotNull(userId, prodId);
            // Materials consumed: k * 1 = k, so 10 - k remain.
            await AssertRawItemAmount(userId, MaterialRecipeMaterialNo, material3000Start - k);
            AssertCoreInvariantRaw(userId, prodId);
        }

        // addProducedCount material-LIMITED (produced_production_no stop model): facility No 123
        // running recipe 30, crewed, clock backdated k=5 cycles, but only 2 of material 3000 in
        // inventory → produced = 2 < timeCount 5. The STOP: production_no = 0 (no active recipe),
        // producing_start_unix_sec PRESERVED (NOT advanced, NOT nulled), produced_production_no
        // PRESERVED (sticky — still MaterialRecipeNo, so getProducedItems can later grant), and
        // the crew STAYS ASSIGNED (the stop signal is production_no = 0, NOT a crew unassign).
        // No Crews side-channel (the proto no longer carries one).
        private static async UniTask TestAddProducedCountMaterialLimited()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 624L;
            const int k = 5;
            const long material3000Start = 2L; // < k → material-limited.

            await SeedProducingFacilityWithMaterial(
                backend, userId, prodId, MaterialFacilityNo, MaterialRecipeNo,
                MaterialRecipeMaterialNo, material3000Start, elapsedCycles: k,
                durationSec: MaterialRecipeDurationSec);

            // The seed stamps producing_start_unix_sec = now - k*duration — capture it so we can assert
            // the stop model PRESERVES it verbatim (NOT advanced, NOT nulled).
            long originalStart = ReadRawProducingStart(userId, prodId);

            (_, LocalFacilityBackend facilityBackend, _, _) =
                await NewProductionBackend(backend);

            NetworkResponse<FacilityAddProducedCount> resp =
                await facilityBackend.AddProducedCountAsync((FacilityId)(ulong)prodId);
            if (!resp.IsSuccess)
            {
                throw new Exception(
                    $"addProducedCount IsSuccess=false, Code={CodeOfAddProduced(resp)}");
            }
            // produced = min(timeCount=5, materialCount=2) = 2.
            if ((int)resp.Data.Facility.ProducedCount != 2)
            {
                throw new Exception(
                    $"limited produced_count={(int)resp.Data.Facility.ProducedCount}, want 2");
            }
            // Stop model: producing_start_unix_sec PRESERVED (unchanged, non-zero).
            if ((long)resp.Data.Facility.ProducingStartUnixSec != originalStart)
            {
                throw new Exception(
                    "limited must PRESERVE producing_start_unix_sec, got " +
                    $"{(long)resp.Data.Facility.ProducingStartUnixSec}, want {originalStart}");
            }
            // production_no = 0 (the STOP — no active recipe after material exhaust).
            if ((int)resp.Data.Facility.ProductionNo != 0)
            {
                throw new Exception(
                    "limited must STOP (production_no = 0), got " +
                    $"{(int)resp.Data.Facility.ProductionNo}");
            }
            // produced_production_no PRESERVED (sticky — the accumulated output still belongs to
            // the recipe that produced it, so getProducedItems can later grant from it).
            if ((int)resp.Data.Facility.ProducedProductionNo != MaterialRecipeNo)
            {
                throw new Exception(
                    "limited must PRESERVE produced_production_no, got " +
                    $"{(int)resp.Data.Facility.ProducedProductionNo}, want {MaterialRecipeNo}");
            }
            // The crew STAYS ASSIGNED → derived AssignedCrewNo on the returned DTO is unchanged.
            if ((int)resp.Data.Facility.AssignedCrewNo != FacilityCrewNo)
            {
                throw new Exception(
                    "limited must KEEP the facility's crew (derived AssignedCrewNo), got " +
                    $"{(int)resp.Data.Facility.AssignedCrewNo}, want {FacilityCrewNo}");
            }
            // addProducedCount no longer frees a crew — the proto carries no Crews side-channel.
            AssertRawProducedCount(userId, prodId, 2);
            AssertRawProductionNo(userId, prodId, 0);
            AssertRawProducedProductionNo(userId, prodId, MaterialRecipeNo);
            AssertRawProducingStart(userId, prodId, originalStart);
            // The facility's crew row is UNCHANGED (crews.assigned_id still points at the facility).
            AssertRawCrewAssignedId(userId, FacilityCrewNo, prodId);
            // All 2 materials consumed.
            await AssertRawItemAmount(userId, MaterialRecipeMaterialNo, 0);
            AssertCoreInvariantRaw(userId, prodId);
        }

        // addProducedCount ZERO-MATERIALS + elapsed time (stop model NEW): facility No 123 running
        // recipe 30, crewed, clock backdated k cycles, but ZERO of material 3000 in inventory →
        // materialCount 0 < 1 → reject InsufficientItem (the go CodeInsufficientItem mirror). The
        // OLD model produced 0 and settled; the stop model ERRORS. Nothing changes in the DB.
        private static async UniTask TestAddProducedCountZeroMaterialsRejects()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 627L;
            const int k = 3;
            const long material3000Start = 0L; // ZERO materials → materialCount 0.

            await SeedProducingFacilityWithMaterial(
                backend, userId, prodId, MaterialFacilityNo, MaterialRecipeNo,
                MaterialRecipeMaterialNo, material3000Start, elapsedCycles: k,
                durationSec: MaterialRecipeDurationSec);

            long originalStart = ReadRawProducingStart(userId, prodId);

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<FacilityAddProducedCount> resp =
                await facilityBackend.AddProducedCountAsync((FacilityId)(ulong)prodId);

            AssertRejected(resp.IsSuccess, CodeOfAddProduced(resp), EErrorCode.InsufficientItem,
                "zero-materials addProducedCount");
            // Reject → DB unchanged: produced_count 0, recipe + clock + crew intact.
            AssertRawProducedCount(userId, prodId, 0);
            AssertRawProductionNo(userId, prodId, MaterialRecipeNo);
            AssertRawProducingStart(userId, prodId, originalStart);
            AssertRawCrewAssignedId(userId, FacilityCrewNo, prodId);
            AssertCoreInvariantRaw(userId, prodId);
        }

        // addProducedCount empty-materials: facility No 101 running material-free recipe 1, crewed,
        // clock backdated k cycles → produced = timeCount = k, NO consumption.
        private static async UniTask TestAddProducedCountEmptyMaterials()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 625L;
            const int k = 4;

            await SeedProducingFacilityNoMaterial(
                backend, userId, prodId, ProductionFacilityNo, FreeRecipeNo,
                elapsedCycles: k, durationSec: FreeRecipeDurationSec);

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<FacilityAddProducedCount> resp =
                await facilityBackend.AddProducedCountAsync((FacilityId)(ulong)prodId);
            if (!resp.IsSuccess)
            {
                throw new Exception(
                    $"addProducedCount IsSuccess=false, Code={CodeOfAddProduced(resp)}");
            }
            if ((int)resp.Data.Facility.ProducedCount != k)
            {
                throw new Exception(
                    $"empty-materials produced_count={(int)resp.Data.Facility.ProducedCount}, want {k}");
            }
            // Empty materials → never material-limited → clock advanced (non-null), recipe kept.
            if ((long)resp.Data.Facility.ProducingStartUnixSec == 0)
            {
                throw new Exception("empty-materials must advance producing_start_unix_sec");
            }
            // The published ItemDiff must be empty (nothing consumed).
            if (resp.Data.ItemDiff != null && resp.Data.ItemDiff.Count != 0)
            {
                throw new Exception(
                    $"empty-materials ItemDiff count={resp.Data.ItemDiff.Count}, want 0 " +
                    "(no consumption)");
            }
            AssertRawProducedCount(userId, prodId, k);
            AssertRawProductionNo(userId, prodId, FreeRecipeNo);
            AssertCoreInvariantRaw(userId, prodId);
        }

        // addProducedCount multi-material: facility No 123 running recipe 31 (materials 3001 +
        // 3002, each x1), crewed, clock backdated k cycles, with enough of BOTH → produced = k,
        // BOTH materials consumed (k each).
        private static async UniTask TestAddProducedCountMultiMaterial()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 626L;
            const int k = 3;
            const long matStart = 10L;

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, prodId, MaterialFacilityNo, state: 1,
                    posX: 2, posY: 2, producedCount: 0, productionNo: MultiMaterialRecipeNo);
                raw.Execute(
                    "UPDATE crews SET assigned_id = ?, ship_cabin_idx = 0 " +
                    "WHERE user_id = ? AND crew_no = ?",
                    prodId, userId, FacilityCrewNo);
                long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                raw.Execute(
                    "UPDATE facilities SET producing_start_unix_sec = ? " +
                    "WHERE user_id = ? AND facility_id = ?",
                    nowSec - k * MultiMaterialDurationSec, userId, prodId);
                SeedGoodsItem(raw, userId, MultiMaterialNoA, matStart);
                SeedGoodsItem(raw, userId, MultiMaterialNoB, matStart);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<FacilityAddProducedCount> resp =
                await facilityBackend.AddProducedCountAsync((FacilityId)(ulong)prodId);
            if (!resp.IsSuccess)
            {
                throw new Exception(
                    $"multi-material addProducedCount IsSuccess=false, Code={CodeOfAddProduced(resp)}");
            }
            if ((int)resp.Data.Facility.ProducedCount != k)
            {
                throw new Exception(
                    $"multi-material produced_count={(int)resp.Data.Facility.ProducedCount}, want {k}");
            }
            // BOTH materials consumed k each.
            await AssertRawItemAmount(userId, MultiMaterialNoA, matStart - k);
            await AssertRawItemAmount(userId, MultiMaterialNoB, matStart - k);
            AssertCoreInvariantRaw(userId, prodId);
        }

        // getProducedItems reject (produced_count==0): nothing to collect → InvalidState.
        private static async UniTask TestGetProducedItemsRejectNothing()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 630L;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: 0, productionNo: FreeRecipeNo);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<FacilityGetProducedItems> resp =
                await facilityBackend.GetProducedItemsAsync((FacilityId)(ulong)prodId);

            AssertRejected(resp.IsSuccess, CodeOfGetProduced(resp), EErrorCode.FacilityNothingToCollect,
                "produced==0 getProducedItems");
        }

        // getProducedItems success: Placed facility No 101 running recipe 1 with produced_count=4,
        // a Placed storage (cap 100) so the grant fits. Grants product 3000 = 1*4, zeroes
        // produced_count, preserves production_no + producing_start_unix_sec.
        private static async UniTask TestGetProducedItemsGrantsAndPreserves()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 631L;
            const long storageId = 632L;
            const int producedCount = 4;

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: producedCount, productionNo: FreeRecipeNo);
                // A non-null producing clock so we can assert it is PRESERVED (not zeroed).
                long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                raw.Execute(
                    "UPDATE facilities SET producing_start_unix_sec = ? " +
                    "WHERE user_id = ? AND facility_id = ?",
                    nowSec, userId, prodId);
                SeedStorageFacility(raw, userId, storageId, level: 1, posX: 8, posY: 8);
            }

            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend, _, _) =
                await NewProductionBackend(backend);

            ItemStatusEvent statusEvent = null;
            Action<ItemStatusEvent> statusHandler = e => statusEvent = e;
            eventBus.Subscribe(statusHandler);
            NetworkResponse<FacilityGetProducedItems> resp;
            try
            {
                resp = await facilityBackend.GetProducedItemsAsync((FacilityId)(ulong)prodId);
            }
            finally
            {
                eventBus.Unsubscribe(statusHandler);
            }
            if (!resp.IsSuccess)
            {
                throw new Exception(
                    $"getProducedItems IsSuccess=false, Code={CodeOfGetProduced(resp)}");
            }
            if ((int)resp.Data.Facility.ProducedCount != 0)
            {
                throw new Exception("getProducedItems must zero produced_count");
            }
            if ((int)resp.Data.Facility.ProductionNo != FreeRecipeNo)
            {
                throw new Exception("getProducedItems must PRESERVE production_no");
            }
            if ((long)resp.Data.Facility.ProducingStartUnixSec == 0)
            {
                throw new Exception("getProducedItems must PRESERVE producing_start_unix_sec");
            }
            // The grant bridge: ItemStatusEvent must carry the granted product post-state.
            if (statusEvent == null)
            {
                throw new Exception("getProducedItems must publish ItemStatusEvent (grant bridge)");
            }
            AssertRawProducedCount(userId, prodId, 0);
            AssertRawProductionNo(userId, prodId, FreeRecipeNo);
            // getProducedItems resyncs produced_production_no = production_no (FreeRecipeNo).
            AssertRawProducedProductionNo(userId, prodId, FreeRecipeNo);
            AssertRawProducingStartNotNull(userId, prodId);
            // Granted product 3000 = amount(1) * producedCount(4) = 4.
            await AssertRawItemAmount(userId, FreeRecipeProductNo, producedCount);
            AssertCoreInvariantRaw(userId, prodId);
        }

        // getProducedItems PARTIAL FILL (storage-cap overflow): produced_count so large the FULL
        // Goods grant exceeds the placed storage's level-1 capacity, but the storage is EMPTY so many
        // whole cycles still fit. The collect grants the whole cycles that fit — floor(cap /
        // goodsPerCycle) = cap cycles at goodsPerCycle 1 — NOT all-or-nothing, leaving the integer
        // leftover and keeping the sticky recipe. Mirrors the go get_produced_items.go partial fill.
        // Cap-agnostic: tracks CMS, not a magic 100.
        private static async UniTask TestGetProducedItemsPartialFill()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 633L;
            const long storageId = 634L;
            // 2x the live cap → the FULL grant exceeds capacity, but the empty storage admits exactly
            // `cap` whole cycles (goodsPerCycle = 1), leaving `cap` as the integer leftover.
            int producedCount = StorageLevel1Capacity * 2;
            int leftover = producedCount - StorageLevel1Capacity;

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: producedCount, productionNo: FreeRecipeNo);
                SeedStorageFacility(raw, userId, storageId, level: 1, posX: 8, posY: 8);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<FacilityGetProducedItems> resp =
                await facilityBackend.GetProducedItemsAsync((FacilityId)(ulong)prodId);

            if (!resp.IsSuccess)
            {
                throw new Exception(
                    $"partial-fill getProducedItems IsSuccess=false, Code={CodeOfGetProduced(resp)} " +
                    "(empty storage admits cap whole cycles — must partial-fill, not reject)");
            }
            // produced_count decremented to the leftover (NOT 0, NOT unchanged).
            if ((int)resp.Data.Facility.ProducedCount != leftover)
            {
                throw new Exception(
                    $"partial-fill produced_count = {(int)resp.Data.Facility.ProducedCount}, " +
                    $"want leftover {leftover}");
            }
            // production_no preserved; produced_production_no kept STICKY (leftover > 0).
            if ((int)resp.Data.Facility.ProductionNo != FreeRecipeNo)
            {
                throw new Exception("partial-fill must PRESERVE production_no");
            }
            AssertRawProducedCount(userId, prodId, leftover);
            AssertRawProductionNo(userId, prodId, FreeRecipeNo);
            AssertRawProducedProductionNo(userId, prodId, FreeRecipeNo);
            // Granted product 3000 = the cap cycles that fit (fills the storage exactly).
            await AssertRawItemAmount(userId, FreeRecipeProductNo, StorageLevel1Capacity);
            AssertCoreInvariantRaw(userId, prodId);
        }

        // getProducedItems ZeroFit reject: storage filled to capacity (headroom 0) with a facility
        // holding produced output → not even one whole Goods cycle fits → StorageCapacityExceeded,
        // produced_count UNCHANGED (no state mutation on the reject). The single-path mirror of
        // TestGetAllZeroFit and the go get_produced_items.go cyclesToGrant<=0 branch — the only
        // remaining all-or-nothing case after the partial-fill change.
        private static async UniTask TestGetProducedItemsZeroFit()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 635L;
            const long storageId = 636L;
            const int cycles = 1;                   // 1 banked cycle of produced output.
            long capacity = StorageLevel1Capacity;  // LIVE cap; fill inventory to it → headroom 0.

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: cycles, productionNo: FreeRecipeNo);
                SeedStorageFacility(raw, userId, storageId, level: 1, posX: 8, posY: 8);
                // Fill Goods inventory to capacity → headroom 0 → not even one cycle fits.
                SeedGoodsItem(raw, userId, FreeRecipeProductNo, capacity);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<FacilityGetProducedItems> resp =
                await facilityBackend.GetProducedItemsAsync((FacilityId)(ulong)prodId);

            AssertRejected(resp.IsSuccess, CodeOfGetProduced(resp),
                EErrorCode.StorageCapacityExceeded, "zero-fit getProducedItems");
            // produced_count unchanged on the reject (no save); the prior stack is intact.
            AssertRawProducedCount(userId, prodId, cycles);
            await AssertRawItemAmount(userId, FreeRecipeProductNo, capacity);
            AssertCoreInvariantRaw(userId, prodId);
        }

        // =====================================================================================
        // Harvest-all (getAllProducedItems) — the batch "모두 획득" collect. The localbackend mirror of
        // go/lobbyd/facility_get_all_test.go (TestFacilityGetAll_*), exercising
        // GetAllProducedItemsAsync (NO facilityId — it collects EVERY eligible placed facility in
        // one call). Mirrors the economically-meaningful cases against the same crop-style
        // material-free Goods recipe the single-facility tests use (FacilityNo 101, recipe 1,
        // product 3000 = 1 Goods/cycle, so cycle granularity == item-count granularity).
        //
        // Multi-facility setup is tractable in localbackend: SeedFacilityFull seeds BOTH production_no and
        // produced_production_no, and harvest-all gates only on (Placed, produced_count > 0,
        // produced_production_no resolvable in CMS) — no crew or producing clock is required to
        // bank produced_count for the collect (the accrual is what addProducedCount does; here the
        // banked produced_count is seeded directly). NewProductionBackend loads the model WITHOUT
        // the on-load batch settlement, so the seeded produced_count survives to the collect.
        // Storage capacity is a single shared scalar (PlacedStorageCapacity over all placed
        // storages), so one placed storage governs headroom for every producing facility.
        // =====================================================================================

        // (1) NothingToCollect — a single Placed facility with produced_count == 0 is the only
        // facility, so NO facility is eligible across the whole batch → FacilityNothingToCollect
        // (the single-path "nothing opened, no popup" code), nothing granted. Mirrors
        // TestFacilityGetAll_NothingToCollect.
        private static async UniTask TestGetAllNothingToCollect()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 660L;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: 0, productionNo: FreeRecipeNo);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<FacilityGetAllProducedItems> resp =
                await facilityBackend.GetAllProducedItemsAsync();

            AssertRejected(resp.IsSuccess, CodeOfGetAllProduced(resp),
                EErrorCode.FacilityNothingToCollect, "nothing-to-collect getAllProducedItems");
            // Produced output is untouched (still 0) — nothing mutated on the no-op reject.
            AssertRawProducedCount(userId, prodId, 0);
            AssertCoreInvariantRaw(userId, prodId);
        }

        // (2) FullFit multi-facility — TWO Placed facilities (No 101, recipe 1) each with
        // produced_count > 0 producing the SAME Goods product (3000), plus one Placed storage
        // (level 1, cap 100) with ample headroom (3 + 4 = 7 ≪ 100). Harvest-all collects BOTH
        // (each produced_count → 0) and grants the AGGREGATED sum (7) of the shared product —
        // exercising shared-Goods aggregation across facilities. Mirrors
        // TestFacilityGetAll_FullFit_MultipleFacilities.
        private static async UniTask TestGetAllFullFitMultipleFacilities()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long facAId = 661L;       // lower facility_id (settles first).
            const long facBId = 662L;       // higher facility_id.
            const long storageId = 663L;
            const int cyclesA = 3;
            const int cyclesB = 4;

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, facAId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: cyclesA, productionNo: FreeRecipeNo);
                SeedFacilityFull(raw, userId, facBId, ProductionFacilityNo, state: 1,
                    posX: 2, posY: 2, producedCount: cyclesB, productionNo: FreeRecipeNo);
                SeedStorageFacility(raw, userId, storageId, level: 1, posX: 8, posY: 8);
            }

            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend, _, _) =
                await NewProductionBackend(backend);

            ItemStatusEvent statusEvent = null;
            FacilityGetAllProducedItems publishedAck = null;
            Action<ItemStatusEvent> statusHandler = e => statusEvent = e;
            Action<FacilityGetAllProducedItems> ackHandler = a => publishedAck = a;
            eventBus.Subscribe(statusHandler);
            eventBus.Subscribe(ackHandler);
            NetworkResponse<FacilityGetAllProducedItems> resp;
            try
            {
                resp = await facilityBackend.GetAllProducedItemsAsync();
            }
            finally
            {
                eventBus.Unsubscribe(statusHandler);
                eventBus.Unsubscribe(ackHandler);
            }

            if (!resp.IsSuccess)
            {
                throw new Exception(
                    $"FullFit getAllProducedItems IsSuccess=false, Code={CodeOfGetAllProduced(resp)}");
            }
            // The L2C ack must carry BOTH facilities (FacilityStore upserts them).
            if (publishedAck == null || publishedAck.Facilities == null)
            {
                throw new Exception("FullFit getAllProducedItems did not publish the ack");
            }
            if (publishedAck.Facilities.Count != 2)
            {
                throw new Exception(
                    $"FullFit ack Facilities count={publishedAck.Facilities.Count}, want 2");
            }
            // Both facilities fully collected → produced_count → 0 on the raw DB.
            AssertRawProducedCount(userId, facAId, 0);
            AssertRawProducedCount(userId, facBId, 0);
            // getProducedItems-parity resync: produced_production_no = production_no (still recipe 1).
            AssertRawProducedProductionNo(userId, facAId, FreeRecipeNo);
            AssertRawProducedProductionNo(userId, facBId, FreeRecipeNo);
            // Aggregated grant: product 3000 = 1/cycle * (cyclesA + cyclesB).
            await AssertRawItemAmount(userId, FreeRecipeProductNo, cyclesA + cyclesB);
            // The grant bridge (localbackend path publishes ItemStatusEvent itself).
            if (statusEvent == null)
            {
                throw new Exception("FullFit getAllProducedItems must publish ItemStatusEvent (grant bridge)");
            }
            // The response ItemDiff carries the aggregated DELTA (fresh bot: prior 0 → delta == sum).
            AssertResponseItemDiffAmount(resp.Data, FreeRecipeProductNo, cyclesA + cyclesB,
                "FullFit");
            AssertCoreInvariantRaw(userId, facAId);
            AssertCoreInvariantRaw(userId, facBId);
        }

        // (3) Frontier partial fill — combined Goods output exceeds the level-1 headroom (LIVE cap
        // from CMS, fresh bot holds 0 Goods → headroom == cap). Three facilities seeded in ASCENDING
        // facility_id order so the greedy facility_id-asc spend produces a clean mid-frontier split,
        // expressed RELATIVE to the live cap so the split holds at ANY capacity:
        //   A = cap-1 cycles → fills fully, leaving exactly 1 unit of room.
        //   B = 3 cycles     → frontier: only 1 of its 3 cycles fits → produced_count decremented to
        //                      the EXACT integer remainder (2), sticky recipe kept.
        //   C = 2 cycles     → past the frontier (room already exhausted) → UNTOUCHED.
        // Total granted == capacity; every fittable Goods unit, no more. Mirrors
        // TestFacilityGetAll_Frontier_PartialFill.
        private static async UniTask TestGetAllFrontierPartialFill()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long facAId = 670L;       // fills fully.
            const long facBId = 671L;       // frontier (partial).
            const long facCId = 672L;       // past the frontier (untouched).
            const long storageId = 673L;
            int capacity = StorageLevel1Capacity;   // LIVE level-1 cap from CMS.
            int cyclesA = capacity - 1;             // cap-1 → exactly 1 unit of room left after A.
            const int cyclesB = 3;                  // frontier: 1 fits, remainder 2.
            const int cyclesC = 2;                  // untouched.
            int wantBRemainder = cyclesB - (capacity - cyclesA); // 3 - 1 = 2, at any cap.

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, facAId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: cyclesA, productionNo: FreeRecipeNo);
                SeedFacilityFull(raw, userId, facBId, ProductionFacilityNo, state: 1,
                    posX: 2, posY: 2, producedCount: cyclesB, productionNo: FreeRecipeNo);
                SeedFacilityFull(raw, userId, facCId, ProductionFacilityNo, state: 1,
                    posX: 3, posY: 3, producedCount: cyclesC, productionNo: FreeRecipeNo);
                SeedStorageFacility(raw, userId, storageId, level: 1, posX: 8, posY: 8);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<FacilityGetAllProducedItems> resp =
                await facilityBackend.GetAllProducedItemsAsync();

            if (!resp.IsSuccess)
            {
                throw new Exception(
                    $"Frontier getAllProducedItems IsSuccess=false, Code={CodeOfGetAllProduced(resp)}");
            }
            // A fully collected.
            AssertRawProducedCount(userId, facAId, 0);
            AssertRawProducedProductionNo(userId, facAId, FreeRecipeNo);
            // B frontier: only (capacity - cyclesA) == 1 cycle fit, exact integer remainder 2; the
            // sticky recipe is KEPT (still has uncollected output).
            AssertRawProducedCount(userId, facBId, wantBRemainder);
            AssertRawProducedProductionNo(userId, facBId, FreeRecipeNo);
            // C untouched (room exhausted before it — produced_count unchanged).
            AssertRawProducedCount(userId, facCId, cyclesC);
            AssertRawProducedProductionNo(userId, facCId, FreeRecipeNo);
            // Total granted == capacity (every fittable Goods unit, no more).
            await AssertRawItemAmount(userId, FreeRecipeProductNo, capacity);
            // The response ItemDiff carries the aggregated DELTA == capacity (fresh bot).
            AssertResponseItemDiffAmount(resp.Data, FreeRecipeProductNo, capacity, "Frontier");
            AssertCoreInvariantRaw(userId, facAId);
            AssertCoreInvariantRaw(userId, facBId);
            AssertCoreInvariantRaw(userId, facCId);
        }

        // (4) Response delta, not post-state — seed a PRIOR stack of the product (3000) so the
        // granted DELTA differs from the post-state stack total, harvest one facility's output, and
        // assert the published/returned ItemDiff carries the DELTA harvested by THIS action (so the
        // reward popup shows "+N"), while the model/DB total == prior + delta. Guards the
        // online↔localbackend parity break a player who already holds a stack would otherwise expose.
        // Mirrors TestFacilityGetAll_ResponseDiffIsHarvestedDelta.
        private static async UniTask TestGetAllResponseDiffIsHarvestedDelta()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long facAId = 680L;
            const long storageId = 681L;
            const int cycles = 3;
            const long prior = 100L;        // a PRIOR stack so post-state (103) != delta (3).

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, facAId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: cycles, productionNo: FreeRecipeNo);
                // Use a higher storage level for ample headroom so prior(100) + 3 always fits and
                // the case exercises the delta-vs-post-state distinction, not a capacity reject.
                SeedStorageFacility(raw, userId, storageId, level: HighStorageLevel, posX: 8, posY: 8);
                // Seed the prior product stack directly (load does not validate capacity).
                SeedGoodsItem(raw, userId, FreeRecipeProductNo, prior);
            }

            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend, _, _) =
                await NewProductionBackend(backend);

            ItemStatusEvent statusEvent = null;
            Action<ItemStatusEvent> statusHandler = e => statusEvent = e;
            eventBus.Subscribe(statusHandler);
            NetworkResponse<FacilityGetAllProducedItems> resp;
            try
            {
                resp = await facilityBackend.GetAllProducedItemsAsync();
            }
            finally
            {
                eventBus.Unsubscribe(statusHandler);
            }

            if (!resp.IsSuccess)
            {
                throw new Exception(
                    $"ResponseDelta getAllProducedItems IsSuccess=false, " +
                    $"Code={CodeOfGetAllProduced(resp)}");
            }
            // The response ItemDiff must carry the DELTA (cycles), NOT the post-state total
            // (prior + cycles). This is the parity assertion the prior stack makes meaningful.
            AssertResponseItemDiffAmount(resp.Data, FreeRecipeProductNo, cycles, "ResponseDelta");
            // The authoritative DB total IS prior + harvested.
            await AssertRawItemAmount(userId, FreeRecipeProductNo, prior + cycles);
            AssertRawProducedCount(userId, facAId, 0);
            if (statusEvent == null)
            {
                throw new Exception("ResponseDelta getAllProducedItems must publish ItemStatusEvent");
            }
            AssertCoreInvariantRaw(userId, facAId);
        }

        // (5) ZeroFit — storage filled to capacity (headroom 0) with a facility holding produced
        // output → zero whole Goods cycles fit → harvest grants nothing → StorageCapacityExceeded,
        // and the facility's produced_count is UNCHANGED (no state mutation on the reject). Mirrors
        // TestFacilityGetAll_ZeroFit.
        private static async UniTask TestGetAllZeroFit()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long facAId = 690L;
            const long storageId = 691L;
            const int cycles = 1;           // 1 banked cycle of produced output.
            long capacity = StorageLevel1Capacity; // LIVE cap; fill inventory to it → headroom 0.

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, facAId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: cycles, productionNo: FreeRecipeNo);
                SeedStorageFacility(raw, userId, storageId, level: 1, posX: 8, posY: 8);
                // Fill Goods inventory to capacity (load does not validate) → headroom 0.
                SeedGoodsItem(raw, userId, FreeRecipeProductNo, capacity);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<FacilityGetAllProducedItems> resp =
                await facilityBackend.GetAllProducedItemsAsync();

            AssertRejected(resp.IsSuccess, CodeOfGetAllProduced(resp),
                EErrorCode.StorageCapacityExceeded, "zero-fit getAllProducedItems");
            // produced_count unchanged on the reject (no save); the prior stack is intact.
            AssertRawProducedCount(userId, facAId, cycles);
            await AssertRawItemAmount(userId, FreeRecipeProductNo, capacity);
            AssertCoreInvariantRaw(userId, facAId);
        }

        // Facility-harvest EXP golden vector — the CROSS-HARNESS parity guard (the ONLY thing that
        // links this isolated Unity harness to the go test). It MUST assert the SAME hand-computed
        // values as the go side's facility exp golden test for the SAME inputs (const = 0.1, realistic
        // min duration 120):
        //   (a) single:        dur=120, cycles=5 → unitExp=floor(12.0)=12 → 12×5 = 60
        //   (b) per-unit floor: dur=125, cycles=2 → floor(12.5)=12 → 12×2 = 24  (NOT 12.5×2=25)
        //   (c) aggregation:   facility A dur=120,cyc5 → 60  +  facility B dur=120,cyc3 → 36  = 96
        // The expression below MUST byte-match LocalFacilityBackend.FacilityExpPerCycle (the pinned
        // (double)-cast multiply then truncate-toward-zero) + the INTEGER unitExp×cyclesToGrant and Σ
        // the harvest handlers do — single-precision or Math.Round here would silently diverge from go.
        private static UniTask TestFacilityExpGoldenVector()
        {
            // Guard the hardcoded golden values against a const retune: a mismatch here is a const
            // RETUNE, not a code bug — update the golden values below (and the go exp_grant_test.go
            // mirror) to match the new constant.
            if (System.Math.Abs(FS1.Cms.UserExpPerProductionSec.Value - 0.1f) > 1e-9f)
            {
                throw new Exception(
                    "golden vector assumes UserExpPerProductionSec == 0.1, got " +
                    FS1.Cms.UserExpPerProductionSec.Value +
                    " — const RETUNE, not a code bug: update the golden values in this test and the " +
                    "go exp_grant_test.go mirror to match the new constant");
            }

            // (a) single harvest.
            long unitA = ExpUnit(120);
            if (unitA != 12L)
            {
                throw new Exception($"(a) unit floor: dur=120 → expected 12, got {unitA}");
            }
            long expA = unitA * 5L;
            if (expA != 60L)
            {
                throw new Exception($"(a) single: dur=120×cyc5 → expected 60, got {expA}");
            }

            // (b) per-unit floor proof: 12.5 floored to 12 BEFORE the ×2, so 24 not 25.
            long unitB = ExpUnit(125);
            if (unitB != 12L)
            {
                throw new Exception($"(b) per-unit floor: dur=125 → expected 12, got {unitB}");
            }
            long expB = unitB * 2L;
            if (expB != 24L)
            {
                throw new Exception($"(b) per-unit floor: dur=125×cyc2 → expected 24 (NOT 25), got {expB}");
            }

            // (c) aggregation: each facility's unit floored then ×cycles, summed (pure integer).
            long total = (ExpUnit(120) * 5L) + (ExpUnit(120) * 3L);
            if (total != 96L)
            {
                throw new Exception($"(c) aggregation: (120,5)+(120,3) → expected 96, got {total}");
            }

            return UniTask.CompletedTask;
        }

        // Byte-match of LocalFacilityBackend.FacilityExpPerCycle (private — replicated here because
        // this editor assembly cannot see Assembly-CSharp internals). The (double) cast is
        // LOAD-BEARING; keep this in lockstep with the helper it mirrors.
        private static long ExpUnit(int durationSec)
        {
            return (long)((double)durationSec * (double)FS1.Cms.UserExpPerProductionSec.Value);
        }

        // assignCrew clock (assign to crewless w/ production_no): a Placed facility with a recipe
        // set but NO crew (producing_start null), assignCrew(2) → producing_start stamped to now.
        private static async UniTask TestAssignCrewClockAssignStampsStart()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 640L;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                // Recipe set, no crew, clock null.
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: 0, productionNo: FreeRecipeNo);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<FacilityAssignCrew> resp =
                await facilityBackend.AssignCrewAsync((FacilityId)(ulong)prodId, (CrewNo)FacilityCrewNo);
            if (!resp.IsSuccess)
            {
                throw new Exception($"assignCrew IsSuccess=false, Code={CodeOfAssign(resp)}");
            }
            // Assign-to-crewless w/ recipe → clock stamped now.
            AssertRawProducingStartNotNull(userId, prodId);
            AssertRawProductionNo(userId, prodId, FreeRecipeNo);
            AssertCoreInvariantRaw(userId, prodId);
        }

        // assignCrew unassign (생산 대기 model, produced_count==0): a Placed facility with a recipe +
        // crew + clock + produced_count==0, assignCrew(0) → ONLY the crew is removed. The recipe
        // stays SELECTED (production_no UNCHANGED), and producing_start_unix_sec + produced_production_no
        // are UNTOUCHED. The facility enters 생산 대기 (recipe set, no crew); re-assigning a crew
        // restamps the clock and resumes. "Producing" is the production_no AND crew 2-AND.
        private static async UniTask TestAssignCrewUnassignKeepsRecipeZeroProduced()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 641L;
            long startUnixSec;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: 0, productionNo: FreeRecipeNo);
                raw.Execute(
                    "UPDATE crews SET assigned_id = ?, ship_cabin_idx = 0 " +
                    "WHERE user_id = ? AND crew_no = ?",
                    prodId, userId, FacilityCrewNo);
                startUnixSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                raw.Execute(
                    "UPDATE facilities SET producing_start_unix_sec = ? " +
                    "WHERE user_id = ? AND facility_id = ?",
                    startUnixSec, userId, prodId);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<FacilityAssignCrew> resp =
                await facilityBackend.AssignCrewAsync((FacilityId)(ulong)prodId, (CrewNo)0);
            if (!resp.IsSuccess)
            {
                throw new Exception($"unassign IsSuccess=false, Code={CodeOfAssign(resp)}");
            }
            // Unassign KEEPS the recipe (생산 대기): production_no UNCHANGED, clock + sticky UNCHANGED.
            AssertRawProducingStart(userId, prodId, startUnixSec);
            AssertRawProductionNo(userId, prodId, FreeRecipeNo);
            AssertRawProducedProductionNo(userId, prodId, FreeRecipeNo);
            // The crew was removed (crews.assigned_id == 0).
            AssertRawCrewAssignedId(userId, FacilityCrewNo, 0);
            AssertCoreInvariantRaw(userId, prodId);
        }

        // assignCrew unassign (생산 대기 model, produced_count>0): a Placed facility with a recipe +
        // crew + clock + produced_count>0, assignCrew(0) → ONLY the crew is removed. production_no,
        // producing_start_unix_sec, produced_production_no and produced_count are ALL UNTOUCHED — the
        // facility enters 생산 대기 with its accumulated output still collectable. (It does not
        // produce while crewless — the production_no AND crew 2-AND fails.)
        private static async UniTask TestAssignCrewUnassignKeepsRecipeHasProduced()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 642L;
            long startUnixSec;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: 3, productionNo: FreeRecipeNo);
                raw.Execute(
                    "UPDATE crews SET assigned_id = ?, ship_cabin_idx = 0 " +
                    "WHERE user_id = ? AND crew_no = ?",
                    prodId, userId, FacilityCrewNo);
                startUnixSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                raw.Execute(
                    "UPDATE facilities SET producing_start_unix_sec = ? " +
                    "WHERE user_id = ? AND facility_id = ?",
                    startUnixSec, userId, prodId);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<FacilityAssignCrew> resp =
                await facilityBackend.AssignCrewAsync((FacilityId)(ulong)prodId, (CrewNo)0);
            if (!resp.IsSuccess)
            {
                throw new Exception($"unassign IsSuccess=false, Code={CodeOfAssign(resp)}");
            }
            // Unassign KEEPS the recipe (생산 대기): production_no UNCHANGED; clock + sticky + count UNTOUCHED.
            AssertRawProducingStart(userId, prodId, startUnixSec);
            AssertRawProductionNo(userId, prodId, FreeRecipeNo);
            AssertRawProducedProductionNo(userId, prodId, FreeRecipeNo);
            AssertRawProducedCount(userId, prodId, 3);
            AssertRawCrewAssignedId(userId, FacilityCrewNo, 0);
            AssertCoreInvariantRaw(userId, prodId);
        }

        // cheat facilityProducingStart reject (not producing): a Placed facility with NO recipe
        // (production_no==0) → InvalidState (nothing to backdate).
        private static async UniTask TestCheatProducingStartRejectNotProducing()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 650L;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: 0, productionNo: 0);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<CheatFacilityProducingStart> resp =
                await facilityBackend.CheatFacilityProducingStartAsync(
                    (FacilityId)(ulong)prodId, 100);

            AssertRejected(resp.IsSuccess, CodeOfCheatProducing(resp), EErrorCode.FacilityNoRecipe,
                "not-producing cheat backdate");
        }

        // cheat facilityProducingStart reject (unknown id): InvalidParam.
        private static async UniTask TestCheatProducingStartRejectNotFound()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long prodId = 651L;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, prodId, ProductionFacilityNo, state: 1,
                    posX: 1, posY: 1, producedCount: 0, productionNo: FreeRecipeNo);
            }

            (_, LocalFacilityBackend facilityBackend, _, _) = await NewProductionBackend(backend);

            NetworkResponse<CheatFacilityProducingStart> resp =
                await facilityBackend.CheatFacilityProducingStartAsync(
                    (FacilityId)(ulong)99999L, 100);

            AssertRejected(resp.IsSuccess, CodeOfCheatProducing(resp), EErrorCode.InvalidParam,
                "not-found cheat backdate");
        }

        // --- facility/status BATCH settlement (the go settleAllFacilities localbackend mirror) ---

        // A SECOND facility-type crew (CrewNo 14 — confirmed CrewAssignType=Facility,
        // may work any facility, like CrewNo 2) so the contested-material batch test can
        // crew TWO mills at once (a crew's assigned_id points at one facility, so two producing
        // facilities need two distinct crews). New Game seeds only CrewNo 2's row, so the batch
        // tests INSERT this second crews row directly; the rebuilder force-loads it from crews at
        // settlement time. Kept local to the batch tests (the per-facility tests need only one crew).
        private const int FacilityCrewNo2 = 14;

        // Inserts a crews row already ASSIGNED to a facility (assigned_id = facilityId, a facility
        // assignment so ship_cabin_idx = 0). The crews table keys on (user_id, crew_no); New Game
        // seeds CrewNo 2's row, so the second crew (CrewNo 14) is INSERTed here. The rebuilder reads
        // crews.assigned_id to derive the facility-side AssignedCrewNo the settlement gates on.
        private static void SeedCrewAssignedToFacility(
            SQLite.SQLiteConnection raw, long userId, int crewNo, long facilityId)
        {
            // CrewNo 2 already exists (New Game) → UPDATE; CrewNo 14 does not → INSERT. Use an
            // upsert-style: try UPDATE, INSERT when no row was affected.
            int updated = raw.Execute(
                "UPDATE crews SET assigned_id = ?, ship_cabin_idx = 0 " +
                "WHERE user_id = ? AND crew_no = ?",
                facilityId, userId, crewNo);
            if (updated == 0)
            {
                raw.Execute(
                    "INSERT INTO crews (user_id, crew_no, assigned_id, ship_cabin_idx) " +
                    "VALUES (?, ?, ?, 0)",
                    userId, crewNo, facilityId);
            }
        }

        // status batch CONTESTED material (the go T-AC3 localbackend mirror, AC-3/AC-9): wheat = 10, two
        // mills (FacilityNo 123, recipe 30 = 1 wheat/cycle) — a LOWER facility_id mill A and a
        // HIGHER facility_id mill B — both crewed and clock-backdated ≥10 cycles. After
        // LoadAndPublishAsync runs the batch settlement: A settles FIRST (facility_id-asc), consuming
        // its full affordable share (timeCount 10, materialCount 10 → produced 10, all 10 wheat);
        // B then sees ownedNet = 10 - 10 = 0 → materialCount 0 → SKIPPED (settles nothing). Total
        // wheat consumed across both = exactly 10 (no double-spend), and the published ItemDiffEvent
        // carries the net -10. Asserts the lower id won, the higher settled nothing, and the raw DB
        // wheat is 0.
        private static async UniTask TestStatusBatchContestedMaterial()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long millLowId = 700L;  // settles FIRST (lower facility_id).
            const long millHighId = 701L; // settles SECOND — should be starved.
            const int elapsed = 10;       // >= 10 cycles each so time is not the limiter.
            const long wheatStart = 10L;  // the single contested pool.

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, millLowId, MaterialFacilityNo, state: 1,
                    posX: 2, posY: 2, producedCount: 0, productionNo: MaterialRecipeNo);
                SeedFacilityFull(raw, userId, millHighId, MaterialFacilityNo, state: 1,
                    posX: 3, posY: 3, producedCount: 0, productionNo: MaterialRecipeNo);

                // Crew each mill (two distinct facility crews) and backdate both clocks 10 cycles.
                SeedCrewAssignedToFacility(raw, userId, FacilityCrewNo, millLowId);
                SeedCrewAssignedToFacility(raw, userId, FacilityCrewNo2, millHighId);
                long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                long backdated = nowSec - (long)elapsed * MaterialRecipeDurationSec;
                raw.Execute(
                    "UPDATE facilities SET producing_start_unix_sec = ? WHERE user_id = ? AND facility_id = ?",
                    backdated, userId, millLowId);
                raw.Execute(
                    "UPDATE facilities SET producing_start_unix_sec = ? WHERE user_id = ? AND facility_id = ?",
                    backdated, userId, millHighId);

                // The single contested wheat pool (item_no 3000 = Wheat).
                SeedGoodsItem(raw, userId, MaterialRecipeMaterialNo, wheatStart);
            }

            // The full production-capable graph; LoadAndPublishAsync (NOT WithoutSettle) RUNS the
            // batch settlement — this is the behavior under test. Capture FacilityStatus + the
            // cumulative ItemDiffEvent the settle publishes.
            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend) =
                await NewSettlingBackend(backend);

            FacilityStatus statusEvent = null;
            ItemDiffEvent diffEvent = null;
            Action<FacilityStatus> statusHandler = s => statusEvent = s;
            Action<ItemDiffEvent> diffHandler = d => diffEvent = d;
            eventBus.Subscribe(statusHandler);
            eventBus.Subscribe(diffHandler);
            try
            {
                await facilityBackend.LoadAndPublishAsync();
            }
            finally
            {
                eventBus.Unsubscribe(statusHandler);
                eventBus.Unsubscribe(diffHandler);
            }

            // The published status must reflect the SETTLED state: A produced 10 (production_no
            // kept — time-limited), B produced 0 (skipped — starved).
            if (statusEvent == null || statusEvent.Facilities == null)
            {
                throw new Exception("batch settle did not publish a FacilityStatus");
            }
            Facility low = FindById(statusEvent, millLowId);
            Facility high = FindById(statusEvent, millHighId);
            if ((int)low.ProducedCount != elapsed)
            {
                throw new Exception(
                    $"contested: lower-id mill produced_count={(int)low.ProducedCount}, want {elapsed} " +
                    "(it settles first and takes the full pool)");
            }
            if ((int)high.ProducedCount != 0)
            {
                throw new Exception(
                    $"contested: higher-id mill produced_count={(int)high.ProducedCount}, want 0 " +
                    "(starved — no wheat left)");
            }

            // The cumulative ItemDiffEvent: exactly the net -10 wheat (no double-spend).
            if (diffEvent == null || diffEvent.Items == null)
            {
                throw new Exception("batch settle did not publish an ItemDiffEvent");
            }
            long wheatDelta = 0;
            foreach (Item it in diffEvent.Items)
            {
                if ((int)it.No == MaterialRecipeMaterialNo)
                {
                    wheatDelta += (long)it.Amount;
                }
            }
            if (wheatDelta != -wheatStart)
            {
                throw new Exception(
                    $"contested: published ItemDiffEvent wheat delta={wheatDelta}, want {-wheatStart}");
            }

            // Raw DB: total wheat consumed across both = 10 (the pool is empty), each mill's
            // produced_count persisted, A still running (production_no kept), B unchanged.
            AssertRawProducedCount(userId, millLowId, elapsed);
            AssertRawProducedCount(userId, millHighId, 0);
            AssertRawProductionNo(userId, millLowId, MaterialRecipeNo);
            await AssertRawItemAmount(userId, MaterialRecipeMaterialNo, 0);
            AssertCoreInvariantRaw(userId, millLowId);
            AssertCoreInvariantRaw(userId, millHighId);
        }

        // status batch PARTIAL contested (the go partial-share mirror): wheat = 10, mill A
        // (lower id) backdated only 9 cycles → A is TIME-limited to 9 (produced 9, consumes 9,
        // production_no kept). Mill B (higher id) backdated ≥10 cycles → after A leaves 1 wheat,
        // B sees ownedNet = 1 → produced 1 (material-limited STOP: production_no = 0, sticky
        // produced_production_no preserved). Total consumed = exactly 10. Proves the cumulative
        // accounting hands the leftover to the next facility (not a flat skip).
        private static async UniTask TestStatusBatchContestedMaterialPartial()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long millLowId = 710L;   // 9 cycles → time-limited to 9.
            const long millHighId = 711L;  // 10 cycles → material-limited to the 1 leftover.
            const long wheatStart = 10L;

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, millLowId, MaterialFacilityNo, state: 1,
                    posX: 2, posY: 2, producedCount: 0, productionNo: MaterialRecipeNo);
                SeedFacilityFull(raw, userId, millHighId, MaterialFacilityNo, state: 1,
                    posX: 3, posY: 3, producedCount: 0, productionNo: MaterialRecipeNo);

                SeedCrewAssignedToFacility(raw, userId, FacilityCrewNo, millLowId);
                SeedCrewAssignedToFacility(raw, userId, FacilityCrewNo2, millHighId);
                long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                raw.Execute(
                    "UPDATE facilities SET producing_start_unix_sec = ? WHERE user_id = ? AND facility_id = ?",
                    nowSec - 9L * MaterialRecipeDurationSec, userId, millLowId);
                raw.Execute(
                    "UPDATE facilities SET producing_start_unix_sec = ? WHERE user_id = ? AND facility_id = ?",
                    nowSec - 10L * MaterialRecipeDurationSec, userId, millHighId);

                SeedGoodsItem(raw, userId, MaterialRecipeMaterialNo, wheatStart);
            }

            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend) =
                await NewSettlingBackend(backend);

            ItemDiffEvent diffEvent = null;
            Action<ItemDiffEvent> diffHandler = d => diffEvent = d;
            eventBus.Subscribe(diffHandler);
            try
            {
                await facilityBackend.LoadAndPublishAsync();
            }
            finally
            {
                eventBus.Unsubscribe(diffHandler);
            }

            // A: time-limited 9 (production_no kept). B: material-limited 1 (production_no → 0,
            // sticky produced_production_no preserved). Total wheat consumed = 10.
            AssertRawProducedCount(userId, millLowId, 9);
            AssertRawProductionNo(userId, millLowId, MaterialRecipeNo);
            AssertRawProducedCount(userId, millHighId, 1);
            AssertRawProductionNo(userId, millHighId, 0);
            AssertRawProducedProductionNo(userId, millHighId, MaterialRecipeNo);
            await AssertRawItemAmount(userId, MaterialRecipeMaterialNo, 0);
            AssertCoreInvariantRaw(userId, millLowId);
            AssertCoreInvariantRaw(userId, millHighId);

            // The cumulative ItemDiffEvent carries the net -10 wheat (9 + 1).
            if (diffEvent == null || diffEvent.Items == null)
            {
                throw new Exception("partial batch settle did not publish an ItemDiffEvent");
            }
            long wheatDelta = 0;
            foreach (Item it in diffEvent.Items)
            {
                if ((int)it.No == MaterialRecipeMaterialNo)
                {
                    wheatDelta += (long)it.Amount;
                }
            }
            if (wheatDelta != -wheatStart)
            {
                throw new Exception(
                    $"partial contested: ItemDiffEvent wheat delta={wheatDelta}, want {-wheatStart}");
            }
        }

        // status batch MATERIAL-LIMITED STOP (the go TestFacilityStatusSettlement_MaterialLimitedStop
        // localbackend mirror): ONE mill (FacilityNo 123, recipe 30 = 1 wheat/cycle), crewed, clock
        // backdated 5 cycles, but only 2 wheat seeded. The batch settle (run by LoadAndPublishAsync)
        // produces materialCount(2) < timeCount(5): a material-limited STOP. Asserts the full stop
        // model on the published FacilityStatus AND the raw DB — produced_count == 2, production_no
        // == 0 (STOP, no active recipe), produced_production_no == recipe 30 (STICKY, so a later
        // collect still attributes the output), producing_start PRESERVED (neither advanced nor
        // nulled — still the backdated non-null clock), the cumulative ItemDiffEvent net wheat == -2,
        // and the raw DB wheat consumed to 0.
        private static async UniTask TestStatusBatchMaterialLimitedStop()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long millId = 720L;
            const int elapsed = 5;        // timeCount 5 — the time the clock has run.
            const long wheatStart = 2L;   // materialCount 2 < timeCount 5 → material-limited.

            long originalStart;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, millId, MaterialFacilityNo, state: 1,
                    posX: 2, posY: 2, producedCount: 0, productionNo: MaterialRecipeNo);
                SeedCrewAssignedToFacility(raw, userId, FacilityCrewNo, millId);
                long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                originalStart = nowSec - (long)elapsed * MaterialRecipeDurationSec;
                raw.Execute(
                    "UPDATE facilities SET producing_start_unix_sec = ? WHERE user_id = ? AND facility_id = ?",
                    originalStart, userId, millId);
                SeedGoodsItem(raw, userId, MaterialRecipeMaterialNo, wheatStart);
            }

            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend) =
                await NewSettlingBackend(backend);

            FacilityStatus statusEvent = null;
            ItemDiffEvent diffEvent = null;
            Action<FacilityStatus> statusHandler = s => statusEvent = s;
            Action<ItemDiffEvent> diffHandler = d => diffEvent = d;
            eventBus.Subscribe(statusHandler);
            eventBus.Subscribe(diffHandler);
            try
            {
                await facilityBackend.LoadAndPublishAsync();
            }
            finally
            {
                eventBus.Unsubscribe(statusHandler);
                eventBus.Unsubscribe(diffHandler);
            }

            // The published status carries the STOP model: produced 2 (materialCount), no active
            // recipe (production_no 0), sticky produced_production_no, and a preserved clock.
            if (statusEvent == null || statusEvent.Facilities == null)
            {
                throw new Exception("material-limited batch settle did not publish a FacilityStatus");
            }
            Facility mill = FindById(statusEvent, millId);
            if ((int)mill.ProducedCount != (int)wheatStart)
            {
                throw new Exception(
                    $"material-limited: produced_count={(int)mill.ProducedCount}, want {wheatStart} " +
                    "(materialCount, NOT the 5 elapsed cycles)");
            }
            if ((int)mill.ProductionNo != 0)
            {
                throw new Exception(
                    $"material-limited must STOP (production_no 0), got {(int)mill.ProductionNo}");
            }
            if ((int)mill.ProducedProductionNo != MaterialRecipeNo)
            {
                throw new Exception(
                    "material-limited must keep produced_production_no STICKY, got " +
                    $"{(int)mill.ProducedProductionNo}, want {MaterialRecipeNo}");
            }
            // producing_start PRESERVED: not nulled (still the seeded non-zero backdated clock) and
            // not advanced (still exactly originalStart).
            if ((long)mill.ProducingStartUnixSec != originalStart)
            {
                throw new Exception(
                    "material-limited must PRESERVE producing_start_unix_sec (not null, not advanced), got " +
                    $"{(long)mill.ProducingStartUnixSec}, want {originalStart}");
            }

            // The cumulative ItemDiffEvent: exactly the net -2 wheat consumed.
            if (diffEvent == null || diffEvent.Items == null)
            {
                throw new Exception("material-limited batch settle did not publish an ItemDiffEvent");
            }
            long wheatDelta = 0;
            foreach (Item it in diffEvent.Items)
            {
                if ((int)it.No == MaterialRecipeMaterialNo)
                {
                    wheatDelta += (long)it.Amount;
                }
            }
            if (wheatDelta != -wheatStart)
            {
                throw new Exception(
                    $"material-limited: ItemDiffEvent wheat delta={wheatDelta}, want {-wheatStart}");
            }

            // Raw DB mirrors the stop model + the consumed-to-zero wheat pool.
            AssertRawProducedCount(userId, millId, (int)wheatStart);
            AssertRawProductionNo(userId, millId, 0);
            AssertRawProducedProductionNo(userId, millId, MaterialRecipeNo);
            AssertRawProducingStart(userId, millId, originalStart);
            await AssertRawItemAmount(userId, MaterialRecipeMaterialNo, 0);
            AssertCoreInvariantRaw(userId, millId);
        }

        // status batch SKIPS NON-SETTLEABLE (the go TestFacilityStatusSettlement_SkipsNonSettleable
        // localbackend mirror): one SETTLEABLE mill (crew + recipe + elapsed time + materials) alongside
        // non-settleable facilities — one with NO crew, one with NO recipe (production_no 0). After
        // the settling LoadAndPublishAsync the settleable one's produced_count advances while the
        // others stay 0, with NO exception/error (the pass completes — settle silently skips the rest,
        // it does NOT toast/throw like the single-facility path). Uses recipe 30 (1 wheat/cycle) with
        // ample wheat so the settleable mill is TIME-limited, not material-limited.
        private static async UniTask TestStatusBatchSkipsNonSettleable()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long settleableId = 730L; // crew + recipe + elapsed time + materials → settles.
            const long noRecipeId = 731L;   // placed, but production_no 0 → skipped.
            const long noCrewId = 732L;     // recipe set, but no crew (clock NULL) → skipped.
            const int elapsed = 3;          // time-limited to 3 cycles.
            const long wheatStart = 100L;   // ample → the settleable mill is never material-limited.

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                // (1) SETTLEABLE: recipe 30, crewed, clock backdated 3 cycles.
                SeedFacilityFull(raw, userId, settleableId, MaterialFacilityNo, state: 1,
                    posX: 2, posY: 2, producedCount: 0, productionNo: MaterialRecipeNo);
                SeedCrewAssignedToFacility(raw, userId, FacilityCrewNo, settleableId);
                long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                raw.Execute(
                    "UPDATE facilities SET producing_start_unix_sec = ? WHERE user_id = ? AND facility_id = ?",
                    nowSec - (long)elapsed * MaterialRecipeDurationSec, userId, settleableId);

                // (2) NO RECIPE: placed, production_no 0 (SeedFacility leaves it 0).
                SeedFacility(raw, userId, noRecipeId, MaterialFacilityNo, state: 1, posX: 3, posY: 3);

                // (3) NO CREW: recipe set + clock backdated, but no crews row points at it (so the
                // rebuilder derives no AssignedCrewNo → timeCount 0 → not settleable).
                SeedFacilityFull(raw, userId, noCrewId, MaterialFacilityNo, state: 1,
                    posX: 4, posY: 4, producedCount: 0, productionNo: MaterialRecipeNo);
                raw.Execute(
                    "UPDATE facilities SET producing_start_unix_sec = ? WHERE user_id = ? AND facility_id = ?",
                    nowSec - (long)elapsed * MaterialRecipeDurationSec, userId, noCrewId);

                SeedGoodsItem(raw, userId, MaterialRecipeMaterialNo, wheatStart);
            }

            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend) =
                await NewSettlingBackend(backend);

            FacilityStatus statusEvent = null;
            Action<FacilityStatus> statusHandler = s => statusEvent = s;
            eventBus.Subscribe(statusHandler);
            try
            {
                // The settling load MUST NOT throw on the mixed set (a thrown exception would be
                // caught by Run and fail the scenario — that is exactly the no-error guarantee).
                await facilityBackend.LoadAndPublishAsync();
            }
            finally
            {
                eventBus.Unsubscribe(statusHandler);
            }

            if (statusEvent == null || statusEvent.Facilities == null)
            {
                throw new Exception("mixed-set batch settle did not publish a FacilityStatus");
            }
            Facility settleable = FindById(statusEvent, settleableId);
            Facility noRecipe = FindById(statusEvent, noRecipeId);
            Facility noCrew = FindById(statusEvent, noCrewId);
            if ((int)settleable.ProducedCount != elapsed)
            {
                throw new Exception(
                    $"settleable mill produced_count={(int)settleable.ProducedCount}, want {elapsed}");
            }
            if ((int)noRecipe.ProducedCount != 0)
            {
                throw new Exception(
                    "no-recipe facility must be skipped (produced_count 0), got " +
                    $"{(int)noRecipe.ProducedCount}");
            }
            if ((int)noCrew.ProducedCount != 0)
            {
                throw new Exception(
                    "no-crew facility must be skipped (produced_count 0), got " +
                    $"{(int)noCrew.ProducedCount}");
            }

            // Raw DB mirrors: only the settleable mill advanced; the others are untouched.
            AssertRawProducedCount(userId, settleableId, elapsed);
            AssertRawProducedCount(userId, noRecipeId, 0);
            AssertRawProducedCount(userId, noCrewId, 0);
            AssertCoreInvariantRaw(userId, settleableId);
            AssertCoreInvariantRaw(userId, noRecipeId);
            AssertCoreInvariantRaw(userId, noCrewId);
        }

        // status batch IDEMPOTENT RELOAD (the go TestFacilityStatusSettlement_Idempotent localbackend
        // mirror): after a settling LoadAndPublishAsync that produces N, a SECOND settling load —
        // built fresh over the now-settled DB (a clean reload, like a relogin) — settles nothing
        // further: produced_count is unchanged and the second pass publishes NO ItemDiffEvent (or an
        // empty one). Uses recipe 30 with ample wheat so the first pass is TIME-limited (keeps the
        // recipe + advances the clock); the time-limited branch then has timeCount<1 on the second
        // pass, so it is a no-op. The clean double-load IS supported here: NewSettlingBackend builds a
        // fresh item+facility graph each call and the settled state is already persisted, so a second
        // NewSettlingBackend reloads from the settled DB exactly as a relogin would.
        private static async UniTask TestStatusBatchIdempotentReload()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long millId = 740L;
            const int elapsed = 4;        // produces 4 on the first pass.
            const long wheatStart = 100L; // ample → time-limited (recipe kept, clock advanced).

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, millId, MaterialFacilityNo, state: 1,
                    posX: 2, posY: 2, producedCount: 0, productionNo: MaterialRecipeNo);
                SeedCrewAssignedToFacility(raw, userId, FacilityCrewNo, millId);
                long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                raw.Execute(
                    "UPDATE facilities SET producing_start_unix_sec = ? WHERE user_id = ? AND facility_id = ?",
                    nowSec - (long)elapsed * MaterialRecipeDurationSec, userId, millId);
                SeedGoodsItem(raw, userId, MaterialRecipeMaterialNo, wheatStart);
            }

            // First settling pass: produces `elapsed`, keeps the recipe (time-limited), advances the
            // clock, consumes `elapsed` wheat.
            (NetworkEventBus firstBus, LocalFacilityBackend firstBackend) =
                await NewSettlingBackend(backend);
            FacilityStatus firstStatus = null;
            Action<FacilityStatus> firstHandler = s => firstStatus = s;
            firstBus.Subscribe(firstHandler);
            try
            {
                await firstBackend.LoadAndPublishAsync();
            }
            finally
            {
                firstBus.Unsubscribe(firstHandler);
            }
            if (firstStatus == null || firstStatus.Facilities == null)
            {
                throw new Exception("idempotent: first settle did not publish a FacilityStatus");
            }
            int firstProduced = (int)FindById(firstStatus, millId).ProducedCount;
            if (firstProduced != elapsed)
            {
                throw new Exception(
                    $"idempotent: first pass produced_count={firstProduced}, want {elapsed}");
            }
            AssertRawProducedCount(userId, millId, elapsed);
            await AssertRawItemAmount(userId, MaterialRecipeMaterialNo, wheatStart - elapsed);

            // Second settling pass over the now-settled DB (a clean reload). Nothing left to settle:
            // the time-limited branch sees timeCount<1, so produced_count is unchanged and NO
            // ItemDiffEvent is published (consumes nothing).
            (NetworkEventBus secondBus, LocalFacilityBackend secondBackend) =
                await NewSettlingBackend(backend);
            FacilityStatus secondStatus = null;
            ItemDiffEvent secondDiff = null;
            Action<FacilityStatus> secondStatusHandler = s => secondStatus = s;
            Action<ItemDiffEvent> secondDiffHandler = d => secondDiff = d;
            secondBus.Subscribe(secondStatusHandler);
            secondBus.Subscribe(secondDiffHandler);
            try
            {
                await secondBackend.LoadAndPublishAsync();
            }
            finally
            {
                secondBus.Unsubscribe(secondStatusHandler);
                secondBus.Unsubscribe(secondDiffHandler);
            }
            if (secondStatus == null || secondStatus.Facilities == null)
            {
                throw new Exception("idempotent: second settle did not publish a FacilityStatus");
            }
            int secondProduced = (int)FindById(secondStatus, millId).ProducedCount;
            if (secondProduced != firstProduced)
            {
                throw new Exception(
                    $"idempotent: second pass changed produced_count {firstProduced} → {secondProduced} " +
                    "(a re-settle must be a no-op)");
            }
            // The second pass must consume nothing: either no ItemDiffEvent at all, or one whose net
            // wheat delta is 0. A non-zero decrement would mean a double-settle.
            if (secondDiff != null && secondDiff.Items != null)
            {
                long wheatDelta = 0;
                foreach (Item it in secondDiff.Items)
                {
                    if ((int)it.No == MaterialRecipeMaterialNo)
                    {
                        wheatDelta += (long)it.Amount;
                    }
                }
                if (wheatDelta != 0)
                {
                    throw new Exception(
                        $"idempotent: second pass ItemDiffEvent wheat delta={wheatDelta}, want 0 " +
                        "(re-settle must consume nothing)");
                }
            }
            // Raw DB: wheat unchanged from after the first pass (no further consumption).
            await AssertRawItemAmount(userId, MaterialRecipeMaterialNo, wheatStart - elapsed);
            AssertRawProducedCount(userId, millId, elapsed);
            AssertCoreInvariantRaw(userId, millId);
        }

        // Builds the full production-capable backend graph over the shared item + facility + crew
        // models (like NewProductionBackend) but does NOT pre-load the facility model — the caller
        // drives LoadAndPublishAsync itself so the BATCH settlement runs as the behavior under test
        // (NewProductionBackend uses the non-settling load for the isolated per-facility tests).
        // Loads only the shared items model up front (the settlement consumes against it).
        private static async UniTask<(NetworkEventBus, LocalFacilityBackend)> NewSettlingBackend(
            LocalBackendImpl backend)
        {
            var eventBus = new NetworkEventBus();
            var cms = new CmsProvider();
            var itemModel = new LocalItemModel();
            var facilityModel = new LocalFacilityModel();
            var itemDb = new LocalItemDatabase(backend);
            var crewDb = new LocalCrewDatabase(backend);
            var crewModel = new LocalCrewModel();
            var fleetModel = new LocalFleetModel();

            var itemBackend = new LocalItemBackend(backend, eventBus, itemDb, itemModel);
            await itemBackend.LoadAndPublishAsync();

            var rebuilder = new LocalAssignmentRebuilder(
                backend, crewDb, crewModel, facilityModel, fleetModel, cms);
            var trackModel = new LocalTrackModel();
            var trackDb = new LocalTrackDatabase(backend, itemDb);
            var trackBackend = new LocalTrackBackend(
                backend, eventBus, trackDb, cms,
                trackModel, itemModel, facilityModel, new LocalItemWorld(itemModel, cms),
                new LocalTrackWorld(backend, trackDb, cms, trackModel, itemModel, facilityModel, fleetModel, crewModel, new LocalUserModel()));
            var fleetDb = new LocalFleetDatabase(backend);
            var facilityBackend = new LocalFacilityBackend(
                backend, new LocalFacilityDatabase(backend, itemDb, crewDb, fleetDb),
                eventBus, cms, itemModel, facilityModel, trackBackend,
                crewModel, crewDb, rebuilder, fleetModel, fleetDb, new LocalItemWorld(itemModel, cms), new LocalFleetWorld(fleetModel, cms, rebuilder), new LocalFacilityWorld(rebuilder));
            return (eventBus, facilityBackend);
        }

        // --- Production helpers ---

        // Builds the full production-capable backend graph over the shared item + facility + crew
        // models (the DI-singleton arrangement, mirroring TestBuyAccumulatesBackingItemQuest), and
        // LOADS the item + facility models for the active save so the mutation authority validates
        // against populated models. Returns the bus + facility backend + the two shared models so a
        // production test can assign crew, change production, settle, collect, and backdate. The
        // crew model is force-loaded lazily by LocalAssignmentRebuilder, so it is not loaded here.
        private static async UniTask<(NetworkEventBus, LocalFacilityBackend, LocalItemModel,
            LocalFacilityModel)> NewProductionBackend(LocalBackendImpl backend)
        {
            var eventBus = new NetworkEventBus();
            var cms = new CmsProvider();
            var itemModel = new LocalItemModel();
            var facilityModel = new LocalFacilityModel();
            var itemDb = new LocalItemDatabase(backend);
            var crewDb = new LocalCrewDatabase(backend);
            var crewModel = new LocalCrewModel();
            var fleetModel = new LocalFleetModel();

            // Load the items model for the active save (Buy/addProducedCount spend against it).
            var itemBackend = new LocalItemBackend(backend, eventBus, itemDb, itemModel);
            await itemBackend.LoadAndPublishAsync();

            var rebuilder = new LocalAssignmentRebuilder(
                backend, crewDb, crewModel, facilityModel, fleetModel, cms);
            var trackModel = new LocalTrackModel();
            var trackDb = new LocalTrackDatabase(backend, itemDb);
            var trackBackend = new LocalTrackBackend(
                backend, eventBus, trackDb, cms,
                trackModel, itemModel, facilityModel, new LocalItemWorld(itemModel, cms),
                new LocalTrackWorld(backend, trackDb, cms, trackModel, itemModel, facilityModel, fleetModel, crewModel, new LocalUserModel()));
            var fleetDb = new LocalFleetDatabase(backend);
            var facilityBackend = new LocalFacilityBackend(
                backend, new LocalFacilityDatabase(backend, itemDb, crewDb, fleetDb),
                eventBus, cms, itemModel, facilityModel, trackBackend,
                crewModel, crewDb, rebuilder, fleetModel, fleetDb, new LocalItemWorld(itemModel, cms), new LocalFleetWorld(fleetModel, cms, rebuilder), new LocalFacilityWorld(rebuilder));

            // Load the facility model (stamps LoadedForSaveId for the mutation freshness guard)
            // WITHOUT running the batch settlement: these per-facility production tests seed a
            // producing facility then exercise ONE endpoint in isolation (the server analog of
            // calling that endpoint with no preceding facility/status), so the load must not settle
            // their seeded state. The batch-settlement-on-load behavior is covered by the dedicated
            // TestStatusBatch* cases via LoadAndPublishAsync.
            await facilityBackend.LoadAndPublishWithoutSettleAsync();
            return (eventBus, facilityBackend, itemModel, facilityModel);
        }

        // ─────────────────────────────────────────────────────────────────────────────────────
        // 선창 (cargo) fallback tests — a docked facility consume draws its itemstore shortfall
        // from the FirstFleet's cargo (the go ConsumeWithCargoFallback localbackend mirror). There is
        // no localbackend cargo-ACQUISITION path, so these seed a non-NULL fleets.cargo row directly and
        // dock the FirstFleet at the homestead port, then exercise each consume with the itemstore
        // short + cargo covering the rest.
        // ─────────────────────────────────────────────────────────────────────────────────────

        // Builds a backend graph whose injected LocalFleetModel is actually LOADED (via the real
        // LocalFleetBackend) so IsFirstFleetDockedAtHomestead sees the seeded docked fleet + its
        // cargo. Mirrors NewProductionBackend but ALSO loads the fleet model (the production helper
        // leaves it empty, which would read as "no fleet → not docked"). Items are loaded; the
        // facility model is loaded WITHOUT settle so a seeded facility is exercised in isolation.
        // Returns the bus + facility backend + the shared item + fleet models so a test can assert
        // post-consume state directly on the models (in addition to the raw DB).
        private static async UniTask<(NetworkEventBus, LocalFacilityBackend, LocalItemModel,
            LocalFleetModel)> NewCargoFallbackBackend(LocalBackendImpl backend)
        {
            var eventBus = new NetworkEventBus();
            var cms = new CmsProvider();
            var itemModel = new LocalItemModel();
            var facilityModel = new LocalFacilityModel();
            var fleetModel = new LocalFleetModel();
            var itemDb = new LocalItemDatabase(backend);
            var crewDb = new LocalCrewDatabase(backend);
            var crewModel = new LocalCrewModel();
            var fleetDb = new LocalFleetDatabase(backend);

            // Load the items + fleet models for the active save (the consume validates against the
            // items model; the docking gate reads the fleet model). A docked fleet is stationary,
            // so the AllOcean tilemap is never touched by ToWireDto's stationary short-circuit.
            var itemBackend = new LocalItemBackend(backend, eventBus, itemDb, itemModel);
            await itemBackend.LoadAndPublishAsync();

            var rebuilder = new LocalAssignmentRebuilder(
                backend, crewDb, crewModel, facilityModel, fleetModel, cms);
            var fleetBackend = new LocalFleetBackend(
                backend, fleetDb, eventBus,
                FleetTestTilemapSupport.AllOceanProvider(), new GameClock(),
                fleetModel, new LocalTrackModel(), crewModel, crewDb, rebuilder, cms, new LocalFleetWorld(fleetModel, cms, rebuilder), new LocalShipyardModel(), new LocalItemModel());
            await fleetBackend.LoadAndPublishAsync();

            var trackModel = new LocalTrackModel();
            var trackDb = new LocalTrackDatabase(backend, itemDb);
            var trackBackend = new LocalTrackBackend(
                backend, eventBus, trackDb, cms,
                trackModel, itemModel, facilityModel, new LocalItemWorld(itemModel, cms),
                new LocalTrackWorld(backend, trackDb, cms, trackModel, itemModel, facilityModel, fleetModel, crewModel, new LocalUserModel()));
            var facilityBackend = new LocalFacilityBackend(
                backend, new LocalFacilityDatabase(backend, itemDb, crewDb, fleetDb),
                eventBus, cms, itemModel, facilityModel, trackBackend,
                crewModel, crewDb, rebuilder, fleetModel, fleetDb, new LocalItemWorld(itemModel, cms), new LocalFleetWorld(fleetModel, cms, rebuilder), new LocalFacilityWorld(rebuilder));
            await facilityBackend.LoadAndPublishWithoutSettleAsync();
            return (eventBus, facilityBackend, itemModel, fleetModel);
        }

        // Docks the FirstFleet at the homestead port (CMS port No.1) and sets its cargo manifest.
        // The seeded New-Game fleet is placed at the CMS default position; this UPDATEs pos ==
        // target == the homestead port tile so IsFirstFleetDockedAtHomestead reads stationary AND
        // within the dock radius (the precise client FleetDockStatus formula). `cargoJson` is the
        // raw manifest string (quoted item_no, mirroring the server) or NULL for an empty hold.
        // There is exactly one fleet row per save, so the UPDATE keys on user_id only.
        private static void DockFleetWithCargo(
            SQLite.SQLiteConnection raw, long userId, ICmsProvider cms, string cargoJson)
        {
            CmsPortRow home = cms.GetPort(PortNoHomestead.Value.Value);
            if (home == null)
            {
                throw new Exception("CMS homestead port (No.1) row missing — cannot dock the fleet");
            }
            raw.Execute(
                "UPDATE fleets SET pos_x = ?, pos_y = ?, target_pos_x = ?, target_pos_y = ?, " +
                "move_start_unix_sec = NULL, cargo = ? WHERE user_id = ?",
                home.PosX, home.PosY, home.PosX, home.PosY, cargoJson, userId);
        }

        // Moves the FirstFleet far from the homestead port (NOT docked) and sets its cargo. Used by
        // the not-docked regression: the cargo exists but must NOT be counted, so the consume falls
        // back to itemstore-only and rejects. Pos == target keeps it stationary (so the rejection is
        // purely the distance gate, not the moving gate). The offset is well beyond the dock radius.
        private static void UndockFleetWithCargo(
            SQLite.SQLiteConnection raw, long userId, ICmsProvider cms, string cargoJson)
        {
            CmsPortRow home = cms.GetPort(PortNoHomestead.Value.Value);
            if (home == null)
            {
                throw new Exception("CMS homestead port (No.1) row missing");
            }
            int farX = home.PosX + 100;
            int farY = home.PosY + 100;
            raw.Execute(
                "UPDATE fleets SET pos_x = ?, pos_y = ?, target_pos_x = ?, target_pos_y = ?, " +
                "move_start_unix_sec = NULL, cargo = ? WHERE user_id = ?",
                farX, farY, farX, farY, cargoJson, userId);
        }

        // Reads the raw fleets.cargo JSON for the single fleet row (NULL → null). DrainAndReset
        // FIRST (a preceding consume ran a tx + BackupVerifiedAsync on the shared pool).
        private static async UniTask<string> ReadRawFleetCargo(long userId)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                List<CargoStrRow> rows = raw.Query<CargoStrRow>(
                    "SELECT cargo FROM fleets WHERE user_id = ?", userId);
                return rows.Count > 0 ? rows[0].Cargo : null;
            }
        }

        // Asserts the amount of `itemNo` carried in the raw fleets.cargo manifest (0 when absent or
        // the manifest is NULL). Parses the JSON with the same tolerant shape the model uses.
        private static async UniTask AssertRawCargoAmount(long userId, int itemNo, long expect)
        {
            string json = await ReadRawFleetCargo(userId);
            long actual = CargoAmountInJson(json, itemNo);
            if (actual != expect)
            {
                throw new Exception(
                    $"raw fleets.cargo item_no {itemNo} amount={actual}, want {expect} (json={json ?? "NULL"})");
            }
        }

        // Tiny tolerant parse of the cargo manifest for the test assertions — the manifest is a
        // small JSON array of {"item_no":"N","amount":M,"average_cost":C}; this sums the amounts for
        // the matching item_no. Uses the same CargoJson POCO the model parses with (quoted item_no
        // maps onto the int tolerantly). NULL/empty → 0.
        private static long CargoAmountInJson(string json, int itemNo)
        {
            if (string.IsNullOrEmpty(json) || json == "null" || json == "[]")
            {
                return 0;
            }
            List<CargoJson> parsed =
                Newtonsoft.Json.JsonConvert.DeserializeObject<List<CargoJson>>(json);
            if (parsed == null)
            {
                return 0;
            }
            long total = 0;
            foreach (CargoJson c in parsed)
            {
                if (c.ItemNo == itemNo)
                {
                    total += c.Amount;
                }
            }
            return total;
        }

        // Row POCO for the raw cargo-column read (sqlite-net maps the nullable TEXT column).
        private sealed class CargoStrRow
        {
            [SQLite.Column("cargo")]
            public string Cargo { get; set; }
        }

        // Builds a single-slot cargo manifest JSON for `itemNo` x `amount` (average_cost 0),
        // matching the server's quoted-item_no shape so the load round-trips it.
        private static string CargoJsonOf(int itemNo, long amount)
        {
            return $"[{{\"item_no\":\"{itemNo}\",\"amount\":{amount},\"average_cost\":0}}]";
        }

        // cargo fallback Buy (docked): seed Gold below the buy cost but cargo holding the rest, dock
        // the fleet, and Buy. Expect success; the itemstore is deducted only by its part (invPart),
        // the cargo by the shortfall, and the updated Fleet is published (ItemUnloadAllCargo — the
        // silent cargo refresh that does NOT blank the ship roster).
        private static async UniTask TestBuyCargoFallbackDocked()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            // BuyableNo costs BuyableGoldCost (100) Gold. Put 40 in the itemstore and 60 in cargo —
            // combined 100 covers exactly. invPart = 40, cargoPart = 60.
            const long goldInStore = 40L;
            const long goldInCargo = 60L;

            var cms = new CmsProvider();
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SetItemAmount(raw, userId, GoldItemNo, goldInStore);
                DockFleetWithCargo(raw, userId, cms, CargoJsonOf(GoldItemNo, goldInCargo));
            }

            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend, _, _) =
                await NewCargoFallbackBackend(backend);

            // Capture the silent cargo-refresh fleet publish (ItemUnloadAllCargo) the cargo draw
            // emits — it must carry the updated Fleet and must NOT blank ships.
            ItemUnloadAllCargo fleetRefresh = null;
            Action<ItemUnloadAllCargo> fleetHandler = e => fleetRefresh = e;
            eventBus.Subscribe(fleetHandler);
            NetworkResponse<FacilityBuy> resp;
            try
            {
                resp = await facilityBackend.BuyAsync((FacilityNo)BuyableNo);
            }
            finally
            {
                eventBus.Unsubscribe(fleetHandler);
            }

            if (!resp.IsSuccess)
            {
                throw new Exception($"docked cargo Buy IsSuccess=false, Code={CodeOfBuy(resp)}");
            }

            // The fleet publish must have fired with an updated Fleet (the silent refresh path).
            if (fleetRefresh == null || fleetRefresh.Fleet == null)
            {
                throw new Exception("docked cargo Buy did not publish the updated Fleet (ItemUnloadAllCargo)");
            }

            // Itemstore: Gold deducted by invPart (40) → 0. Cargo: deducted by cargoPart (60) → 0
            // (the slot drained, so the manifest marshals to NULL).
            await AssertRawItemAmount(userId, GoldItemNo, 0);
            await AssertRawCargoAmount(userId, GoldItemNo, 0);

            // The facility row was inserted (Buy succeeded).
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                long facCount = raw.ExecuteScalar<long>(
                    "SELECT COUNT(*) FROM facilities WHERE user_id = ? AND facility_no = ?",
                    userId, BuyableNo);
                if (facCount != 1)
                {
                    throw new Exception($"docked cargo Buy: facilities rows for No={BuyableNo} = {facCount}, want 1");
                }
            }
        }

        // cargo fallback Buy NOT docked: same seeds (Gold 40 in store, 60 in cargo) but the fleet is
        // far from the homestead → cargo is NOT counted → 40 < 100 → InsufficientItem. The itemstore
        // and the cargo are both unchanged (the reject persists nothing). This is the regression
        // guard: not-docked behaves exactly like the itemstore-only path.
        private static async UniTask TestBuyCargoFallbackNotDockedRejects()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long goldInStore = 40L;
            const long goldInCargo = 60L;

            var cms = new CmsProvider();
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SetItemAmount(raw, userId, GoldItemNo, goldInStore);
                UndockFleetWithCargo(raw, userId, cms, CargoJsonOf(GoldItemNo, goldInCargo));
            }

            (_, LocalFacilityBackend facilityBackend, _, _) =
                await NewCargoFallbackBackend(backend);

            NetworkResponse<FacilityBuy> resp = await facilityBackend.BuyAsync((FacilityNo)BuyableNo);

            if (resp.IsSuccess)
            {
                throw new Exception("not-docked cargo Buy unexpectedly succeeded (cargo must not be counted)");
            }
            if (CodeOfBuy(resp) != EErrorCode.InsufficientItem)
            {
                throw new Exception($"not-docked cargo Buy Code={CodeOfBuy(resp)}, want InsufficientItem");
            }

            // Nothing consumed: Gold still 40, cargo still 60, no facility row inserted.
            await AssertRawItemAmount(userId, GoldItemNo, goldInStore);
            await AssertRawCargoAmount(userId, GoldItemNo, goldInCargo);
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                long facCount = raw.ExecuteScalar<long>(
                    "SELECT COUNT(*) FROM facilities WHERE user_id = ? AND facility_no = ?",
                    userId, BuyableNo);
                if (facCount != 0)
                {
                    throw new Exception($"not-docked cargo Buy: facilities rows for No={BuyableNo} = {facCount}, want 0");
                }
            }
        }

        // cargo fallback addProducedCount (docked): a producing mill needs Wheat, but ALL the Wheat
        // is in cargo (itemstore has none). Docked → the affordability counts cargo → produced ≥ 1,
        // the itemstore is untouched, the cargo is decremented. Proves the affordability is
        // cargo-aware (else materialCount would be 0 and the call would reject InsufficientItem).
        private static async UniTask TestAddProducedCountCargoFallbackDocked()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long millId = 820L;
            const int elapsed = 3;          // 3 cycles elapsed (time is not the limiter).
            const long wheatInCargo = 3L;   // exactly 3 cycles' worth, all in cargo.

            var cms = new CmsProvider();
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, millId, MaterialFacilityNo, state: 1,
                    posX: 2, posY: 2, producedCount: 0, productionNo: MaterialRecipeNo);
                SeedCrewAssignedToFacility(raw, userId, FacilityCrewNo, millId);
                long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                raw.Execute(
                    "UPDATE facilities SET producing_start_unix_sec = ? WHERE user_id = ? AND facility_id = ?",
                    nowSec - (long)elapsed * MaterialRecipeDurationSec, userId, millId);
                // NO wheat in the itemstore — it lives entirely in cargo.
                DockFleetWithCargo(raw, userId, cms, CargoJsonOf(MaterialRecipeMaterialNo, wheatInCargo));
            }

            (_, LocalFacilityBackend facilityBackend, _, _) =
                await NewCargoFallbackBackend(backend);

            NetworkResponse<FacilityAddProducedCount> resp =
                await facilityBackend.AddProducedCountAsync((FacilityId)(ulong)millId);

            if (!resp.IsSuccess)
            {
                throw new Exception(
                    $"docked cargo addProducedCount IsSuccess=false, Code=" +
                    $"{(resp.ErrorData?.Info != null ? resp.ErrorData.Info.Code : EErrorCode.NoError)} " +
                    "(affordability must count docked cargo)");
            }

            // produced == 3 (min(timeCount 3, materialCount 3 from cargo)). Wheat cargo drained to 0;
            // the itemstore Wheat row was never created (no itemstore consumption).
            AssertRawProducedCount(userId, millId, elapsed);
            await AssertRawCargoAmount(userId, MaterialRecipeMaterialNo, 0);
            await AssertRawItemAmount(userId, MaterialRecipeMaterialNo, 0);
        }

        // cargo fallback settle two-facility / one cargo slot (the consumedCargo double-spend guard,
        // the localbackend mirror of the go server settle's consumedCargo accounting): itemstore has NO wheat,
        // cargo holds 10 wheat, two mills (lower id A + higher id B) each backdated ≥10 cycles. On
        // LoadAndPublishAsync the batch settle runs: A draws its full 10 from cargo, then B sees the
        // cargo NET of A's draw (consumedCargo) = 0 → B settles nothing. Total cargo consumed = 10
        // (the slot empties), NOT 20 (which a missing consumedCargo would double-spend). Proves the
        // second facility sees the reduced cargo.
        private static async UniTask TestStatusBatchCargoNoDoubleSpend()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const long millLowId = 830L;
            const long millHighId = 831L;
            const int elapsed = 10;
            const long wheatInCargo = 10L; // one shared cargo pool, enough for ONE mill only.

            var cms = new CmsProvider();
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, millLowId, MaterialFacilityNo, state: 1,
                    posX: 2, posY: 2, producedCount: 0, productionNo: MaterialRecipeNo);
                SeedFacilityFull(raw, userId, millHighId, MaterialFacilityNo, state: 1,
                    posX: 3, posY: 3, producedCount: 0, productionNo: MaterialRecipeNo);
                SeedCrewAssignedToFacility(raw, userId, FacilityCrewNo, millLowId);
                SeedCrewAssignedToFacility(raw, userId, FacilityCrewNo2, millHighId);
                long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                long backdated = nowSec - (long)elapsed * MaterialRecipeDurationSec;
                raw.Execute(
                    "UPDATE facilities SET producing_start_unix_sec = ? WHERE user_id = ? AND facility_id = ?",
                    backdated, userId, millLowId);
                raw.Execute(
                    "UPDATE facilities SET producing_start_unix_sec = ? WHERE user_id = ? AND facility_id = ?",
                    backdated, userId, millHighId);
                // NO itemstore wheat — the whole pool is in cargo.
                DockFleetWithCargo(raw, userId, cms, CargoJsonOf(MaterialRecipeMaterialNo, wheatInCargo));
            }

            // LoadAndPublishAsync RUNS the batch settle (NewCargoFallbackBackend loads WITHOUT
            // settle, so call the settling load here on a backend whose fleet model is loaded).
            (NetworkEventBus eventBus, LocalFacilityBackend facilityBackend, _, _) =
                await NewSettlingCargoBackend(backend);

            ItemUnloadAllCargo fleetRefresh = null;
            Action<ItemUnloadAllCargo> fleetHandler = e => fleetRefresh = e;
            eventBus.Subscribe(fleetHandler);
            try
            {
                await facilityBackend.LoadAndPublishAsync();
            }
            finally
            {
                eventBus.Unsubscribe(fleetHandler);
            }

            // A (lower id) produced 10 from cargo; B (higher id) starved → produced 0. No double-spend.
            AssertRawProducedCount(userId, millLowId, elapsed);
            AssertRawProducedCount(userId, millHighId, 0);
            // Cargo wheat consumed = exactly 10 (the slot empties), proving B saw consumedCargo.
            await AssertRawCargoAmount(userId, MaterialRecipeMaterialNo, 0);
            // No itemstore wheat row was ever created (the draw was cargo-only).
            await AssertRawItemAmount(userId, MaterialRecipeMaterialNo, 0);
            // The settle published the updated Fleet (cargo emptied).
            if (fleetRefresh == null || fleetRefresh.Fleet == null)
            {
                throw new Exception("cargo settle did not publish the updated Fleet (ItemUnloadAllCargo)");
            }
        }

        // Like NewSettlingBackend, but with the fleet model LOADED so the settle's docking gate
        // sees the seeded docked fleet (NewSettlingBackend leaves the fleet model empty → never
        // docked). Loads items + fleet, returns the bus + facility backend + item + fleet models.
        private static async UniTask<(NetworkEventBus, LocalFacilityBackend, LocalItemModel,
            LocalFleetModel)> NewSettlingCargoBackend(LocalBackendImpl backend)
        {
            var eventBus = new NetworkEventBus();
            var cms = new CmsProvider();
            var itemModel = new LocalItemModel();
            var facilityModel = new LocalFacilityModel();
            var fleetModel = new LocalFleetModel();
            var itemDb = new LocalItemDatabase(backend);
            var crewDb = new LocalCrewDatabase(backend);
            var crewModel = new LocalCrewModel();
            var fleetDb = new LocalFleetDatabase(backend);

            var itemBackend = new LocalItemBackend(backend, eventBus, itemDb, itemModel);
            await itemBackend.LoadAndPublishAsync();

            var rebuilder = new LocalAssignmentRebuilder(
                backend, crewDb, crewModel, facilityModel, fleetModel, cms);
            var fleetBackend = new LocalFleetBackend(
                backend, fleetDb, eventBus,
                FleetTestTilemapSupport.AllOceanProvider(), new GameClock(),
                fleetModel, new LocalTrackModel(), crewModel, crewDb, rebuilder, cms, new LocalFleetWorld(fleetModel, cms, rebuilder), new LocalShipyardModel(), new LocalItemModel());
            await fleetBackend.LoadAndPublishAsync();

            var trackModel = new LocalTrackModel();
            var trackDb = new LocalTrackDatabase(backend, itemDb);
            var trackBackend = new LocalTrackBackend(
                backend, eventBus, trackDb, cms,
                trackModel, itemModel, facilityModel, new LocalItemWorld(itemModel, cms),
                new LocalTrackWorld(backend, trackDb, cms, trackModel, itemModel, facilityModel, fleetModel, crewModel, new LocalUserModel()));
            var facilityBackend = new LocalFacilityBackend(
                backend, new LocalFacilityDatabase(backend, itemDb, crewDb, fleetDb),
                eventBus, cms, itemModel, facilityModel, trackBackend,
                crewModel, crewDb, rebuilder, fleetModel, fleetDb, new LocalItemWorld(itemModel, cms), new LocalFleetWorld(fleetModel, cms, rebuilder), new LocalFacilityWorld(rebuilder));
            return (eventBus, facilityBackend, itemModel, fleetModel);
        }

        // Seeds a Placed producing facility (recipe set, crew assigned, clock backdated
        // elapsedCycles*durationSec) AND a single material stack of `materialStart`. Used by the
        // material-sufficient / material-limited addProducedCount cases.
        private static async UniTask SeedProducingFacilityWithMaterial(
            LocalBackendImpl backend, long userId, long facilityId, int facilityNo,
            int productionNo, int materialNo, long materialStart, int elapsedCycles, int durationSec)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, facilityId, facilityNo, state: 1,
                    posX: 2, posY: 2, producedCount: 0, productionNo: productionNo);
                raw.Execute(
                    "UPDATE crews SET assigned_id = ?, ship_cabin_idx = 0 " +
                    "WHERE user_id = ? AND crew_no = ?",
                    facilityId, userId, FacilityCrewNo);
                long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                raw.Execute(
                    "UPDATE facilities SET producing_start_unix_sec = ? " +
                    "WHERE user_id = ? AND facility_id = ?",
                    nowSec - (long)elapsedCycles * durationSec, userId, facilityId);
                SeedGoodsItem(raw, userId, materialNo, materialStart);
            }
        }

        // Seeds a Placed producing facility (material-free recipe, crew assigned, clock backdated
        // elapsedCycles*durationSec). Used by the empty-materials addProducedCount case.
        private static async UniTask SeedProducingFacilityNoMaterial(
            LocalBackendImpl backend, long userId, long facilityId, int facilityNo,
            int productionNo, int elapsedCycles, int durationSec)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SeedFacilityFull(raw, userId, facilityId, facilityNo, state: 1,
                    posX: 2, posY: 2, producedCount: 0, productionNo: productionNo);
                raw.Execute(
                    "UPDATE crews SET assigned_id = ?, ship_cabin_idx = 0 " +
                    "WHERE user_id = ? AND crew_no = ?",
                    facilityId, userId, FacilityCrewNo);
                long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                raw.Execute(
                    "UPDATE facilities SET producing_start_unix_sec = ? " +
                    "WHERE user_id = ? AND facility_id = ?",
                    nowSec - (long)elapsedCycles * durationSec, userId, facilityId);
            }
        }

        // Inserts a Placed Storage facility (FacilityNo 30) at the given level so its
        // PlacedStorageCapacity is non-zero (the CMS StorageLevel row's Capacity). opt MUST be
        // {"level":N} or the capacity parses to 0. The getProducedItems success cases need a
        // placed storage so the Goods product grant fits.
        private static void SeedStorageFacility(
            SQLite.SQLiteConnection raw, long userId, long facilityId, int level, int posX, int posY)
        {
            raw.Execute(
                "INSERT INTO facilities (user_id, facility_id, facility_no, state, pos_x, " +
                "pos_y, production_no, produced_count, producing_start_unix_sec, opt) " +
                "VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)",
                userId, facilityId, StorageFacilityNo, 1, posX, posY,
                0, 0, null, $"{{\"level\":{level}}}");
        }

        // Inserts a fresh stack item row (item_id minted MAX+1 per save) of a Goods item_no at the
        // given amount. New Game does NOT seed production materials/products (only Gold + crew
        // items), so the production tests INSERT them here rather than SetItemAmount (which
        // requires a pre-existing row). One row per item_no (the stack-fold invariant).
        private static void SeedGoodsItem(
            SQLite.SQLiteConnection raw, long userId, int itemNo, long amount)
        {
            long itemId = raw.ExecuteScalar<long>(
                "SELECT IFNULL(MAX(item_id), 0) + 1 FROM items WHERE user_id = ?", userId);
            raw.Execute(
                "INSERT INTO items (user_id, item_id, item_no, amount, lv, opt) " +
                "VALUES (?, ?, ?, ?, 0, '{}')",
                userId, itemId, itemNo, amount);
        }

        // --- Production raw-DB assertion helpers (each DrainAndResetPoolAsync FIRST — a preceding
        // mutation ran a tx + BackupVerifiedAsync on the shared pool, and a bare OpenRaw mid-write
        // crashes the editor) ---

        private static void AssertRawProductionNo(long userId, long facilityId, int expect)
        {
            int actual;
            using (var raw = OpenRaw())
            {
                actual = raw.ExecuteScalar<int>(
                    "SELECT production_no FROM facilities WHERE user_id = ? AND facility_id = ?",
                    userId, facilityId);
            }
            if (actual != expect)
            {
                throw new Exception(
                    $"raw production_no={actual}, want {expect} (facility {facilityId})");
            }
        }

        private static void AssertRawProducedCount(long userId, long facilityId, int expect)
        {
            int actual;
            using (var raw = OpenRaw())
            {
                actual = raw.ExecuteScalar<int>(
                    "SELECT produced_count FROM facilities WHERE user_id = ? AND facility_id = ?",
                    userId, facilityId);
            }
            if (actual != expect)
            {
                throw new Exception(
                    $"raw produced_count={actual}, want {expect} (facility {facilityId})");
            }
        }

        // Asserts producing_start_unix_sec IS NULL (a crewless/idle facility, or a material-limited stop).
        private static void AssertRawProducingStartNull(long userId, long facilityId)
        {
            int nonNullCount;
            using (var raw = OpenRaw())
            {
                nonNullCount = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM facilities WHERE user_id = ? AND facility_id = ? " +
                    "AND producing_start_unix_sec IS NOT NULL",
                    userId, facilityId);
            }
            if (nonNullCount != 0)
            {
                throw new Exception(
                    $"raw producing_start_unix_sec is NOT NULL, want NULL (facility {facilityId})");
            }
        }

        // Asserts producing_start_unix_sec IS NOT NULL (a crewed, ticking facility).
        private static void AssertRawProducingStartNotNull(long userId, long facilityId)
        {
            int nonNullCount;
            using (var raw = OpenRaw())
            {
                nonNullCount = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM facilities WHERE user_id = ? AND facility_id = ? " +
                    "AND producing_start_unix_sec IS NOT NULL",
                    userId, facilityId);
            }
            if (nonNullCount != 1)
            {
                throw new Exception(
                    $"raw producing_start_unix_sec IS NULL, want NOT NULL (facility {facilityId})");
            }
        }

        // Reads the raw producing_start_unix_sec (a non-null clock is expected; the caller seeds one).
        // Returns the unix-seconds value so a test can capture it pre-mutation and assert the
        // stop model PRESERVES it verbatim.
        private static long ReadRawProducingStart(long userId, long facilityId)
        {
            using (var raw = OpenRaw())
            {
                return raw.ExecuteScalar<long>(
                    "SELECT producing_start_unix_sec FROM facilities WHERE user_id = ? AND facility_id = ?",
                    userId, facilityId);
            }
        }

        // Asserts producing_start_unix_sec equals the expected unix-seconds value (the stop model's
        // PRESERVE assertion — the clock is neither advanced nor nulled).
        private static void AssertRawProducingStart(long userId, long facilityId, long expect)
        {
            long actual = ReadRawProducingStart(userId, facilityId);
            if (actual != expect)
            {
                throw new Exception(
                    $"raw producing_start_unix_sec={actual}, want {expect} (facility {facilityId})");
            }
        }

        // Asserts a crew's crews.assigned_id equals the expected value (0 = unassigned). Used by
        // the stop-model material-limited / unassign cases to verify the crew row was (or was not)
        // cleared. DrainAndResetPoolAsync is NOT done here — callers run it via the surrounding
        // assertion flow; OpenRaw after a committed mutation is safe once the pool is drained.
        private static void AssertRawCrewAssignedId(long userId, int crewNo, long expect)
        {
            long actual;
            using (var raw = OpenRaw())
            {
                actual = raw.ExecuteScalar<long>(
                    "SELECT assigned_id FROM crews WHERE user_id = ? AND crew_no = ?",
                    userId, crewNo);
            }
            if (actual != expect)
            {
                throw new Exception(
                    $"raw crew {crewNo} assigned_id={actual}, want {expect}");
            }
        }

        // The core invariant on the RAW DB row (the produced_production_no model): a facility
        // must NEVER hold produced_production_no==0 while produced_count>0 — the accumulated
        // output must always be attributable to a recipe so getProducedItems can grant it.
        // (production_no MAY be 0 while produced_count>0 — that is exactly the material-exhaust /
        // unassign STOP, where the active recipe stopped but the sticky produced_production_no
        // still owns the output.) Asserted after every mutating step.
        private static void AssertCoreInvariantRaw(long userId, long facilityId)
        {
            int producedProductionNo;
            int producedCount;
            using (var raw = OpenRaw())
            {
                producedProductionNo = raw.ExecuteScalar<int>(
                    "SELECT produced_production_no FROM facilities " +
                    "WHERE user_id = ? AND facility_id = ?",
                    userId, facilityId);
                producedCount = raw.ExecuteScalar<int>(
                    "SELECT produced_count FROM facilities WHERE user_id = ? AND facility_id = ?",
                    userId, facilityId);
            }
            if (producedProductionNo == 0 && producedCount > 0)
            {
                throw new Exception(
                    $"CORE-INV VIOLATED (raw): produced_production_no==0 while " +
                    $"produced_count={producedCount} (facility {facilityId})");
            }
        }

        // Reads + asserts the raw produced_production_no (the sticky produced-output recipe).
        private static void AssertRawProducedProductionNo(long userId, long facilityId, int expect)
        {
            int actual;
            using (var raw = OpenRaw())
            {
                actual = raw.ExecuteScalar<int>(
                    "SELECT produced_production_no FROM facilities " +
                    "WHERE user_id = ? AND facility_id = ?",
                    userId, facilityId);
            }
            if (actual != expect)
            {
                throw new Exception(
                    $"raw produced_production_no={actual}, want {expect} (facility {facilityId})");
            }
        }

        // Asserts a Goods item stack row exists at the exact amount (DrainAndResetPoolAsync FIRST).
        private static async UniTask AssertRawItemAmount(long userId, int itemNo, long expect)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            long actual;
            int rowCount;
            using (var raw = OpenRaw())
            {
                rowCount = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM items WHERE user_id = ? AND item_no = ?", userId, itemNo);
                actual = rowCount > 0
                    ? raw.ExecuteScalar<long>(
                        "SELECT amount FROM items WHERE user_id = ? AND item_no = ?", userId, itemNo)
                    : 0L;
            }
            if (expect == 0)
            {
                // A consumed-to-zero stack may either keep a 0-amount row or be absent — both OK.
                if (rowCount > 0 && actual != 0)
                {
                    throw new Exception(
                        $"raw item_no {itemNo} amount={actual}, want 0 (consumed to empty)");
                }
                return;
            }
            if (rowCount != 1 || actual != expect)
            {
                throw new Exception(
                    $"raw item_no {itemNo} amount={actual} (rows={rowCount}), want {expect}");
            }
        }

        // Asserts NO stack row exists for the item_no (used by the storage-overflow reject — the
        // grant must not have inserted the product row). DrainAndResetPoolAsync FIRST.
        private static async UniTask AssertRawItemMissing(long userId, int itemNo)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            int rowCount;
            using (var raw = OpenRaw())
            {
                rowCount = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM items WHERE user_id = ? AND item_no = ?", userId, itemNo);
            }
            if (rowCount != 0)
            {
                throw new Exception(
                    $"raw item_no {itemNo} row count={rowCount}, want 0 (reject must not grant)");
            }
        }

        // Shared reject assertion: the response must have failed with the expected code.
        private static void AssertRejected(
            bool isSuccess, EErrorCode actual, EErrorCode expect, string what)
        {
            if (isSuccess)
            {
                throw new Exception($"{what} IsSuccess=true (want false)");
            }
            if (actual != expect)
            {
                throw new Exception($"{what} Code={actual}, want {expect}");
            }
        }

        // Typed reject-code extractors for the production L2C payloads (mirror CodeOf/CodeOfBuy).
        private static EErrorCode CodeOfChangeProduction(NetworkResponse<FacilityChangeProduction> r)
            => (r.ErrorData?.Info != null) ? r.ErrorData.Info.Code : EErrorCode.NoError;

        private static EErrorCode CodeOfAddProduced(NetworkResponse<FacilityAddProducedCount> r)
            => (r.ErrorData?.Info != null) ? r.ErrorData.Info.Code : EErrorCode.NoError;

        private static EErrorCode CodeOfGetProduced(NetworkResponse<FacilityGetProducedItems> r)
            => (r.ErrorData?.Info != null) ? r.ErrorData.Info.Code : EErrorCode.NoError;

        private static EErrorCode CodeOfGetAllProduced(NetworkResponse<FacilityGetAllProducedItems> r)
            => (r.ErrorData?.Info != null) ? r.ErrorData.Info.Code : EErrorCode.NoError;

        // Asserts the harvest-all response's ItemDiff carries `expect` for the given product item_no.
        // The ItemDiff is the DELTA harvested by THIS action (so the reward popup shows "+N"), NOT
        // the post-state stack total — the ResponseDelta case seeds a prior stack to make the two
        // differ, the others run on a fresh bot (prior 0 → delta == post-state). Fails if the
        // product is absent (a granted product MUST appear in the diff).
        private static void AssertResponseItemDiffAmount(
            FacilityGetAllProducedItems data, int productNo, long expect, string what)
        {
            if (data == null || data.ItemDiff == null)
            {
                throw new Exception($"{what}: response ItemDiff is null");
            }
            long amount = 0;
            bool found = false;
            foreach (Item it in data.ItemDiff)
            {
                if ((int)it.No == productNo)
                {
                    found = true;
                    amount += (long)it.Amount;
                }
            }
            if (!found)
            {
                throw new Exception(
                    $"{what}: product {productNo} missing from response ItemDiff");
            }
            if (amount != expect)
            {
                throw new Exception(
                    $"{what}: response ItemDiff amount={amount}, want {expect} (DELTA, not post-state)");
            }
        }

        private static EErrorCode CodeOfAssign(NetworkResponse<FacilityAssignCrew> r)
            => (r.ErrorData?.Info != null) ? r.ErrorData.Info.Code : EErrorCode.NoError;

        private static EErrorCode CodeOfCheatProducing(NetworkResponse<CheatFacilityProducingStart> r)
            => (r.ErrorData?.Info != null) ? r.ErrorData.Info.Code : EErrorCode.NoError;

        // Constructs a real LocalSaveDatabase (the Save domain's DB half) over the test
        // LocalBackend, wired with the 5 domain DBs its New-Game seed composite needs — the
        // same nested graph VContainer builds in production. Routed through one helper so the
        // nested construction is not copy-pasted at every LocalSaveBackend test site.
        private static LocalSaveDatabase NewSaveDb(LocalBackendImpl backend)
        {
            var crewDb = new LocalCrewDatabase(backend); // satisfies the new assignCrew ctor deps
            var fleetDb = new LocalFleetDatabase(backend);
            return new LocalSaveDatabase(
                backend,
                new LocalItemDatabase(backend),
                new LocalFacilityDatabase(backend, new LocalItemDatabase(backend), crewDb, fleetDb),
                fleetDb,
                new LocalMailDatabase(backend, new LocalItemDatabase(backend)));
        }

    }
}
#endif
