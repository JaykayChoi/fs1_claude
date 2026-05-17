using Cysharp.Threading.Tasks;
using FS1.Network.C2E;
using FS1.Network.Core;
using UnityEngine;

namespace FS1.Network.Clients
{
    // IStatusClient 의 기본 구현 — HttpTransport 직접 호출.
    //
    // NetworkClientBase 상속 안 함:
    //   - X-Secret-Session 헤더 미필요 (pre-login)
    //   - NetworkEventBus 발행할 도메인 이벤트 없음 (status 응답은 caller 가 직접 처리)
    //   - LobbyClient/PushClient 와 *base server* 가 다름 (gatewayd vs lobbyd/pushd)
    public sealed class StatusClient : IStatusClient
    {
        private readonly NetworkConfig config;

        public StatusClient(NetworkConfig config)
        {
            this.config = config;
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
                Debug.LogWarning($"[StatusClient] /endpoint/status failed: {response.StatusCode}");
            }
            return response;
        }
    }
}
