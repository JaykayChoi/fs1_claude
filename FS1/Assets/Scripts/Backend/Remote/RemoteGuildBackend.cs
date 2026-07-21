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
    // Server-backed IGuildBackend: a thin pass-through to ILobbyClient.ReqGuild*. The lobby methods
    // already publish their L2C response on NetworkEventBus via NetworkClientBase.SendAsync (and the
    // create/storage ItemDiff routes to ItemStore through ItemDiffEvent), so there are no extra side
    // effects here — mirror RemoteTradeBackend.
    //
    // SERVER-PARITY exception: guild chat is go-only (STEAM_BUILD_MODE excluded — pushd + chat), so
    // there is no chat method on this port and no LocalGuildChatBackend twin.
    public sealed class RemoteGuildBackend : IGuildBackend
    {
        private readonly ILobbyClient lobby;

        public RemoteGuildBackend(ILobbyClient lobby)
        {
            this.lobby = lobby;
        }

        public UniTask<NetworkResponse<GuildCreate>> CreateGuildAsync(
            string name, EGuildJoinPolicy joinPolicy, int emblemNo,
            Action<GuildCreate> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuildCreate(name, joinPolicy, emblemNo, onSuccess, onError);

        public UniTask<NetworkResponse<GuildJoin>> JoinGuildAsync(
            GuildId guildId, string message,
            Action<GuildJoin> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuildJoin(guildId, message, onSuccess, onError);

        public UniTask<NetworkResponse<GuildApprove>> ApproveApplicantAsync(
            GuildId guildId, UserId userId,
            Action<GuildApprove> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuildApprove(guildId, userId, onSuccess, onError);

        public UniTask<NetworkResponse<GuildReject>> RejectApplicantAsync(
            GuildId guildId, UserId userId,
            Action<GuildReject> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuildReject(guildId, userId, onSuccess, onError);

        public UniTask<NetworkResponse<GuildLeave>> LeaveGuildAsync(
            Action<GuildLeave> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuildLeave(onSuccess, onError);

        public UniTask<NetworkResponse<GuildKick>> KickMemberAsync(
            UserId userId,
            Action<GuildKick> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuildKick(userId, onSuccess, onError);

        public UniTask<NetworkResponse<GuildTransferMaster>> TransferMasterAsync(
            UserId userId,
            Action<GuildTransferMaster> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuildTransferMaster(userId, onSuccess, onError);

        public UniTask<NetworkResponse<GuildAppointVice>> AppointViceAsync(
            UserId userId,
            Action<GuildAppointVice> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuildAppointVice(userId, onSuccess, onError);

        public UniTask<NetworkResponse<GuildRemoveVice>> RemoveViceAsync(
            UserId userId,
            Action<GuildRemoveVice> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuildRemoveVice(userId, onSuccess, onError);

        public UniTask<NetworkResponse<GuildDisband>> DisbandGuildAsync(
            Action<GuildDisband> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuildDisband(onSuccess, onError);

        public UniTask<NetworkResponse<GuildStatus>> GetGuildStatusAsync(
            Action<GuildStatus> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuildStatus(onSuccess, onError);

        public UniTask<NetworkResponse<GuildMembers>> GetMembersAsync(
            GuildId guildId,
            Action<GuildMembers> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuildMembers(guildId, onSuccess, onError);

        public UniTask<NetworkResponse<GuildApplicants>> GetApplicantsAsync(
            GuildId guildId,
            Action<GuildApplicants> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuildApplicants(guildId, onSuccess, onError);

        public UniTask<NetworkResponse<GuildNoticesGet>> GetNoticesAsync(
            Action<GuildNoticesGet> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuildNoticesGet(onSuccess, onError);

        public UniTask<NetworkResponse<GuildNoticesMarkRead>> MarkNoticesReadAsync(
            Action<GuildNoticesMarkRead> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuildNoticesMarkRead(onSuccess, onError);

        public UniTask<NetworkResponse<GuildSearch>> SearchGuildsAsync(
            string text,
            Action<GuildSearch> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuildSearch(text, onSuccess, onError);

        public UniTask<NetworkResponse<GuildSetEmblem>> SetEmblemAsync(
            int emblemNo,
            Action<GuildSetEmblem> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuildSetEmblem(emblemNo, onSuccess, onError);

        public UniTask<NetworkResponse<GuildSetNotice>> SetNoticeAsync(
            string notice,
            Action<GuildSetNotice> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuildSetNotice(notice, onSuccess, onError);

        public UniTask<NetworkResponse<GuildStorageGet>> StorageGetAsync(
            Action<GuildStorageGet> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuildStorageGet(onSuccess, onError);

        public UniTask<NetworkResponse<GuildStorageDeposit>> StorageDepositAsync(
            ItemNo itemNo, long amount,
            Action<GuildStorageDeposit> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuildStorageDeposit(itemNo, amount, onSuccess, onError);

        public UniTask<NetworkResponse<GuildStorageWithdraw>> StorageWithdrawAsync(
            ItemNo itemNo, long amount,
            Action<GuildStorageWithdraw> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqGuildStorageWithdraw(itemNo, amount, onSuccess, onError);
    }
}
