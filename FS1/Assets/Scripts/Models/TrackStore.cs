using System;
using System.Collections.Generic;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Clients;
using FS1.Network.L2C;
using UnityEngine;

namespace FS1.Models
{
    // Track(메인 퀘스트 + play track) 서버 상태의 순수 캐시 — FleetStore 패턴.
    // post-login 체인의 ReqTrackStatus 응답(L2C.TrackStatus)을 NetworkEventBus 로
    // 수신해 채워진다. Store 는 서버 응답 이외의 경로로 변형되지 않는다 (Steam 오프라인도
    // LocalTrackBackend 가 같은 L2C 이벤트를 publish 하는 방식으로만 채운다).
    public sealed class TrackStore : ITrackStore, IDisposable
    {
        private readonly NetworkEventBus eventBus;
        private readonly ILobbyClient lobby;

        private List<PlayTrack> playTracks = new();

        public MainQuest MainQuest { get; private set; }
        public IReadOnlyList<PlayTrack> PlayTracks => playTracks;
        public int DailyResetTimer { get; private set; }

        public event Action Loaded;
        public event Action MainQuestChanged;

        public TrackStore(NetworkEventBus eventBus, ILobbyClient lobby)
        {
            this.eventBus = eventBus;
            this.lobby = lobby;
            eventBus.Subscribe<TrackStatus>(HandleTrackStatus);
            eventBus.Subscribe<TrackMainQuestAccept>(HandleMainQuestAccept);
            eventBus.Subscribe<TrackMainQuestReward>(HandleMainQuestReward);
            lobby.OnSessionExpired += HandleSessionExpired;
        }

        public void Dispose()
        {
            eventBus.Unsubscribe<TrackStatus>(HandleTrackStatus);
            eventBus.Unsubscribe<TrackMainQuestAccept>(HandleMainQuestAccept);
            eventBus.Unsubscribe<TrackMainQuestReward>(HandleMainQuestReward);
            lobby.OnSessionExpired -= HandleSessionExpired;
        }

        public void Clear()
        {
            MainQuest = null;
            playTracks = new List<PlayTrack>();
            DailyResetTimer = 0;
        }

        private void HandleTrackStatus(TrackStatus data)
        {
            // status 응답은 전체 스냅샷 — 통째로 교체한다.
            MainQuest = data.MainQuest;
            playTracks = data.PlayTracks ?? new List<PlayTrack>();
            DailyResetTimer = data.DailyResetTimer;
            Loaded?.Invoke();
            MainQuestChanged?.Invoke();
        }

        // NOTE: accept/reward 의 Store 갱신 경로는 온라인/오프라인이 의도적으로 다르다.
        // 온라인은 이 개별 핸들러들(서버 응답 패킷)로 MainQuest 만 갱신하고, 오프라인
        // LocalTrackBackend 는 전체 TrackStatus 스냅샷을 publish 해 HandleTrackStatus 로
        // 들어온다 (그래서 오프라인에서만 Loaded 가 추가 발화). 최종 MainQuest 상태는 양쪽이
        // 수렴하므로 한쪽을 "통일"하려면 Loaded 의미론과 아래 null 가드를 함께 검토할 것.
        private void HandleMainQuestAccept(TrackMainQuestAccept data)
        {
            // accept 응답은 전이 후 메인 퀘스트 스냅샷 (ready → in_progress).
            MainQuest = data.MainQuest;
            MainQuestChanged?.Invoke();
        }

        private void HandleMainQuestReward(TrackMainQuestReward data)
        {
            // 서버 RewardMainQuest 미러: rewarded=true 는 마지막 퀘스트 완료(머무름),
            // false 는 다음 퀘스트로 전진(카운트 리셋 + 응답 State = 새 퀘스트의 연출 게이트).
            if (MainQuest == null)
            {
                return;
            }

            if (data.Rewarded)
            {
                MainQuest.Rewarded = true;
            }
            else
            {
                MainQuest = new MainQuest
                {
                    No = data.NewMainQuestNo,
                    Count = 0,
                    Rewarded = false,
                    State = data.State,
                };
            }
            MainQuestChanged?.Invoke();
        }

        private void HandleSessionExpired()
        {
            Clear();
            Debug.Log("[TrackStore] Session expired, data cleared");
        }
    }
}
