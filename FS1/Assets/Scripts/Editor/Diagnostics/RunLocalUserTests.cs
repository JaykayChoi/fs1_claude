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
// `LocalBackend` is both a namespace (FS1.Backend.Local) and a type
// (FS1.Backend.Local.LocalBackend); inside this file the unqualified name binds to the
// namespace, so alias the type to use it unambiguously (the established runner idiom).
using LocalBackendImpl = FS1.Backend.Local.LocalBackend;

namespace FS1.Editor.Diagnostics
{
    // User localbackend tests — functional coverage for LocalUserBackend, the localbackend authority
    // for user/registerNickname (닉네임) AND user/expandTile (공관 영토 확장) — the localbackend twins of
    // the go server's route/user/nickname.go handleRegisterNickname + route/user/expand_tile.go
    // handleExpandTile. The nickname is NOT a Secure* model: it is a plain text field on the users
    // row (users.character_name), written once and read back at the next auth time by
    // LocalAuthBackend's Login synthesis, so those cases assert the row directly via raw SQLite. The
    // expand COUNT is cheat-relevant: the backend lazy-seeds an in-memory Secure* count from
    // users.homestead_expansion_count and validates/mutates against it + the shared Secure* item
    // model, so those cases seed via raw SQLite, drive ExpandTileAsync, and assert BOTH the published
    // L2C.ExpandTile + ItemDiffEvent and the write-through columns.
    //
    // The backend is built directly (not via VContainer) like the other Local* runners: NewSaveAsync
    // creates a fresh save (which opens + keys the DB, sets ActiveSaveId + OpenedSteamId — the guards
    // both ops require), then NewUserBackendAsync wires the 7 real ctor deps (backend, saveDb, the
    // shared LocalItemModel loaded + stamped for the active save, a real LocalItemWorld, CmsProvider,
    // the bus, and a fresh LocalUserModel the backend lazy-seeds on first expand). Seed/inspect the
    // users + items rows through the raw connection (OpenRaw), and
    // capture the published L2C events on the bus.
    //
    // go parity (route/user/nickname.go), mirrored vs intentionally skipped:
    //   - empty nickname (len == 0 → CodeInvalidNickname) — MIRRORED (case 2).
    //   - already-have-nickname (len(User.Name) != 0 → CodeAlreadyHaveNickname) — MIRRORED (case 3).
    //   - happy register (writes the name, NameChangeCount = 1, publishes the L2C ack) — MIRRORED
    //     (case 1; since New-Game now seeds an auto-nickname, case 1 first CLEARS character_name to
    //     reach the write path — the defensive not-yet-named / legacy-NULL state).
    //   - auto-nickname onboarding: New-Game seeds users.character_name with a "Port"+5char
    //     auto-nickname (LocalSaveDatabase.GenAutoNickname, the go createNicknameAuto mirror with
    //     gameRule.genNicknameAuto ON), so a fresh save is already named and RegisterNickname
    //     rejects AlreadyHaveNickname — case 4 (the go-with-auto-ON parity).
    //   - DuplicateNickname (MySQL unique-violation on the nicknames table) — SKIPPED: there is one
    //     user per localbackend DB, so a global nickname-uniqueness check is meaningless in localbackend
    //     (LocalUserBackend intentionally drops it; see its header comment).
    //   - forbidden-name (gconf.IsPushdEnabled → notifier.CheckForbiddenName → CodeNicknameForbidden)
    //     — SKIPPED: pushd does not exist in localbackend, so the check is dropped by design.
    // The go handler's only other nickname validation is the empty-length check ("world.IsValidName
    // 미구현 — 기본 길이 체크로 대체"): there is no length-bound or charset rule to mirror, so no
    // over-length / charset reject case exists. (LocalUserBackend additionally rejects
    // null/whitespace-only via string.IsNullOrEmpty for empty; whitespace-only is NOT rejected —
    // string.IsNullOrEmpty(" ") is false — matching the go len()==0 check, which also accepts a
    // space, so case 2 tests empty + null only, the two the backend actually rejects.)
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run Local User Tests".
    public static class RunLocalUserTests
    {
        // Distinct from every other runner's TestSteamId so the runners never share a DB file.
        private const ulong TestSteamId = 8520963074185296UL;
        private const string ResultKey = "FS1.Test.RunLocalUserTests.Result";

        [MenuItem("FS1/Test/Run Local User Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== LocalUser 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            PlayerPrefs.DeleteKey(ResultKey);

            // The expandTile cases read CMS TileExpansion rows + the Exp-item/user-level tables via
            // a real CmsProvider, so CMS must be loaded first (the nickname cases don't need it, but
            // a single init up front is harmless — idempotent). Mirrors RunLocalFacilityTests.
            CmsManager.Initialize();

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            await Run("(1) register happy on a cleared name → persisted + L2C ack (count 1)",
                TestRegisterHappy, v => passed += v, e => failed += e);
            await Run("(2) reject empty/null → InvalidNickname, auto-nickname unchanged",
                TestRejectEmpty, v => passed += v, e => failed += e);
            await Run("(3) reject already-set → AlreadyHaveNickname, name unchanged",
                TestRejectAlreadySet, v => passed += v, e => failed += e);
            await Run("(4) fresh save has auto-nickname → register rejects AlreadyHaveNickname",
                TestFreshSaveAutoNickname, v => passed += v, e => failed += e);
            await Run("(5) expand happy → count++ + cost deducted + L2C.ExpandTile + ItemDiffEvent",
                TestExpandHappy, v => passed += v, e => failed += e);
            await Run("(6) expand level-lock → TileExpansionLevelRequired, count unchanged",
                TestExpandLevelLocked, v => passed += v, e => failed += e);
            await Run("(7) expand insufficient cost → InsufficientItem, count + cost unchanged",
                TestExpandInsufficient, v => passed += v, e => failed += e);
            await Run("(8) expand at max → TileExpansionMaxReached, count unchanged",
                TestExpandMaxReached, v => passed += v, e => failed += e);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            string summary = $"=== LocalUser 테스트 완료: {passed} passed, {failed} failed ===";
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
        // test cases
        // =====================================================================

        // (1) register happy on a CLEARED name: New-Game now seeds an auto-nickname, so to reach
        // the write path this first NULLs character_name (the defensive not-yet-named / legacy-NULL
        // state), then RegisterNicknameAsync("새이름") →
        //   - IsSuccess + Data carries Nickname=="새이름" and NicknameChangeCount==1,
        //   - the published L2C.RegisterNickname event carries the same,
        //   - users.character_name in the DB equals "새이름" (the persistence read-back).
        private static async UniTask TestRegisterHappy()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            // Clear the seeded auto-nickname so the register write path is reachable.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SetCharacterName(raw, userId, null);
            }

            const string newName = "새이름";
            (NetworkResponse<RegisterNickname> resp, RegisterNickname published) =
                await RegisterCapturing(backend, newName);

            if (!resp.IsSuccess)
            {
                throw new Exception($"register happy rejected, Code={CodeOf(resp)}");
            }
            if (resp.Data == null || resp.Data.Nickname != newName)
            {
                throw new Exception(
                    $"register happy Data.Nickname={resp.Data?.Nickname ?? "null"}, want {newName}");
            }
            if (resp.Data.NicknameChangeCount != 1)
            {
                throw new Exception(
                    $"register happy Data.NicknameChangeCount={resp.Data.NicknameChangeCount}, want 1");
            }

            // The L2C.RegisterNickname event was published with the same payload.
            if (published == null)
            {
                throw new Exception("register happy: no L2C.RegisterNickname event published");
            }
            if (published.Nickname != newName)
            {
                throw new Exception(
                    $"published event Nickname={published.Nickname}, want {newName}");
            }
            if (published.NicknameChangeCount != 1)
            {
                throw new Exception(
                    $"published event NicknameChangeCount={published.NicknameChangeCount}, want 1");
            }

            // Persistence: users.character_name now holds the registered name.
            string persisted = await CharacterNameFromDb(userId);
            if (persisted != newName)
            {
                throw new Exception(
                    $"after register, users.character_name={persisted ?? "null"}, want {newName}");
            }
        }

        // (2) reject empty: RegisterNicknameAsync("") and RegisterNicknameAsync(null) both →
        // InvalidNickname (the go len(nickname)==0 → CodeInvalidNickname mirror; the backend's
        // string.IsNullOrEmpty covers both forms; the empty-check runs BEFORE the already-have
        // guard). users.character_name stays the seeded auto-nickname (the reject writes nothing).
        private static async UniTask TestRejectEmpty()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            (LocalUserBackend user, _) = await NewUserBackendAsync(backend, new NetworkEventBus());

            NetworkResponse<RegisterNickname> emptyResp = await user.RegisterNicknameAsync("");
            AssertReject(emptyResp, EErrorCode.InvalidNickname, "empty");

            NetworkResponse<RegisterNickname> nullResp = await user.RegisterNicknameAsync(null);
            AssertReject(nullResp, EErrorCode.InvalidNickname, "null");

            // The empty/null rejects wrote nothing — character_name stays the auto-nickname the
            // New-Game seed stamped (NOT cleared).
            string persisted = await CharacterNameFromDb(userId);
            if (string.IsNullOrEmpty(persisted) || !persisted.StartsWith("Port"))
            {
                throw new Exception(
                    $"after empty/null reject, users.character_name={persisted ?? "null"}, " +
                    "want the unchanged 'Port' auto-nickname");
            }
        }

        // (3) reject already-set: seed users.character_name with an existing name, then
        // RegisterNicknameAsync("다른이름") → AlreadyHaveNickname (the go len(User.Name)!=0 →
        // CodeAlreadyHaveNickname mirror). The persisted name stays the ORIGINAL (the rejected
        // call writes nothing).
        private static async UniTask TestRejectAlreadySet()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const string existing = "기존이름";

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SetCharacterName(raw, userId, existing);
            }

            (LocalUserBackend user, _) = await NewUserBackendAsync(backend, new NetworkEventBus());
            NetworkResponse<RegisterNickname> resp = await user.RegisterNicknameAsync("다른이름");
            AssertReject(resp, EErrorCode.AlreadyHaveNickname, "already set");

            // The original name is untouched (the reject persisted nothing).
            string persisted = await CharacterNameFromDb(userId);
            if (persisted != existing)
            {
                throw new Exception(
                    $"after already-set reject, users.character_name={persisted ?? "null"}, " +
                    $"want {existing} (unchanged)");
            }
        }

        // (4) auto-nickname onboarding (the go-with-genNicknameAuto-ON parity): a freshly created
        // save is already named — character_name holds a "Port"+5char auto-nickname (GenAutoNickname,
        // the go createNicknameAuto mirror) — so RegisterNicknameAsync rejects AlreadyHaveNickname,
        // exactly as go's handleRegisterNickname rejects when User.Name is already set.
        private static async UniTask TestFreshSaveAutoNickname()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            // The seed stamped a "Port"+5char auto-nickname (length 4 + AutoNicknamePostfixLen 5 = 9).
            string seeded = await CharacterNameFromDb(userId);
            if (string.IsNullOrEmpty(seeded) || !seeded.StartsWith("Port") || seeded.Length != 9)
            {
                throw new Exception(
                    $"fresh save character_name={seeded ?? "null"}, want a 'Port'+5char auto-nickname (len 9)");
            }

            // Manual register is consequently a no-op — it rejects AlreadyHaveNickname.
            (LocalUserBackend user, _) = await NewUserBackendAsync(backend, new NetworkEventBus());
            NetworkResponse<RegisterNickname> resp = await user.RegisterNicknameAsync("다른이름");
            AssertReject(resp, EErrorCode.AlreadyHaveNickname, "fresh auto-nicknamed save");

            // The auto-nickname is untouched by the rejected register.
            string after = await CharacterNameFromDb(userId);
            if (after != seeded)
            {
                throw new Exception(
                    $"after reject, users.character_name={after ?? "null"}, want {seeded} (unchanged)");
            }
        }

        // (5) expand happy: a fresh save (count 0) → next step 1. Seed a huge Exp total (pass any
        // level gate) and — when step 1 is priced — exactly ItemAmount of the cost item, then
        // ExpandTileAsync →
        //   - IsSuccess + Data.NewHomesteadExpansionCount == 1,
        //   - the published L2C.ExpandTile carries count 1,
        //   - users.homestead_expansion_count == 1 (persisted write-through),
        //   - a priced row publishes ONE ItemDiffEvent delta of -ItemAmount for the cost item; a
        //     free row (ItemNo/ItemAmount <= 0) publishes NO ItemDiffEvent.
        // Inconclusive (soft pass) only when CMS has no TileExpansion[1] at all.
        private static async UniTask TestExpandHappy()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            CmsTileExpansionRow row = TileRow(1);
            if (row == null || row.IsInvalid())
            {
                Debug.LogWarning("expand happy inconclusive: TileExpansion[1] absent in CMS");
                return;
            }

            int costItemNo = row.ItemNo;
            long costAmount = row.ItemAmount;
            bool hasCost = costItemNo > 0 && costAmount > 0;
            int expItemNo = CmsEx.ExpItemNo;

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                // Pass the level gate with a huge Exp total (skip when no Exp item is defined, or
                // when the cost IS the Exp item — the cost seed below then carries the huge amount).
                if (expItemNo != 0 && expItemNo != costItemNo)
                {
                    SetItemAmountCost(raw, userId, expItemNo, 1_000_000_000L, 0);
                }
                if (hasCost)
                {
                    // Afford the cost. If the cost item is also the Exp item, seed a huge amount so
                    // BOTH the level gate AND affordability pass (the deduction leaves huge-cost).
                    long seed = (expItemNo == costItemNo) ? 1_000_000_000L : costAmount;
                    SetItemAmountCost(raw, userId, costItemNo, seed, 0);
                }
            }

            (NetworkResponse<ExpandTile> resp, ExpandTile published, ItemDiffEvent diff) =
                await ExpandCapturing(backend);

            if (!resp.IsSuccess)
            {
                throw new Exception($"expand happy rejected, Code={CodeOfExpand(resp)}");
            }
            if (resp.Data == null || resp.Data.NewHomesteadExpansionCount != 1)
            {
                throw new Exception(
                    $"expand happy count={resp.Data?.NewHomesteadExpansionCount}, want 1");
            }
            if (published == null || published.NewHomesteadExpansionCount != 1)
            {
                throw new Exception("expand happy: no L2C.ExpandTile published with count 1");
            }

            int persisted = await HomesteadCountFromDb(userId);
            if (persisted != 1)
            {
                throw new Exception($"expand happy persisted count={persisted}, want 1");
            }

            if (hasCost)
            {
                if (diff == null || diff.Items == null || diff.Items.Count != 1)
                {
                    throw new Exception(
                        "expand happy: expected ONE ItemDiffEvent delta for the single cost item");
                }
                long delta = (long)diff.Items[0].Amount;
                if (delta != -costAmount)
                {
                    throw new Exception($"expand happy cost delta={delta}, want {-costAmount}");
                }
            }
            else if (diff != null)
            {
                throw new Exception("expand happy: a free row must publish NO ItemDiffEvent");
            }
        }

        // (6) expand level-lock: pick the first TileExpansion row whose UserLevelLimit a ZERO-Exp
        // user cannot meet, set the count to that row's step - 1 (so it becomes the next step),
        // clear the Exp item to 0, then ExpandTileAsync → TileExpansionLevelRequired; the count is
        // unchanged (the reject persists nothing). Inconclusive (soft pass) when no Exp item is
        // defined or no CMS row gates a zero-Exp user — the gate then genuinely cannot fire.
        private static async UniTask TestExpandLevelLocked()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            int expItemNo = CmsEx.ExpItemNo;
            if (expItemNo == 0)
            {
                Debug.LogWarning("expand level-lock inconclusive: no Exp item (CmsEx.ExpItemNo == 0)");
                return;
            }
            int zeroLevel = CmsEx.UserLevelFromExp(0);
            CmsTileExpansionRow row = FirstRowWhere(r => r.UserLevelLimit > zeroLevel);
            if (row == null)
            {
                Debug.LogWarning(
                    "expand level-lock inconclusive: no TileExpansion row gates a zero-Exp user");
                return;
            }

            int startCount = row.No - 1;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SetHomesteadCount(raw, userId, startCount);
                SetItemAmountCost(raw, userId, expItemNo, 0, 0); // zero Exp → below the gate
            }

            (NetworkResponse<ExpandTile> resp, _, _) = await ExpandCapturing(backend);
            AssertRejectExpand(resp, EErrorCode.TileExpansionLevelRequired, "level-locked");

            int persisted = await HomesteadCountFromDb(userId);
            if (persisted != startCount)
            {
                throw new Exception(
                    $"after level reject, count={persisted}, want {startCount} (unchanged)");
            }
        }

        // (7) expand insufficient cost: pick the first priced TileExpansion row, set the count to its
        // step - 1, pass the level gate (huge Exp), and hold ONE SHORT of the cost item, then
        // ExpandTileAsync → InsufficientItem; the count AND the cost item are unchanged. Inconclusive
        // (soft pass) when CMS has no priced row, or when the cost item IS the Exp item (seeding it
        // one-short would also perturb the level gate — the two concerns can't be isolated).
        private static async UniTask TestExpandInsufficient()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            CmsTileExpansionRow row = FirstRowWhere(r => r.ItemNo > 0 && r.ItemAmount > 0);
            if (row == null)
            {
                Debug.LogWarning("expand insufficient inconclusive: no priced TileExpansion row in CMS");
                return;
            }

            int costItemNo = row.ItemNo;
            long costAmount = row.ItemAmount;
            int expItemNo = CmsEx.ExpItemNo;
            if (expItemNo != 0 && expItemNo == costItemNo)
            {
                Debug.LogWarning(
                    "expand insufficient inconclusive: cost item IS the Exp item (gate/cost coupling)");
                return;
            }

            int startCount = row.No - 1;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SetHomesteadCount(raw, userId, startCount);
                if (expItemNo != 0)
                {
                    SetItemAmountCost(raw, userId, expItemNo, 1_000_000_000L, 0); // pass level gate
                }
                SetItemAmountCost(raw, userId, costItemNo, costAmount - 1, 0); // one short
            }

            (NetworkResponse<ExpandTile> resp, _, _) = await ExpandCapturing(backend);
            AssertRejectExpand(resp, EErrorCode.InsufficientItem, "insufficient cost");

            int persisted = await HomesteadCountFromDb(userId);
            if (persisted != startCount)
            {
                throw new Exception(
                    $"after insufficient reject, count={persisted}, want {startCount} (unchanged)");
            }
            long costHeld = await ItemAmountFromDb(userId, costItemNo);
            if (costHeld != costAmount - 1)
            {
                throw new Exception(
                    $"after insufficient reject, cost item amount={costHeld}, want {costAmount - 1}");
            }
        }

        // (8) expand at max: force the count beyond every CMS TileExpansion row so the next step's
        // row is absent, then ExpandTileAsync → TileExpansionMaxReached; the count is unchanged.
        private static async UniTask TestExpandMaxReached()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            const int hugeCount = 999_999; // next step 1_000_000 — past any TileExpansion row
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                SetHomesteadCount(raw, userId, hugeCount);
            }

            (NetworkResponse<ExpandTile> resp, _, _) = await ExpandCapturing(backend);
            AssertRejectExpand(resp, EErrorCode.TileExpansionMaxReached, "already max");

            int persisted = await HomesteadCountFromDb(userId);
            if (persisted != hugeCount)
            {
                throw new Exception(
                    $"after max reject, count={persisted}, want {hugeCount} (unchanged)");
            }
        }

        // =====================================================================
        // Harness — backend construction + L2C capture
        // =====================================================================

        // Runs RegisterNicknameAsync over a fresh LocalUserBackend while capturing the L2C
        // RegisterNickname event the backend publishes on its bus (the localbackend parity of the server
        // putting its L2C response on the bus). Returns both the response and the captured event.
        private static async UniTask<(NetworkResponse<RegisterNickname>, RegisterNickname)>
            RegisterCapturing(LocalBackendImpl backend, string nickname)
        {
            var bus = new NetworkEventBus();
            (LocalUserBackend user, _) = await NewUserBackendAsync(backend, bus);

            RegisterNickname published = null;
            Action<RegisterNickname> handler = e => published = e;
            bus.Subscribe(handler);
            NetworkResponse<RegisterNickname> resp;
            try
            {
                resp = await user.RegisterNicknameAsync(nickname);
            }
            finally
            {
                bus.Unsubscribe(handler);
            }
            return (resp, published);
        }

        // Runs ExpandTileAsync over a fresh backend while capturing BOTH the L2C.ExpandTile response
        // AND the ItemDiffEvent the backend publishes on its bus (the localbackend parity of the online
        // path publishing the L2C response + extracting its ItemDiff into an ItemDiffEvent). Either
        // captured event is null when not published (a reject publishes neither; a free expansion
        // publishes ExpandTile but no ItemDiffEvent).
        private static async UniTask<(NetworkResponse<ExpandTile>, ExpandTile, ItemDiffEvent)>
            ExpandCapturing(LocalBackendImpl backend)
        {
            var bus = new NetworkEventBus();
            (LocalUserBackend user, _) = await NewUserBackendAsync(backend, bus);

            ExpandTile expand = null;
            ItemDiffEvent diff = null;
            Action<ExpandTile> expandHandler = e => expand = e;
            Action<ItemDiffEvent> diffHandler = e => diff = e;
            bus.Subscribe(expandHandler);
            bus.Subscribe(diffHandler);
            NetworkResponse<ExpandTile> resp;
            try
            {
                resp = await user.ExpandTileAsync();
            }
            finally
            {
                bus.Unsubscribe(expandHandler);
                bus.Unsubscribe(diffHandler);
            }
            return (resp, expand, diff);
        }

        // The TileExpansion row for a step (curr+1), or null when absent (the max-reached signal).
        private static CmsTileExpansionRow TileRow(int step)
        {
            return CmsManager.GetTileExpansion(step);
        }

        // The lowest-No TileExpansion row matching pred (invalid rows skipped), or null when none —
        // the CMS-data probe the level/insufficient cases use to build a deterministic scenario.
        private static CmsTileExpansionRow FirstRowWhere(Func<CmsTileExpansionRow, bool> pred)
        {
            CmsTileExpansionRow best = null;
            foreach (CmsTileExpansionRow r in CmsManager.GetAllTileExpansionRows())
            {
                if (r == null || r.IsInvalid() || !pred(r))
                {
                    continue;
                }
                if (best == null || r.No < best.No)
                {
                    best = r;
                }
            }
            return best;
        }

        // =====================================================================
        // Harness — save + raw seed/inspect (mirrors RunLocalTradeTests)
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

        // Builds a fully-wired LocalUserBackend on the given bus. Loads + STAMPS the shared item
        // model from the active save's DB rows (so ExpandTile's item-model freshness guard passes
        // and its level/cost checks validate against the seeded items), and wires a real
        // LocalItemWorld + CmsProvider. Returns the backend AND the loaded item model. The nickname
        // cases ignore the model (RegisterNickname doesn't touch it) but the ctor requires it. Call
        // this AFTER any raw seeding so the model reflects the seeded rows (it loads once here — the
        // same load-then-validate order the production login sweep + the cargo runner use).
        private static async UniTask<(LocalUserBackend, LocalItemModel)> NewUserBackendAsync(
            LocalBackendImpl backend, NetworkEventBus bus)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var cms = new CmsProvider();
            var itemDb = new LocalItemDatabase(backend);
            var itemModel = new LocalItemModel();
            List<ItemRow> rows = await itemDb.GetActiveSaveItemRowsAsync();
            itemModel.LoadFrom(rows, backend.ActiveSaveId.GetValueOrDefault());
            // Fresh LocalUserModel (unseeded): with no login run here, LocalUserBackend lazy-seeds it
            // from users.homestead_expansion_count on the first ExpandTile — the standalone-path
            // fallback the model header describes.
            // Fresh LocalCrewModel (unseeded): the nickname / expandTile cases ignore it (only
            // profile/setImage validates crew ownership against it), but the ctor requires it.
            var user = new LocalUserBackend(
                backend, NewSaveDb(backend), itemModel, new LocalItemWorld(itemModel, cms), cms, bus,
                new LocalUserModel(), new LocalCrewModel());
            return (user, itemModel);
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

        // Seeds users.character_name to a fixed value (the already-set case). A single UPDATE on the
        // one users row this save owns.
        private static void SetCharacterName(SQLite.SQLiteConnection raw, long userId, string name)
        {
            raw.Execute(
                "UPDATE users SET character_name = ? WHERE user_id = ?", name, userId);
        }

        // Reads users.character_name back (the column LocalUserBackend writes + the next Login reads).
        // A missing/NULL column comes back as null.
        private static async UniTask<string> CharacterNameFromDb(long userId)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                return raw.ExecuteScalar<string>(
                    "SELECT character_name FROM users WHERE user_id = ?", userId);
            }
        }

        // Seeds users.homestead_expansion_count (the column LocalUserBackend lazy-seeds its Secure*
        // count from + writes through). A single UPDATE on the one users row this save owns.
        private static void SetHomesteadCount(SQLite.SQLiteConnection raw, long userId, int count)
        {
            raw.Execute(
                "UPDATE users SET homestead_expansion_count = ? WHERE user_id = ?", count, userId);
        }

        // Reads users.homestead_expansion_count back (the write-through target of a successful expand).
        private static async UniTask<int> HomesteadCountFromDb(long userId)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                return raw.ExecuteScalar<int>(
                    "SELECT homestead_expansion_count FROM users WHERE user_id = ?", userId);
            }
        }

        // Sets a stack item's amount + average_cost to exact values — UPDATE-ing the single seeded
        // row, or INSERT-ing one when the New-Game seed didn't grant this item_no (the Exp / cost item
        // the expand cases introduce). Keeps one row per item_no (the model's by-item_no identity and
        // the DeductStack WHERE item_no=? UPDATE both assume one folded row per stack no). Mirrors
        // RunLocalCargoTests.SetItemAmountCost.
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

        // Reads a stack item's amount back (0 when the row is absent) — the cost-unchanged read-back
        // for the insufficient-reject case.
        private static async UniTask<long> ItemAmountFromDb(long userId, int itemNo)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                return raw.ExecuteScalar<long>(
                    "SELECT amount FROM items WHERE user_id = ? AND item_no = ?", userId, itemNo);
            }
        }

        // =====================================================================
        // Reject-code extractor + assertion
        // =====================================================================

        private static EErrorCode CodeOf(NetworkResponse<RegisterNickname> resp)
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

        private static void AssertReject(
            NetworkResponse<RegisterNickname> resp, EErrorCode want, string label)
        {
            if (resp.IsSuccess)
            {
                throw new Exception($"register reject '{label}' succeeded, want {want}");
            }
            if (CodeOf(resp) != want)
            {
                throw new Exception($"register reject '{label}' Code={CodeOf(resp)}, want {want}");
            }
        }

        private static EErrorCode CodeOfExpand(NetworkResponse<ExpandTile> resp)
        {
            return ErrCode(resp.ErrorData);
        }

        private static void AssertRejectExpand(
            NetworkResponse<ExpandTile> resp, EErrorCode want, string label)
        {
            if (resp.IsSuccess)
            {
                throw new Exception($"expand reject '{label}' succeeded, want {want}");
            }
            if (CodeOfExpand(resp) != want)
            {
                throw new Exception($"expand reject '{label}' Code={CodeOfExpand(resp)}, want {want}");
            }
        }

        // =====================================================================
        // Raw connection (white-box seed/inspect)
        // =====================================================================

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
