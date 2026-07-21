using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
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

        // The number of pending friend requests the caller has RECEIVED — the last FriendList payload's
        // IncomingRequests slice size, cached as a scalar. Drives the friend HUD red-dot (> 0 => at least
        // one request to review). A pure cached count: NO Secure*, NO validation (a Store is a display
        // cache — LOCALBACKEND.md hard rule).
        int IncomingRequestCount { get; }

        // Raised after any of the three slices is refreshed from a published L2C event.
        event Action FriendsChanged;

        // Raised ONLY when IncomingRequestCount actually changes (a FriendList ingest that moves the
        // count, or a session-expiry clear). The friend red-dot signal MainViewModel subscribes to —
        // kept distinct from the broad FriendsChanged so the red-dot recomputes only on a real
        // incoming-count change, mirroring MailStore.MailsChanged → IsMailRedDotVisible.
        event Action IncomingRequestsChanged;
    }

    // Pure server-state cache for the Friend graph — the mode-agnostic Store both RemoteFriendBackend
    // (online, real server FriendList) and LocalFriendBackend (the dev bot FriendList) drive by
    // publishing the SAME L2C payloads on NetworkEventBus. It subscribes to the three graph reads that
    // carry a friend list (FriendList / FriendRecommend / FriendPresence — plus FriendSearch, which
    // shares the recommend slice) and mirrors them into read-only slices. It holds NO validation and
    // NO Secure* (a Store is a pure display cache — LOCALBACKEND.md hard rule); the backend validates
    // and publishes, the Store just ingests. Mirrors the FacilityStore shape (subscribe in ctor,
    // Unsubscribe in Dispose, clear on session expiry).
    //
    // It ALSO subscribes to PushdEvent to keep the friend red-dot LIVE: a NewFriendRequest game-event
    // (someone sent the caller a request) triggers a friend/list re-fetch that refreshes the cached
    // IncomingRequestCount — the EXACT mechanism MailStore uses for the NewMail red-dot. Injecting the
    // IFriendBackend port for that re-fetch mirrors MailStore injecting IMailBackend (a Store re-fetching
    // its own status is an established pattern, not a violation of the pure-cache rule — it still never
    // mutates a Store directly; the re-fetch republishes a FriendList the Store ingests as usual).
    public sealed class FriendStore : IFriendStore, IDisposable
    {
        private readonly NetworkEventBus eventBus;
        private readonly ILobbyClient lobby;
        // The friend port, used only to re-fetch friend/list on a NewFriendRequest push (mirror
        // MailStore.mailBackend.RefreshStatusAsync). Friend.List is exempt from the global input blocker
        // (ServerRequestExemptions), so this background re-fetch never raises the input cover.
        private readonly IFriendBackend friendBackend;

        private List<FriendSummary> friends = new();
        private List<FriendSummary> recommend = new();
        private List<FriendSummary> presence = new();
        private int incomingRequestCount;

        public IReadOnlyList<FriendSummary> Friends => friends;
        public IReadOnlyList<FriendSummary> Recommend => recommend;
        public IReadOnlyList<FriendSummary> Presence => presence;
        public int IncomingRequestCount => incomingRequestCount;

        public event Action FriendsChanged;
        public event Action IncomingRequestsChanged;

        public FriendStore(NetworkEventBus eventBus, ILobbyClient lobby, IFriendBackend friendBackend)
        {
            this.eventBus = eventBus;
            this.lobby = lobby;
            this.friendBackend = friendBackend;
            eventBus.Subscribe<FriendList>(HandleFriendList);
            eventBus.Subscribe<FriendRecommend>(HandleFriendRecommend);
            eventBus.Subscribe<FriendSearch>(HandleFriendSearch);
            eventBus.Subscribe<FriendPresence>(HandleFriendPresence);
            // Live friend red-dot: a NewFriendRequest pushd game-event carries no useful payload, so
            // re-fetch the full friend/list to refresh IncomingRequestCount — the EXACT mechanism
            // MailStore uses for the NewMail red-dot. (localbackend mode has no pushd; there the
            // request-arrival path publishes a FriendList directly — see
            // LocalFriendBackend.PublishNewFriendRequestNotification.)
            eventBus.Subscribe<PushdEvent>(HandlePushdEvent);
            lobby.OnSessionExpired += HandleSessionExpired;
        }

        public void Dispose()
        {
            eventBus.Unsubscribe<FriendList>(HandleFriendList);
            eventBus.Unsubscribe<FriendRecommend>(HandleFriendRecommend);
            eventBus.Unsubscribe<FriendSearch>(HandleFriendSearch);
            eventBus.Unsubscribe<FriendPresence>(HandleFriendPresence);
            eventBus.Unsubscribe<PushdEvent>(HandlePushdEvent);
            lobby.OnSessionExpired -= HandleSessionExpired;
        }

        // friend/list — full replace of the friends slice (the caller's own friends) plus the cached
        // incoming-request count (from the IncomingRequests slice) that drives the red-dot. The
        // OutgoingRequests slice is still not cached — a request UI reads it from the response directly;
        // this Store's mandate is the friend + presence lists and the incoming-request COUNT.
        private void HandleFriendList(FriendList data)
        {
            friends = data?.Friends != null ? new List<FriendSummary>(data.Friends) : new List<FriendSummary>();
            SetIncomingRequestCount(data?.IncomingRequests?.Count ?? 0);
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

        // A NewFriendRequest pushd game-event means someone sent the caller a friend request. It carries
        // no useful payload (like NewMail), so re-fetch the full friend/list to refresh the cached
        // IncomingRequestCount — the online live-red-dot path (mirror MailStore.HandlePushdEvent). Fires
        // only online; in localbackend mode there is no pushd (the request-arrival twin publishes a
        // FriendList directly), so this handler is inert there.
        private void HandlePushdEvent(PushdEvent ev)
        {
            if (ev.Category == EPushdCategory.Game
                && ev.Type == (short)EGameEventType.NewFriendRequest)
            {
                friendBackend.ListAsync().Forget();
            }
        }

        // Update the cached incoming-request count and raise IncomingRequestsChanged only on a real
        // transition (mirrors ReactiveProperty's change-only semantics), so a FriendList ingest that
        // leaves the count unchanged does not needlessly recompute the red-dot.
        private void SetIncomingRequestCount(int count)
        {
            if (incomingRequestCount == count)
            {
                return;
            }
            incomingRequestCount = count;
            IncomingRequestsChanged?.Invoke();
        }

        public void Clear()
        {
            friends = new List<FriendSummary>();
            recommend = new List<FriendSummary>();
            presence = new List<FriendSummary>();
            // Clear the red-dot too (raises IncomingRequestsChanged when it was non-zero) so a logout
            // hides it — the count is server state and must not survive the session.
            SetIncomingRequestCount(0);
        }

        private void HandleSessionExpired()
        {
            Clear();
            Debug.Log("[FriendStore] Session expired, data cleared");
        }
    }
}
