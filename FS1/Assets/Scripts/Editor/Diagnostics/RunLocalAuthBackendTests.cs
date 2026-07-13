#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Backend.Local;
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
using FS1.Steam;
using FS1.Backend.Dto;

namespace FS1.Editor.Diagnostics
{
    // Phase 7 Tier A — LocalAuthBackend (IAuthBackend) contract verification.
    //
    // Subject under test: FS1.Backend.Local.LocalAuthBackend, the localbackend Steam
    // auth backend that synthesizes a Login locally from the active save context
    // instead of contacting a lobby server. A fake ISteamIdProvider returns the
    // dedicated TEST SteamID; a real LocalBackend + LocalSaveBackend create a save
    // first so an active context (and a character row) exist before auth.
    //
    // Coverage:
    //   - SteamAuthRequest success: IsSuccess, SessionId == "local:{activeSaveId}",
    //     SessionTimeoutSec == int.MaxValue, AccountId/UserId derived from
    //     ActiveOwnerId, Nickname == save's character_name (a "Port"+5char auto-nickname for a
    //     fresh save; the "Player" NULL-fallback only covers a legacy NULL-name save).
    //   - The synthesized Login is published on NetworkEventBus (a subscriber set
    //     up before the call must fire with the same SessionId).
    //   - NetworkSession is NOT made valid by Steam auth. LocalAuthBackend takes no
    //     NetworkSession dependency at all, so there is no session for the test to
    //     inspect; the structural guarantee (the backend never touches a session)
    //     is what LocalAuthBackend's design promises for a build with no go server
    //     session (see IAuthBackend XML doc / STEAMWORKS.md), and is asserted
    //     indirectly: the publish + return path
    //     completes without any NetworkSession in the graph.
    //   - DevAuthRequest → ArgumentException (wrong branch).
    //   - Cleared active context → IsSuccess == false (EErrorCode.InvalidState).
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run LocalAuthBackend Tests" 또는
    //   unity-cli exec "FS1.Editor.Diagnostics.RunLocalAuthBackendTests.RunAllTests();"
    public static class RunLocalAuthBackendTests
    {
        private const ulong TestSteamId = 1234567890123456UL;
        private const string ResultKey = "FS1.Test.RunLocalAuthBackendTests.Result";

        [MenuItem("FS1/Test/Run LocalAuthBackend Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== LocalAuthBackend 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            // Clear any prior result so a poll-based driver can never read a stale
            // value from a previous run before this async pass writes the new one.
            PlayerPrefs.DeleteKey(ResultKey);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            await Run("SteamAuth 성공: SessionId/Timeout/AccountId/Nickname 동기화",
                TestSteamAuthSuccessFields, v => passed += v, e => failed += e);

            await Run("SteamAuth 성공: Login 이 NetworkEventBus 로 publish 됨",
                TestSteamAuthPublishesLogin, v => passed += v, e => failed += e);

            await Run("DevAuthRequest → ArgumentException",
                TestDevRequestThrows, v => passed += v, e => failed += e);

            await Run("active context 없음 → IsSuccess=false (InvalidState)",
                TestNoActiveContextFails, v => passed += v, e => failed += e);

            await Run("IsPrologueSeen: 신규 save=false → 완료 기록 후 재인증=true",
                TestPrologueSeenSynthesis, v => passed += v, e => failed += e);

            await Run("Prologue: store 미완성 → reject(InvalidState), 완료 latch 후 → 성공",
                TestPrologueRejectsWhenStoreIncomplete, v => passed += v, e => failed += e);

            await Run("HomesteadExpansionCount: users 컬럼값이 synthesized Login 으로 round-trip",
                TestHomesteadExpansionCountSynthesis, v => passed += v, e => failed += e);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            string summary = $"=== LocalAuthBackend 테스트 완료: {passed} passed, {failed} failed ===";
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

        private static async UniTask TestSteamAuthSuccessFields()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveDb = NewSaveDb(backend);
            var saveBackend = new LocalSaveBackend(backend, clock, new FS1.Cms.CmsProvider(), saveDb);
            var eventBus = new NetworkEventBus();
            var steamProvider = new FakeSteamIdProvider(TestSteamId);
            var authBackend = new LocalAuthBackend(backend, steamProvider, clock, eventBus, saveBackend, saveDb, new LocalUserModel());

            // A save must exist so an active context (+ account id) is set before auth.
            clock.UpdateFromServerSec(1_700_000_000L);
            NewSaveResult created = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!created.IsSuccess)
            {
                throw new Exception($"precondition create failed: {created.Error}");
            }

            uint expectedOwner = backend.ActiveOwnerId.Value;
            SaveId expectedSaveId = backend.ActiveSaveId.Value;

            NetworkResponse<Login> response =
                await authBackend.AuthenticateAsync(new SteamAuthRequest(), CancellationToken.None);

            if (!response.IsSuccess)
            {
                throw new Exception($"SteamAuth IsSuccess=false (ErrorData={response.ErrorData?.Info?.Code})");
            }

            Login login = response.Data;
            if (login == null)
            {
                throw new Exception("SteamAuth returned null Login data");
            }

            string expectedSessionId = $"local:{expectedSaveId}";
            if (login.SessionId != expectedSessionId)
            {
                throw new Exception($"SessionId='{login.SessionId}', want '{expectedSessionId}'");
            }
            if (login.SessionTimeoutSec != int.MaxValue)
            {
                throw new Exception($"SessionTimeoutSec={login.SessionTimeoutSec}, want int.MaxValue");
            }
            // AccountId and UserId derive from TWO DISTINCT values since the users refactor
            // (server parity): AccountId from users.account_id (ActiveOwnerId, the random
            // mint) and UserId from users.user_id (ActiveSaveId, the AUTOINCREMENT row id).
            if (login.AccountId.Value != expectedOwner)
            {
                throw new Exception($"AccountId={login.AccountId.Value}, want {expectedOwner} (from ActiveOwnerId / users.account_id)");
            }
            if (login.UserId.Value != (uint)expectedSaveId.Value)
            {
                throw new Exception($"UserId={login.UserId.Value}, want {expectedSaveId.Value} (from ActiveSaveId / users.user_id)");
            }
            // A freshly created save is stamped with an auto-nickname at New-Game seed
            // ("Port"+5char — the go createNicknameAuto mirror), so the synthesized Login carries
            // it, NOT the "Player" NULL-fallback (which now only covers a legacy NULL-name save).
            // Mirror of go lobbyd_test's auto-nickname check: prefix "Port", total length =
            // 4 + AutoNicknamePostfixLen(5) = 9.
            if (string.IsNullOrEmpty(login.Nickname) ||
                !login.Nickname.StartsWith("Port") || login.Nickname.Length != 9)
            {
                throw new Exception($"Nickname='{login.Nickname}', want a 'Port'+5char auto-nickname (len 9)");
            }

            // The auth path stamps users.last_login_dt (the localbackend mirror of the go server
            // recording a login). The fresh row seeds it 0 (column DEFAULT), so any value
            // >= the driven clock base proves the UPDATE landed. (Exact equality is not
            // asserted — GameClock advances with real elapsed time past the driven base.)
            // NOTE: the stamp is independent of the synthesized Login's fields (ServerUnixSec
            // reads the clock directly) — this asserts the DB write only.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                long lastLogin = raw.ExecuteScalar<long>(
                    "SELECT last_login_dt FROM users WHERE user_id = ?", expectedSaveId.Value);
                if (lastLogin < 1_700_000_000L)
                {
                    throw new Exception(
                        $"users.last_login_dt={lastLogin}, want >= 1700000000 (auth must stamp it)");
                }
            }
        }

        private static async UniTask TestSteamAuthPublishesLogin()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveDb = NewSaveDb(backend);
            var saveBackend = new LocalSaveBackend(backend, clock, new FS1.Cms.CmsProvider(), saveDb);
            var eventBus = new NetworkEventBus();
            var steamProvider = new FakeSteamIdProvider(TestSteamId);
            var authBackend = new LocalAuthBackend(backend, steamProvider, clock, eventBus, saveBackend, saveDb, new LocalUserModel());

            clock.UpdateFromServerSec(1_700_000_000L);
            await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            SaveId activeSaveId = backend.ActiveSaveId.Value;

            // Subscribe BEFORE auth so the publish during AuthenticateAsync fires us.
            Login published = null;
            Action<Login> handler = login => published = login;
            eventBus.Subscribe(handler);
            try
            {
                NetworkResponse<Login> response =
                    await authBackend.AuthenticateAsync(new SteamAuthRequest(), CancellationToken.None);

                if (!response.IsSuccess)
                {
                    throw new Exception("auth failed; cannot verify publish");
                }
                if (published == null)
                {
                    throw new Exception("NetworkEventBus subscriber did not receive a Login (publish missing)");
                }
                string expectedSessionId = $"local:{activeSaveId}";
                if (published.SessionId != expectedSessionId)
                {
                    throw new Exception(
                        $"published Login.SessionId='{published.SessionId}', want '{expectedSessionId}'");
                }
                // Same instance the response returned — the publish carries the
                // synthesized Login, not a copy.
                if (!ReferenceEquals(published, response.Data))
                {
                    throw new Exception("published Login is not the same instance returned in the response");
                }
            }
            finally
            {
                eventBus.Unsubscribe(handler);
            }
        }

        private static async UniTask TestDevRequestThrows()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveDb = NewSaveDb(backend);
            var saveBackend = new LocalSaveBackend(backend, clock, new FS1.Cms.CmsProvider(), saveDb);
            var eventBus = new NetworkEventBus();
            var steamProvider = new FakeSteamIdProvider(TestSteamId);
            var authBackend = new LocalAuthBackend(backend, steamProvider, clock, eventBus, saveBackend, saveDb, new LocalUserModel());

            bool threw = false;
            try
            {
                await authBackend.AuthenticateAsync(
                    new DevAuthRequest("alice", "pw1234"), CancellationToken.None);
            }
            catch (ArgumentException)
            {
                threw = true;
            }

            if (!threw)
            {
                throw new Exception("DevAuthRequest did not throw ArgumentException on LocalAuthBackend");
            }
        }

        private static async UniTask TestNoActiveContextFails()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveDb = NewSaveDb(backend);
            var saveBackend = new LocalSaveBackend(backend, clock, new FS1.Cms.CmsProvider(), saveDb);
            var eventBus = new NetworkEventBus();
            var steamProvider = new FakeSteamIdProvider(TestSteamId);
            var authBackend = new LocalAuthBackend(backend, steamProvider, clock, eventBus, saveBackend, saveDb, new LocalUserModel());

            // Create a save (sets context), then clear it so auth sees no context.
            clock.UpdateFromServerSec(1_700_000_000L);
            await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            backend.ClearActiveContext();
            if (backend.HasActiveContext)
            {
                throw new Exception("precondition: context not cleared");
            }

            NetworkResponse<Login> response =
                await authBackend.AuthenticateAsync(new SteamAuthRequest(), CancellationToken.None);

            if (response.IsSuccess)
            {
                throw new Exception("SteamAuth without active context unexpectedly succeeded");
            }
            // The backend returns a typed InvalidState error in this path.
            EErrorCode code = response.ErrorData?.Info?.Code ?? EErrorCode.NoError;
            if (code != EErrorCode.InvalidState)
            {
                throw new Exception($"ErrorData code={code}, want InvalidState");
            }
        }

        private static async UniTask TestPrologueSeenSynthesis()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveDb = NewSaveDb(backend);
            var saveBackend = new LocalSaveBackend(backend, clock, new FS1.Cms.CmsProvider(), saveDb);
            var eventBus = new NetworkEventBus();
            var steamProvider = new FakeSteamIdProvider(TestSteamId);
            var authBackend = new LocalAuthBackend(backend, steamProvider, clock, eventBus, saveBackend, saveDb, new LocalUserModel());

            clock.UpdateFromServerSec(1_700_000_000L);
            NewSaveResult created = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!created.IsSuccess)
            {
                throw new Exception($"precondition create failed: {created.Error}");
            }

            // Fresh save: users.is_prologue_seen seeds 0 (column DEFAULT) — the
            // synthesized Login must carry false so the prologue plays.
            NetworkResponse<Login> first =
                await authBackend.AuthenticateAsync(new SteamAuthRequest(), CancellationToken.None);
            if (!first.IsSuccess)
            {
                throw new Exception("first auth failed");
            }
            if (first.Data.IsPrologueSeen)
            {
                throw new Exception("fresh save synthesized IsPrologueSeen=true, want false");
            }

            // Record completion (the LocalPrologueBackend write path) and re-auth —
            // the flag must round-trip into the next synthesized Login (= the next
            // login skips the prologue). The ACK is gated on store-completeness
            // (LocalStoreCompletion, the localbackend ValidateStoreComplete mirror); this test
            // does not run the status sweep, so latch completion manually to reproduce the
            // post-sweep state the real prologue cutscene runs in.
            var storeCompletion = new LocalStoreCompletion();
            storeCompletion.MarkComplete(backend.ActiveSaveId.Value);
            var prologueBackend = new LocalPrologueBackend(backend, saveDb, eventBus, storeCompletion);
            NetworkResponse<PrologueCompleted> done = await prologueBackend.CompleteAsync();
            if (!done.IsSuccess)
            {
                throw new Exception("LocalPrologueBackend.CompleteAsync failed");
            }
            // Idempotent second call must also be OK (the replayed-ACK contract).
            NetworkResponse<PrologueCompleted> again = await prologueBackend.CompleteAsync();
            if (!again.IsSuccess)
            {
                throw new Exception("idempotent second CompleteAsync failed");
            }

            NetworkResponse<Login> second =
                await authBackend.AuthenticateAsync(new SteamAuthRequest(), CancellationToken.None);
            if (!second.IsSuccess)
            {
                throw new Exception("second auth failed");
            }
            if (!second.Data.IsPrologueSeen)
            {
                throw new Exception("completed save synthesized IsPrologueSeen=false, want true");
            }
        }

        // The localbackend ValidateStoreComplete gate (LocalStoreCompletion): the prologue ACK
        // must reject while the login status sweep has not latched completion for the active
        // save, and succeed once it has. Mirrors go handlePrologueCompleted's
        // rtutil.ValidateStoreComplete(s.Store()) call.
        private static async UniTask TestPrologueRejectsWhenStoreIncomplete()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveDb = NewSaveDb(backend);
            var saveBackend = new LocalSaveBackend(backend, clock, new FS1.Cms.CmsProvider(), saveDb);
            var eventBus = new NetworkEventBus();

            clock.UpdateFromServerSec(1_700_000_000L);
            NewSaveResult created = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!created.IsSuccess)
            {
                throw new Exception($"precondition create failed: {created.Error}");
            }

            // Active context is set (Create succeeded) but the status sweep never ran, so
            // the completion latch is unmarked → the ACK must reject with InvalidState (the
            // localbackend store-complete gate, not the active-context guard above it).
            var storeCompletion = new LocalStoreCompletion();
            var prologueBackend = new LocalPrologueBackend(backend, saveDb, eventBus, storeCompletion);
            NetworkResponse<PrologueCompleted> rejected = await prologueBackend.CompleteAsync();
            if (rejected.IsSuccess)
            {
                throw new Exception("prologue ACK succeeded with incomplete store, want reject");
            }
            EErrorCode code = rejected.ErrorData?.Info?.Code ?? EErrorCode.NoError;
            if (code != EErrorCode.InvalidState)
            {
                throw new Exception($"incomplete-store reject code={code}, want InvalidState");
            }

            // Latch completion for this save (what the sweep does) → the same ACK succeeds:
            // the gate opens exactly when the sweep has finished.
            storeCompletion.MarkComplete(backend.ActiveSaveId.Value);
            NetworkResponse<PrologueCompleted> ok = await prologueBackend.CompleteAsync();
            if (!ok.IsSuccess)
            {
                throw new Exception("prologue ACK rejected after store marked complete, want success");
            }
        }

        // Regression guard: the synthesized Login must carry users.homestead_expansion_count so a
        // re-login does NOT reset the owned area / 공관 popup. LocalUserBackend.ExpandTileAsync
        // persists the column; LocalAuthBackend must read it back (the go server's newLoginPacket
        // sets it from s.HomesteadExpansionCount()). The bug this guards: the count was hardcoded 0
        // in the synthesized Login, so every re-login looked like the expansion never happened.
        private static async UniTask TestHomesteadExpansionCountSynthesis()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveDb = NewSaveDb(backend);
            var saveBackend = new LocalSaveBackend(backend, clock, new FS1.Cms.CmsProvider(), saveDb);
            var eventBus = new NetworkEventBus();
            var steamProvider = new FakeSteamIdProvider(TestSteamId);
            var authBackend = new LocalAuthBackend(backend, steamProvider, clock, eventBus, saveBackend, saveDb, new LocalUserModel());

            clock.UpdateFromServerSec(1_700_000_000L);
            NewSaveResult created = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!created.IsSuccess)
            {
                throw new Exception($"precondition create failed: {created.Error}");
            }
            SaveId activeSaveId = backend.ActiveSaveId.Value;

            // A fresh save seeds homestead_expansion_count = 0 (column DEFAULT). Write a non-zero
            // value directly (white-box) to stand in for a prior ExpandTileAsync, so this test
            // isolates the login-read regression and needs no CMS TileExpansion data. Drain the
            // async pool first so a second raw handle can open the file; the backend reopens on auth.
            const int seededCount = 3;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                raw.Execute(
                    "UPDATE users SET homestead_expansion_count = ? WHERE user_id = ?",
                    seededCount, activeSaveId.Value);
            }

            NetworkResponse<Login> response =
                await authBackend.AuthenticateAsync(new SteamAuthRequest(), CancellationToken.None);
            if (!response.IsSuccess)
            {
                throw new Exception($"auth failed (ErrorData={response.ErrorData?.Info?.Code})");
            }
            if (response.Data.HomesteadExpansionCount != seededCount)
            {
                throw new Exception(
                    $"synthesized Login.HomesteadExpansionCount={response.Data.HomesteadExpansionCount}, " +
                    $"want {seededCount} (login must read users.homestead_expansion_count)");
            }
        }

        // --- Fakes & helpers ---

        // Minimal ISteamIdProvider that returns a fixed TEST SteamID so the auth
        // path runs with a deterministic, non-real account. Never returns 0.
        private sealed class FakeSteamIdProvider : ISteamIdProvider
        {
            private readonly ulong steamId;

            public FakeSteamIdProvider(ulong steamId)
            {
                this.steamId = steamId;
            }

            public UniTask<ulong> GetSteamIdAsync(CancellationToken ct)
            {
                return UniTask.FromResult(steamId);
            }
        }

        // Opens our OWN raw (synchronous) connection to the test DB for the
        // last_login_dt white-box assertion; the caller must drain/reset the async pool
        // first so the file is unlocked for a second handle.
        private static SQLite.SQLiteConnection OpenRaw()
        {
            // Backend default (editor) mode is plaintext (see LocalBackend.encrypt), so white-box inspection opens the same unencrypted .editor.db with no key.
            var connString = new SQLite.SQLiteConnectionString(
                System.IO.Path.Combine(
                    Application.persistentDataPath, $"LocalBackend_{TestSteamId}.editor.db"),
                SQLite.SQLiteOpenFlags.Create | SQLite.SQLiteOpenFlags.ReadWrite | SQLite.SQLiteOpenFlags.FullMutex,
                storeDateTimeAsTicks: false,
                key: null);
            return new SQLite.SQLiteConnection(connString);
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
                new LocalMailDatabase(backend, new LocalItemDatabase(backend)));
        }

    }
}
#endif
