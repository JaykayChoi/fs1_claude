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

        public TrackStore(NetworkEventBus eventBus, ILobbyClient lobby)
        {
            this.eventBus = eventBus;
            this.lobby = lobby;
            eventBus.Subscribe<TrackStatus>(HandleTrackStatus);
            lobby.OnSessionExpired += HandleSessionExpired;
        }

        public void Dispose()
        {
            eventBus.Unsubscribe<TrackStatus>(HandleTrackStatus);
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
        }

        private void HandleSessionExpired()
        {
            Clear();
            Debug.Log("[TrackStore] Session expired, data cleared");
        }
    }
}
