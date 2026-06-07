using System;
using System.Collections.Generic;
using FS1.Network;

namespace FS1.Models
{
    // Track(서버 추적 상태) 캐시의 읽기 전용 인터페이스.
    //
    // MainQuest 는 서버가 보낸 RAW 저장 값 그대로다 — current-state 타입
    // (Production/HasItem) 퀘스트의 Count 는 서버 설계상 항상 0 으로 유지된다.
    // HasItem 진행 UI 를 만들 때는 IItemStore 의 실 보유 수량으로 진행도를 계산할 것;
    // 이 Count 를 클라이언트에서 "보정"하지 않는다 (적립형 GetItem 만 Count 가 누적됨).
    public interface ITrackStore
    {
        // 첫 TrackStatus 수신 전에는 null.
        MainQuest MainQuest { get; }

        // 사전 적립 카운터 목록. Key = "trackingType:cond1:cond2".
        IReadOnlyList<PlayTrack> PlayTracks { get; }

        // 다음 데일리 리셋까지 남은 초 (서버 계산값).
        int DailyResetTimer { get; }

        // TrackStatus 전체 스냅샷 수신 시 (post-login 로드 / 재조회).
        event Action Loaded;

        // MainQuest 가 갱신될 때마다 (status 스냅샷 / accept 전이 / reward 전진 모두 포함).
        // MainQuestFlowService 가 구독해 ready 연출 게이트를 처리한다.
        event Action MainQuestChanged;
    }
}
