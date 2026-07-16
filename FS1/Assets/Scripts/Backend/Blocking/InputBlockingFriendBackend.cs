using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Models.Application;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Blocking
{
    /// <summary>
    /// Default-on input-blocking decorator for the Friend (친구) domain. Every mutating op
    /// (addRequest / respond / delete / block / unblock) blocks — they are real single-submit
    /// gestures. The reads (recommend / search / list / presence) are exempt (panel opens /
    /// directory browse / presence refresh — no double-submit harm), routed through
    /// <see cref="IServerRequestBlockService.Track"/> with their exemption label. The composition
    /// root binds this as the public <see cref="IFriendBackend"/> via a factory that injects the
    /// resolved concrete as <c>inner</c> — no marker interface, no concrete change (the standing
    /// rule, CLIENT_RULE §3).
    /// </summary>
    public sealed class InputBlockingFriendBackend : IFriendBackend
    {
        private readonly IFriendBackend inner;
        private readonly IServerRequestBlockService blockService;

        public InputBlockingFriendBackend(
            IFriendBackend inner,
            IServerRequestBlockService blockService)
        {
            this.inner = inner;
            this.blockService = blockService;
        }

        public UniTask<NetworkResponse<FriendRecommend>> RecommendAsync(
            Action<FriendRecommend> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.RecommendAsync(onSuccess, onError), ServerRequestExemptions.FriendRecommend);

        public UniTask<NetworkResponse<FriendSearch>> SearchAsync(
            string text,
            Action<FriendSearch> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.SearchAsync(text, onSuccess, onError), ServerRequestExemptions.FriendSearch);

        public UniTask<NetworkResponse<FriendList>> ListAsync(
            Action<FriendList> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.ListAsync(onSuccess, onError), ServerRequestExemptions.FriendList);

        public UniTask<NetworkResponse<FriendPresence>> PresenceAsync(
            Action<FriendPresence> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.PresenceAsync(onSuccess, onError), ServerRequestExemptions.FriendPresence);

        public UniTask<NetworkResponse<FriendAddRequest>> AddRequestAsync(
            UserId targetUserId,
            Action<FriendAddRequest> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.AddRequestAsync(targetUserId, onSuccess, onError), "Friend.AddRequest");

        public UniTask<NetworkResponse<FriendRespond>> RespondAsync(
            UserId userId, bool accept,
            Action<FriendRespond> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.RespondAsync(userId, accept, onSuccess, onError), "Friend.Respond");

        public UniTask<NetworkResponse<FriendDelete>> DeleteAsync(
            UserId userId,
            Action<FriendDelete> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.DeleteAsync(userId, onSuccess, onError), "Friend.Delete");

        public UniTask<NetworkResponse<FriendBlock>> BlockAsync(
            UserId userId,
            Action<FriendBlock> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.BlockAsync(userId, onSuccess, onError), "Friend.Block");

        public UniTask<NetworkResponse<FriendUnblock>> UnblockAsync(
            UserId userId,
            Action<FriendUnblock> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.UnblockAsync(userId, onSuccess, onError), "Friend.Unblock");

        // visit is a READ — exempt (Friend.Visit), routed through Track with its exemption label.
        public UniTask<NetworkResponse<FriendVisit>> VisitAsync(
            UserId userId,
            Action<FriendVisit> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.VisitAsync(userId, onSuccess, onError), ServerRequestExemptions.FriendVisit);

        // help is a user-gesture WRITE that grants a heart — BLOCK (not exempt).
        public UniTask<NetworkResponse<FriendHelpFacility>> HelpFacilityAsync(
            UserId friendUserId, FacilityId facilityId,
            Action<FriendHelpFacility> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.HelpFacilityAsync(friendUserId, facilityId, onSuccess, onError), "Friend.HelpFacility");

        public UniTask<NetworkResponse<GuestbookWrite>> WriteGuestbookAsync(
            UserId ownerUserId, string text,
            Action<GuestbookWrite> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.WriteGuestbookAsync(ownerUserId, text, onSuccess, onError), "Guestbook.Write");

        public UniTask<NetworkResponse<GuestbookDelete>> DeleteGuestbookAsync(
            UserId ownerUserId, GuestbookId entryId,
            Action<GuestbookDelete> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.DeleteGuestbookAsync(ownerUserId, entryId, onSuccess, onError), "Guestbook.Delete");

        // list is a READ — exempt (Guestbook.List), routed through Track with its exemption label.
        public UniTask<NetworkResponse<GuestbookList>> ListGuestbookAsync(
            UserId ownerUserId,
            Action<GuestbookList> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.ListGuestbookAsync(ownerUserId, onSuccess, onError), ServerRequestExemptions.GuestbookList);
    }
}
