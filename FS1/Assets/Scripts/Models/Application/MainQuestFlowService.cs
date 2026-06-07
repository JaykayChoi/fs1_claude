using System;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using VContainer.Unity;

namespace FS1.Models.Application
{
    // 메인 퀘스트 ready(시작 대화 미시청) 상태의 연출 게이트 처리.
    //
    // TrackStore.MainQuestChanged(status 스냅샷 / accept 전이 / reward 전진)를 구독해
    // 현재 퀘스트가 ready 일 때:
    // - PrevStartDialogueNo != 0 → 시작 대화 연출 후 ITrackBackend.AcceptMainQuestAsync 로
    //   in_progress 전이. 연출 시스템이 아직 없어 TODO 로 두고 ready 를 유지한다
    //   (적립·보상은 ready 에서도 동작하므로 게임 진행은 막히지 않는다).
    // - PrevStartDialogueNo == 0 → 서버 파생 규칙상 ready 로 관측될 수 없지만,
    //   (과거 데이터 등으로) 관측되면 즉시 accept 를 요청하는 가드. 서버 accept 는
    //   멱등(이미 in_progress 면 no-op 성공)이라 중복 호출에 안전하다.
    //
    // accept 응답은 TrackStore 가 ingest 하며 다시 MainQuestChanged 가 돌지만,
    // 그때는 state 가 in_progress 라 이 서비스는 아무것도 하지 않는다 (재진입 안전).
    // RegisterEntryPoint (DI_GUIDE Rule 3/4): 구독은 ctor 가 아니라 Initialize 에서 —
    // 컨테이너 빌드 직후 호출되어 첫 TrackStatus 도착 전에 구독이 살아 있다.
    public sealed class MainQuestFlowService : IInitializable, IDisposable
    {
        private readonly ITrackStore trackStore;
        private readonly ITrackBackend trackBackend;
        private readonly ICmsProvider cms;

        public MainQuestFlowService(
            ITrackStore trackStore,
            ITrackBackend trackBackend,
            ICmsProvider cms)
        {
            this.trackStore = trackStore;
            this.trackBackend = trackBackend;
            this.cms = cms;
        }

        public void Initialize()
        {
            trackStore.MainQuestChanged += HandleMainQuestChanged;
        }

        public void Dispose()
        {
            trackStore.MainQuestChanged -= HandleMainQuestChanged;
        }

        private void HandleMainQuestChanged()
        {
            var mainQuest = trackStore.MainQuest;
            if (mainQuest == null || mainQuest.Rewarded)
            {
                return;
            }
            if (mainQuest.State != EQuestState.Ready)
            {
                return;
            }

            CmsMainQuestRow row = cms.GetMainQuest(mainQuest.No);
            if (row == null)
            {
                return;
            }

            if (row.PrevStartDialogueNo == 0)
            {
                // 가드: 시작 대화가 없는 퀘스트는 ready 일 수 없다 — 관측되면 즉시 수락.
                trackBackend.AcceptMainQuestAsync().Forget();
                return;
            }

            // TODO: PrevStartDialogueNo(row.PrevStartDialogueNoRow) 시작 대화 연출.
            // 연출 시스템이 들어오면 여기서 대화를 재생하고, 연출 종료 콜백에서
            // trackBackend.AcceptMainQuestAsync() 를 호출해 in_progress 로 전이한다.
            // 그 전까지는 ready 를 유지한다 (사용자 결정 — 자동 accept 하지 않음).
        }
    }
}
