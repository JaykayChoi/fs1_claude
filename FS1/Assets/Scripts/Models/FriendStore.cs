using System;
using System.Collections.Generic;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Clients;
using FS1.Network.L2C;
using UnityEngine;

namespace FS1.Models
{
    // Read-only slice of the Friend (친구) graph a ViewModel binds to.
    public interface IFriendStore
    {
        // The caller's current friends (the last FriendList payload's Friends).
        IReadOnlyList<FriendSummary> Friends { get; }

        // The most recent recommend / search candidate list (the last FriendRecommend or
        // FriendSearch payload). Both share this one slice — a ViewModel that wants them apart
        // re-fetches; the localbackend/online graph publishes whichever the last call requested.
        IReadOnlyList<FriendSummary> Recommend { get; }

        // The most recent presence snapshot (the last FriendPresence payload's Friends).
        IReadOnlyList<FriendSummary> Presence { get; }

        // Raised after any of the three slices is refreshed from a published L2C event.
        event Action FriendsChanged;
    }

    // Pure server-state cache for the Friend graph — the mode-agnostic Store both RemoteFriendBackend
    // (online, real server FriendList) and LocalFriendBackend (the dev bot FriendList) drive by
    // publishing the SAME L2C payloads on NetworkEventBus. It subscribes to the three graph reads that
    // carry a friend list (FriendList / FriendRecommend / FriendPresence — plus FriendSearch, which
    // shares the recommend slice) and mirrors them into read-only slices. It holds NO validation and
    // NO Secure* (a Store is a pure display cache — LOCALBACKEND.md hard rule); the backend validates
    // and publishes, the Store just ingests. Mirrors the FacilityStore shape (subscribe in ctor,
    // Unsubscribe in Dispose, clear on session expiry).
    public sealed class FriendStore : IFriendStore, IDisposable
    {
        private readonly NetworkEventBus eventBus;
        private readonly ILobbyClient lobby;

        private List<FriendSummary> friends = new();
        private List<FriendSummary> recommend = new();
        private List<FriendSummary> presence = new();

        public IReadOnlyList<FriendSummary> Friends => friends;
        public IReadOnlyList<FriendSummary> Recommend => recommend;
        public IReadOnlyList<FriendSummary> Presence => presence;

        public event Action FriendsChanged;

        public FriendStore(NetworkEventBus eventBus, ILobbyClient lobby)
        {
            this.eventBus = eventBus;
            this.lobby = lobby;
            eventBus.Subscribe<FriendList>(HandleFriendList);
            eventBus.Subscribe<FriendRecommend>(HandleFriendRecommend);
            eventBus.Subscribe<FriendSearch>(HandleFriendSearch);
            eventBus.Subscribe<FriendPresence>(HandleFriendPresence);
            lobby.OnSessionExpired += HandleSessionExpired;
        }

        public void Dispose()
        {
            eventBus.Unsubscribe<FriendList>(HandleFriendList);
            eventBus.Unsubscribe<FriendRecommend>(HandleFriendRecommend);
            eventBus.Unsubscribe<FriendSearch>(HandleFriendSearch);
            eventBus.Unsubscribe<FriendPresence>(HandleFriendPresence);
            lobby.OnSessionExpired -= HandleSessionExpired;
        }

        // friend/list — full replace of the friends slice (the caller's own friends). The pending
        // request slices (IncomingRequests / OutgoingRequests) are not cached here — a request UI can
        // read them from the response directly; this Store's mandate is the friend + presence lists.
        private void HandleFriendList(FriendList data)
        {
            friends = data?.Friends != null ? new List<FriendSummary>(data.Friends) : new List<FriendSummary>();
            FriendsChanged?.Invoke();
        }

        private void HandleFriendRecommend(FriendRecommend data)
        {
            recommend = data?.Friends != null ? new List<FriendSummary>(data.Friends) : new List<FriendSummary>();
            FriendsChanged?.Invoke();
        }

        // friend/search shares the recommend slice — both are "candidates to befriend" lists.
        private void HandleFriendSearch(FriendSearch data)
        {
            recommend = data?.Friends != null ? new List<FriendSummary>(data.Friends) : new List<FriendSummary>();
            FriendsChanged?.Invoke();
        }

        private void HandleFriendPresence(FriendPresence data)
        {
            presence = data?.Friends != null ? new List<FriendSummary>(data.Friends) : new List<FriendSummary>();
            FriendsChanged?.Invoke();
        }

        public void Clear()
        {
            friends = new List<FriendSummary>();
            recommend = new List<FriendSummary>();
            presence = new List<FriendSummary>();
        }

        private void HandleSessionExpired()
        {
            Clear();
            Debug.Log("[FriendStore] Session expired, data cleared");
        }
    }
}
