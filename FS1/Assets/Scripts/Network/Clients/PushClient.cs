using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.Errors;

// using FS1.Network.C2P / FS1.Network.P2C 미포함 — C2P/P2C 에 동명의 Status, Fetch 가 있어 ambiguous reference 발생.
// 모든 C2P/P2C 타입을 본 파일 내에서 fully-qualified 로 참조.

namespace FS1.Network.Clients
{
    // pushd /chat/{status,fetch,msg} 채널 구현.
    //
    // NetworkClientBase 를 상속해 SendAsync / HandleError / PublishL2CResponse / OnSessionExpired 인프라를 그대로 사용한다.
    // lobbyd 채널인 LobbyClient 와 sibling — URL base 만 NetworkConfig.PushdAddress 로 다르고,
    // 세션 헤더(X-Secret-Session)는 동일하게 NetworkSession 에서 주입.
    //
    // 라이프사이클 / 동시성 모델:
    //  • StartFetchLoop / StopFetchLoop 는 멱등하며 단일 스레드(Unity 메인) 에서만 호출됨.
    //  • 헌 fetch 응답이 StopFetchLoop 이후에 도착해 stale 이벤트를 publish 하는 race 를
    //    'generation 카운터' 로 차단 (Codex 적대적 리뷰 Finding 2 대응).
    //    StartFetchLoop 가 ++currentGen 하고, RunFetchLoopAsync 가 자기 myGen 을 캡쳐 후
    //    각 await 직후 (myGen != currentGen || ct.IsCancellationRequested) 면 즉시 return.
    //  • HttpTransport.PostAsync 는 CancellationToken 을 받지 않아 await 자체를 인터럽트할 수 없으므로,
    //    generation + ct 체크가 publish 게이트가 된다.
    public sealed class PushClient : NetworkClientBase, IPushClient, IDisposable
    {
        // MaxChatMessageLength 만 본다 — IPushdConfig 로 좁게 주입 (GameConfig.cs 규칙).
        private readonly IPushdConfig pushdConfig;
        private CancellationTokenSource fetchCts;
        // generation: StartFetchLoop 호출 시마다 증가. RunFetchLoopAsync 의 로컬 myGen 과 다르면
        // "이미 새 세대가 시작됐다" 의미이므로 publish 금지하고 자신은 종료.
        private int currentGen;

        public PushClient(
            NetworkSession session,
            NetworkEventBus eventBus,
            NetworkConfig config,
            IPushdConfig pushdConfig)
            : base(session, eventBus, config)
        {
            this.pushdConfig = pushdConfig;
        }

        public UniTask<NetworkResponse<P2C.Status>> ReqStatus(
            Action<P2C.Status> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.PushdAddress + NetworkConfig.Routes.PushdStatus;
            // [Idempotent] — READ-only. 5xx transient 시 SendWithRetry 가 jitter+backoff
            // 3회. ClientNetworkBootstrap 의 register → status 흐름이 transient 장애에
            // 견딜 수 있게 한다.
            return SendWithRetry<C2P.Status, P2C.Status>(
                url, new C2P.Status(), withSessionHeaders: true,
                onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<P2C.Fetch>> ReqFetch(
            long reqTimeUs,
            Action<P2C.Fetch> onSuccess = null,
            Action<Proto> onError = null)
        {
            string url = config.PushdAddress + NetworkConfig.Routes.PushdFetch;
            return SendAsync<C2P.Fetch, P2C.Fetch>(
                url, new C2P.Fetch { ReqTime = reqTimeUs }, withSessionHeaders: true,
                onSuccess: onSuccess, onError: onError);
        }

        public UniTask<NetworkResponse<P2C.Msg>> ReqMsg(
            ChannelId chanId,
            string msg,
            Action<P2C.Msg> onSuccess = null,
            Action<Proto> onError = null)
        {
            // 클라 측 단일 검증 — 길이만. 차단어/도배/카테고리 권한은 서버 신뢰.
            // IPushdConfig.MaxChatMessageLength 와 pushd 서버 측 한도가 어긋날 경우 서버 에러로 fallback.
            if (msg != null && msg.Length > pushdConfig.MaxChatMessageLength)
            {
                var errorResp = new NetworkResponse<P2C.Msg>
                {
                    IsSuccess = false,
                    StatusCode = 0,
                    ErrorData = new Error
                    {
                        Info = new Proto
                        {
                            Code = EErrorCode.InvalidParam,
                            Handle = EErrorHandle.Toast,
                            Dev = $"Message length {msg.Length} exceeds client limit {pushdConfig.MaxChatMessageLength}.",
                        },
                    },
                };
                onError?.Invoke(errorResp.ErrorData.Info);
                return UniTask.FromResult(errorResp);
            }

            string url = config.PushdAddress + NetworkConfig.Routes.PushdMsg;
            // pushd 서버는 C2P.Message.Msg 필드를 FClientMsg({"msg":"..."}) JSON 봉투로 디코드한다
            // (go/pushd/route/chat/msg.go:25-29, 78-79 참조). 향후 첨부 메타(mention, 이모지 코드 등)
            // 가 같은 봉투에 추가될 수 있도록 한 단계 더 감싼 구조. 원시 텍스트를 그대로 보내면
            // 서버가 json.Unmarshal 실패로 InvalidParam 거절. JsonConvert.SerializeObject 가 따옴표/
            // 백슬래시/Unicode 를 안전하게 escape.
            string envelope = "{\"msg\":" + JsonConvert.SerializeObject(msg) + "}";
            // 요청은 C2P.Message, 응답은 P2C.Msg — codegen 비대칭이며 의도된 것.
            return SendAsync<C2P.Message, P2C.Msg>(
                url, new C2P.Message { ChanId = chanId, Msg = envelope }, withSessionHeaders: true,
                onSuccess: onSuccess, onError: onError);
        }

        public void StartFetchLoop()
        {
            // 이미 실행 중이면 멱등. fetchCts != null 은 "활성 루프 존재" 의미.
            // 재로그인 시 동일 PushClient 인스턴스에서 Stop → Start 순으로 호출되며, Stop이 cts를 null로 만들었으므로 이 가드 통과.
            if (fetchCts != null)
            {
                return;
            }
            fetchCts = new CancellationTokenSource();
            // ++currentGen: 이번 루프의 세대 식별자. 캡처 후 RunFetchLoopAsync 로 전달.
            // 후속 StopFetchLoop 이후 또 StartFetchLoop 가 불리면 currentGen 이 또 증가하므로
            // 헌 루프의 myGen 캡쳐값과 달라져 publish 가 차단됨.
            int myGen = ++currentGen;
            RunFetchLoopAsync(myGen, fetchCts.Token).Forget();
        }

        public void StopFetchLoop()
        {
            // OnSessionExpired 와 Dispose 양쪽에서 호출됨. 이미 중단된 상태에서도 안전.
            // CancellationTokenSource Cancel/Dispose 는 멱등. 단 Dispose 후 Cancel 호출은 ObjectDisposedException 이므로
            // 순서 보장 위해 Cancel → Dispose 순으로 호출.
            fetchCts?.Cancel();
            fetchCts?.Dispose();
            fetchCts = null;
        }

        public void Dispose()
        {
            // VContainer 의 IDisposable 라이프타임이 컨테이너 teardown 시 호출. 헌 루프 정리.
            StopFetchLoop();
        }

        private async UniTaskVoid RunFetchLoopAsync(int myGen, CancellationToken ct)
        {
            // myGen != currentGen 체크는 "내가 헌 세대가 됐다" 감지용. ct.IsCancellationRequested 는 명시적 취소.
            // 둘 다 체크하는 이유: cts.Cancel() 이후에도 await 가 끝나기 전에 새 cts/새 세대가 시작되었을 수 있음.
            while (myGen == currentGen && !ct.IsCancellationRequested)
            {
                // ReqTime 은 서버 측 필터링용이 아니고 round-trip 식별자 (hub/session.go 의 GetMessages 는 buffer drain).
                // 현재 unix microseconds 를 그대로 사용 — 새 세션에서도 누적 상태 없이 깨끗하게 시작 가능.
                long reqTimeUs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1000;
                var resp = await ReqFetch(reqTimeUs);

                // await 직후 race 차단 (Codex Finding 2): HTTP 응답이 도착했지만 그 사이 Stop/Start 가 일어났을 수 있음.
                // 새 세대가 시작됐거나 명시적 취소 요청이 있었으면 publish 없이 즉시 종료.
                if (myGen != currentGen || ct.IsCancellationRequested)
                {
                    return;
                }

                if (resp.IsSuccess && resp.Data?.Events != null)
                {
                    foreach (var ev in resp.Data.Events)
                    {
                        // Control 카테고리 이벤트(FetchTimeout, FetchCanceled)는 long-poll 전송 제어 sentinel — Store/UI 에 흘리지 않음.
                        if (ev.Category == EPushdCategory.Control)
                        {
                            continue;
                        }
                        eventBus.Publish(ev);
                    }
                }
                else if (myGen == currentGen && !ct.IsCancellationRequested)
                {
                    // 실패 시 재시도까지 고정 주기 대기 (지수 백오프 아님 — Spec Round 5).
                    // 401 의 경우 NetworkClientBase.HandleError 가 OnSessionExpired 이벤트를 발행 → 드라이버에서 StopFetchLoop 호출 → ct 취소 → Delay 가 OperationCanceledException 으로 빠져나옴.
                    try
                    {
                        await UniTask.Delay(
                            TimeSpan.FromSeconds(config.PushdFetchRetryIntervalSec),
                            cancellationToken: ct);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    // Delay 도중 새 세대가 시작됐을 수 있으므로 다시 한 번 체크.
                    if (myGen != currentGen)
                    {
                        return;
                    }
                }
            }
        }
    }
}
