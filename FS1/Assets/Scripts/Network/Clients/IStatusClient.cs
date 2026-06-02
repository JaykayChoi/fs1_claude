using Cysharp.Threading.Tasks;
using FS1.Network.Core;
using FS1.Network.E2C;

namespace FS1.Network.Clients
{
    // gatewayd 의 /endpoint/status 를 호출해 동적 lobbyd / pushd URL 을 받는
    // 클라이언트. multi-node 운영에서 부팅(최초 로그인) / 재로그인 시점에 가장
    // 먼저 호출되는 엔트리.
    //
    // ProjectLifetimeScope 에 항상 등록된다. GameConfig.EnableGateway 가 false 면
    // SessionRecoveryManager 가 호출 자체를 skip 하므로 NetworkConfig 의 hardcoded
    // ServerAddress / PushdAddress 만 사용된다.
    //
    // 인증 토큰 미사용 — gatewayd 는 pre-login 엔드포인트라 X-Secret-Session
    // 헤더 없이 호출. 그래서 NetworkClientBase 의 인프라를 상속하지 않고
    // HttpTransport 를 직접 사용한다 (Lobby/Push 와 다른 layering).
    //
    // 실패 모드:
    //   - StatusCode 0 / 5xx — 네트워크 / gateway 일시 장애. caller 가 retry
    //     또는 fallback (NetworkConfig hardcoded URL) 결정.
    //   - 4xx with ErrorData — 운영 정책 거부 (e.g. blocked region).
    //
    // 자동 re-login 흐름 (ε 프로토콜) 의 첫 단계로 IStatusClient.ReqStatus
    // 호출 → 응답의 ServerUrl 로 LobbyClient 의 base URL 갱신 → ReqDevLogin
    // 재시도. 본 인터페이스는 그 첫 단계만 책임 — re-login orchestration 은
    // 별도 manager (SESSION_TODO Phase I follow-up).
    public interface IStatusClient
    {
        UniTask<NetworkResponse<Status>> ReqStatus(string platform, string version);
    }
}
