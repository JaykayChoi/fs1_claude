using System;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.L2C;
using UnityEngine;
using VContainer.Unity;

namespace FS1.Models.Application
{
    // auto-finish(IsAutoFinishOnComplete) 메인 퀘스트의 무음 자동 완료.
    //
    // 일반 퀘스트는 보상 클레임(MainViewModel)으로 reward 를 호출해 전진하지만, auto-finish
    // 퀘스트는 보상이 없으므로 클레임 UI/보상 팝업이 없다 — questcount 도달 즉시 바로 다음
    // 퀘스트로 전진해야 한다. 이 서비스가 TrackStore 의 진행도 신호를 구독해, 활성 퀘스트가
    // auto-finish 이고 완료 조건을 만족하면 ITrackBackend.CompleteMainQuestAsync 를 발화한다.
    //
    // 레이어링(CLIENT_RULE §3): 트리거는 Application Service 가 소유한다 — TrackStore(순수
    // 캐시)는 진행도 신호(ProgressChanged)와 순수 판정만 제공하고 백엔드를 호출하지
    // 않는다. 포트(ITrackBackend)는 mode-agnostic 이라 localbackend(LocalTrackBackend)도 동일 경로.
    //
    // MainQuestFlowService 와 달리 연출/대화/씬(activeSceneKey)에 게이팅되지 않는다 — auto-finish
    // 완료는 무음·씬 무관이며, questcount 가 어느 씬에서 채워지든 즉시 전진해야 하기 때문이다.
    public sealed class MainQuestAutoFinishService : IInitializable, IDisposable
    {
        private readonly ITrackStore trackStore;
        private readonly ITrackBackend trackBackend;

        // complete 라운드트립 in-flight 가드 — await 전에 set, await 완료 후 finally 에서 해제한다.
        // 해제를 await 완료 후로 미루는 게 핵심: 응답(online TrackMainQuestComplete / localbackend
        // TrackStatus)이 Store 에 반영돼 진행도가 갱신된 뒤에야 판정을 다시 돌 수 있다. 응답은
        // await 내부에서 동기적으로 신호를 발화할 수 있는데, 그때는 inFlight 가 아직 true 라
        // 재진입이 억제된다. 최종 중복 방어는 판정(IsActiveMainQuestAutoFinishCompletable)이 매번
        // 현재 Store 상태를 재검사하는 것이며, 서버 멱등(stale-no no-op + 완료 재검증)이 백스톱.
        private bool inFlight;

        public MainQuestAutoFinishService(ITrackStore trackStore, ITrackBackend trackBackend)
        {
            this.trackStore = trackStore;
            this.trackBackend = trackBackend;
        }

        public void Initialize()
        {
            // ProgressChanged 하나만 구독한다: 체이닝 규칙상 모든 정체성 경로(status/accept/
            // reward/complete)가 ProgressChanged 도 함께 쏘고, 현재-상태 틱(item/facility)도
            // ProgressChanged 로 오므로 이 신호 하나가 완료 판정에 필요한 모든 시점을 덮는다.
            // MainQuestChanged 를 추가 구독하면 정체성 경로마다 TryAutoComplete 가 중복 호출될
            // 뿐(inFlight 가드로 무해하지만 잉여)이라 구독하지 않는다 — MainViewModel 의
            // ProgressChanged-단일 구독과 동일한 근거.
            trackStore.ProgressChanged += TryAutoComplete;
        }

        public void Dispose()
        {
            trackStore.ProgressChanged -= TryAutoComplete;
        }

        private void TryAutoComplete()
        {
            if (inFlight)
            {
                return;
            }
            if (!trackStore.IsActiveMainQuestAutoFinishCompletable)
            {
                return;
            }

            MainQuest mq = trackStore.MainQuest;
            if (mq == null)
            {
                // 판정이 true 면 mq 는 non-null 이지만, 신호 사이 경쟁 대비 방어.
                return;
            }

            inFlight = true;
            // 활성 퀘스트 No 를 stale-no 가드로 전달 — 서버가 현재 활성과 다르면 멱등 no-op.
            CompleteAsync(mq.No).Forget();
        }

        private async UniTaskVoid CompleteAsync(MainQuestNo mainQuestNo)
        {
            bool advanced = false;
            try
            {
                NetworkResponse<TrackMainQuestComplete> resp =
                    await trackBackend.CompleteMainQuestAsync(mainQuestNo);
                advanced = resp.IsSuccess;
            }
            catch (Exception e)
            {
                // 복구 가능: 실패해도 다음 ProgressChanged 신호에서 재시도되므로
                // 치명적이지 않다. 진행 신호는 자주 발생하니 LogError 대신 LogWarning 으로 둬
                // 지속 거부 시 콘솔 오염을 줄인다.
                Debug.LogWarning(
                    $"[MainQuestAutoFinishService] CompleteMainQuestAsync failed: {e.Message}");
            }
            finally
            {
                inFlight = false;
            }

            // 캐스케이드: 방금 전진한 다음 퀘스트도 auto-finish 이고 이미 완료 조건을 만족하면
            // 연달아 완료시킨다. 판정이 현재 Store 상태를 재검사하므로 안전 — 미충족/비-auto-finish
            // 면 no-op. 성공한 경우에만 재검사한다: 실패 시 재검사하면 같은(미전진) 퀘스트로 무한
            // 재시도가 되기 때문(실패는 다음 ProgressChanged 신호에서 재시도).
            if (advanced)
            {
                TryAutoComplete();
            }
        }
    }
}
