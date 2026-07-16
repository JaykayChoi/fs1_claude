using System;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Network.Clients;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Remote
{
    // Server-backed IFriendBackend: a thin pass-through to ILobbyClient.ReqFriend*. The lobby methods
    // already publish their L2C response on NetworkEventBus via NetworkClientBase.SendAsync, so there
    // are no extra side effects here — mirror RemoteGuildBackend.
    public sealed class RemoteFriendBackend : IFriendBackend
    {
        private readonly ILobbyClient lobby;

        public RemoteFriendBackend(ILobbyClient lobby)
        {
            this.lobby = lobby;
        }

        public UniTask<NetworkResponse<FriendRecommend>> RecommendAsync(
            Action<FriendRecommend> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFriendRecommend(onSuccess, onError);

        public UniTask<NetworkResponse<FriendSearch>> SearchAsync(
            string text,
            Action<FriendSearch> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFriendSearch(text, onSuccess, onError);

        public UniTask<NetworkResponse<FriendList>> ListAsync(
            Action<FriendList> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFriendList(onSuccess, onError);

        public UniTask<NetworkResponse<FriendPresence>> PresenceAsync(
            Action<FriendPresence> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFriendPresence(onSuccess, onError);

        public UniTask<NetworkResponse<FriendAddRequest>> AddRequestAsync(
            UserId targetUserId,
            Action<FriendAddRequest> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFriendAddRequest(targetUserId, onSuccess, onError);

        public UniTask<NetworkResponse<FriendRespond>> RespondAsync(
            UserId userId, bool accept,
            Action<FriendRespond> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFriendRespond(userId, accept, onSuccess, onError);

        public UniTask<NetworkResponse<FriendDelete>> DeleteAsync(
            UserId userId,
            Action<FriendDelete> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFriendDelete(userId, onSuccess, onError);

        public UniTask<NetworkResponse<FriendBlock>> BlockAsync(
            UserId userId,
            Action<FriendBlock> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFriendBlock(userId, onSuccess, onError);

        public UniTask<NetworkResponse<FriendUnblock>> UnblockAsync(
            UserId userId,
            Action<FriendUnblock> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFriendUnblock(userId, onSuccess, onError);

        public UniTask<NetworkResponse<FriendVisit>> VisitAsync(
            UserId userId,
            Action<FriendVisit> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFriendVisit(userId, onSuccess, onError);

        public UniTask<NetworkResponse<FriendHelpFacility>> HelpFacilityAsync(
            UserId friendUserId, FacilityId facilityId,
            Action<FriendHelpFacility> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFriendHelpFacility(friendUserId, facilityId, onSuccess, onError);

        public UniTask<NetworkResponse<GuestbookWrite>> WriteGuestbookAsync(
            UserId ownerUserId, string text,
            Action<GuestbookWrite> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuestbookWrite(ownerUserId, text, onSuccess, onError);

        public UniTask<NetworkResponse<GuestbookDelete>> DeleteGuestbookAsync(
            UserId ownerUserId, GuestbookId entryId,
            Action<GuestbookDelete> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuestbookDelete(ownerUserId, entryId, onSuccess, onError);

        public UniTask<NetworkResponse<GuestbookList>> ListGuestbookAsync(
            UserId ownerUserId,
            Action<GuestbookList> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuestbookList(ownerUserId, onSuccess, onError);
    }
}
