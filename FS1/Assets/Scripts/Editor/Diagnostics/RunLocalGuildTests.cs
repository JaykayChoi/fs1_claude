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
// (FS1.Backend.Local.LocalBackend); alias the type to use it unambiguously (the established
// runner idiom shared with RunLocalTradeTests).
using LocalBackendImpl = FS1.Backend.Local.LocalBackend;

namespace FS1.Editor.Diagnostics
{
    // Guild (길드) localbackend tests — functional coverage for LocalGuildBackend, the localbackend
    // authority for the guild CRUD lifecycle + emblem + the shared storage vault (the localbackend
    // twin of the go server's route/guild handlers). It validates against its in-memory Secure*
    // LocalGuildModel, persists to SQLite in ONE tx, then publishes the SAME L2C event types the go
    // server returns.
    //
    // Two independent surfaces are exercised:
    //   1. The SINGLE-PLAYER runtime sanity of LocalGuildBackend end-to-end (create -> self master;
    //      leave/disband REAL; set-emblem REAL; storage deposit/withdraw with the fleet-docked gate +
    //      stackable guard + capacity; join/approve/reject/kick/search -> no-op success empty payload).
    //      The backend + its shared models are built DIRECTLY (not via VContainer), mirroring
    //      RunLocalTradeTests.BuildTradeBackend (item model loaded + stamped; fleet model loaded via a
    //      real LocalFleetBackend + docked at the homestead; the guild world/model/database wired).
    //   2. The go <-> localbackend PARITY fixture (TestGuildParityFixture): the SAME committed file
    //      go's wguild.TestGuildParityFixture reads (go/lobbyd/genv/testdata/guild_validation_parity.json)
    //      is driven through the REAL LocalGuildWorld over a fixture-built CmsProviderStub subclass, so
    //      both runtimes reproduce every expect* column from the synthetic GuildLevel/GuildEmblem inputs.
    //
    // DB-runner discipline (EDITOR_TESTING.md): run this runner ONE AT A TIME (never chained with
    // another DB-backed runner in a single exec) — the shared SQLiteAsyncConnection pool makes a
    // concurrent reset a native use-after-free. A DEDICATED TestSteamId keeps its DB file distinct.
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run LocalGuild Tests".
    public static class RunLocalGuildTests
    {
        // Distinct from every other runner's TestSteamId so the runners never share a DB file.
        // (RunLocalTradeTests uses 7531086420975310; RunLocalCargoTests 8642097531086420.)
        private const ulong TestSteamId = 6420975310864209UL;
        private const string ResultKey = "FS1.Test.RunLocalGuildTests.Result";

        // The gold currency item_no (ItemNoGold.Value == 1) — the create-cost debit stack.
        private static readonly int GoldItemNo = (int)ItemNoGold.Value;

        // A comfortable gold float so GuildCreateCost (1000) never blocks a create under test.
        private const long StartGold = 5000;

        // Resolved at runtime in RunAllTestsAsync: a STACKABLE goods item (not Money, not unique) the
        // storage deposit/withdraw happy paths move, and how much to move.
        private static int stackableItemNo;
        private const long DepositAmount = 5;
        private const long WarehouseStock = 100;

        // Resolved at runtime: a Storage-type facility no. BuildGuildBackend seeds ONE placed instance
        // of it into the facility model so PlacedStorageCapacity is non-zero — the withdraw grant now
        // gates on receiving-inventory capacity (LocalStorageGuard, the go withdraw's ValidateDiff
        // mirror), so a 0-capacity model would spuriously reject the withdraw-happy path. Mirrors the
        // go withdraw test's dockedBotWithStorage (which buys + places a level-1 storage).
        private static int storageFacilityNo;

        // A valid emblem the set-emblem happy path selects (No.2 exists in the real GuildEmblem CMS).
        private const int ValidEmblemNo = 2;

        [MenuItem("FS1/Test/Run LocalGuild Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== LocalGuild 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            // CMS is needed by LocalGuildWorld (CalcLevel/caps) + the stackable-item resolution + the
            // emblem existence check.
            CmsManager.Initialize();
            if (!ResolveStackableItem())
            {
                Debug.LogError("✗ no stackable goods item in CMS — cannot run guild storage tests");
                PlayerPrefs.SetString(ResultKey, "0 passed, 1 failed");
                PlayerPrefs.Save();
                return;
            }
            if (!ResolveStorageFacility())
            {
                Debug.LogError("✗ no Storage-type facility in CMS — cannot run guild storage tests");
                PlayerPrefs.SetString(ResultKey, "0 passed, 1 failed");
                PlayerPrefs.Save();
                return;
            }

            PlayerPrefs.DeleteKey(ResultKey);
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            // --- CRUD lifecycle ---
            await Run("(1) create happy: self is the sole Master of a new 1-member guild; gold -= cost",
                TestCreateHappy, v => passed += v, e => failed += e);
            await Run("(2) create reject: already in a guild -> GuildAlreadyJoinedAnotherGuild",
                TestCreateAlreadyJoined, v => passed += v, e => failed += e);
            await Run("(3) leave reject: the sole master cannot leave -> GuildMasterCannotLeave",
                TestLeaveMasterCannotLeave, v => passed += v, e => failed += e);
            await Run("(4) disband happy: the solo master disbands -> REAL, MyGuildId cleared",
                TestDisbandSolo, v => passed += v, e => failed += e);

            // --- Emblem (ungated) ---
            await Run("(5) set-emblem happy: any existing emblem is selectable -> Guild.EmblemNo updated",
                TestSetEmblemHappy, v => passed += v, e => failed += e);
            await Run("(6) set-emblem reject: a non-existent emblem_no -> GuildEmblemNotFound",
                TestSetEmblemNotFound, v => passed += v, e => failed += e);
            await Run("(7) set-emblem reject: not in a guild (not a manager) -> GuildNotManager",
                TestSetEmblemNotManager, v => passed += v, e => failed += e);

            // --- Storage (창고) ---
            await Run("(8) deposit happy (docked): vault gains N, warehouse loses N + negative ItemDiff",
                TestStorageDepositHappy, v => passed += v, e => failed += e);
            await Run("(9) deposit reject: first fleet NOT docked at homestead -> PortTooFar",
                TestStorageDepositUndocked, v => passed += v, e => failed += e);
            await Run("(10) deposit reject: a Money/unique item is not stackable -> GuildStorageItemNotStackable",
                TestStorageDepositNotStackable, v => passed += v, e => failed += e);
            await Run("(11) withdraw happy: vault loses N, warehouse gains N (ItemDiff)",
                TestStorageWithdrawHappy, v => passed += v, e => failed += e);
            await Run("(12) withdraw reject: more than the vault holds -> GuildStorageInsufficient",
                TestStorageWithdrawInsufficient, v => passed += v, e => failed += e);

            // --- Single-player no-op social ops (SF-3): success + empty payload, never InvalidState ---
            await Run("(13) social ops (join/approve/reject/kick/search) -> no-op success, empty payload",
                TestSocialNoOps, v => passed += v, e => failed += e);

            // --- go <-> localbackend parity fixture ---
            await Run("(14) LocalGuild_ParityFixture: CalcLevel/caps/emblem-existence match the shared go fixture",
                TestGuildParityFixture, v => passed += v, e => failed += e);

            string summary = $"=== LocalGuild 테스트 완료: {passed} passed, {failed} failed ===";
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
        // CRUD lifecycle
        // =====================================================================

        // (1) create happy: seed >= cost gold, then CreateGuildAsync ->
        //   - IsSuccess, Guild.MemberCount == 1, the sole member is the caller as Master,
        //   - MyGuildId set on the model, gold ItemDiff == -GuildCreateCost.
        private static async UniTask TestCreateHappy()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();
            SeedGold(userId, StartGold);

            GuildCtx ctx = await BuildGuildBackend(backend);
            NetworkResponse<GuildCreate> resp =
                await ctx.Guild.CreateGuildAsync("TestGuild", EGuildJoinPolicy.Auto, 1);
            if (!resp.IsSuccess)
            {
                throw new Exception($"create happy rejected, Code={ErrCode(resp)}");
            }
            if (resp.Data.Guild.MemberCount != 1 || resp.Data.Members == null || resp.Data.Members.Count != 1)
            {
                throw new Exception($"create: expected a 1-member guild, got MemberCount={resp.Data.Guild.MemberCount}");
            }
            GuildMember self = resp.Data.Members[0];
            if (self.Role != EGuildRole.Master || self.UserId != (UserId)(uint)userId)
            {
                throw new Exception($"create: self is not the Master (Role={self.Role}, UserId={self.UserId})");
            }
            if (resp.Data.Guild.MasterUserId != (UserId)(uint)userId)
            {
                throw new Exception($"create: Guild.MasterUserId={resp.Data.Guild.MasterUserId}, want {userId}");
            }
            if (ctx.GuildModel.MyGuildId == 0)
            {
                throw new Exception("create: MyGuildId still 0 after a REAL create");
            }
            long goldDiff = GoldDiff(resp.Data.ItemDiff);
            if (goldDiff != -GuildCreateCost.Value)
            {
                throw new Exception($"create: gold ItemDiff={goldDiff}, want {-GuildCreateCost.Value}");
            }
        }

        // (2) create reject: a second create while already in a guild -> GuildAlreadyJoinedAnotherGuild
        // (the already-joined gate is checked BEFORE affordability, so it fires even with the gold spent).
        private static async UniTask TestCreateAlreadyJoined()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();
            SeedGold(userId, StartGold);

            GuildCtx ctx = await BuildGuildBackend(backend);
            NetworkResponse<GuildCreate> first =
                await ctx.Guild.CreateGuildAsync("TestGuildA", EGuildJoinPolicy.Auto, 1);
            if (!first.IsSuccess)
            {
                throw new Exception($"create #1 rejected, Code={ErrCode(first)}");
            }
            NetworkResponse<GuildCreate> second =
                await ctx.Guild.CreateGuildAsync("TestGuildB", EGuildJoinPolicy.Auto, 1);
            if (second.IsSuccess || ErrCode(second) != EErrorCode.GuildAlreadyJoinedAnotherGuild)
            {
                throw new Exception($"create #2 Code={ErrCode(second)}, want GuildAlreadyJoinedAnotherGuild");
            }
        }

        // (3) leave reject: in single-player the sole member IS the master, so leave always rejects
        // GuildMasterCannotLeave (faithful to the go rule — the master disbands, never leaves).
        private static async UniTask TestLeaveMasterCannotLeave()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();
            SeedGold(userId, StartGold);

            GuildCtx ctx = await BuildGuildBackend(backend);
            await CreateOrThrow(ctx);
            NetworkResponse<GuildLeave> resp = await ctx.Guild.LeaveGuildAsync();
            if (resp.IsSuccess || ErrCode(resp) != EErrorCode.GuildMasterCannotLeave)
            {
                throw new Exception($"leave Code={ErrCode(resp)}, want GuildMasterCannotLeave");
            }
        }

        // (4) disband happy: the solo master disbands -> REAL success, the model's MyGuildId cleared.
        private static async UniTask TestDisbandSolo()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();
            SeedGold(userId, StartGold);

            GuildCtx ctx = await BuildGuildBackend(backend);
            await CreateOrThrow(ctx);
            NetworkResponse<GuildDisband> resp = await ctx.Guild.DisbandGuildAsync();
            if (!resp.IsSuccess)
            {
                throw new Exception($"disband rejected, Code={ErrCode(resp)}");
            }
            if (ctx.GuildModel.MyGuildId != 0)
            {
                throw new Exception($"disband: MyGuildId still {ctx.GuildModel.MyGuildId} after a REAL disband");
            }
        }

        // =====================================================================
        // Emblem (ungated)
        // =====================================================================

        // (5) set-emblem happy: any existing emblem is selectable regardless of guild level (UNGATED)
        // -> IsSuccess, the echoed Guild carries the new EmblemNo.
        private static async UniTask TestSetEmblemHappy()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();
            SeedGold(userId, StartGold);

            GuildCtx ctx = await BuildGuildBackend(backend);
            await CreateOrThrow(ctx);
            NetworkResponse<GuildSetEmblem> resp = await ctx.Guild.SetEmblemAsync(ValidEmblemNo);
            if (!resp.IsSuccess)
            {
                throw new Exception($"set-emblem happy rejected, Code={ErrCode(resp)}");
            }
            if (resp.Data.Guild.EmblemNo != ValidEmblemNo)
            {
                throw new Exception($"set-emblem: Guild.EmblemNo={resp.Data.Guild.EmblemNo}, want {ValidEmblemNo}");
            }
        }

        // (6) set-emblem reject: a non-existent emblem_no -> GuildEmblemNotFound.
        private static async UniTask TestSetEmblemNotFound()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();
            SeedGold(userId, StartGold);

            GuildCtx ctx = await BuildGuildBackend(backend);
            await CreateOrThrow(ctx);
            NetworkResponse<GuildSetEmblem> resp = await ctx.Guild.SetEmblemAsync(999999);
            if (resp.IsSuccess || ErrCode(resp) != EErrorCode.GuildEmblemNotFound)
            {
                throw new Exception($"set-emblem bad no Code={ErrCode(resp)}, want GuildEmblemNotFound");
            }
        }

        // (7) set-emblem reject: a caller not in a guild is not a manager -> GuildNotManager.
        private static async UniTask TestSetEmblemNotManager()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            GuildCtx ctx = await BuildGuildBackend(backend);
            NetworkResponse<GuildSetEmblem> resp = await ctx.Guild.SetEmblemAsync(ValidEmblemNo);
            if (resp.IsSuccess || ErrCode(resp) != EErrorCode.GuildNotManager)
            {
                throw new Exception($"set-emblem no-guild Code={ErrCode(resp)}, want GuildNotManager");
            }
        }

        // =====================================================================
        // Storage (창고)
        // =====================================================================

        // (8) deposit happy: docked at the homestead, deposit N of the stackable goods ->
        //   - IsSuccess, the vault holds N, the warehouse (items) lost N, a NEGATIVE ItemDiff.
        private static async UniTask TestStorageDepositHappy()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();
            SeedGold(userId, StartGold);
            SeedItem(userId, stackableItemNo, WarehouseStock);

            GuildCtx ctx = await BuildGuildBackend(backend, dock: true);
            await CreateOrThrow(ctx);
            NetworkResponse<GuildStorageDeposit> resp =
                await ctx.Guild.StorageDepositAsync(new ItemNo(stackableItemNo), DepositAmount);
            if (!resp.IsSuccess)
            {
                throw new Exception($"deposit happy rejected, Code={ErrCode(resp)}");
            }
            long vault = VaultAmount(resp.Data.Items, stackableItemNo);
            if (vault != DepositAmount)
            {
                throw new Exception($"deposit: vault holds {vault}, want {DepositAmount}");
            }
            long diff = ItemDiffAmount(resp.Data.ItemDiff, stackableItemNo);
            if (diff != -DepositAmount)
            {
                throw new Exception($"deposit: ItemDiff={diff}, want {-DepositAmount}");
            }
            long warehouse = await ItemAmountFromDb(userId, stackableItemNo);
            if (warehouse != WarehouseStock - DepositAmount)
            {
                throw new Exception($"deposit: warehouse={warehouse}, want {WarehouseStock - DepositAmount}");
            }
        }

        // (9) deposit reject: the first fleet is NOT docked at the homestead -> PortTooFar (the
        // physical vault-access gate), with nothing consumed.
        private static async UniTask TestStorageDepositUndocked()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();
            SeedGold(userId, StartGold);
            SeedItem(userId, stackableItemNo, WarehouseStock);

            GuildCtx ctx = await BuildGuildBackend(backend, dock: false);
            await CreateOrThrow(ctx);
            NetworkResponse<GuildStorageDeposit> resp =
                await ctx.Guild.StorageDepositAsync(new ItemNo(stackableItemNo), DepositAmount);
            if (resp.IsSuccess || ErrCode(resp) != EErrorCode.PortTooFar)
            {
                throw new Exception($"deposit undocked Code={ErrCode(resp)}, want PortTooFar");
            }
            long warehouse = await ItemAmountFromDb(userId, stackableItemNo);
            if (warehouse != WarehouseStock)
            {
                throw new Exception($"deposit undocked mutated the warehouse: {warehouse} != {WarehouseStock}");
            }
        }

        // (10) deposit reject: the Money (gold) stack is not stackable into the vault (guild_items has
        // item_no+amount only) -> GuildStorageItemNotStackable, with nothing consumed.
        private static async UniTask TestStorageDepositNotStackable()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();
            SeedGold(userId, StartGold);

            GuildCtx ctx = await BuildGuildBackend(backend, dock: true);
            await CreateOrThrow(ctx);
            NetworkResponse<GuildStorageDeposit> resp =
                await ctx.Guild.StorageDepositAsync(new ItemNo(GoldItemNo), 1);
            if (resp.IsSuccess || ErrCode(resp) != EErrorCode.GuildStorageItemNotStackable)
            {
                throw new Exception($"deposit money Code={ErrCode(resp)}, want GuildStorageItemNotStackable");
            }
        }

        // (11) withdraw happy: deposit N then withdraw M (< N) -> IsSuccess, the vault holds N-M, the
        // warehouse regained M (a positive grant ItemDiff).
        private static async UniTask TestStorageWithdrawHappy()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();
            SeedGold(userId, StartGold);
            SeedItem(userId, stackableItemNo, WarehouseStock);

            GuildCtx ctx = await BuildGuildBackend(backend, dock: true);
            await CreateOrThrow(ctx);
            NetworkResponse<GuildStorageDeposit> dep =
                await ctx.Guild.StorageDepositAsync(new ItemNo(stackableItemNo), DepositAmount);
            if (!dep.IsSuccess)
            {
                throw new Exception($"withdraw setup deposit rejected, Code={ErrCode(dep)}");
            }
            const long take = 3;
            NetworkResponse<GuildStorageWithdraw> resp =
                await ctx.Guild.StorageWithdrawAsync(new ItemNo(stackableItemNo), take);
            if (!resp.IsSuccess)
            {
                throw new Exception($"withdraw happy rejected, Code={ErrCode(resp)}");
            }
            long vault = VaultAmount(resp.Data.Items, stackableItemNo);
            if (vault != DepositAmount - take)
            {
                throw new Exception($"withdraw: vault holds {vault}, want {DepositAmount - take}");
            }
            long diff = ItemDiffAmount(resp.Data.ItemDiff, stackableItemNo);
            if (diff != take)
            {
                throw new Exception($"withdraw: ItemDiff={diff}, want {take}");
            }
        }

        // (12) withdraw reject: withdrawing more than the vault holds -> GuildStorageInsufficient.
        private static async UniTask TestStorageWithdrawInsufficient()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();
            SeedGold(userId, StartGold);
            SeedItem(userId, stackableItemNo, WarehouseStock);

            GuildCtx ctx = await BuildGuildBackend(backend, dock: true);
            await CreateOrThrow(ctx);
            NetworkResponse<GuildStorageDeposit> dep =
                await ctx.Guild.StorageDepositAsync(new ItemNo(stackableItemNo), DepositAmount);
            if (!dep.IsSuccess)
            {
                throw new Exception($"withdraw setup deposit rejected, Code={ErrCode(dep)}");
            }
            NetworkResponse<GuildStorageWithdraw> resp =
                await ctx.Guild.StorageWithdrawAsync(new ItemNo(stackableItemNo), DepositAmount + 100);
            if (resp.IsSuccess || ErrCode(resp) != EErrorCode.GuildStorageInsufficient)
            {
                throw new Exception($"withdraw over-held Code={ErrCode(resp)}, want GuildStorageInsufficient");
            }
        }

        // =====================================================================
        // Single-player no-op social ops (SF-3)
        // =====================================================================

        // (13) join/approve/reject/kick/search resolve success with an EMPTY payload (a single-player
        // world has no other players to join/approve/kick or a directory to search), never a reject.
        private static async UniTask TestSocialNoOps()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            GuildCtx ctx = await BuildGuildBackend(backend);
            var otherGuild = (GuildId)(ulong)999;
            var otherUser = (UserId)(uint)999;

            NetworkResponse<GuildJoin> join = await ctx.Guild.JoinGuildAsync(otherGuild, "");
            NetworkResponse<GuildApprove> approve = await ctx.Guild.ApproveApplicantAsync(otherGuild, otherUser);
            NetworkResponse<GuildReject> reject = await ctx.Guild.RejectApplicantAsync(otherGuild, otherUser);
            NetworkResponse<GuildKick> kick = await ctx.Guild.KickMemberAsync(otherUser);
            NetworkResponse<GuildSearch> search = await ctx.Guild.SearchGuildsAsync("anything");

            if (!join.IsSuccess || !approve.IsSuccess || !reject.IsSuccess || !kick.IsSuccess || !search.IsSuccess)
            {
                throw new Exception(
                    $"social no-op not all success (join={join.IsSuccess}, approve={approve.IsSuccess}, " +
                    $"reject={reject.IsSuccess}, kick={kick.IsSuccess}, search={search.IsSuccess})");
            }
            if (search.Data.Guilds == null || search.Data.Guilds.Count != 0)
            {
                throw new Exception("social no-op: search returned a non-empty result set");
            }
        }

        // =====================================================================
        // go <-> localbackend parity fixture
        // =====================================================================

        // (14) LocalGuild_ParityFixture: read the SHARED committed go fixture
        // (go/lobbyd/genv/testdata/guild_validation_parity.json) and drive its synthetic
        // GuildLevel/GuildEmblem tables through the REAL LocalGuildWorld over a fixture-built
        // CmsProviderStub subclass, asserting the exp->level, level->caps, and emblem-existence outputs
        // equal the fixture's hand-derived expect* columns. Reading the SAME file go's
        // wguild.TestGuildParityFixture reads is what proves go<->localbackend agreement.
        private static UniTask TestGuildParityFixture()
        {
            string path = ParityFixturePath();
            if (!System.IO.File.Exists(path))
            {
                throw new Exception($"guild parity fixture not found at repo-rel path: {path}");
            }
            string json = System.IO.File.ReadAllText(path);
            GuildParityFile file = Newtonsoft.Json.JsonConvert.DeserializeObject<GuildParityFile>(json);
            if (file?.levels == null || file.levelCases == null || file.emblemCases == null
                || file.levels.Count == 0)
            {
                throw new Exception("guild parity fixture deserialized empty/incomplete");
            }

            var fakeCms = new FakeGuildCmsProvider(file);
            var world = new LocalGuildWorld(fakeCms);

            foreach (GuildParityLevelCase tc in file.levelCases)
            {
                int gotLevel = world.CalcLevel(tc.exp);
                if (gotLevel != tc.expectLevel)
                {
                    throw new Exception($"parity {tc.name}: CalcLevel({tc.exp})={gotLevel}, want {tc.expectLevel}");
                }
                int gotMembers = world.MaxMembers(tc.expectLevel);
                if (gotMembers != tc.expectMaxMembers)
                {
                    throw new Exception($"parity {tc.name}: MaxMembers({tc.expectLevel})={gotMembers}, want {tc.expectMaxMembers}");
                }
                int gotVices = world.MaxVices(tc.expectLevel);
                if (gotVices != tc.expectMaxVices)
                {
                    throw new Exception($"parity {tc.name}: MaxVices({tc.expectLevel})={gotVices}, want {tc.expectMaxVices}");
                }
                int gotSlots = world.MaxStorageSlots(tc.expectLevel);
                if (gotSlots != tc.expectMaxStorageSlots)
                {
                    throw new Exception($"parity {tc.name}: MaxStorageSlots({tc.expectLevel})={gotSlots}, want {tc.expectMaxStorageSlots}");
                }
            }

            foreach (GuildParityEmblemCase tc in file.emblemCases)
            {
                // The SAME ICmsProvider.ContainsGuildEmblem check LocalGuildBackend.SetEmblemAsync uses.
                bool exists = fakeCms.ContainsGuildEmblem(tc.emblemNo);
                if (exists != tc.expectExists)
                {
                    throw new Exception($"parity {tc.name}: emblem {tc.emblemNo} exists={exists}, want {tc.expectExists}");
                }
            }
            return UniTask.CompletedTask;
        }

        // =====================================================================
        // Subject construction (DI-less, mirrors RunLocalTradeTests.BuildTradeBackend)
        // =====================================================================

        private sealed class GuildCtx
        {
            public LocalGuildBackend Guild;
            public NetworkEventBus Bus;
            public LocalItemModel ItemModel;
            public LocalFleetModel FleetModel;
            public LocalGuildModel GuildModel;
        }

        // Builds a LocalGuildBackend over a freshly loaded shared graph:
        //   - the item model is loaded from the DB and STAMPED with the active save (the guild
        //     create/deposit spend/consume against it),
        //   - the fleet model is loaded by a real LocalFleetBackend.LoadAndPublishAsync (stamps the
        //     save id + parses the seeded cargo); when `dock`, the FirstFleet is parked ON the
        //     homestead port marker so IsFirstFleetDockedAtHomestead passes; when !dock it is made
        //     MOVING (pos != target) so the storage fleet-gate rejects PortTooFar,
        //   - the guild world/model/database are wired and the backend constructed directly.
        private static async UniTask<GuildCtx> BuildGuildBackend(LocalBackendImpl backend, bool dock = true)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var bus = new NetworkEventBus();
            var cms = new CmsProvider();
            var itemDb = new LocalItemDatabase(backend);

            // Item model — load + stamp the active save (create spends gold; deposit consumes goods).
            var itemModel = new LocalItemModel();
            List<ItemRow> itemRows = await itemDb.GetActiveSaveItemRowsAsync();
            itemModel.LoadFrom(itemRows, backend.ActiveSaveId.GetValueOrDefault());

            // Fleet model — loaded (and stamped) by a real LocalFleetBackend so the freshness stamp is
            // set and IsFirstFleetDockedAtHomestead reads a real FirstFleet. NullTilemapProvider keeps a
            // moving-fleet seed from NPEing the load.
            var fleetModel = new LocalFleetModel();
            var crewDb = new LocalCrewDatabase(backend);
            var crewModel = new LocalCrewModel();
            // Facility model — seeded with ONE placed level-1 storage so PlacedStorageCapacity is
            // ample (level-1 = 1000 Goods). The withdraw grant gates on receiving-inventory capacity
            // (the go withdraw's ValidateDiff mirror); without a placed storage the capacity would be
            // 0 and the withdraw-happy path would spuriously reject. Mirrors the go withdraw test's
            // dockedBotWithStorage (buys + places a level-1 storage).
            var facilityModel = new LocalFacilityModel();
            facilityModel.LoadFrom(
                new List<FacilityRow>
                {
                    new FacilityRow
                    {
                        UserId = backend.ActiveSaveId.Value.Value,
                        FacilityId = 1,
                        FacilityNo = storageFacilityNo,
                        State = (int)EFacilityState.Placed,
                        Opt = "{\"level\":1}",
                    },
                },
                backend.ActiveSaveId.GetValueOrDefault());
            var rebuilder = new LocalAssignmentRebuilder(
                backend, crewDb, crewModel, facilityModel, fleetModel, cms);
            var fleetWorld = new LocalFleetWorld(fleetModel, cms, rebuilder);
            var fleetBackend = new LocalFleetBackend(
                backend, new LocalFleetDatabase(backend), bus,
                new NullTilemapProvider(), new GameClock(),
                fleetModel, new LocalTrackModel(), crewModel, crewDb, rebuilder, cms,
                fleetWorld, new LocalShipyardModel(), new LocalItemModel());

            // Dock / undock the FirstFleet BEFORE the model loads. Docked: park pos == target == the
            // homestead port marker (stationary + within dock radius). Undocked: push the target away and
            // stamp a move_start so the fleet reads MOVING (the strict stationary gate then fails).
            long saveUserId = backend.ActiveSaveId.Value.Value;
            if (dock)
            {
                CmsPortRow home = cms.GetPort(PortNoHomestead.Value);
                await backend.Db.RunInTransactionAsync(conn =>
                    conn.Execute(
                        "UPDATE fleets SET pos_x = ?, pos_y = ?, target_pos_x = ?, target_pos_y = ?, " +
                        "move_start_unix_sec = NULL WHERE user_id = ?",
                        home.PosX, home.PosY, home.PosX, home.PosY, saveUserId));
            }
            else
            {
                await backend.Db.RunInTransactionAsync(conn =>
                    conn.Execute(
                        "UPDATE fleets SET target_pos_x = pos_x + 5, move_start_unix_sec = 1700000000 " +
                        "WHERE user_id = ?",
                        saveUserId));
            }

            await fleetBackend.LoadAndPublishAsync();

            var guildModel = new LocalGuildModel();
            var guildWorld = new LocalGuildWorld(cms);
            var itemWorld = new LocalItemWorld(itemModel, cms);
            var guildDb = new LocalGuildDatabase(backend, itemDb);
            var guild = new LocalGuildBackend(
                backend, guildDb, bus, cms, guildModel, guildWorld, itemWorld, fleetWorld,
                facilityModel);

            return new GuildCtx
            {
                Guild = guild,
                Bus = bus,
                ItemModel = itemModel,
                FleetModel = fleetModel,
                GuildModel = guildModel,
            };
        }

        // A moving-fleet-free tilemap provider (the fleet load path only needs it non-null).
        private sealed class NullTilemapProvider : IWorldTilemapProvider
        {
            public UniTask<WorldTilemapData> GetAsync() =>
                UniTask.FromResult<WorldTilemapData>(null);
        }

        // Creates the caller's guild for a test that needs an existing guild; throws on rejection.
        private static async UniTask CreateOrThrow(GuildCtx ctx)
        {
            NetworkResponse<GuildCreate> resp =
                await ctx.Guild.CreateGuildAsync("TestGuild", EGuildJoinPolicy.Auto, 1);
            if (!resp.IsSuccess)
            {
                throw new Exception($"setup create rejected, Code={ErrCode(resp)}");
            }
        }

        // =====================================================================
        // CMS resolution + parity fixture path
        // =====================================================================

        // Resolves a STACKABLE goods item (a CmsGoodsRow whose backing item is neither Money nor a
        // unique type) for the storage happy paths. Returns false when CMS has none.
        private static bool ResolveStackableItem()
        {
            foreach (CmsGoodsRow goods in CmsManager.GetAllGoodsRows())
            {
                if (goods == null)
                {
                    continue;
                }
                CmsItemRow item = CmsManager.GetItem(goods.ItemNo);
                if (item == null || item.ItemType == EItemType.Money || ItemTypeEx.IsUniqueType(item.ItemType))
                {
                    continue;
                }
                stackableItemNo = goods.ItemNo;
                return true;
            }
            return false;
        }

        // Resolves the first Storage-type facility no from CMS (the withdraw capacity gate needs a
        // placed storage to grant into). Returns false when CMS has none.
        private static bool ResolveStorageFacility()
        {
            foreach (CmsFacilityRow facility in CmsManager.GetAllFacilityRows())
            {
                if (facility != null && facility.FacilityType == EFacilityType.Storage)
                {
                    storageFacilityNo = facility.No;
                    return true;
                }
            }
            return false;
        }

        // The repo-root-relative path to the SHARED go guild parity fixture. Editor cwd is unreliable,
        // so derive the repo root from Application.dataPath (= <repo>/FS1/Assets): its grandparent is
        // the repo root. This reads the EXACT file go's wguild.TestGuildParityFixture reads.
        private static string ParityFixturePath()
        {
            string repoRoot = System.IO.Directory.GetParent(Application.dataPath).Parent.FullName;
            return System.IO.Path.Combine(
                repoRoot, "go", "lobbyd", "genv", "testdata", "guild_validation_parity.json");
        }

        // =====================================================================
        // Assertion + seed helpers
        // =====================================================================

        private static EErrorCode ErrCode<T>(NetworkResponse<T> resp)
        {
            FS1.Network.Error error = resp.ErrorData;
            if (error == null || error.Info == null)
            {
                return EErrorCode.NoError;
            }
            return error.Info.Code;
        }

        private static long GoldDiff(List<Item> itemDiff)
        {
            return ItemDiffAmount(itemDiff, GoldItemNo);
        }

        private static long ItemDiffAmount(List<Item> itemDiff, int itemNo)
        {
            if (itemDiff == null)
            {
                return 0;
            }
            foreach (Item it in itemDiff)
            {
                if ((int)it.No == itemNo)
                {
                    return it.Amount;
                }
            }
            return 0;
        }

        private static long VaultAmount(List<GuildItem> items, int itemNo)
        {
            if (items == null)
            {
                return 0;
            }
            foreach (GuildItem gi in items)
            {
                if ((int)gi.ItemNo == itemNo)
                {
                    return gi.Amount;
                }
            }
            return 0;
        }

        private static void SeedGold(long userId, long amount)
        {
            SeedItem(userId, GoldItemNo, amount);
        }

        // Sets a stack item's amount to an exact value — UPDATE-ing the seeded row, or INSERT-ing one
        // when the New-Game seed did not grant the item_no. One row per item_no (the model's identity).
        private static void SeedItem(long userId, int itemNo, long amount)
        {
            using (var raw = OpenRaw())
            {
                int updated = raw.Execute(
                    "UPDATE items SET amount = ? WHERE user_id = ? AND item_no = ?",
                    amount, userId, itemNo);
                if (updated == 0)
                {
                    long itemId = 980000L + itemNo;
                    raw.Execute(
                        "INSERT INTO items (user_id, item_id, item_no, amount, lv, average_cost, opt) " +
                        "VALUES (?, ?, ?, ?, 0, 0, '{}')",
                        userId, itemId, itemNo, amount);
                }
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

        // =====================================================================
        // Save bootstrap + raw connection (mirrors RunLocalTradeTests)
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

        // =====================================================================
        // Parity fixture shape + fixture-built fake CMS
        // =====================================================================

        // The shared parity fixture's top-level shape (go/lobbyd/genv/testdata/guild_validation_parity.json).
        // Only the input + expected columns are read; the "_comment" annotation is ignored by Newtonsoft.
        private sealed class GuildParityFile
        {
            public List<GuildParityLevel> levels { get; set; }
            public List<GuildParityLevelCase> levelCases { get; set; }
            public int emblemCount { get; set; }
            public List<GuildParityEmblemCase> emblemCases { get; set; }
        }

        private sealed class GuildParityLevel
        {
            public int no { get; set; }
            public int requiredTotalExp { get; set; }
            public int maxMembers { get; set; }
            public int maxVices { get; set; }
            public int maxStorageSlots { get; set; }
        }

        private sealed class GuildParityLevelCase
        {
            public string name { get; set; }
            public long exp { get; set; }
            public int expectLevel { get; set; }
            public int expectMaxMembers { get; set; }
            public int expectMaxVices { get; set; }
            public int expectMaxStorageSlots { get; set; }
        }

        private sealed class GuildParityEmblemCase
        {
            public string name { get; set; }
            public int emblemNo { get; set; }
            public bool expectExists { get; set; }
        }

        // A CmsProviderStub subclass fed the fixture's synthetic GuildLevel/GuildEmblem tables, so the
        // REAL LocalGuildWorld runs CalcLevel/caps over fixture data (CMS-independent parity — the go
        // side seeds the identical rows into its cms globals). Overrides ONLY the guild accessors the
        // world + the emblem check touch; every other stub member throws (never reached here).
        private sealed class FakeGuildCmsProvider : CmsProviderStub
        {
            private readonly List<CmsGuildLevelRow> levels;
            private readonly int emblemCount;

            public FakeGuildCmsProvider(GuildParityFile file)
            {
                levels = new List<CmsGuildLevelRow>();
                foreach (GuildParityLevel l in file.levels)
                {
                    levels.Add(new CmsGuildLevelRow
                    {
                        No = l.no,
                        RequiredTotalExp = l.requiredTotalExp,
                        MaxMembers = l.maxMembers,
                        MaxVices = l.maxVices,
                        MaxStorageSlots = l.maxStorageSlots,
                    });
                }
                emblemCount = file.emblemCount;
            }

            public override IEnumerable<CmsGuildLevelRow> GetAllGuildLevelRows()
            {
                return levels;
            }

            public override CmsGuildLevelRow GetGuildLevel(int id)
            {
                foreach (CmsGuildLevelRow row in levels)
                {
                    if (row.No == id)
                    {
                        return row;
                    }
                }
                return null;
            }

            public override bool ContainsGuildEmblem(int id)
            {
                return id >= 1 && id <= emblemCount;
            }
        }
    }
}
#endif
