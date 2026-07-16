using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend
{
    // Domain port for the Friend (친구) graph — Phase 1: the read + mutation triad mirroring the go
    // route/friend handlers. Like every other domain port it ships the full triad: RemoteFriendBackend
    // (online, wraps ILobbyClient.ReqFriend*) + LocalFriendBackend (the localbackend authority),
    // selected at the composition root, so gameplay works identically in every build with no
    // client-side mode branch. Signatures mirror ILobbyClient's ReqFriend* 1:1 and carry the generated
    // c2l request fields / l2c response payloads.
    //
    // Friend is fundamentally an ONLINE feature (a cross-player social graph). The RemoteFriendBackend
    // performs the real online operation; the LocalFriendBackend returns EMPTY reads and no-op-success
    // mutations — the release localbackend friend list is intentionally empty (a single-player world
    // has no other players). See the LocalFriendBackend class-header comment for the authoritative
    // single-player contract (and the DEV-ONLY passive-bot scaffold planned for a later phase).
    //
    // This port surfaces the nine graph endpoints (recommend / search / list / presence /
    // addRequest / respond / delete / block / unblock), friend_visit (Phase 3 — a READ-ONLY
    // homestead snapshot, the container guestbook/help render inside), plus the three guestbook
    // (방명록) endpoints (write / delete / list — Phase 5, cross-player owner-scoped ring buffer).
    // friend_helpFacility / profile_* are later phases and are deliberately absent from this port.
    public interface IFriendBackend
    {
        // friend/recommend — server-scoped friend suggestions (non-friends, same world). Remote: REAL.
        // Local: empty friend list (no other players in single-player).
        UniTask<NetworkResponse<FriendRecommend>> RecommendAsync(
            Action<FriendRecommend> onSuccess = null,
            Action<Proto> onError = null);

        // friend/search — server-scoped name substring search for users to befriend. Remote: REAL.
        // Local: empty result set (no cross-player directory in single-player).
        UniTask<NetworkResponse<FriendSearch>> SearchAsync(
            string text,
            Action<FriendSearch> onSuccess = null,
            Action<Proto> onError = null);

        // friend/list — the caller's own friends + incoming + outgoing pending requests. Remote: REAL.
        // Local: empty on all three lists (the release friend graph is empty by design).
        UniTask<NetworkResponse<FriendList>> ListAsync(
            Action<FriendList> onSuccess = null,
            Action<Proto> onError = null);

        // friend/presence — online/last-login presence for the caller's current friends. Remote: REAL.
        // Local: empty friend list (no friends to report presence for in single-player).
        UniTask<NetworkResponse<FriendPresence>> PresenceAsync(
            Action<FriendPresence> onSuccess = null,
            Action<Proto> onError = null);

        // friend/addRequest — send a friend request to `targetUserId`. Remote: REAL. Local: no-op
        // success, empty payload (no target to request in single-player).
        UniTask<NetworkResponse<FriendAddRequest>> AddRequestAsync(
            UserId targetUserId,
            Action<FriendAddRequest> onSuccess = null,
            Action<Proto> onError = null);

        // friend/respond — accept (`accept` true) or decline an incoming request from `userId`.
        // Remote: REAL. Local: no-op success, empty payload (no incoming requests in single-player).
        UniTask<NetworkResponse<FriendRespond>> RespondAsync(
            UserId userId, bool accept,
            Action<FriendRespond> onSuccess = null,
            Action<Proto> onError = null);

        // friend/delete — remove `userId` from the caller's friends (both edges). Remote: REAL.
        // Local: no-op success, empty payload (no friends to delete in single-player).
        UniTask<NetworkResponse<FriendDelete>> DeleteAsync(
            UserId userId,
            Action<FriendDelete> onSuccess = null,
            Action<Proto> onError = null);

        // friend/block — mutually block `userId`. Remote: REAL. Local: no-op success, empty payload
        // (no one to block in single-player).
        UniTask<NetworkResponse<FriendBlock>> BlockAsync(
            UserId userId,
            Action<FriendBlock> onSuccess = null,
            Action<Proto> onError = null);

        // friend/unblock — lift a block on `userId`. Remote: REAL. Local: no-op success, empty payload
        // (no active blocks in single-player).
        UniTask<NetworkResponse<FriendUnblock>> UnblockAsync(
            UserId userId,
            Action<FriendUnblock> onSuccess = null,
            Action<Proto> onError = null);

        // friend/visit — READ-ONLY homestead snapshot (owner summary + facility placement) of
        // `userId`. Remote: REAL. Local: no-op SUCCESS with an EMPTY payload (friend is online-first
        // and there are no bots yet; Phase 1.3's dev-bot scaffold will render a bot's real homestead
        // here).
        UniTask<NetworkResponse<FriendVisit>> VisitAsync(
            UserId userId,
            Action<FriendVisit> onSuccess = null,
            Action<Proto> onError = null);

        // friend/helpFacility — help `friendUserId`'s producing facility `facilityId`: the caller
        // gains a heart (money-type) + 1:1 intimacy, and the friend's facility gets a −10% boost
        // window. Remote: REAL. Local: grants the PLAYER the heart (helping a dev bot); no
        // receiver-side boost or pushd (passive bots), intimacy/daily-cap persistence lands with the
        // Phase 1.3 bot scaffold. Response carries the heart ItemDiff + TrackDiff + updated Friend
        // summary + the facility's new HelpBoostExpireUnixSec.
        UniTask<NetworkResponse<FriendHelpFacility>> HelpFacilityAsync(
            UserId friendUserId, FacilityId facilityId,
            Action<FriendHelpFacility> onSuccess = null,
            Action<Proto> onError = null);

        // guestbook/write — append `text` to `ownerUserId`'s book (writing on your own book is
        // allowed). Remote: REAL. Local: STATEFUL — persists to the localbackend guestbooks table and
        // publishes L2C.GuestbookWrite with the reloaded newest-first entries.
        UniTask<NetworkResponse<GuestbookWrite>> WriteGuestbookAsync(
            UserId ownerUserId, string text,
            Action<GuestbookWrite> onSuccess = null,
            Action<Proto> onError = null);

        // guestbook/delete — remove entry `entryId` from `ownerUserId`'s book (caller must be the
        // owner or the author). Remote: REAL. Local: STATEFUL — deletes then publishes the reloaded
        // entries.
        UniTask<NetworkResponse<GuestbookDelete>> DeleteGuestbookAsync(
            UserId ownerUserId, GuestbookId entryId,
            Action<GuestbookDelete> onSuccess = null,
            Action<Proto> onError = null);

        // guestbook/list — read `ownerUserId`'s book newest-first. Remote: REAL. Local: STATEFUL —
        // reads the localbackend guestbooks table and publishes L2C.GuestbookList.
        UniTask<NetworkResponse<GuestbookList>> ListGuestbookAsync(
            UserId ownerUserId,
            Action<GuestbookList> onSuccess = null,
            Action<Proto> onError = null);
    }
}
