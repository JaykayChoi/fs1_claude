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
            var response = await HttpTransport.PostAsync<C2E.Status, E2C.Status>(url, packet, headers: null);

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
