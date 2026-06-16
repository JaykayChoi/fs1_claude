using System;
using System.Collections.Generic;
using FS1.Cms;
using FS1.Network;

namespace FS1.Models
{
    // Track(서버 추적 상태) 캐시 + 클라이언트 추적 허브의 읽기 전용 인터페이스.
    //
    // MainQuest 는 서버가 보낸 RAW 저장 값 그대로다 — current-state 타입
    // (Production/HasItem/PlaceFacility) 퀘스트의 Count 는 서버 설계상 항상 0 으로 유지된다.
    // 그 대신 TrackStore 가 ItemStore/FacilityStore 를 READ-ONLY 로 참조해 current-state
    // 진행도를 직접 산출하고, 모든 dispatch 마다 통합 진행도를 ActiveQuestProgress 에 캐시한 뒤
    // 단일 ProgressChanged 신호를 broadcast 한다 (consumer 는 read-on-event, 재계산 없음).
    public interface ITrackStore
    {
        // 첫 TrackStatus 수신 전에는 null.
        MainQuest MainQuest { get; }

        // 사전 적립 카운터 목록. Key = "trackingType:cond1:cond2".
        IReadOnlyList<PlayTrack> PlayTracks { get; }

        // 다음 데일리 리셋까지 남은 초 (서버 계산값).
        int DailyResetTimer { get; }

        // 활성 메인 퀘스트의 "유효 진행도" — 모든 tracking type 을 통합한 캐시 값.
        // 매 dispatch(서버 status/accept/reward/trackdiff OR 클라 item/facility 변경) 직전에
        // 통째로 재계산되어 저장되므로, ProgressChanged 시점에 항상 일관된 스냅샷이다.
        // (read 시 재계산하지 않음 — recompute-on-read 금지.)
        int ActiveQuestProgress { get; }

        // (type, cond1, cond2) 한 쌍의 비적립형 평가값 — 서버 wtrack.GetNonAccumulatingValue 와
        // 같은 이름·형태. HasItem → 보유 수량, PlaceFacility → 배치된 시설 수, 미구현 이벤트 타입
        // (ArrivePort/HasCargo/RecruitCrew/EnterInn/Production) → 0 // TODO.
        // UsePlayTrack 은 여기서 다루지 않는다 (PlayTracks 값은 ActiveQuestProgress 계산에서 처리).
        int GetNonAccumulatingValue(ETrackingType type, int cond1, int cond2);

        // 활성 메인 퀘스트가 auto-finish(IsAutoFinishOnComplete)이고 완료 조건(ActiveQuestProgress
        // >= QuestCount)을 만족하는지 — 순수 판정(백엔드 호출 없음). MainQuestAutoFinishService 가
        // ProgressChanged/MainQuestChanged 마다 읽어 complete 호출 여부를 결정한다. CMS row 가
        // 없으면(stale/마지막) false.
        bool IsActiveMainQuestAutoFinishCompletable { get; }

        // TrackStatus 전체 스냅샷 수신 시 (post-login 로드 / 재조회).
        event Action Loaded;

        // MainQuest 정체성/lifecycle 변화 (status 스냅샷 / accept 전이 / reward 전진).
        // NARROW — MainQuestFlowService 가 구독해 ready 연출 게이트를 처리한다.
        // (chaining 규칙: 이 신호를 올리는 경로는 ProgressChanged 도 반드시 함께 올린다.)
        event Action MainQuestChanged;

        // 진행도 재계산이 일어날 때마다 발화 — current-state(item/facility) tick 포함. BROAD.
        // MainViewModel 의 퀘스트 진행 렌더가 이 신호를 구독한다.
        // (item/facility tick 은 ONLY 이 신호만 올린다; 정체성 변화 경로는 둘 다 올린다.)
        event Action ProgressChanged;
    }
}
