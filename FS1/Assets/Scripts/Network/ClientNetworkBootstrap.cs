using Cysharp.Threading.Tasks;
using UnityEngine;
using VContainer;
using FS1.Network.Clients;
using FS1.Network.Core;
using FS1.Network.L2C;

namespace FS1.Network
{
    /// <summary>
    /// Drives periodic /ping requests once the session is valid, and orchestrates
    /// pushd register/fetch lifecycle when <see cref="IPushdConfig.EnablePushd"/> is true
    /// (backed by GameConfig.asset's enablePushd field).
    /// </summary>
    /// <remarks>
    /// Ping cadence comes from <see cref="IPingConfig.PingIntervalSec"/> (designer-
    /// editable in the GameConfig.asset Inspector). The interval must stay below
    /// the server's SessionTimeoutSec so the session never expires between pings.
    ///
    /// pushd lifecycle:
    ///  • Login 성공 → NetworkEventBus 가 L2C.Login publish → OnLoginReceived 호출 →
    ///    lobby.ReqRegisterChat() → 성공 시 push.ReqStatus() (pushd 세션을 Closed →
    ///    OnConnected 로 전환) → 성공 시 push.StartFetchLoop().
    ///  • 세션 만료 → lobby.OnSessionExpired 와 push.OnSessionExpired 둘 다 구독 (같은
    ///    세션을 공유하므로 먼저 401 을 받는 쪽이 곧 다른 쪽의 만료) → push.StopFetchLoop().
    ///  • IPushClient 는 ProjectLifetimeScope 에서 enablePushd=true 때만 등록되므로
    ///    enablePushd=false 시 push 가 null 이고 모든 pushd 코드가 short-circuit.
    ///
    /// <c>NetworkSession.ScheduleNextPing</c> / <c>ShouldPing</c> still exist
    /// but are no longer consulted from this driver — the file is documented
    /// as do-not-modify, so the legacy methods stay in place as dead-ish code
    /// rather than being deleted in this change.
    /// </remarks>
    public sealed class ClientNetworkBootstrap : MonoBehaviour
    {
        private ILobbyClient lobbyClient;
        private NetworkEventBus eventBus;
        // IPingConfig 로 좁게 주입 — concrete GameConfig 의존 금지 (GameConfig.cs 규칙).
        // GameConfig.asset 가 ProjectLifetimeScope 에서 IPingConfig 로 등록되어 같은 .asset
        // 인스턴스의 pingIntervalSec 값이 전달된다.
        private IPingConfig pingConfig;
        // enablePushd=true 시에만 ProjectLifetimeScope 가 IPushClient 를 등록 → 여기 주입됨.
        // false 면 try-resolve 가 실패해 null 유지 — 모든 pushd 트리거가 short-circuit.
        private IPushClient pushClient;
        // Local cadence anchor. -infinity-ish initial value so the first
        // ping fires as soon as the session becomes valid.
        private float nextPingTime;

        [Inject]
        public void Construct(ILobbyClient lobbyClient, NetworkEventBus eventBus, IPingConfig pingConfig, IObjectResolver resolver)
        {
            this.lobbyClient = lobbyClient;
            this.eventBus = eventBus;
            this.pingConfig = pingConfig;
            // IPushClient 는 IPushdConfig.EnablePushd=false 시 컨테이너에 등록되지 않음 (ProjectLifetimeScope 의 조건부 Register).
            // 등록 없으면 Resolve 가 VContainerException 던지므로 try/catch 로 swallow 하고 null 유지.
            // VContainer 버전마다 TryResolve 메서드 유무가 달라 try/catch 가 가장 호환성 높음.
            try
            {
                this.pushClient = resolver.Resolve<IPushClient>();
            }
            catch (VContainerException)
            {
                this.pushClient = null;
            }
        }

        private void OnEnable()
        {
            // L2C.Login 응답은 LobbyClient.ReqDevLogin onSuccess → NetworkClientBase.SendAsync 내부
            // PublishL2CResponse 를 거쳐 이미 NetworkEventBus 에 publish 됨 (NetworkClientBase.cs:48,64).
            // 새 OnLoginSucceeded 이벤트를 만들지 않고 기존 버스를 재사용해 PushClient lifecycle 트리거 — Architect synthesis #3.
            if (eventBus != null)
            {
                eventBus.Subscribe<Login>(OnLoginReceived);
            }
            if (lobbyClient != null)
            {
                lobbyClient.OnSessionExpired += OnSessionExpired;
            }
            // lobby/push 가 동일 세션을 공유하므로 401 을 먼저 받는 쪽이 곧 다른 쪽의 만료이기도 하다.
            // push 쪽 401 을 lobby ping 이 별도로 다시 만날 때까지 (= pingIntervalSec 만큼) 기다리지 않고
            // 즉시 fetch 루프를 끊기 위해 push 의 이벤트도 같이 구독한다. 핸들러(OnSessionExpired)는 멱등.
            if (pushClient != null)
            {
                pushClient.OnSessionExpired += OnSessionExpired;
            }
        }

        private void OnDisable()
        {
            if (eventBus != null)
            {
                eventBus.Unsubscribe<Login>(OnLoginReceived);
            }
            if (lobbyClient != null)
            {
                lobbyClient.OnSessionExpired -= OnSessionExpired;
            }
            if (pushClient != null)
            {
                pushClient.OnSessionExpired -= OnSessionExpired;
            }
            // 컴포넌트 해제 경로에서도 명시적 정리. pushClient 가 null 이면 short-circuit.
            // (Dispose 가 컨테이너 teardown 에서 또 호출되지만 StopFetchLoop 은 멱등.)
            pushClient?.StopFetchLoop();
        }

        private void Update()
        {
            if (lobbyClient == null || pingConfig == null)
            {
                return;
            }
            if (!lobbyClient.Session.IsValid)
            {
                return;
            }
            if (Time.realtimeSinceStartup < nextPingTime)
            {
                return;
            }

            nextPingTime = Time.realtimeSinceStartup + pingConfig.PingIntervalSec;
            lobbyClient.ReqPing().Forget();
        }

        private void OnLoginReceived(Login _)
        {
            // pushClient 가 null (enablePushd=false) 이면 register 자체를 skip — lobbyd 라우트는 호출해봤자 서버 측 gconf.IsPushdEnabled 가 false 면 no-op 이지만 트래픽 자체를 아끼는 게 깔끔.
            if (pushClient == null)
            {
                return;
            }
            // Codex Finding 1 대응: ReqRegisterChat 은 ILobbyClient 에 있음 (URL 이 lobbyd /secure/user/registerChat).
            // onSuccess 콜백에서 pushd /status → OnConnected 후 fetch loop 시작.
            // /status 는 pushd 세션을 open 상태로 전환(OnConnected)하므로 반드시 fetch 전에 호출해야 한다.
            // /status 를 건너뛰면 세션이 Closed 상태로 남아 WriteMessage 가 모든 game event 를 drop.
            lobbyClient.ReqRegisterChat(onSuccess: _ =>
            {
                pushClient.ReqStatus(onSuccess: _ => pushClient.StartFetchLoop());
            }).Forget();
        }

        private void OnSessionExpired()
        {
            // 세션 만료 시 fetch 루프 종료. PushClient.StopFetchLoop 이 CTS cancel + null 처리.
            // 재로그인 시 다시 L2C.Login 이 발행되어 OnLoginReceived 가 호출되며 StartFetchLoop 가 멱등하게 재시작.
            pushClient?.StopFetchLoop();
        }
    }
}
