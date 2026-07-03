using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.Errors;

// using FS1.Network.C2P / FS1.Network.P2C 를 의도적으로 가져오지 않음:
// C2P 와 P2C 양쪽에 동명의 Status / Fetch 클래스가 있어 fully-qualify 필요.
// 본 인터페이스는 응답 타입만 노출 (P2C.*), 요청 타입은 구현체 내부에서만 사용 (C2P.*).
namespace FS1.Network.Clients
{
    // Pushd 채널 인터페이스.
    //
    // URL ownership = interface ownership 원칙: 이 인터페이스의 ReqXxx 메서드들은
    // 모두 NetworkConfig.PushdAddress + /chat/{status,fetch,msg} 를 타겟한다.
    // lobbyd /secure/user/registerChat 은 ILobbyClient.ReqRegisterChat 에 있다.
    //
    // 라이프사이클: ClientNetworkBootstrap 이 L2C.Login NetworkEventBus 이벤트 수신 시
    // ILobbyClient.ReqRegisterChat() → 성공 시 IPushClient.ReqStatus() → 성공 시
    // StartFetchLoop() 호출. 종료 시 ILobbyClient.OnSessionExpired 와
    // IPushClient.OnSessionExpired 둘 다 구독 (같은 세션을 공유하므로 먼저 401 을
    // 받는 쪽이 트리거) → StopFetchLoop().
    //
    // 본 이터레이션 범위: globalChannel 채팅 1개 (Spec Round 2 결정).
    // 채널 join/leave/channels API 는 deferred.
    public interface IPushClient
    {
        // pushd 호출에서 401(세션 만료) 응답을 받으면 발화. lobbyd 와 동일한 X-Secret-Session 을
        // 공유하므로 한쪽이 만료를 감지하면 양쪽 모두 무효 상태로 봐야 한다. 본 이벤트가 노출되지
        // 않으면 fetch 루프는 자체 ct 가 끊길 때까지(=lobby ping 이 401 을 받아 OnSessionExpired
        // 를 발화할 때까지, 최대 pingIntervalSec) 401 을 반복하며 retry 한다.
        // ClientNetworkBootstrap 이 lobby/push 양쪽 이벤트를 모두 subscribe 해서 어느 쪽이 먼저
        // 401 을 잡든 즉시 StopFetchLoop 가 실행되도록 한다.
        event Action OnSessionExpired;

        // 등록 직후 클라가 호출해 pushd 측 세션 상태를 조회. globalChannel 자동 가입
        // 결과 + fetch 주기 등을 응답에 포함.
        //
        // [Idempotent] — pure read. 서버 state 변경 없음 (state-mutating join 은 register
        // 단계에서 끝). 5xx transient 시 SendWithRetry 가 안전.
        [Idempotent]
        UniTask<NetworkResponse<P2C.Status>> ReqStatus(
            Action<P2C.Status> onSuccess = null,
            Action<Proto> onError = null);

        // 장기 폴링 fetch. reqTimeUs는 클라가 현재 unix microseconds 를 보냄 — 서버는 echo 하며 실제 필터링은 server-side buffer drain.
        // 응답 Events 배열에 Control 카테고리(EControlEventType.FetchTimeout) 이벤트만 들어오면 보류 만료 sentinel — PushClient 가 필터 후 다음 fetch 호출.
        //
        // **NOT [Idempotent]** — long-poll 이라 서버가 호출마다 자신의 buffer 를 drain.
        // retry 가 같은 호출을 두 번 실행하면 이미 drain 된 buffer 를 또 한 번 비워서
        // 중간 이벤트가 누락될 수 있다. transient 실패는 RunFetchLoopAsync 의 retry
        // interval (PushdFetchRetryIntervalSec) 이 자체 처리.
        UniTask<NetworkResponse<P2C.Fetch>> ReqFetch(
            long reqTimeUs,
            Action<P2C.Fetch> onSuccess = null,
            Action<Proto> onError = null);

        // 채팅 메시지 송신. 요청 타입은 C2P.Message (NOT C2P.Msg - codegen 비대칭이므로 변경 금지),
        // 응답 타입은 P2C.Msg (빈 ack).
        // 클라 측 검증: GameConfig.maxChatMessageLength 초과 시 로컬 에러 반환만 (HTTP 호출 없이).
        // 차단어 / 도배 방지는 서버 측 pushd chatFilter + AntiSpamLog 가 처리.
        //
        // **NOT [Idempotent]** — state-mutating write. retry 시 같은 메시지가 중복 publish.
        UniTask<NetworkResponse<P2C.Msg>> ReqMsg(
            ChannelId chanId,
            string msg,
            Action<P2C.Msg> onSuccess = null,
            Action<Proto> onError = null);

        // 드라이버(ClientNetworkBootstrap)가 호출하는 fetch 루프 제어.
        // PushClient 자체가 CancellationTokenSource 와 세대(generation) 카운터를 소유.
        // 이미 실행 중이면 멱등 — 재로그인 시 같은 인스턴스에서 재호출 안전.
        void StartFetchLoop();
        void StopFetchLoop();
    }
}
