using System;
using Cysharp.Threading.Tasks;
using FS1.Core.Navigation;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network.Clients;
using FS1.Network.Core;
using UnityEngine;
using VContainer.Unity;
using FS1.Backend;

namespace FS1.Network
{
    // Phase I — ILobbyClient.OnSessionExpired 발생 시 회복 흐름의 orchestrator.
    // 더불어 gateway URL 해석(ResolveGatewayUrlsIfEnabledAsync)의 단일 소유자로,
    // 부팅(최초 로그인) 시 LoginViewModel 이, 세션 만료 시 본 manager 가 같은
    // 게이트를 거쳐 호출한다 — 즉 gatewayd 사용 여부 판단이 한 곳에 모인다.
    //
    // 흐름:
    //   1. (옵션) IStatusClient.ReqStatus 호출 — gatewayd 의 동적 URL 갱신
    //      → NetworkConfig.SetRuntimeServerAddress / SetRuntimePushdAddress
    //      EnableGateway 가 false 면 이 단계 skip (NetworkConfig 의 hardcoded URL
    //      만 사용).
    //   2. delayPolicy.DelayAsync — thundering-herd 방지. 다수 클라가
    //      동시 session 만료 시 동시 재로그인으로 서버 폭주 회피.
    //   3. credential 있으면 자동 re-login + 게임씬 복귀, 없거나 실패면 LoginScene.
    //
    // Lifecycle: ProjectLifetimeScope 가 RegisterEntryPoint 로 등록. ctor 는
    // 의존성 저장만 하고, lobby.OnSessionExpired 구독은 IInitializable.Initialize
    // 에서 일어남 — VContainer 가 컨테이너 빌드 직후 호출한다. ctor 에서 부수효과
    // (이벤트 구독) 를 일으키지 않는 것이 DI 패턴의 정석. IDisposable 은 컨테이너
    // teardown 시 자동으로 unsubscribe.
    public sealed class SessionRecoveryManager : IInitializable, IDisposable
    {
        private readonly ILobbyClient lobby;
        private readonly NetworkConfig networkConfig;
        private readonly IGatewayConfig gatewayConfig;
        private readonly IGameSceneService gameScene;
        private readonly IAuthCredentialStore credentialStore;
        private readonly IPostLoginGameStateLoader stateLoader;
        private readonly IStatusClient statusClient;
        private readonly ISessionRecoveryDelayPolicy delayPolicy;
        private readonly IReadOnlyBuildModeState buildModeState;

        // 이미 회복 중이면 추가 OnSessionExpired 이벤트는 무시 (재진입 방지).
        // 단위 테스트는 fake gameScene 의 LoadX-call 카운터로 간접 검증 — flag 자체
        // 직접 노출은 회피.
        private bool recoveryInProgress;

        // 외부 로그인 흐름 (LoginViewModel.LoginAsync) 진행 중인지. true 면
        // OnSessionExpired 가 도착해도 HandleSessionExpired 가 RunRecoveryAsync 를
        // 스폰하지 않음 — 외부 로그인 흐름이 자체적으로 결과를 처리.
        //
        // recoveryInProgress 와 별도 flag 인 이유: SessionRecoveryManager 의 자체
        // RunRecoveryAsync 가 finally 에서 recoveryInProgress=false 로 reset 함.
        // 단일 flag 면 외부 로그인 도중 recovery 가 완료되면 recoveryInProgress 가
        // false 로 풀려 후속 OnSessionExpired 가 또 trigger 될 수 있음. 두 flag 로
        // 분리하면 외부 로그인 종료 시점만 외부가 책임.
        private bool externalLoginInProgress;

        // IStatusClient 는 항상 등록됨 — EnableGateway=false 일 때도 DI 에 존재
        // 하지만 본 manager 의 분기에서 호출 안 함.
        //
        // 생성자는 의존성 저장만 — 부수효과(이벤트 구독)는 Initialize() 로 분리.
        // jitterMaxMs 같은 primitive 를 default value ctor 파라미터로 받으면 VContainer 의
        // ReflectionInjector 와 호환되지 않아 부팅이 깨진다 (DI_GUIDE §7 Rule 1/2) — 반드시
        // 정책 객체(ISessionRecoveryDelayPolicy) 로 감싼다.
        public SessionRecoveryManager(
            ILobbyClient lobby,
            NetworkConfig networkConfig,
            IGatewayConfig gatewayConfig,
            IGameSceneService gameScene,
            IAuthCredentialStore credentialStore,
            IPostLoginGameStateLoader stateLoader,
            IStatusClient statusClient,
            ISessionRecoveryDelayPolicy delayPolicy,
            IReadOnlyBuildModeState buildModeState)
        {
            this.lobby = lobby;
            this.networkConfig = networkConfig;
            this.gatewayConfig = gatewayConfig;
            this.gameScene = gameScene;
            this.credentialStore = credentialStore;
            this.stateLoader = stateLoader;
            this.statusClient = statusClient;
            this.delayPolicy = delayPolicy;
            this.buildModeState = buildModeState;
        }

        // VContainer entry point — RegisterEntryPoint 로 등록된 인스턴스는
        // 컨테이너 빌드 직후 Initialize 가 호출된다. ctor 는 의존성 저장만 하고
        // 부수효과(이벤트 구독)는 여기서 시작 — "생성된 객체" 와 "lifecycle 이
        // 시작된 객체" 의 경계를 분명히 한다.
        public void Initialize()
        {
            lobby.OnSessionExpired += HandleSessionExpired;
        }

        public void Dispose()
        {
            lobby.OnSessionExpired -= HandleSessionExpired;
        }

        // 단위 테스트가 직접 호출 가능 — OnSessionExpired event 우회.
        public void HandleSessionExpired()
        {
            if (recoveryInProgress || externalLoginInProgress)
            {
                Debug.Log("[SessionRecoveryManager] Recovery skipped (in-progress: " +
                    $"recovery={recoveryInProgress}, externalLogin={externalLoginInProgress})");
                return;
            }
            recoveryInProgress = true;
            RunRecoveryAsync().Forget();
        }

        // BeginExternalLogin / EndExternalLogin — LoginViewModel.LoginAsync 가 try/finally
        // 로 wrap. 외부 로그인 흐름이 직접 status fetch + scene 진입을 처리하는 동안
        // OnSessionExpired 가 도착하면 SessionRecoveryManager 가 parallel recovery 를
        // 스폰하지 않도록 가드. 둘이 동시에 scene 전이를 시도하면 사용자 화면이 두 번
        // 깜빡이거나 잘못된 scene 으로 fallback.
        public void BeginExternalLogin() => externalLoginInProgress = true;
        public void EndExternalLogin() => externalLoginInProgress = false;

        // public UniTask — 운영 흐름은 HandleSessionExpired 의 .Forget() 이 결과 대기 없이
        // 진행하지만, 단위 테스트는 await 으로 완료 후 assert 가능해야 한다. UniTask 로
        // 노출해도 Forget() 은 그대로 작동한다.
        public async UniTask RunRecoveryAsync()
        {
            try
            {
                // Steam mode has no go server session to recover. The LocalAuthBackend
                // issues a synthetic local login that never expires, so
                // OnSessionExpired cannot fire in a meaningful way; any spurious
                // firing is a no-op here.
                //
                // This guard lives INSIDE the try so the finally below still runs and
                // resets recoveryInProgress. HandleSessionExpired sets that flag true
                // before spawning this task; an early return placed BEFORE the
                // try/finally would leave the flag stuck true after a single spurious
                // Steam-mode firing, permanently disabling all future recovery.
                //
                // This BuildMode.Steam branch is a SANCTIONED client mode-branch (session
                // lifecycle guard — localbackend has no go server session to recover): see
                // .claude/rules/STEAM_BUILD_MODE.md § Client mode-agnosticism.
                if (buildModeState.Current == BuildMode.Steam)
                {
                    return;
                }

                // 1. Gateway 호출 (옵션) — 동적 URL 갱신. 부팅(최초 로그인) 경로인
                //    LoginViewModel.LoginAsync 와 동일한 게이트를 공유한다. 위 Steam
                //    early-return 으로 여기 도달 시엔 이미 non-Steam 이므로 메서드 내부
                //    Steam 체크는 no-op.
                await ResolveGatewayUrlsIfEnabledAsync();

                // 2. Delay policy — thundering-herd 방지. 운영은 random jitter,
                //    테스트는 SessionRecoveryOptions(JitterMaxMs=0) 로 사실상 no-op.
                await delayPolicy.DelayAsync();

                // 3. credential 있으면 자동 re-login 시도. 성공 → 모든 Store
                // 다시 채워서 (HIGH #1 회귀 방지) HomesteadScene 으로. 실패 시
                // HIGH #2 정책: auth 거부 (401) 만 credential clear, transient/
                // network 실패는 credential 보존 후 LoginScene fallback.
                if (credentialStore.HasDevCredential &&
                    credentialStore.TryGetDevCredential(out var account, out var password))
                {
                    Debug.Log("[SessionRecoveryManager] Stored credential found — auto re-login");
                    var result = await lobby.ReqDevLogin(account, password);
                    if (result.IsSuccess)
                    {
                        // PostLoginGameStateLoader 가 LoginViewModel 의 manual login
                        // 흐름과 동일하게 모든 status 를 fetch. 누락 시 자동 복구
                        // 후 빈 화면 (HIGH #1).
                        await stateLoader.LoadAllAsync();
                        Debug.Log("[SessionRecoveryManager] Auto re-login OK + state loaded — HomesteadScene");
                        gameScene.LoadHomestead();
                        return;
                    }
                    Debug.LogWarning($"[SessionRecoveryManager] Auto re-login failed (status={result.StatusCode}); fallback to LoginScene");
                    // 401 만 credential 무효 — transient/network 실패는 valid
                    // credential 을 wipe 하면 안 됨 (HIGH #2).
                    if (result.StatusCode == 401)
                    {
                        credentialStore.Clear();
                    }
                }

                // 4. LoginScene 으로 navigate.
                Debug.Log("[SessionRecoveryManager] Navigating to LoginScene");
                gameScene.LoadLogin();
            }
            catch (Exception e)
            {
                Debug.LogError($"[SessionRecoveryManager] Recovery flow failed: {e}");
                // Last-resort fallback — 어쨌든 LoginScene 으로.
                try { gameScene.LoadLogin(); } catch { /* swallow */ }
            }
            finally
            {
                recoveryInProgress = false;
            }
        }

        // 부팅(최초 로그인) 시 gateway URL 해석 — LoginViewModel.LoginAsync 가
        // AuthenticateAsync 직전에 호출한다. EnableGateway=true 면 ReqStatus 로 동적
        // lobbyd / pushd URL 을 먼저 받아 NetworkConfig 에 적용하므로, 첫 접속부터
        // hardcoded ServerAddress 가 아닌 gatewayd 가 준 URL 로 붙는다. 반드시 부팅
        // 경로(LoginViewModel)와 복구 경로(RunRecoveryAsync 1단계) 양쪽이 이 메서드를
        // 공유해야 한다 — 복구 경로만 호출하면 EnableGateway=true 로 설정해도 최초
        // 접속은 hardcoded URL 로 lobbyd 에 직접 붙게 된다.
        //
        // 세션 복구 흐름(RunRecoveryAsync 의 1단계)과 동일한 게이트를 공유한다:
        //   - Steam 모드는 go server 세션 자체가 없고 gatewayd 가 제외 기능이므로 skip
        //     (STEAM_BUILD_MODE.md). 호출부(LoginViewModel)가 buildModeService.Apply
        //     직후 호출하므로 buildModeState.Current 가 이미 정확하다.
        //   - EnableGateway=false 면 NetworkConfig 의 hardcoded URL 만 사용.
        //
        // gatewayd 장애에서도 로그인을 무한정 막지 않는다 (graceful degradation):
        // 에러/거부/연결거부는 CallStatusAndApplyUrls 가 실패 응답·예외를 삼키고
        // hardcoded URL 로 fallback 하고, 응답 없는 hang(black-hole)은 StatusClient
        // 의 타임아웃(StatusTimeoutSec)이 끊어 동일하게 fallback 시킨다.
        public async UniTask ResolveGatewayUrlsIfEnabledAsync()
        {
            if (buildModeState.Current == BuildMode.Steam)
            {
                return;
            }
            if (gatewayConfig.EnableGateway)
            {
                await CallStatusAndApplyUrls();
            }
        }

        private async UniTask CallStatusAndApplyUrls()
        {
            // ClientPlatform.Resolve() — 로그인과 동일한 EClientPlatform 매핑.
            // Application.platform.ToString()("WindowsEditor" 등)을 그대로 보내면
            // 서버가 EClientPlatform 으로 못 파싱해 400 "undefined enum name" 으로
            // 거절한다 (gatewayd /endpoint/status handleStatus 의 platform.Set).
            string platform = ClientPlatform.Resolve();
            string version = Application.version;
            try
            {
                var response = await statusClient.ReqStatus(platform, version);
                if (response.IsSuccess && response.Data != null)
                {
                    if (!string.IsNullOrEmpty(response.Data.ServerUrl))
                    {
                        networkConfig.SetRuntimeServerAddress(response.Data.ServerUrl);
                        Debug.Log($"[SessionRecoveryManager] ServerAddress overridden: {response.Data.ServerUrl}");
                    }
                    if (!string.IsNullOrEmpty(response.Data.ChatUrl))
                    {
                        networkConfig.SetRuntimePushdAddress(response.Data.ChatUrl);
                        Debug.Log($"[SessionRecoveryManager] PushdAddress overridden: {response.Data.ChatUrl}");
                    }
                }
                else
                {
                    Debug.LogWarning("[SessionRecoveryManager] IStatusClient.ReqStatus failed; fallback to hardcoded NetworkConfig URLs");
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[SessionRecoveryManager] IStatusClient.ReqStatus threw: {e.Message}; fallback to hardcoded URLs");
            }
        }
    }
}
