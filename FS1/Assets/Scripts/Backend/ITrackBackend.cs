using System;
using Cysharp.Threading.Tasks;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend
{
    // Track 도메인 mutation 포트 (ports-always — 게임플레이는 ILobbyClient 를 직접 부르지
    // 않는다). 읽기(track status)는 별도 — post-login 로더가 채우는 TrackStore 가 담당한다.
    //
    // - AcceptMainQuestAsync: ready(시작 대화 미시청) → in_progress 전이.
    //   서버 멱등(이미 in_progress 면 no-op 성공) — MainQuestFlowService 의 가드가
    //   중복 호출해도 안전하다. 응답은 accept 후 메인 퀘스트 스냅샷.
    // - RewardMainQuestAsync: 보상 수령 — 보상 아이템을 지급하고 다음 퀘스트로
    //   진행시킨다 (마지막 퀘스트면 rewarded=true 로 머무름). state 는 보상 게이트가
    //   아니므로 ready 인 채로도 보상 가능.
    public interface ITrackBackend
    {
        UniTask<NetworkResponse<TrackMainQuestAccept>> AcceptMainQuestAsync(
            Action<TrackMainQuestAccept> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<TrackMainQuestReward>> RewardMainQuestAsync(
            Action<TrackMainQuestReward> onSuccess = null,
            Action<Proto> onError = null);
    }
}
