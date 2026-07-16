// FriendBackendResolverForDev is the DEV-build runtime dispatcher: it reads BuildMode at call time
// and delegates each IFriendBackend call to the matching backend. It only exists in builds where
// LocalFriendBackend is also compiled in (FS1_INCLUDE_LOCALBACKEND). Steam release registers a single
// fixed IFriendBackend (LocalFriendBackend) directly in ProjectLifetimeScope and never uses this
// resolver; network/mobile builds register RemoteFriendBackend directly. Mirror
// GuildBackendResolverForDev.
#if FS1_INCLUDE_LOCALBACKEND
using System;
using Cysharp.Threading.Tasks;
using FS1.Backend.Local;
using FS1.Backend.Remote;
using FS1.Cms;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Dev
{
    /// <summary>
    /// IFriendBackend implementation that selects the correct backend based on the active
    /// <see cref="BuildMode"/>. <see cref="BuildMode.Steam"/> delegates to
    /// <see cref="LocalFriendBackend"/> (the localbackend authority — empty reads / no-op mutations);
    /// Dev/Release delegate to <see cref="RemoteFriendBackend"/> (server-backed, wraps ILobbyClient).
    /// Mirrors <see cref="GuildBackendResolverForDev"/>.
    /// </summary>
    public sealed class FriendBackendResolverForDev : IFriendBackend
    {
        private readonly IReadOnlyBuildModeState buildMode;
        private readonly RemoteFriendBackend remote;
        private readonly LocalFriendBackend local;

        public FriendBackendResolverForDev(
            IReadOnlyBuildModeState buildMode,
            RemoteFriendBackend remote,
            LocalFriendBackend local)
        {
            this.buildMode = buildMode;
            this.remote = remote;
            this.local = local;
        }

        public UniTask<NetworkResponse<FriendRecommend>> RecommendAsync(
            Action<FriendRecommend> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.RecommendAsync(onSuccess, onError)
                : remote.RecommendAsync(onSuccess, onError);

        public UniTask<NetworkResponse<FriendSearch>> SearchAsync(
            string text, Action<FriendSearch> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.SearchAsync(text, onSuccess, onError)
                : remote.SearchAsync(text, onSuccess, onError);

        public UniTask<NetworkResponse<FriendList>> ListAsync(
            Action<FriendList> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.ListAsync(onSuccess, onError)
                : remote.ListAsync(onSuccess, onError);

        public UniTask<NetworkResponse<FriendPresence>> PresenceAsync(
            Action<FriendPresence> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.PresenceAsync(onSuccess, onError)
                : remote.PresenceAsync(onSuccess, onError);

        public UniTask<NetworkResponse<FriendAddRequest>> AddRequestAsync(
            UserId targetUserId, Action<FriendAddRequest> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.AddRequestAsync(targetUserId, onSuccess, onError)
                : remote.AddRequestAsync(targetUserId, onSuccess, onError);

        public UniTask<NetworkResponse<FriendRespond>> RespondAsync(
            UserId userId, bool accept, Action<FriendRespond> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.RespondAsync(userId, accept, onSuccess, onError)
                : remote.RespondAsync(userId, accept, onSuccess, onError);

        public UniTask<NetworkResponse<FriendDelete>> DeleteAsync(
            UserId userId, Action<FriendDelete> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.DeleteAsync(userId, onSuccess, onError)
                : remote.DeleteAsync(userId, onSuccess, onError);

        public UniTask<NetworkResponse<FriendBlock>> BlockAsync(
            UserId userId, Action<FriendBlock> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.BlockAsync(userId, onSuccess, onError)
                : remote.BlockAsync(userId, onSuccess, onError);

        public UniTask<NetworkResponse<FriendUnblock>> UnblockAsync(
            UserId userId, Action<FriendUnblock> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.UnblockAsync(userId, onSuccess, onError)
                : remote.UnblockAsync(userId, onSuccess, onError);

        public UniTask<NetworkResponse<FriendVisit>> VisitAsync(
            UserId userId, Action<FriendVisit> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.VisitAsync(userId, onSuccess, onError)
                : remote.VisitAsync(userId, onSuccess, onError);

        public UniTask<NetworkResponse<FriendHelpFacility>> HelpFacilityAsync(
            UserId friendUserId, FacilityId facilityId,
            Action<FriendHelpFacility> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.HelpFacilityAsync(friendUserId, facilityId, onSuccess, onError)
                : remote.HelpFacilityAsync(friendUserId, facilityId, onSuccess, onError);

        public UniTask<NetworkResponse<GuestbookWrite>> WriteGuestbookAsync(
            UserId ownerUserId, string text,
            Action<GuestbookWrite> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.WriteGuestbookAsync(ownerUserId, text, onSuccess, onError)
                : remote.WriteGuestbookAsync(ownerUserId, text, onSuccess, onError);

        public UniTask<NetworkResponse<GuestbookDelete>> DeleteGuestbookAsync(
            UserId ownerUserId, GuestbookId entryId,
            Action<GuestbookDelete> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.DeleteGuestbookAsync(ownerUserId, entryId, onSuccess, onError)
                : remote.DeleteGuestbookAsync(ownerUserId, entryId, onSuccess, onError);

        public UniTask<NetworkResponse<GuestbookList>> ListGuestbookAsync(
            UserId ownerUserId,
            Action<GuestbookList> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.ListGuestbookAsync(ownerUserId, onSuccess, onError)
                : remote.ListGuestbookAsync(ownerUserId, onSuccess, onError);
    }
}
#endif
