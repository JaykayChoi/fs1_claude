using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend
{
    // Domain port for the Guild (길드) feature — CRUD lifecycle + emblem + shared storage vault.
    // Like every other domain port it ships the full triad: RemoteGuildBackend (online, wraps
    // ILobbyClient) + LocalGuildBackend (localbackend authority over the encrypted SQLite DB),
    // selected at the composition root, so gameplay works identically in every build with no
    // client-side mode branch. Signatures mirror ILobbyClient's ReqGuild* 1:1 and carry the
    // generated c2l request fields / l2c response payloads.
    //
    // Chat + push notifications are deliberately ABSENT from this port — they are on the
    // STEAM_BUILD_MODE excluded-features list (pushd + chat), so the localbackend has no
    // LocalGuildChatBackend twin. Guild chat is a go-server-only, client<->pushd concern.
    //
    // Single-player semantics (localbackend, SF-3): the LocalGuildBackend degrades the multi-user
    // social operations to no-op success returning an EMPTY payload — see its class-header comment
    // for the authoritative contract. RemoteGuildBackend performs the real online operation.
    public interface IGuildBackend
    {
        // guild/create — create a new guild with the caller as its Master (1-member guild). Charges
        // the GuildCreateCost gold in the same tx (0 = free). `emblemNo` is the create-time emblem
        // pick (0/unknown → default guild_amblem_001). The L2C.GuildCreate response carries the new
        // guild + members (self as master) + the gold ItemDiff (cost).
        UniTask<NetworkResponse<GuildCreate>> CreateGuildAsync(
            string name, EGuildJoinPolicy joinPolicy, int emblemNo,
            Action<GuildCreate> onSuccess = null,
            Action<Proto> onError = null);

        // guild/join — apply to / join an existing guild by id (auto or approval per join_policy).
        // Localbackend single-player: no-op success, empty payload (SF-3).
        UniTask<NetworkResponse<GuildJoin>> JoinGuildAsync(
            GuildId guildId, string message,
            Action<GuildJoin> onSuccess = null,
            Action<Proto> onError = null);

        // guild/approve — manager approves a pending applicant. Localbackend: no-op success (SF-3).
        UniTask<NetworkResponse<GuildApprove>> ApproveApplicantAsync(
            GuildId guildId, UserId userId,
            Action<GuildApprove> onSuccess = null,
            Action<Proto> onError = null);

        // guild/reject — manager rejects a pending applicant. Localbackend: no-op success (SF-3).
        UniTask<NetworkResponse<GuildReject>> RejectApplicantAsync(
            GuildId guildId, UserId userId,
            Action<GuildReject> onSuccess = null,
            Action<Proto> onError = null);

        // guild/leave — the caller (non-master) leaves their guild. Localbackend: REAL.
        UniTask<NetworkResponse<GuildLeave>> LeaveGuildAsync(
            Action<GuildLeave> onSuccess = null,
            Action<Proto> onError = null);

        // guild/kick — manager kicks a member. Localbackend: no-op success (SF-3).
        UniTask<NetworkResponse<GuildKick>> KickMemberAsync(
            UserId userId,
            Action<GuildKick> onSuccess = null,
            Action<Proto> onError = null);

        // guild/transferMaster — master hands mastership to a member. Localbackend: no-op success
        // (SF-3 — a single-player guild has no other member to transfer to).
        UniTask<NetworkResponse<GuildTransferMaster>> TransferMasterAsync(
            UserId userId,
            Action<GuildTransferMaster> onSuccess = null,
            Action<Proto> onError = null);

        // guild/appointVice — master appoints a member as vice. Localbackend: no-op success (SF-3).
        UniTask<NetworkResponse<GuildAppointVice>> AppointViceAsync(
            UserId userId,
            Action<GuildAppointVice> onSuccess = null,
            Action<Proto> onError = null);

        // guild/removeVice — master demotes a vice. Localbackend: no-op success (SF-3).
        UniTask<NetworkResponse<GuildRemoveVice>> RemoveViceAsync(
            UserId userId,
            Action<GuildRemoveVice> onSuccess = null,
            Action<Proto> onError = null);

        // guild/disband — master deletes a solo guild. Localbackend: REAL.
        UniTask<NetworkResponse<GuildDisband>> DisbandGuildAsync(
            Action<GuildDisband> onSuccess = null,
            Action<Proto> onError = null);

        // guild/status — the caller's own guild + member list (plain read). Localbackend: REAL.
        UniTask<NetworkResponse<GuildStatus>> GetGuildStatusAsync(
            Action<GuildStatus> onSuccess = null,
            Action<Proto> onError = null);

        // guild/members — a guild's member list by id (plain read). Localbackend: REAL for the
        // caller's own guild, empty otherwise (single-player only knows its own guild).
        UniTask<NetworkResponse<GuildMembers>> GetMembersAsync(
            GuildId guildId,
            Action<GuildMembers> onSuccess = null,
            Action<Proto> onError = null);

        // guild/search — server-scoped case-insensitive substring search. Localbackend: no-op
        // success returning an empty result set (SF-3 — no cross-player directory in single-player).
        UniTask<NetworkResponse<GuildSearch>> SearchGuildsAsync(
            string text,
            Action<GuildSearch> onSuccess = null,
            Action<Proto> onError = null);

        // guild/applicants — manager reads the pending join-applicant list (B2). Localbackend: always
        // empty (SF-3 — no cross-player applicants in single-player).
        UniTask<NetworkResponse<GuildApplicants>> GetApplicantsAsync(
            GuildId guildId,
            Action<GuildApplicants> onSuccess = null,
            Action<Proto> onError = null);

        // guild/noticesGet — manager reads the guild notice feed (알림, B6). Localbackend: always empty
        // (SF-3 — no local social events write notices).
        UniTask<NetworkResponse<GuildNoticesGet>> GetNoticesAsync(
            Action<GuildNoticesGet> onSuccess = null,
            Action<Proto> onError = null);

        // guild/noticesMarkRead — manager marks the feed all-read (B6). Localbackend: no-op (empty feed).
        UniTask<NetworkResponse<GuildNoticesMarkRead>> MarkNoticesReadAsync(
            Action<GuildNoticesMarkRead> onSuccess = null,
            Action<Proto> onError = null);

        // guild/setEmblem — manager sets the guild emblem (existence-checked, ungated). Localbackend: REAL.
        UniTask<NetworkResponse<GuildSetEmblem>> SetEmblemAsync(
            int emblemNo,
            Action<GuildSetEmblem> onSuccess = null,
            Action<Proto> onError = null);

        // guild/setNotice — manager edits the guild notice (공지, length-checked; empty clears it).
        // Localbackend: REAL (the notice is a guild-level field the solo master owns).
        UniTask<NetworkResponse<GuildSetNotice>> SetNoticeAsync(
            string notice,
            Action<GuildSetNotice> onSuccess = null,
            Action<Proto> onError = null);

        // guild/storageGet — read the shared vault contents (plain read). Localbackend: REAL.
        UniTask<NetworkResponse<GuildStorageGet>> StorageGetAsync(
            Action<GuildStorageGet> onSuccess = null,
            Action<Proto> onError = null);

        // guild/storageDeposit — move `amount` of `itemNo` from inventory into the vault. Localbackend:
        // REAL — gated on the first fleet being docked at the homestead + stackable-only + slot cap.
        UniTask<NetworkResponse<GuildStorageDeposit>> StorageDepositAsync(
            ItemNo itemNo, long amount,
            Action<GuildStorageDeposit> onSuccess = null,
            Action<Proto> onError = null);

        // guild/storageWithdraw — move `amount` of `itemNo` from the vault into inventory. Localbackend:
        // REAL — same fleet-docked gate; grants via the shared item path (publishes ItemDiff).
        UniTask<NetworkResponse<GuildStorageWithdraw>> StorageWithdrawAsync(
            ItemNo itemNo, long amount,
            Action<GuildStorageWithdraw> onSuccess = null,
            Action<Proto> onError = null);
    }
}
