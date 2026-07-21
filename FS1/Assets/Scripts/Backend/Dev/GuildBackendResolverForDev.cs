// GuildBackendResolverForDev is the DEV-build runtime dispatcher: it reads BuildMode at call time
// and delegates each IGuildBackend call to the matching backend. It only exists in builds where
// LocalGuildBackend is also compiled in (FS1_INCLUDE_LOCALBACKEND). Steam release registers a single
// fixed IGuildBackend (LocalGuildBackend) directly in ProjectLifetimeScope and never uses this
// resolver; network/mobile builds register RemoteGuildBackend directly. Mirror
// TradeBackendResolverForDev.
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
    /// IGuildBackend implementation that selects the correct backend based on the active
    /// <see cref="BuildMode"/>. <see cref="BuildMode.Steam"/> delegates to
    /// <see cref="LocalGuildBackend"/> (the localbackend authority); Dev/Release delegate to
    /// <see cref="RemoteGuildBackend"/> (server-backed, wraps ILobbyClient). Mirrors
    /// <see cref="TradeBackendResolverForDev"/>.
    /// </summary>
    public sealed class GuildBackendResolverForDev : IGuildBackend
    {
        private readonly IReadOnlyBuildModeState buildMode;
        private readonly RemoteGuildBackend remote;
        private readonly LocalGuildBackend local;

        public GuildBackendResolverForDev(
            IReadOnlyBuildModeState buildMode,
            RemoteGuildBackend remote,
            LocalGuildBackend local)
        {
            this.buildMode = buildMode;
            this.remote = remote;
            this.local = local;
        }

        public UniTask<NetworkResponse<GuildCreate>> CreateGuildAsync(
            string name, EGuildJoinPolicy joinPolicy, int emblemNo,
            Action<GuildCreate> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.CreateGuildAsync(name, joinPolicy, emblemNo, onSuccess, onError)
                : remote.CreateGuildAsync(name, joinPolicy, emblemNo, onSuccess, onError);

        public UniTask<NetworkResponse<GuildJoin>> JoinGuildAsync(
            GuildId guildId, string message, Action<GuildJoin> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.JoinGuildAsync(guildId, message, onSuccess, onError)
                : remote.JoinGuildAsync(guildId, message, onSuccess, onError);

        public UniTask<NetworkResponse<GuildApprove>> ApproveApplicantAsync(
            GuildId guildId, UserId userId,
            Action<GuildApprove> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.ApproveApplicantAsync(guildId, userId, onSuccess, onError)
                : remote.ApproveApplicantAsync(guildId, userId, onSuccess, onError);

        public UniTask<NetworkResponse<GuildReject>> RejectApplicantAsync(
            GuildId guildId, UserId userId,
            Action<GuildReject> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.RejectApplicantAsync(guildId, userId, onSuccess, onError)
                : remote.RejectApplicantAsync(guildId, userId, onSuccess, onError);

        public UniTask<NetworkResponse<GuildLeave>> LeaveGuildAsync(
            Action<GuildLeave> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.LeaveGuildAsync(onSuccess, onError)
                : remote.LeaveGuildAsync(onSuccess, onError);

        public UniTask<NetworkResponse<GuildKick>> KickMemberAsync(
            UserId userId, Action<GuildKick> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.KickMemberAsync(userId, onSuccess, onError)
                : remote.KickMemberAsync(userId, onSuccess, onError);

        public UniTask<NetworkResponse<GuildTransferMaster>> TransferMasterAsync(
            UserId userId, Action<GuildTransferMaster> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.TransferMasterAsync(userId, onSuccess, onError)
                : remote.TransferMasterAsync(userId, onSuccess, onError);

        public UniTask<NetworkResponse<GuildAppointVice>> AppointViceAsync(
            UserId userId, Action<GuildAppointVice> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.AppointViceAsync(userId, onSuccess, onError)
                : remote.AppointViceAsync(userId, onSuccess, onError);

        public UniTask<NetworkResponse<GuildRemoveVice>> RemoveViceAsync(
            UserId userId, Action<GuildRemoveVice> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.RemoveViceAsync(userId, onSuccess, onError)
                : remote.RemoveViceAsync(userId, onSuccess, onError);

        public UniTask<NetworkResponse<GuildDisband>> DisbandGuildAsync(
            Action<GuildDisband> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.DisbandGuildAsync(onSuccess, onError)
                : remote.DisbandGuildAsync(onSuccess, onError);

        public UniTask<NetworkResponse<GuildStatus>> GetGuildStatusAsync(
            Action<GuildStatus> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.GetGuildStatusAsync(onSuccess, onError)
                : remote.GetGuildStatusAsync(onSuccess, onError);

        public UniTask<NetworkResponse<GuildMembers>> GetMembersAsync(
            GuildId guildId, Action<GuildMembers> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.GetMembersAsync(guildId, onSuccess, onError)
                : remote.GetMembersAsync(guildId, onSuccess, onError);

        public UniTask<NetworkResponse<GuildApplicants>> GetApplicantsAsync(
            GuildId guildId, Action<GuildApplicants> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.GetApplicantsAsync(guildId, onSuccess, onError)
                : remote.GetApplicantsAsync(guildId, onSuccess, onError);

        public UniTask<NetworkResponse<GuildNoticesGet>> GetNoticesAsync(
            Action<GuildNoticesGet> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.GetNoticesAsync(onSuccess, onError)
                : remote.GetNoticesAsync(onSuccess, onError);

        public UniTask<NetworkResponse<GuildNoticesMarkRead>> MarkNoticesReadAsync(
            Action<GuildNoticesMarkRead> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.MarkNoticesReadAsync(onSuccess, onError)
                : remote.MarkNoticesReadAsync(onSuccess, onError);

        public UniTask<NetworkResponse<GuildSearch>> SearchGuildsAsync(
            string text, Action<GuildSearch> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.SearchGuildsAsync(text, onSuccess, onError)
                : remote.SearchGuildsAsync(text, onSuccess, onError);

        public UniTask<NetworkResponse<GuildSetEmblem>> SetEmblemAsync(
            int emblemNo, Action<GuildSetEmblem> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.SetEmblemAsync(emblemNo, onSuccess, onError)
                : remote.SetEmblemAsync(emblemNo, onSuccess, onError);

        public UniTask<NetworkResponse<GuildSetNotice>> SetNoticeAsync(
            string notice, Action<GuildSetNotice> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.SetNoticeAsync(notice, onSuccess, onError)
                : remote.SetNoticeAsync(notice, onSuccess, onError);

        public UniTask<NetworkResponse<GuildStorageGet>> StorageGetAsync(
            Action<GuildStorageGet> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.StorageGetAsync(onSuccess, onError)
                : remote.StorageGetAsync(onSuccess, onError);

        public UniTask<NetworkResponse<GuildStorageDeposit>> StorageDepositAsync(
            ItemNo itemNo, long amount,
            Action<GuildStorageDeposit> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.StorageDepositAsync(itemNo, amount, onSuccess, onError)
                : remote.StorageDepositAsync(itemNo, amount, onSuccess, onError);

        public UniTask<NetworkResponse<GuildStorageWithdraw>> StorageWithdrawAsync(
            ItemNo itemNo, long amount,
            Action<GuildStorageWithdraw> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.StorageWithdrawAsync(itemNo, amount, onSuccess, onError)
                : remote.StorageWithdrawAsync(itemNo, amount, onSuccess, onError);
    }
}
#endif
