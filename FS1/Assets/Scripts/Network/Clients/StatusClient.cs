using Cysharp.Threading.Tasks;
using FS1.Network.C2E;
using FS1.Network.Core;
using UnityEngine;

namespace FS1.Network.Clients
{
    // FGatewayStatusFailedEvent — gatewayd /endpoint/status 호출 실패 시 NetworkEventBus
    // publish. 운영 환경에서 ops dashboard / 알림 시스템이 이 이벤트를 구독해서 gatewayd
    // outage 를 detect. 단순 Debug.LogWarning 만 있던 이전 동작은 운영자가 console 을
    // 직접 보고 있을 때만 detection 가능 — 자동화된 monitoring 으로 격상.
    public readonly struct FGatewayStatusFailedEvent
    {
        public readonly int StatusCode;
        public readonly string Message;

        public FGatewayStatusFailedEvent(int statusCode, string message)
        {
            StatusCode = statusCode;
            Message = message;
        }
    }

    // IStatusClient 의 기본 구현 — HttpTransport 직접 호출.
    //
    // NetworkClientBase 상속 안 함:
    //   - X-Secret-Session 헤더 미필요 (pre-login)
    //   - LobbyClient/PushClient 와 *base server* 가 다름 (gatewayd vs lobbyd/pushd)
    // 그러나 NetworkEventBus 는 inject 받아 실패 시 FGatewayStatusFailedEvent 발행 —
    // gatewayd outage 가 silently 묻히지 않도록 (이전 Debug.LogWarning 만 했던 회귀).
    public sealed class StatusClient : IStatusClient
    {
        // gatewayd /endpoint/status 는 부팅(최초 로그인)의 *동기* 경로에서도 호출되므로
        // (LoginViewModel → SessionRecoveryManager.ResolveGatewayUrlsIfEnabledAsync),
        // 응답 없는 gatewayd(black-hole: TCP 는 수락하고 HTTP 응답을 안 주는 경우 —
        // 먹통 프로세스 / 방화벽 DROP / stale LB)가 로그인 스피너를 무한정 막지 못하도록
        // 타임아웃을 둔다. 초과 시 IsSuccess=false → caller 가 hardcoded URL 로 fallback.
        // pushd long-poll(무제한 hold-open) 과 달리 이건 짧게 끝나야 하는 pre-login 요청
        // 이므로 HttpTransport 의 opt-in timeoutSec 를 사용한다. 정상 gatewayd 는 즉시
        // 응답하므로 10초는 느린 네트워크에서도 false-abort 없이 넉넉한 여유.
        private const int StatusTimeoutSec = 10;

        private readonly NetworkConfig config;
        private readonly NetworkEventBus eventBus;

        public StatusClient(NetworkConfig config, NetworkEventBus eventBus)
        {
            this.config = config;
            this.eventBus = eventBus;
        }

        public async UniTask<NetworkResponse<E2C.Status>> ReqStatus(string platform, string version)
        {
            var packet = new C2E.Status
            {
                Platform = platform,
                Version = version,
            };
            string url = config.GatewayAddress + NetworkConfig.Routes.EndpointStatus;

            // HttpTransport 직접 호출 — withSessionHeaders 개념 자체가 없음.
            // headers=null 이면 default Content-Type / User-Agent 만 적용.
            // timeoutSec: 부팅 동기 경로 hang 방지 (위 StatusTimeoutSec 주석 참고).
            var response = await HttpTransport.PostAsync<C2E.Status, E2C.Status>(
                url, packet, headers: null, timeoutSec: StatusTimeoutSec);

            if (response.IsSuccess)
            {
                Debug.Log($"[StatusClient] /endpoint/status OK: ServerUrl={response.Data.ServerUrl} ChatUrl={response.Data.ChatUrl}");
            }
            else
            {
                string msg = $"/endpoint/status failed: {response.StatusCode}";
                Debug.LogWarning($"[StatusClient] {msg}");
                // ops monitoring 이 구독 가능하도록 event 발행. 구독자가 0 명이면
                // no-op (NetworkEventBus.Publish<T> 의 nil-handler 분기 안전).
                eventBus.Publish(new FGatewayStatusFailedEvent(response.StatusCode, msg));
            }
            return response;
        }
    }
}
