using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Navigation;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network;
using FS1.Backend;
using FS1.Network.Clients;
using FS1.Network.Core;
using FS1.Network.E2C;
using FS1.Network.L2C;
using FS1.Network.Errors;
using FS1.ViewModels.Login;
using UnityEditor;
using UnityEngine;
using FS1.Backend.Dto;

namespace FS1.Editor.Diagnostics
{
    // Phase I follow-up — SessionRecoveryManager 의 회복 흐름 단위 검증.
    //
    // 검증 영역:
    //   - jitter 범위 (jitterMaxMs=0 일 때 delay 없음)
    //   - 재진입 가드 (recoveryInProgress flag 가 동시 호출 차단)
    //   - dead-code 가드 (statusClient default null 제거 회귀 방지)
    //   - branch:
    //     * EnableGateway=false → IStatusClient.ReqStatus 미호출
    //     * EnableGateway=true + ReqStatus 성공 → NetworkConfig.SetRuntime* 적용
    //     * HasDevCredential=false → LoadLogin 직접
    //     * HasDevCredential=true + 자동 re-login 성공 → LoadAllAsync + LoadHomestead
    //     * 자동 re-login 401 → credentialStore.Clear() + LoadLogin
    //     * 자동 re-login 500 → credential 보존 (Clear() 미호출) + LoadLogin
    //
    // 5xx 분기 통합 검토 (코드 리뷰 결과 — runtime test 불필요):
    //   NetworkClientBase.HandleError 가 4-mode 로 분기되어 있음:
    //     Mode 1 (401)  → ClearSession + OnSessionExpired (재로그인 트리거)
    //     Mode 2 (0)    → ClearSession + OnSessionExpired (URL unreachable)
    //     Mode 3 (5xx)  → OnTransientServerError (별도 event, session 보존)
    //     Mode 4 (4xx)  → OnServerError + onError callback
    //   5xx 는 OnSessionExpired 를 발생시키지 않으므로 SessionRecoveryManager 가
    //   transient 장애에 잘못 trigger 되지 않는다. 이는 SendWithRetry 와 함께 thundering-
    //   herd 회피 정책의 일부 (NetworkClientBase.cs 의 Codex Finding 3 설계).
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run SessionRecoveryManager Tests" 또는
    //   unity-cli exec "FS1.Editor.Diagnostics.RunSessionRecoveryManagerTests.RunAllTests();"
    public static class RunSessionRecoveryManagerTests
    {
        [MenuItem("FS1/Test/Run SessionRecoveryManager Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== SessionRecoveryManager 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            await Run("ctor: statusClient 가 항상 비-null (dead-code guard)",
                TestCtorNonNullStatusClient, v => passed += v, e => failed += e);

            await Run("lifecycle: Initialize 호출 전엔 OnSessionExpired 구독 없음",
                TestInitializeRequiredForSubscription, v => passed += v, e => failed += e);

            await Run("jitter: jitterMaxMs=0 일 때 delay 호출 안 됨",
                TestJitterZero, v => passed += v, e => failed += e);

            await Run("재진입: HandleSessionExpired 연속 2회 → LoadX 카운터 == 1",
                TestReentryGuard, v => passed += v, e => failed += e);

            await Run("branch: EnableGateway=false → ReqStatus 미호출",
                TestGatewayDisabledSkipsStatus, v => passed += v, e => failed += e);

            await Run("branch: EnableGateway=true + status 성공 → SetRuntime* 적용",
                TestGatewayEnabledAppliesUrls, v => passed += v, e => failed += e);

            await Run("boot: ResolveGatewayUrlsIfEnabledAsync EnableGateway=true → SetRuntime* 적용",
                TestBootGatewayEnabledAppliesUrls, v => passed += v, e => failed += e);

            await Run("boot: ResolveGatewayUrlsIfEnabledAsync EnableGateway=false → ReqStatus 미호출",
                TestBootGatewayDisabledSkipsStatus, v => passed += v, e => failed += e);

            await Run("boot: ResolveGatewayUrlsIfEnabledAsync Steam → ReqStatus 미호출",
                TestBootSteamSkipsStatus, v => passed += v, e => failed += e);

            await Run("branch: HasDevCredential=false → LoadLogin",
                TestNoCredentialGoesToLogin, v => passed += v, e => failed += e);

            await Run("branch: 자동 re-login 성공 → LoadAllAsync + LoadHomestead",
                TestAutoReloginSuccess, v => passed += v, e => failed += e);

            await Run("branch: re-login 401 → credentialStore.Clear() + LoadLogin",
                TestAutoRelogin401ClearsCredential, v => passed += v, e => failed += e);

            await Run("branch: re-login 500 → credential 보존 + LoadLogin (transient)",
                TestAutoRelogin500PreservesCredential, v => passed += v, e => failed += e);

            await Run("BeginExternalLogin: HandleSessionExpired 차단",
                TestBeginExternalLoginBlocksHandleSessionExpired, v => passed += v, e => failed += e);

            await Run("EndExternalLogin: 다시 HandleSessionExpired 허용",
                TestEndExternalLoginAllowsHandleSessionExpired, v => passed += v, e => failed += e);

            await Run("LoginViewModel.LoginAsync: BeginExternalLogin/EndExternalLogin 로 wrap",
                TestLoginViewModelWrapsWithBeginEnd, v => passed += v, e => failed += e);

            await Run("LoginViewModel.LoginAsync: AuthenticateAsync 전에 gateway 해석(status→devlogin 순서)",
                TestLoginViewModelResolvesGatewayBeforeAuth, v => passed += v, e => failed += e);

            Debug.Log($"=== SessionRecoveryManager 테스트 완료: {passed} passed, {failed} failed ===");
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

        private static async UniTask TestInitializeRequiredForSubscription()
        {
            // 회귀 가드: lobby.OnSessionExpired 구독은 ctor 가 아니라 Initialize()
            // 안에서 일어난다 (VContainer entry-point 패턴). Initialize 없이 생성만
            // 한 manager 에 SessionExpired 가 발화돼도 RunRecoveryAsync 가 trigger
            // 되지 않아야 한다 — 만약 누군가 ctor 안으로 다시 구독을 옮기면 (이전의
            // 부수효과 회귀) 이 테스트가 실패한다.
            var fakes = new TestFakes();
            using (var mgr = fakes.NewManagerWithoutInitialize())
            {
                fakes.Lobby.RaiseOnSessionExpired();
                // recovery 가 Forget() 으로 동작하므로 task 가 진행할 기회를 한 번 yield.
                await UniTask.Yield();
                int total = fakes.GameScene.LoadLoginCalls + fakes.GameScene.LoadHomesteadCalls;
                if (total != 0)
                {
                    throw new Exception(
                        $"Initialize 호출 없이도 recovery 가 트리거됨 (LoadLogin={fakes.GameScene.LoadLoginCalls}, " +
                        $"LoadHomestead={fakes.GameScene.LoadHomesteadCalls}). ctor side-effect 회귀 의심.");
                }
            }
        }

        private static async UniTask TestCtorNonNullStatusClient()
        {
            // dead-code guard: statusClient 가 default null 일 때 ctor 가 throw 하지
            // 않고 정상 진행해야 한다 (이전엔 [InjectOptional] 패턴이라 ctor 가 null
            // 받아도 OK 였고, 현재는 항상 non-null 이 보장되지만 회귀 가드용).
            var fakes = new TestFakes();
            using (var mgr = fakes.NewManager())
            {
                if (mgr == null)
                {
                    throw new Exception("ctor returned null");
                }
            }
            await UniTask.CompletedTask;
        }

        private static async UniTask TestJitterZero()
        {
            // jitterMaxMs=0 → Random.Range(0, 1) == 0 → if(delay>0) 분기로 await
            // UniTask.Delay 미호출. 전체 flow 가 결정적으로 빠르게 끝남.
            // 측정: RunRecoveryAsync 완료까지 < 100ms (real-clock).
            var fakes = new TestFakes();
            // Credential 없음 → 곧바로 LoadLogin 분기 → delay 외 별다른 await 없음.
            using (var mgr = fakes.NewManager())
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                await mgr.RunRecoveryAsync();
                sw.Stop();
                if (sw.ElapsedMilliseconds > 100)
                {
                    throw new Exception($"recovery took {sw.ElapsedMilliseconds}ms with jitterMaxMs=0 (expected <100ms)");
                }
            }
        }

        private static async UniTask TestReentryGuard()
        {
            // HandleSessionExpired x2 — 첫 호출이 recoveryInProgress=true 로 셋업하고
            // Forget() 됨. 두 번째 호출은 flag 보고 skip. 결과적으로 LoadX 호출이
            // 정확히 1회.
            //
            // 결정성: status 호출을 TCS 로 blocking 시켜 첫 flow 가 yield 한 상태에서
            // 두 번째 호출이 진행. 모든 fake 가 fully-synchronous 면 첫 flow 가
            // HandleSessionExpired 반환 전에 완료되어 flag 가 다시 false 가 됨 → guard
            // 무효화 (test design 결함). TCS pause 로 first flow 가 in-progress 상태
            // 유지하는 동안 두 번째 호출.
            var fakes = new TestFakes
            {
                GatewayConfig = new FakeGatewayConfig { EnableGatewayValue = true },
            };
            var statusGate = new UniTaskCompletionSource<NetworkResponse<Status>>();
            fakes.StatusClient.ReqStatusImpl = () => statusGate.Task;

            using (var mgr = fakes.NewManager())
            {
                // 1st call → CallStatusAndApplyUrls 내부에서 statusGate.Task 에서 yield.
                mgr.HandleSessionExpired();
                // yield 가 실제로 일어나도록 한 frame 양보.
                await UniTask.Yield();
                // 2nd call — 첫 flow 가 status 응답을 기다리는 동안 진입. guard 가
                // 잡아야 함 → LoadX 카운터 증가 없음.
                mgr.HandleSessionExpired();
                await UniTask.Yield();

                // 첫 flow 풀어줌 → LoadLogin 1회 호출되고 flag false 로 restore.
                statusGate.TrySetResult(new NetworkResponse<Status> { IsSuccess = true, Data = new Status() });
                await fakes.GameScene.WaitForAnyLoadAsync(TimeSpan.FromSeconds(2));

                // Guard 가 깨졌으면 두 번째 RunRecoveryAsync 가 동시에 진행돼 LoadX
                // 가 2회 fire 될 수 있다. 고정 횟수의 Yield 만으로는 slow runner 에서
                // 두 번째 호출이 도착하기 전 검증해버릴 위험 → bounded loop 로 변경.
                // 최대 ~500ms (250 iterations) 동안 polling 하며 추가 LoadX 가 발생하는지
                // 확인. 발생하지 않으면 guard OK.
                var pollSw = System.Diagnostics.Stopwatch.StartNew();
                while (pollSw.ElapsedMilliseconds < 500)
                {
                    int liveTotal = fakes.GameScene.LoadLoginCalls + fakes.GameScene.LoadHomesteadCalls;
                    if (liveTotal > 1)
                    {
                        throw new Exception($"LoadX total={liveTotal}, expected 1 (re-entry guard 깨짐 — extra load fired)");
                    }
                    await UniTask.Yield();
                }
                int total = fakes.GameScene.LoadLoginCalls + fakes.GameScene.LoadHomesteadCalls;
                if (total != 1)
                {
                    throw new Exception($"LoadX total={total}, expected 1 (re-entry guard 깨짐)");
                }
            }
        }

        private static async UniTask TestGatewayDisabledSkipsStatus()
        {
            var fakes = new TestFakes
            {
                GatewayConfig = new FakeGatewayConfig { EnableGatewayValue = false },
            };
            // statusClient.ReqStatus 호출되면 fail.
            fakes.StatusClient.ReqStatusImpl = () =>
                throw new Exception("ReqStatus must not be called when EnableGateway=false");

            using (var mgr = fakes.NewManager())
            {
                await mgr.RunRecoveryAsync();
            }
            // EnableGateway=false → status skip. credentialStore 도 비어있어 LoadLogin 1회.
            if (fakes.GameScene.LoadLoginCalls != 1)
            {
                throw new Exception($"LoadLoginCalls={fakes.GameScene.LoadLoginCalls}, expected 1");
            }
        }

        private static async UniTask TestGatewayEnabledAppliesUrls()
        {
            var fakes = new TestFakes
            {
                GatewayConfig = new FakeGatewayConfig { EnableGatewayValue = true },
            };
            fakes.StatusClient.ReqStatusImpl = () => UniTask.FromResult(
                new NetworkResponse<Status>
                {
                    IsSuccess = true,
                    StatusCode = 200,
                    Data = new Status { ServerUrl = "http://gw-server:9001", ChatUrl = "http://gw-chat:9022" },
                });

            using (var mgr = fakes.NewManager())
            {
                await mgr.RunRecoveryAsync();
            }
            if (fakes.NetworkConfig.ServerAddress != "http://gw-server:9001")
            {
                throw new Exception($"ServerAddress={fakes.NetworkConfig.ServerAddress}, expected http://gw-server:9001");
            }
            if (fakes.NetworkConfig.PushdAddress != "http://gw-chat:9022")
            {
                throw new Exception($"PushdAddress={fakes.NetworkConfig.PushdAddress}, expected http://gw-chat:9022");
            }
        }

        private static async UniTask TestBootGatewayEnabledAppliesUrls()
        {
            // 부팅(최초 로그인) 경로 fix 의 핵심 검증 — LoginViewModel 이 호출하는
            // ResolveGatewayUrlsIfEnabledAsync 가 EnableGateway=true 일 때 ReqStatus
            // 응답의 동적 URL 을 NetworkConfig 에 적용한다. RunRecoveryAsync(세션 복구)
            // 를 거치지 않고 boot 메서드를 직접 호출 — 이게 동작해야 첫 접속이
            // gatewayd 가 준 URL 로 붙는다 (회귀 시 이 테스트가 실패).
            var fakes = new TestFakes
            {
                GatewayConfig = new FakeGatewayConfig { EnableGatewayValue = true },
            };
            fakes.StatusClient.ReqStatusImpl = () => UniTask.FromResult(
                new NetworkResponse<Status>
                {
                    IsSuccess = true,
                    StatusCode = 200,
                    Data = new Status { ServerUrl = "http://gw-server:9001", ChatUrl = "http://gw-chat:9022" },
                });

            using (var mgr = fakes.NewManager())
            {
                await mgr.ResolveGatewayUrlsIfEnabledAsync();
            }
            if (fakes.NetworkConfig.ServerAddress != "http://gw-server:9001")
            {
                throw new Exception($"ServerAddress={fakes.NetworkConfig.ServerAddress}, expected http://gw-server:9001 (boot 경로에서 gatewayd URL 미적용)");
            }
            if (fakes.NetworkConfig.PushdAddress != "http://gw-chat:9022")
            {
                throw new Exception($"PushdAddress={fakes.NetworkConfig.PushdAddress}, expected http://gw-chat:9022");
            }
        }

        private static async UniTask TestBootGatewayDisabledSkipsStatus()
        {
            // EnableGateway=false → boot 경로에서도 ReqStatus 미호출. 호출되면 throw.
            var fakes = new TestFakes
            {
                GatewayConfig = new FakeGatewayConfig { EnableGatewayValue = false },
            };
            fakes.StatusClient.ReqStatusImpl = () =>
                throw new Exception("ReqStatus must not be called when EnableGateway=false (boot path)");

            using (var mgr = fakes.NewManager())
            {
                await mgr.ResolveGatewayUrlsIfEnabledAsync();
            }
            // URL override 미적용 → NetworkConfig SerializeField 기본값 유지.
            if (fakes.NetworkConfig.ServerAddress != "http://127.0.0.1:9001")
            {
                throw new Exception($"ServerAddress={fakes.NetworkConfig.ServerAddress}, expected default http://127.0.0.1:9001 (EnableGateway=false 는 hardcoded URL 유지)");
            }
        }

        private static async UniTask TestBootSteamSkipsStatus()
        {
            // Steam 모드는 gatewayd 제외 기능 — EnableGateway=true 여도 boot 메서드가
            // buildModeState.Current==Steam 가드로 ReqStatus 를 호출하지 않아야 한다.
            var steamState = new BuildModeState();
            steamState.SetCurrent(BuildMode.Steam);
            var fakes = new TestFakes
            {
                GatewayConfig = new FakeGatewayConfig { EnableGatewayValue = true },
                BuildModeState = steamState,
            };
            fakes.StatusClient.ReqStatusImpl = () =>
                throw new Exception("ReqStatus must not be called in Steam mode (gatewayd excluded)");

            using (var mgr = fakes.NewManager())
            {
                await mgr.ResolveGatewayUrlsIfEnabledAsync();
            }
            if (fakes.NetworkConfig.ServerAddress != "http://127.0.0.1:9001")
            {
                throw new Exception($"ServerAddress={fakes.NetworkConfig.ServerAddress}, expected default (Steam 은 gatewayd skip)");
            }
        }

        private static async UniTask TestNoCredentialGoesToLogin()
        {
            var fakes = new TestFakes();
            // CredentialStore.HasDevCredential = false (default)
            using (var mgr = fakes.NewManager())
            {
                await mgr.RunRecoveryAsync();
            }
            if (fakes.Lobby.DevLoginCalls != 0)
            {
                throw new Exception($"ReqDevLogin calls={fakes.Lobby.DevLoginCalls}, expected 0");
            }
            if (fakes.GameScene.LoadLoginCalls != 1 || fakes.GameScene.LoadHomesteadCalls != 0)
            {
                throw new Exception($"LoadLogin={fakes.GameScene.LoadLoginCalls}, LoadHomestead={fakes.GameScene.LoadHomesteadCalls}; expected 1/0");
            }
        }

        private static async UniTask TestAutoReloginSuccess()
        {
            var fakes = new TestFakes();
            fakes.CredentialStore.SaveDevCredential("alice", "pw1234");
            fakes.Lobby.DevLoginImpl = () => UniTask.FromResult(
                new NetworkResponse<Login> { IsSuccess = true, StatusCode = 200, Data = new Login() });

            using (var mgr = fakes.NewManager())
            {
                await mgr.RunRecoveryAsync();
            }
            if (fakes.Lobby.DevLoginCalls != 1)
            {
                throw new Exception($"ReqDevLogin calls={fakes.Lobby.DevLoginCalls}, expected 1");
            }
            if (fakes.StateLoader.LoadAllCalls != 1)
            {
                throw new Exception($"LoadAllAsync calls={fakes.StateLoader.LoadAllCalls}, expected 1");
            }
            if (fakes.GameScene.LoadHomesteadCalls != 1 || fakes.GameScene.LoadLoginCalls != 0)
            {
                throw new Exception($"LoadHomestead={fakes.GameScene.LoadHomesteadCalls}, LoadLogin={fakes.GameScene.LoadLoginCalls}; expected 1/0");
            }
        }

        private static async UniTask TestAutoRelogin401ClearsCredential()
        {
            var fakes = new TestFakes();
            fakes.CredentialStore.SaveDevCredential("alice", "pw1234");
            fakes.Lobby.DevLoginImpl = () => UniTask.FromResult(
                new NetworkResponse<Login> { IsSuccess = false, StatusCode = 401 });

            using (var mgr = fakes.NewManager())
            {
                await mgr.RunRecoveryAsync();
            }
            if (fakes.CredentialStore.ClearCalls != 1)
            {
                throw new Exception($"credentialStore.Clear calls={fakes.CredentialStore.ClearCalls}, expected 1 (401 must invalidate stored credential)");
            }
            if (fakes.GameScene.LoadLoginCalls != 1)
            {
                throw new Exception($"LoadLoginCalls={fakes.GameScene.LoadLoginCalls}, expected 1");
            }
        }

        private static async UniTask TestLoginViewModelWrapsWithBeginEnd()
        {
            // LoginViewModel.LoginAsync 의 try/finally 가 sessionRecovery.BeginExternalLogin
            // / EndExternalLogin 을 호출하는지 contract 검증. 직접 flag 접근 대신 side
            // effect 로 추론:
            //   1. LoginAsync 가 ReqDevLogin 에서 yield 한 상태에서 HandleSessionExpired
            //      → external-login window 라 skip (LoadX 카운터 변경 없음).
            //   2. ReqDevLogin 완료 + LoginAsync 의 finally 실행 후 HandleSessionExpired
            //      → 정상 진행 (LoadX 카운터 증가).
            // ctor signature 회귀 (SessionRecoveryManager 인자 제거) 가드도 함께.
            var fakes = new TestFakes();
            var devLoginGate = new UniTaskCompletionSource<NetworkResponse<Login>>();
            fakes.Lobby.DevLoginImpl = () => devLoginGate.Task;

            using (var mgr = fakes.NewManager())
            {
                // LoginViewModel no longer injects ILobbyClient directly — it uses
                // IAuthBackend. The fake backend delegates to fakes.Lobby so that
                // DevLoginCalls and DevLoginImpl tracking stays intact.
                IAuthBackend fakeBackend = new FakeAuthBackend(fakes.Lobby);
                // BuildModeService wraps a fresh BuildModeState; mode is set by
                // LoginAsync(BuildMode.Dev) so the write path is exercised.
                IBuildModeService fakeBuildModeService =
                    new BuildModeService(new BuildModeState());
                var loginVm = new LoginViewModel(
                    fakeBackend, fakes.GameScene, fakes.CredentialStore,
                    fakes.StateLoader, mgr, fakeBuildModeService,
                    // Prologue deps — never reached on these failure-path flows
                    // (the gating branch only runs on login success).
                    new FakeAccountStore(), new FakePrologueOverlay(), new FakePrologueBackend());
                loginVm.Account.Value = "alice";
                loginVm.Password.Value = "pw1234";

                var loginTask = loginVm.LoginAsync(BuildMode.Dev);
                // ReqDevLogin await 까지 진행되도록 한 frame yield.
                await UniTask.Yield();

                // 외부 로그인 window 안에서 OnSessionExpired 가 도착해도 skip.
                mgr.HandleSessionExpired();
                await UniTask.Yield();
                int totalDuring = fakes.GameScene.LoadLoginCalls + fakes.GameScene.LoadHomesteadCalls;
                if (totalDuring != 0)
                {
                    throw new Exception(
                        $"LoadX during external login = {totalDuring}, expected 0 (BeginExternalLogin must block during await)");
                }

                // ReqDevLogin 풀어줌 — failure path 로 (LoginAsync 가 LoadX 안 함).
                // 그러면 LoginAsync 가 finally 까지 도달해 EndExternalLogin 호출.
                devLoginGate.TrySetResult(new NetworkResponse<Login>
                {
                    IsSuccess = false,
                    StatusCode = 500,
                });
                await loginTask;

                // EndExternalLogin 후 HandleSessionExpired 가 정상 진행.
                mgr.HandleSessionExpired();
                await fakes.GameScene.WaitForAnyLoadAsync(TimeSpan.FromSeconds(2));
                int totalAfter = fakes.GameScene.LoadLoginCalls + fakes.GameScene.LoadHomesteadCalls;
                if (totalAfter != 1)
                {
                    throw new Exception(
                        $"LoadX after LoginAsync finally = {totalAfter}, expected 1 (EndExternalLogin must restore)");
                }
            }
        }

        private static async UniTask TestLoginViewModelResolvesGatewayBeforeAuth()
        {
            // 회귀 가드 (boot fix 의 실제 한 줄): LoginViewModel.LoginAsync 가
            // AuthenticateAsync *이전에* ResolveGatewayUrlsIfEnabledAsync 를 호출해야
            // gatewayd 가 준 URL 로 첫 로그인이 붙는다. 그 한 줄이 삭제되거나 순서가
            // 뒤바뀌면(또는 status 가 아예 호출되지 않으면) 이 테스트가 실패한다.
            // 다른 boot 테스트들은 메서드를 직접 호출하므로 이 wiring 회귀는 못 잡는다.
            var order = new List<string>();
            var fakes = new TestFakes
            {
                GatewayConfig = new FakeGatewayConfig { EnableGatewayValue = true },
            };
            fakes.StatusClient.ReqStatusImpl = () =>
            {
                order.Add("status");
                return UniTask.FromResult(new NetworkResponse<Status>
                {
                    IsSuccess = true,
                    StatusCode = 200,
                    Data = new Status { ServerUrl = "http://gw-server:9001" },
                });
            };
            fakes.Lobby.DevLoginImpl = () =>
            {
                order.Add("devlogin");
                // 실패(500)로 두어 LoadHomestead/scene 전이 없이 흐름만 검증.
                return UniTask.FromResult(new NetworkResponse<Login> { IsSuccess = false, StatusCode = 500 });
            };

            using (var mgr = fakes.NewManager())
            {
                IAuthBackend fakeBackend = new FakeAuthBackend(fakes.Lobby);
                IBuildModeService fakeBuildModeService =
                    new BuildModeService(new BuildModeState());
                var loginVm = new LoginViewModel(
                    fakeBackend, fakes.GameScene, fakes.CredentialStore,
                    fakes.StateLoader, mgr, fakeBuildModeService,
                    // Prologue deps — never reached on these failure-path flows
                    // (the gating branch only runs on login success).
                    new FakeAccountStore(), new FakePrologueOverlay(), new FakePrologueBackend());
                loginVm.Account.Value = "alice";
                loginVm.Password.Value = "pw1234";

                await loginVm.LoginAsync(BuildMode.Dev);
            }

            if (order.Count < 2 || order[0] != "status" || order[1] != "devlogin")
            {
                throw new Exception(
                    $"call order = [{string.Join(", ", order)}], expected [status, devlogin] " +
                    "(LoginViewModel 이 AuthenticateAsync 전에 ResolveGatewayUrlsIfEnabledAsync 를 호출해야 함)");
            }
        }

        private static async UniTask TestBeginExternalLoginBlocksHandleSessionExpired()
        {
            // External-login window 동안 HandleSessionExpired 가 RunRecoveryAsync 를
            // 스폰하지 않음. LoginViewModel.LoginAsync 가 try/finally 로 wrap 하는
            // 동안 OnSessionExpired 가 도착해도 parallel recovery 차단 — scene 전이
            // 2회 race 방지 (Step 3 MEDIUM #1).
            var fakes = new TestFakes();
            using (var mgr = fakes.NewManager())
            {
                mgr.BeginExternalLogin();
                mgr.HandleSessionExpired(); // skip — external login in progress
                // 한 frame yield — 만약 가드가 깨졌으면 RunRecoveryAsync 가 진행해서
                // fake gameScene.LoadX 가 fire 됨.
                await UniTask.Yield();
                await UniTask.Yield();
                int total = fakes.GameScene.LoadLoginCalls + fakes.GameScene.LoadHomesteadCalls;
                if (total != 0)
                {
                    throw new Exception($"LoadX total={total}, expected 0 (BeginExternalLogin must block recovery)");
                }
            }
        }

        private static async UniTask TestEndExternalLoginAllowsHandleSessionExpired()
        {
            // BeginExternalLogin → EndExternalLogin 후 HandleSessionExpired 가 정상
            // 진행. flag toggle 정합성 검증.
            var fakes = new TestFakes();
            using (var mgr = fakes.NewManager())
            {
                mgr.BeginExternalLogin();
                mgr.EndExternalLogin();
                mgr.HandleSessionExpired(); // 이제 진행해야 함
                // 완료 대기 — fake GameScene WaitForAnyLoadAsync 이용.
                await fakes.GameScene.WaitForAnyLoadAsync(TimeSpan.FromSeconds(2));
                int total = fakes.GameScene.LoadLoginCalls + fakes.GameScene.LoadHomesteadCalls;
                if (total != 1)
                {
                    throw new Exception($"LoadX total={total}, expected 1 (EndExternalLogin must restore recovery)");
                }
            }
        }

        private static async UniTask TestAutoRelogin500PreservesCredential()
        {
            // HIGH #2 회귀 가드 — transient 5xx 가 credential 을 wipe 하면 안 됨.
            // (마찬가지로 status=0 network failure 도 동일하게 보존이 옳음.)
            var fakes = new TestFakes();
            fakes.CredentialStore.SaveDevCredential("alice", "pw1234");
            fakes.Lobby.DevLoginImpl = () => UniTask.FromResult(
                new NetworkResponse<Login> { IsSuccess = false, StatusCode = 500 });

            using (var mgr = fakes.NewManager())
            {
                await mgr.RunRecoveryAsync();
            }
            if (fakes.CredentialStore.ClearCalls != 0)
            {
                throw new Exception($"credentialStore.Clear calls={fakes.CredentialStore.ClearCalls}, expected 0 (transient 5xx 는 credential 보존)");
            }
            if (!fakes.CredentialStore.HasDevCredential)
            {
                throw new Exception("HasDevCredential=false after 500, expected true (credential 가 보존되어야 다음 시도 가능)");
            }
            if (fakes.GameScene.LoadLoginCalls != 1)
            {
                throw new Exception($"LoadLoginCalls={fakes.GameScene.LoadLoginCalls}, expected 1");
            }
        }

        // --- Test fakes ---

        // TestFakes 가 모든 fake 의 생성 + SessionRecoveryManager 의 deps wiring 을 담당.
        // 각 테스트가 필요한 fake field 만 override (e.g. GatewayConfig, Lobby.DevLoginImpl).
        private sealed class TestFakes
        {
            public FakeLobbyClient Lobby { get; } = new FakeLobbyClient();
            public FakeStatusClient StatusClient { get; } = new FakeStatusClient();
            public FakeGameSceneService GameScene { get; } = new FakeGameSceneService();
            public FakeAuthCredentialStore CredentialStore { get; } = new FakeAuthCredentialStore();
            public FakeStateLoader StateLoader { get; } = new FakeStateLoader();
            public FakeGatewayConfig GatewayConfig { get; set; } = new FakeGatewayConfig { EnableGatewayValue = false };
            public NetworkConfig NetworkConfig { get; } = ScriptableObject.CreateInstance<NetworkConfig>();

            // 기본 Dev — boot 경로의 Steam 가드를 검증하는 테스트만 Steam 으로 교체.
            public BuildModeState BuildModeState { get; set; } = new BuildModeState();

            // delayPolicy 기본값은 SessionRecoveryOptions(0) 의 random 정책 — 즉
            // Random.Range(0, 1) == 0 으로 단축되어 delay 가 실제로 발생하지 않는다.
            // 따라서 ms 단위 timing 의존성 없이 동기적으로 흐른다. Initialize() 도
            // helper 안에서 호출 — 모든 테스트가 "lifecycle 이 시작된 manager" 를
            // 받도록 단일 진입점을 유지. 단, "Initialize 없이 생성만 한" 상태를
            // 검증해야 하는 테스트는 NewManagerWithoutInitialize 를 쓴다.
            public SessionRecoveryManager NewManager(ISessionRecoveryDelayPolicy delayPolicy = null)
            {
                var mgr = NewManagerWithoutInitialize(delayPolicy);
                mgr.Initialize();
                return mgr;
            }

            public SessionRecoveryManager NewManagerWithoutInitialize(ISessionRecoveryDelayPolicy delayPolicy = null)
            {
                var policy = delayPolicy
                    ?? new RandomSessionRecoveryDelayPolicy(new SessionRecoveryOptions(0));
                // BuildModeState defaults to BuildMode.Dev so the Steam guard is
                // inert and all existing recovery tests remain green; the boot-path
                // Steam test overrides it to BuildMode.Steam via fakes.BuildModeState.
                return new SessionRecoveryManager(
                    Lobby, NetworkConfig, GatewayConfig, GameScene, CredentialStore,
                    StateLoader, StatusClient, policy, BuildModeState);
            }
        }

        // Thin IAuthBackend wrapper that delegates to FakeLobbyClient so that
        // DevLoginCalls / DevLoginImpl tracking stays intact for the one test that
        // creates a LoginViewModel (the external-login guard test).
        private sealed class FakeAuthBackend : IAuthBackend
        {
            private readonly FakeLobbyClient lobby;

            public FakeAuthBackend(FakeLobbyClient lobby)
            {
                this.lobby = lobby;
            }

            public UniTask<NetworkResponse<Login>> AuthenticateAsync(
                IAuthRequest request, CancellationToken ct)
            {
                var dev = (DevAuthRequest)request;
                return lobby.ReqDevLogin(dev.Account, dev.Password);
            }
        }

        // ILobbyClient 의 14 메서드 중 본 테스트가 호출하는 것: ReqDevLogin + OnSessionExpired
        // event. 그 외 메서드는 호출되면 안 됨 → NotImplementedException 으로 catch.
        private sealed class FakeLobbyClient : ILobbyClient
        {
            public NetworkSession Session => null;
            public event Action OnSessionExpired;
            public event Action<string> OnNetworkError;
            public event Action<Proto> OnServerError;

            public int DevLoginCalls;
            public Func<UniTask<NetworkResponse<Login>>> DevLoginImpl;

            public void RaiseOnSessionExpired() => OnSessionExpired?.Invoke();

            // ReferenceAssemblyCompatibility — unused events accessed via reflection
            // would warn. Reference them once so the compiler is happy.
            private void _UnusedEventTouch()
            {
                OnNetworkError?.Invoke("");
                OnServerError?.Invoke(null);
            }

            public void On<T>(Action<T> handler) { }
            public void Off<T>(Action<T> handler) { }

            public UniTask<NetworkResponse<Login>> ReqDevLogin(string account, string password,
                Action<Login> onSuccess = null, Action<Proto> onError = null)
            {
                DevLoginCalls++;
                return DevLoginImpl != null
                    ? DevLoginImpl()
                    : UniTask.FromResult(new NetworkResponse<Login> { IsSuccess = true, StatusCode = 200, Data = new Login() });
            }

            // 이하는 본 테스트가 호출하지 않는 메서드들. 호출되면 명시적 실패.
            public UniTask<NetworkResponse<Pong>> ReqPing() =>
                throw new NotImplementedException("ReqPing should not be called");

            public UniTask<NetworkResponse<ItemStatus>> ReqItemStatus(
                Action<ItemStatus> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqItemStatus should not be called");

            public UniTask<NetworkResponse<FacilityStatus>> ReqFacilityStatus(
                Action<FacilityStatus> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqFacilityStatus should not be called");

            public UniTask<NetworkResponse<FacilityKeep>> ReqFacilityKeep(
                FacilityId facilityId,
                Action<FacilityKeep> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqFacilityKeep should not be called");

            public UniTask<NetworkResponse<FacilityMove>> ReqFacilityMove(
                FacilityId facilityId, int posX, int posY, int direction,
                Action<FacilityMove> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqFacilityMove should not be called");

            public UniTask<NetworkResponse<FacilityBuy>> ReqFacilityBuy(
                FacilityNo facilityNo, int posX, int posY, int direction, EFacilityState state,
                Action<FacilityBuy> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqFacilityBuy should not be called");

            public UniTask<NetworkResponse<TradePortStatus>> ReqTradePortStatus(
                PortNo portNo,
                Action<TradePortStatus> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqTradePortStatus should not be called");

            public UniTask<NetworkResponse<TradeBuy>> ReqTradeBuy(
                PortNo portNo, GoodsNo goodsNo, int price, int count,
                Action<TradeBuy> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqTradeBuy should not be called");
            public UniTask<NetworkResponse<TradeSell>> ReqTradeSell(
                PortNo portNo, GoodsNo goodsNo, int price, int count,
                Action<TradeSell> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqTradeSell should not be called");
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
                FacilityId facilityId,
                Action<FacilityLevelUpStorage> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqFacilityLevelUpStorage should not be called");

            public UniTask<NetworkResponse<CheatStorageLevel>> ReqCheatStorageLevel(
                int level,
                Action<CheatStorageLevel> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqCheatStorageLevel should not be called");

            public UniTask<NetworkResponse<CheatFacilityProducingStart>> ReqCheatFacilityProducingStart(
                FacilityId facilityId, int elapsedSec,
                Action<CheatFacilityProducingStart> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqCheatFacilityProducingStart should not be called");

            public UniTask<NetworkResponse<CrewStatus>> ReqCrewStatus(
                Action<CrewStatus> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqCrewStatus should not be called");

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
                Action<FleetStatus> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqFleetStatus should not be called");

            public UniTask<NetworkResponse<FleetTarget>> ReqFleetTarget(
                int targetPosX, int targetPosY,
                Action<FleetTarget> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqFleetTarget should not be called");

            public UniTask<NetworkResponse<FleetPath>> ReqFleetPath(
                DefaultFleetNo fleetIdx,
                Action<FleetPath> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqFleetPath should not be called");

            public UniTask<NetworkResponse<FleetArrive>> ReqFleetArrive(
                Action<FleetArrive> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqFleetArrive should not be called");

            public UniTask<NetworkResponse<FacilityAssignCrew>> ReqFacilityAssignCrew(
                FacilityId facilityId, CrewNo crewNo,
                Action<FacilityAssignCrew> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqFacilityAssignCrew should not be called");

            public UniTask<NetworkResponse<FacilityChangeProduction>> ReqFacilityChangeProduction(
                FacilityId facilityId, ProductionNo productionNo,
                Action<FacilityChangeProduction> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqFacilityChangeProduction should not be called");

            public UniTask<NetworkResponse<FacilityAddProducedCount>> ReqFacilityAddProducedCount(
                FacilityId facilityId,
                Action<FacilityAddProducedCount> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqFacilityAddProducedCount should not be called");

            public UniTask<NetworkResponse<FacilityGetProducedItems>> ReqFacilityGetProducedItems(
                FacilityId facilityId,
                Action<FacilityGetProducedItems> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqFacilityGetProducedItems should not be called");

            public UniTask<NetworkResponse<FacilityGetAllProducedItems>> ReqFacilityGetAllProducedItems(
                Action<FacilityGetAllProducedItems> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqFacilityGetAllProducedItems should not be called");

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
                Action<FleetAssignCrew> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqFleetAssignCrew should not be called");

            public UniTask<NetworkResponse<FleetChangeFleet>> ReqFleetChangeFleet(
                DefaultFleetNo fleetIdx, int formationIdx, ShipId shipId, List<CrewNo> crewNos,
                Action<FleetChangeFleet> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqFleetChangeFleet should not be called");

            public UniTask<NetworkResponse<CheatItem>> ReqCheatItem(
                ItemNo no, long amount, int lv = 0,
                Action<CheatItem> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqCheatItem should not be called");

            public UniTask<NetworkResponse<CheatNewUniqueItem>> ReqCheatNewUniqueItem(
                ItemNo no,
                Action<CheatNewUniqueItem> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqCheatNewUniqueItem should not be called");

            public UniTask<NetworkResponse<CheatDelUniqueItem>> ReqCheatDelUniqueItem(
                ItemId id,
                Action<CheatDelUniqueItem> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqCheatDelUniqueItem should not be called");

            public UniTask<NetworkResponse<RegisterChat>> ReqRegisterChat(
                Action<RegisterChat> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqRegisterChat should not be called");

            public UniTask<NetworkResponse<MailStatus>> ReqMailStatus(
                Action<MailStatus> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqMailStatus should not be called");

            public UniTask<NetworkResponse<TrackStatus>> ReqTrackStatus(
                Action<TrackStatus> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqTrackStatus should not be called");

            public UniTask<NetworkResponse<TrackMainQuestAccept>> ReqTrackMainQuestAccept(
                MainQuestNo mainQuestNo, Action<TrackMainQuestAccept> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqTrackMainQuestAccept should not be called");

            public UniTask<NetworkResponse<TrackMainQuestReward>> ReqTrackMainQuestReward(
                Action<TrackMainQuestReward> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqTrackMainQuestReward should not be called");

            public UniTask<NetworkResponse<TrackMainQuestComplete>> ReqTrackMainQuestComplete(
                MainQuestNo mainQuestNo, Action<TrackMainQuestComplete> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqTrackMainQuestComplete should not be called");

            public UniTask<NetworkResponse<CheatMainQuestGoTo>> ReqCheatMainQuestGoTo(
                MainQuestNo mainQuestNo,
                Action<CheatMainQuestGoTo> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqCheatMainQuestGoTo should not be called");

            public UniTask<NetworkResponse<MailRead>> ReqMailRead(
                List<MailId> mailIds, Action<MailRead> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqMailRead should not be called");

            public UniTask<NetworkResponse<MailReceive>> ReqMailReceive(
                MailId mailId, Action<MailReceive> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqMailReceive should not be called");

            public UniTask<NetworkResponse<MailReceiveAll>> ReqMailReceiveAll(
                Action<MailReceiveAll> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqMailReceiveAll should not be called");

            public UniTask<NetworkResponse<MailDelete>> ReqMailDelete(
                List<MailId> mailIds, Action<MailDelete> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqMailDelete should not be called");

            public UniTask<NetworkResponse<CheatMail>> ReqCheatMail(
                MailNo cmsId, string title, string body, string attachment, int expirationSec,
                Action<CheatMail> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqCheatMail should not be called");

            public UniTask<NetworkResponse<CheatMail>> ReqCheatPendingMail(
                MailNo cmsId, string title, string body, string attachment, int expirationSec,
                Action<CheatMail> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqCheatPendingMail should not be called");

            public UniTask<NetworkResponse<PrologueCompleted>> ReqPrologueCompleted(
                Action<PrologueCompleted> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqPrologueCompleted should not be called");

            public UniTask<NetworkResponse<ExpandTile>> ReqExpandTile(
                Action<ExpandTile> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqExpandTile should not be called");

            public UniTask<NetworkResponse<RegisterNickname>> ReqRegisterNickname(
                string nickname, Action<RegisterNickname> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("ReqRegisterNickname should not be called");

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

        // ── Prologue fakes for the LoginViewModel ctor (never exercised here —
        // the gating branch only runs on login SUCCESS, and these tests drive
        // failure paths). Throwing impls keep that assumption loud.
        private sealed class FakeAccountStore : FS1.Models.IAccountStore
        {
            public FS1.Network.L2C.Login LoginData => null;
            public bool IsLoggedIn => false;
            public FS1.Cms.AccountId AccountId => default;
            public FS1.Cms.UserId UserId => default;
            public string Nickname => "";
            public int HomesteadExpansionCount => 0;
            public event System.Action HomesteadExpansionCountChanged { add { } remove { } }
            public bool IsPrologueSeen => true;
            public void ClearLoginData() { }
        }

        private sealed class FakePrologueOverlay : FS1.Core.UI.IPrologueOverlay
        {
            public UniTask PlayAsync(System.Threading.CancellationToken ct) =>
                throw new NotImplementedException("PlayAsync should not be called");
            public UniTask FadeOutAndHideAsync() =>
                throw new NotImplementedException("FadeOutAndHideAsync should not be called");
            public void HideImmediate() { }
        }

        private sealed class FakePrologueBackend : FS1.Backend.IPrologueBackend
        {
            public UniTask<NetworkResponse<PrologueCompleted>> CompleteAsync(
                Action<PrologueCompleted> onSuccess = null, Action<Proto> onError = null) =>
                throw new NotImplementedException("CompleteAsync should not be called");
        }

        private sealed class FakeStatusClient : IStatusClient
        {
            public Func<UniTask<NetworkResponse<Status>>> ReqStatusImpl;

            public UniTask<NetworkResponse<Status>> ReqStatus(string platform, string version)
            {
                return ReqStatusImpl != null
                    ? ReqStatusImpl()
                    : UniTask.FromResult(new NetworkResponse<Status>
                    {
                        IsSuccess = true,
                        StatusCode = 200,
                        Data = new Status(),
                    });
            }
        }

        private sealed class FakeGameSceneService : IGameSceneService
        {
            public int LoadLoginCalls;
            public int LoadHomesteadCalls;
            public int LoadOceanCalls;

            private TaskCompletionSourceLite firstLoadSignal = new TaskCompletionSourceLite();

            public void LoadLogin()
            {
                LoadLoginCalls++;
                firstLoadSignal.TrySet();
            }

            public void LoadHomestead()
            {
                LoadHomesteadCalls++;
                firstLoadSignal.TrySet();
            }

            public UniTask LoadHomesteadAsync()
            {
                // SessionRecovery uses the sync LoadHomestead; this gated overload is
                // only the login path. Behave equivalently for interface satisfaction so
                // the fake stays a faithful counter.
                LoadHomesteadCalls++;
                firstLoadSignal.TrySet();
                return UniTask.CompletedTask;
            }

            public void LoadOcean()
            {
                LoadOceanCalls++;
                firstLoadSignal.TrySet();
            }

            public UniTask LoadOceanAsync()
            {
                // SessionRecovery never enters Ocean; this gated in-game overload exists
                // only for interface satisfaction. Counts as an Ocean load for the fake.
                LoadOceanCalls++;
                firstLoadSignal.TrySet();
                return UniTask.CompletedTask;
            }

            public UniTask LoadHomesteadFromGameAsync(TransitionFailureMode failureMode)
            {
                // SessionRecovery uses the sync LoadHomestead; this gated in-game overload
                // is only the Ocean→Home path. Behave equivalently for the fake counter.
                LoadHomesteadCalls++;
                firstLoadSignal.TrySet();
                return UniTask.CompletedTask;
            }

            public UniTask LoadPortAsync(FS1.Cms.CmsPortRow port)
            {
                // SessionRecovery never enters PortScene; this gated in-game overload exists
                // only for interface satisfaction. Counts as an Ocean-class load for the fake.
                LoadOceanCalls++;
                firstLoadSignal.TrySet();
                return UniTask.CompletedTask;
            }

            public UniTask LoadFriendVisitAsync(FriendVisit payload)
            {
                // SessionRecovery never enters a friend visit; interface-satisfaction stub only.
                return UniTask.CompletedTask;
            }

            public UniTask ReturnFromFriendVisitAsync()
            {
                // SessionRecovery never returns from a friend visit; interface-satisfaction stub only.
                return UniTask.CompletedTask;
            }

            public UniTask WaitForAnyLoadAsync(TimeSpan timeout)
            {
                return firstLoadSignal.WaitAsync(timeout);
            }
        }

        // 가벼운 TaskCompletionSource — UniTask 의 AutoResetUniTaskCompletionSource 대신
        // 본 테스트에 충분한 단순 signal. timeout 으로 안전 unwind.
        private sealed class TaskCompletionSourceLite
        {
            private volatile bool isSet;

            public void TrySet() => isSet = true;

            public async UniTask WaitAsync(TimeSpan timeout)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (!isSet)
                {
                    if (sw.Elapsed > timeout)
                    {
                        return; // 호출자가 결과 검증 — 여기서는 안전 unwind 만.
                    }
                    await UniTask.Yield();
                }
            }
        }

        private sealed class FakeAuthCredentialStore : IAuthCredentialStore
        {
            private string account;
            private string password;
            public int ClearCalls;

            public bool HasDevCredential => !string.IsNullOrEmpty(account);

            public void SaveDevCredential(string acc, string pw)
            {
                account = acc;
                password = pw;
            }

            public bool TryGetDevCredential(out string acc, out string pw)
            {
                acc = account;
                pw = password;
                return HasDevCredential;
            }

            public void Clear()
            {
                account = null;
                password = null;
                ClearCalls++;
            }
        }

        private sealed class FakeStateLoader : IPostLoginGameStateLoader
        {
            public int LoadAllCalls;

            public UniTask LoadAllAsync()
            {
                LoadAllCalls++;
                return UniTask.CompletedTask;
            }
        }

        private sealed class FakeGatewayConfig : IGatewayConfig
        {
            public bool EnableGatewayValue;
            public bool EnableGateway => EnableGatewayValue;
        }
    }
}
