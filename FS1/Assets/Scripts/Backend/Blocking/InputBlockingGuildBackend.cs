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
    /// Default-on input-blocking decorator for the Guild (길드) domain. Every mutating op
    /// (create / join / approve / reject / leave / kick / transfer / vice / disband / set-emblem /
    /// storage deposit+withdraw) blocks — they are real single-submit gestures. The reads
    /// (status / members / search / storage-get) are exempt (panel opens / directory browse —
    /// no double-submit harm), routed through <see cref="IServerRequestBlockService.Track"/> with
    /// their exemption label. The composition root binds this as the public
    /// <see cref="IGuildBackend"/> via a factory that injects the resolved concrete as
    /// <c>inner</c> — no marker interface, no concrete change (the standing rule, CLIENT_RULE §3).
    /// </summary>
    public sealed class InputBlockingGuildBackend : IGuildBackend
    {
        private readonly IGuildBackend inner;
        private readonly IServerRequestBlockService blockService;

        public InputBlockingGuildBackend(
            IGuildBackend inner,
            IServerRequestBlockService blockService)
        {
            this.inner = inner;
            this.blockService = blockService;
        }

        public UniTask<NetworkResponse<GuildCreate>> CreateGuildAsync(
            string name, EGuildJoinPolicy joinPolicy, int emblemNo,
            Action<GuildCreate> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.CreateGuildAsync(name, joinPolicy, emblemNo, onSuccess, onError), "Guild.Create");

        public UniTask<NetworkResponse<GuildJoin>> JoinGuildAsync(
            GuildId guildId, string message,
            Action<GuildJoin> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.JoinGuildAsync(guildId, message, onSuccess, onError), "Guild.Join");

        public UniTask<NetworkResponse<GuildApprove>> ApproveApplicantAsync(
            GuildId guildId, UserId userId,
            Action<GuildApprove> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.ApproveApplicantAsync(guildId, userId, onSuccess, onError), "Guild.Approve");

        public UniTask<NetworkResponse<GuildReject>> RejectApplicantAsync(
            GuildId guildId, UserId userId,
            Action<GuildReject> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.RejectApplicantAsync(guildId, userId, onSuccess, onError), "Guild.Reject");

        public UniTask<NetworkResponse<GuildLeave>> LeaveGuildAsync(
            Action<GuildLeave> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.LeaveGuildAsync(onSuccess, onError), "Guild.Leave");

        public UniTask<NetworkResponse<GuildKick>> KickMemberAsync(
            UserId userId,
            Action<GuildKick> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.KickMemberAsync(userId, onSuccess, onError), "Guild.Kick");

        public UniTask<NetworkResponse<GuildTransferMaster>> TransferMasterAsync(
            UserId userId,
            Action<GuildTransferMaster> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.TransferMasterAsync(userId, onSuccess, onError), "Guild.TransferMaster");

        public UniTask<NetworkResponse<GuildAppointVice>> AppointViceAsync(
            UserId userId,
            Action<GuildAppointVice> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.AppointViceAsync(userId, onSuccess, onError), "Guild.AppointVice");

        public UniTask<NetworkResponse<GuildRemoveVice>> RemoveViceAsync(
            UserId userId,
            Action<GuildRemoveVice> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.RemoveViceAsync(userId, onSuccess, onError), "Guild.RemoveVice");

        public UniTask<NetworkResponse<GuildDisband>> DisbandGuildAsync(
            Action<GuildDisband> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.DisbandGuildAsync(onSuccess, onError), "Guild.Disband");

        public UniTask<NetworkResponse<GuildStatus>> GetGuildStatusAsync(
            Action<GuildStatus> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.GetGuildStatusAsync(onSuccess, onError), ServerRequestExemptions.GuildStatus);

        public UniTask<NetworkResponse<GuildMembers>> GetMembersAsync(
            GuildId guildId,
            Action<GuildMembers> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.GetMembersAsync(guildId, onSuccess, onError), ServerRequestExemptions.GuildMembers);

        public UniTask<NetworkResponse<GuildApplicants>> GetApplicantsAsync(
            GuildId guildId,
            Action<GuildApplicants> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.GetApplicantsAsync(guildId, onSuccess, onError), ServerRequestExemptions.GuildApplicants);

        public UniTask<NetworkResponse<GuildNoticesGet>> GetNoticesAsync(
            Action<GuildNoticesGet> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.GetNoticesAsync(onSuccess, onError), ServerRequestExemptions.GuildNoticesGet);

        public UniTask<NetworkResponse<GuildNoticesMarkRead>> MarkNoticesReadAsync(
            Action<GuildNoticesMarkRead> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.MarkNoticesReadAsync(onSuccess, onError), "Guild.NoticesMarkRead");

        public UniTask<NetworkResponse<GuildSearch>> SearchGuildsAsync(
            string text,
            Action<GuildSearch> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.SearchGuildsAsync(text, onSuccess, onError), ServerRequestExemptions.GuildSearch);

        public UniTask<NetworkResponse<GuildSetEmblem>> SetEmblemAsync(
            int emblemNo,
            Action<GuildSetEmblem> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.SetEmblemAsync(emblemNo, onSuccess, onError), "Guild.SetEmblem");

        public UniTask<NetworkResponse<GuildSetNotice>> SetNoticeAsync(
            string notice,
            Action<GuildSetNotice> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.SetNoticeAsync(notice, onSuccess, onError), "Guild.SetNotice");

        public UniTask<NetworkResponse<GuildStorageGet>> StorageGetAsync(
            Action<GuildStorageGet> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.StorageGetAsync(onSuccess, onError), ServerRequestExemptions.GuildStorageGet);

        public UniTask<NetworkResponse<GuildStorageDeposit>> StorageDepositAsync(
            ItemNo itemNo, long amount,
            Action<GuildStorageDeposit> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.StorageDepositAsync(itemNo, amount, onSuccess, onError), "Guild.StorageDeposit");

        public UniTask<NetworkResponse<GuildStorageWithdraw>> StorageWithdrawAsync(
            ItemNo itemNo, long amount,
            Action<GuildStorageWithdraw> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.StorageWithdrawAsync(itemNo, amount, onSuccess, onError), "Guild.StorageWithdraw");
    }
}
