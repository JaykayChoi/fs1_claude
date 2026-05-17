namespace FS1.Network
{
    // Narrow read-only view of GameConfig for gateway-driven URL resolution.
    //
    // EnableGateway 가 true 면 클라가 부팅 / 재로그인 시 gatewayd 의
    // /endpoint/status 를 먼저 호출해 동적으로 lobbyd / pushd URL 을 얻는다
    // (multi-node 운영 시점에 필요). false 면 NetworkConfig.ServerAddress 의
    // hardcoded URL 을 직접 사용 (dev / 단일 노드 운영).
    //
    // 서버 측 gatewayd 의 /endpoint/status 와는 다른 layer 의 토글 — 클라 단독
    // 으로 끄거나 켤 수 있음. 기본 false (dev 환경 호환).
    //
    // 실제 status 호출 wiring 은 Phase I 의 IStatusClient + 자동 re-login 흐름
    // 에서 구현. 본 인터페이스는 그 wiring 의 활성/비활성 토글로 사용.
    public interface IGatewayConfig
    {
        bool EnableGateway { get; }
    }
}
