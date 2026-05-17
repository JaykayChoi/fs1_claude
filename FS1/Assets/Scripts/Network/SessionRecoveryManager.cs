using System;
using Cysharp.Threading.Tasks;
using FS1.Core.Navigation;
using FS1.Network.Clients;
using FS1.Network.Core;
using UnityEngine;

namespace FS1.Network
{
    // Phase I — ILobbyClient.OnSessionExpired 발생 시 회복 흐름의 orchestrator.
    //
    // 흐름:
    //   1. (옵션) IStatusClient.ReqStatus 호출 — gatewayd 의 동적 URL 갱신
    //      → NetworkConfig.SetRuntimeServerAddress / SetRuntimePushdAddress
    //      EnableGateway 가 false 면 이 단계 skip (NetworkConfig 의 hardcoded URL
    //      만 사용).
    //   2. jitter delay (0..jitterMaxMs) — thundering-herd 방지. 다수 클라가
    //      동시 session 만료 시 동시 재로그인으로 서버 폭주 회피.
    //   3. LoginScene 으로 navigate.
    //
    // 자동 re-login (status → re-login → 게임씬 복귀) 은 dev 의 username/password
    // 와 OAuth 의 stored token 양쪽 credential 저장소 필요 — 별도 작업 (SESSION_TODO
    // Phase I follow-up). 본 manager 는 *gateway 호출 + jitter + LoginScene
    // 진입* 까지만 책임.
    //
    // ProjectLifetimeScope 가 singleton 으로 등록 (IDisposable, 컨테이너 teardown
    // 시 자동 unsubscribe). IStatusClient 는 EnableGateway=true 시에만 DI 에
    // 존재 → 생성자 주입은 optional (VContainer 의 [InjectOptional] 또는
    // Container.TryResolve 패턴 — 본 클래스는 직접 IObjectResolver 받지 않고
    // 옵션 인자로 받는 형태).
    public sealed class SessionRecoveryManager : IDisposable
    {
        private const int DefaultJitterMaxMs = 500;

        private readonly ILobbyClient lobby;
        private readonly NetworkConfig networkConfig;
        private readonly IGatewayConfig gatewayConfig;
        private readonly IGameSceneService gameScene;
        private readonly IAuthCredentialStore credentialStore;
        private readonly IPostLoginGameStateLoader stateLoader;
        private readonly IStatusClient statusClient;
        private readonly int jitterMaxMs;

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

        // IStatusClient 는 항상 등록됨 — EnableGateway=false 일 때도 StatusClient
        // 가 DI 에 존재하지만 본 manager 의 분기에서 호출 안 함. null default 제거
        // (이전 코드의 VContainer-version-fragile 패턴 회피, code review MEDIUM #2).
        public SessionRecoveryManager(
            ILobbyClient lobby,
            NetworkConfig networkConfig,
            IGatewayConfig gatewayConfig,
            IGameSceneService gameScene,
            IAuthCredentialStore credentialStore,
            IPostLoginGameStateLoader stateLoader,
            IStatusClient statusClient,
            int jitterMaxMs = DefaultJitterMaxMs)
        {
            this.lobby = lobby;
            this.networkConfig = networkConfig;
            this.gatewayConfig = gatewayConfig;
            this.gameScene = gameScene;
            this.credentialStore = credentialStore;
            this.stateLoader = stateLoader;
            this.statusClient = statusClient;
            this.jitterMaxMs = jitterMaxMs;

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

        // public UniTask (구 `private UniTaskVoid`) — 운영 흐름은 HandleSessionExpired 의
        // .Forget() 이 결과 대기 없이 진행하지만, 단위 테스트는 await 으로 완료 후 assert
        // 가능해야 한다. UniTask 로 노출하면 Forget() 도 그대로 작동 (compat).
        public async UniTask RunRecoveryAsync()
        {
            try
            {
                // 1. Gateway 호출 (옵션) — 동적 URL 갱신.
                if (gatewayConfig.EnableGateway)
                {
                    await CallStatusAndApplyUrls();
                }

                // 2. Jitter — 0..jitterMaxMs ms.
                int delay = UnityEngine.Random.Range(0, jitterMaxMs + 1);
                if (delay > 0)
                {
                    await UniTask.Delay(delay);
                }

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

        private async UniTask CallStatusAndApplyUrls()
        {
            string platform = Application.platform.ToString();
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
