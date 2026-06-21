#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Backend.Dto;
using FS1.Backend.Local;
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
    // User (닉네임) offline-backend tests — functional coverage for LocalUserBackend, the offline
    // authority for user/registerNickname (the offline twin of the go server's
    // route/user/nickname.go handleRegisterNickname). The nickname is NOT a Secure* model: it is a
    // plain text field on the users row (users.character_name), written once here and read back at
    // the next auth time by LocalAuthBackend's Login synthesis. So LocalUserBackend holds no
    // in-memory model — its single source of truth is the DB row, and these tests assert against
    // that row directly via raw SQLite.
    //
    // The backend is built directly (not via VContainer) like the other Local* runners: NewSaveAsync
    // creates a fresh save (which opens + keys the DB, sets ActiveSaveId + OpenedSteamId — both the
    // guards RegisterNicknameAsync requires), then `new LocalUserBackend(backend, saveDb, bus)` with
    // its three real ctor deps. Seed/inspect users.character_name through the raw connection
    // (OpenRaw), and capture the published L2C.RegisterNickname on the bus.
    //
    // go parity (route/user/nickname.go), mirrored vs intentionally skipped:
    //   - empty nickname (len == 0 → CodeInvalidNickname) — MIRRORED (case 2).
    //   - already-have-nickname (len(User.Name) != 0 → CodeAlreadyHaveNickname) — MIRRORED (case 3).
    //   - happy register (writes the name, NameChangeCount = 1, publishes the L2C ack) — MIRRORED
    //     (case 1, with the DB read-back covering persistence).
    //   - DuplicateNickname (MySQL unique-violation on the nicknames table) — SKIPPED: there is one
    //     user per offline DB, so a global nickname-uniqueness check is meaningless offline
    //     (LocalUserBackend intentionally drops it; see its header comment).
    //   - forbidden-name (gconf.IsPushdEnabled → notifier.CheckForbiddenName → CodeNicknameForbidden)
    //     — SKIPPED: pushd does not exist offline, so the check is dropped by design.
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

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            await Run("(1) register happy: fresh save → name persisted + L2C ack (count 1)",
                TestRegisterHappy, v => passed += v, e => failed += e);
            await Run("(2) reject empty/null → InvalidNickname, name unchanged",
                TestRejectEmpty, v => passed += v, e => failed += e);
            await Run("(3) reject already-set → AlreadyHaveNickname, name unchanged",
                TestRejectAlreadySet, v => passed += v, e => failed += e);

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

        // (1) register happy: a fresh save seeds character_name NULL (New-Game INSERTs it NULL), so
        // RegisterNicknameAsync("새이름") →
        //   - IsSuccess + Data carries Nickname=="새이름" and NicknameChangeCount==1,
        //   - the published L2C.RegisterNickname event carries the same,
        //   - users.character_name in the DB equals "새이름" (the persistence read-back).
        private static async UniTask TestRegisterHappy()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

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
        // string.IsNullOrEmpty covers both forms). users.character_name stays NULL (unchanged).
        private static async UniTask TestRejectEmpty()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await NewSaveAsync();

            var user = new LocalUserBackend(backend, NewSaveDb(backend), new NetworkEventBus());

            NetworkResponse<RegisterNickname> emptyResp = await user.RegisterNicknameAsync("");
            AssertReject(emptyResp, EErrorCode.InvalidNickname, "empty");

            NetworkResponse<RegisterNickname> nullResp = await user.RegisterNicknameAsync(null);
            AssertReject(nullResp, EErrorCode.InvalidNickname, "null");

            // Name was never written — the fresh save's character_name stays NULL.
            string persisted = await CharacterNameFromDb(userId);
            if (!string.IsNullOrEmpty(persisted))
            {
                throw new Exception(
                    $"after empty/null reject, users.character_name={persisted}, want NULL/empty");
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

            var user = new LocalUserBackend(backend, NewSaveDb(backend), new NetworkEventBus());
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

        // =====================================================================
        // Harness — backend construction + L2C capture
        // =====================================================================

        // Runs RegisterNicknameAsync over a fresh LocalUserBackend while capturing the L2C
        // RegisterNickname event the backend publishes on its bus (the offline parity of the server
        // putting its L2C response on the bus). Returns both the response and the captured event.
        private static async UniTask<(NetworkResponse<RegisterNickname>, RegisterNickname)>
            RegisterCapturing(LocalBackendImpl backend, string nickname)
        {
            var bus = new NetworkEventBus();
            var user = new LocalUserBackend(backend, NewSaveDb(backend), bus);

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

        private static LocalSaveDatabase NewSaveDb(LocalBackendImpl backend)
        {
            var crewDb = new LocalCrewDatabase(backend);
            return new LocalSaveDatabase(
                backend,
                new LocalItemDatabase(backend),
                new LocalFacilityDatabase(backend, new LocalItemDatabase(backend), crewDb),
                new LocalFleetDatabase(backend),
                new LocalMailDatabase(backend, new LocalItemDatabase(backend)),
                crewDb);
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
