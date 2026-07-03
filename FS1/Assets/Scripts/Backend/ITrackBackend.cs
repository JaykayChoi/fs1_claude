using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend
{
    // Track 도메인 mutation 포트 (ports-always — 게임플레이는 ILobbyClient 를 직접 부르지
    // 않는다). 읽기(track status)는 별도 — post-login 로더가 채우는 TrackStore 가 담당한다.
    //
    // - AcceptMainQuestAsync: ready(시작 대화 미시청) → in_progress 전이.
    //   go 서버 멱등(이미 in_progress 면 no-op 성공) — MainQuestFlowService 의 가드가
    //   중복 호출해도 안전하다. 응답은 accept 후 메인 퀘스트 스냅샷.
    // - RewardMainQuestAsync: 보상 수령 — 보상 아이템을 지급하고 다음 퀘스트로
    //   진행시킨다 (마지막 퀘스트면 rewarded=true 로 머무름). state 는 보상 게이트가
    //   아니므로 ready 인 채로도 보상 가능.
    public interface ITrackBackend
    {
        // mainQuestNo: 클라이언트가 수락 요청하는 퀘스트 번호. go 서버/로컬 백엔드가 현재
        // 활성 퀘스트와 비교하여 다르면 멱등 no-op(현재 스냅샷) 으로 응답한다.
        // default(MainQuestNo) 를 전달하면 검사를 건너뛴다(레거시 경로 호환).
        UniTask<NetworkResponse<TrackMainQuestAccept>> AcceptMainQuestAsync(
            MainQuestNo mainQuestNo,
            Action<TrackMainQuestAccept> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<TrackMainQuestReward>> RewardMainQuestAsync(
            Action<TrackMainQuestReward> onSuccess = null,
            Action<Proto> onError = null);

        // CompleteMainQuestAsync: auto-finish(IsAutoFinishOnComplete) 퀘스트 완료 — 보상 없이
        // 다음 퀘스트로 전진(reward 의 대체). questcount 도달 감지 시 MainQuestAutoFinishService 가
        // 호출한다(클레임 UI/보상 팝업 없음). mainQuestNo 는 go 서버 stale-no 가드용 — 현재 활성
        // 퀘스트와 다르면 멱등 no-op(현재 스냅샷)으로 응답한다.
        UniTask<NetworkResponse<TrackMainQuestComplete>> CompleteMainQuestAsync(
            MainQuestNo mainQuestNo,
            Action<TrackMainQuestComplete> onSuccess = null,
            Action<Proto> onError = null);
    }
}
