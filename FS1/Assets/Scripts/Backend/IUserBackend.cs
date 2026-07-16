using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend
{
    /// <summary>
    /// Domain backend port for user-account onboarding (ports-always — gameplay never
    /// calls <c>ILobbyClient</c> directly).
    /// </summary>
    /// <remarks>
    /// One operation today: first-time nickname registration. The server endpoint
    /// (<c>/secure/user/registerNickname</c>) is part of the login/onboarding flow — it
    /// is called BEFORE the status sweep, so it is exempt from the store-complete gate.
    /// On success the nickname is persisted (go server nicknames row / localbackend users row)
    /// and surfaces as the next login's <c>Login.Nickname</c>. Bound at the composition
    /// root to <c>RemoteUserBackend</c> (go server) or <c>LocalUserBackend</c> (localbackend
    /// SQLite), exactly like the other domain ports.
    /// </remarks>
    public interface IUserBackend
    {
        /// <summary>
        /// Registers the user's nickname (first-time only). Mirrors the server handler:
        /// rejects an empty nickname (<c>InvalidNickname</c>) and a re-registration when a
        /// nickname is already set (<c>AlreadyHaveNickname</c>); on success persists it and
        /// returns the new nickname + change count.
        /// </summary>
        UniTask<NetworkResponse<RegisterNickname>> RegisterNicknameAsync(
            string nickname,
            Action<RegisterNickname> onSuccess = null,
            Action<Proto> onError = null);

        /// <summary>
        /// Expands the homestead owned area by ONE step (공관 tile expansion). The request
        /// carries NO parameters: the backend owns the count and re-derives the next step from
        /// the stored <c>homestead_expansion_count</c>, so there is no client-supplied desired
        /// count to trust. Mirrors the go handler
        /// (<c>go/lobbyd/route/user/expand_tile.go#handleExpandTile</c>): validates the user's
        /// level against the next <c>TileExpansion</c> row's <c>UserLevelLimit</c>, deducts that
        /// row's <c>ItemNo × ItemAmount</c> cost, increments + persists the count, and returns the
        /// new count + the spend delta. Rejects level-too-low
        /// (<c>TileExpansionLevelRequired</c>), insufficient cost (<c>InsufficientItem</c>), and
        /// already-at-max (<c>TileExpansionMaxReached</c>) each with its own toast code.
        /// </summary>
        UniTask<NetworkResponse<ExpandTile>> ExpandTileAsync(
            Action<ExpandTile> onSuccess = null,
            Action<Proto> onError = null);

        /// <summary>
        /// Sets the profile image to one of the user's OWNED crews' icons (the image IS a
        /// <paramref name="crewNo"/>). Mirrors the go handler
        /// (<c>go/lobbyd/route/user/profile_set_image.go</c>): validates crew ownership,
        /// persists it, and returns the new image no. Rejects a not-owned crew
        /// (<c>ProfileCrewNotOwned</c>). Profile is the user's own data, so this is a
        /// User-domain mutation.
        /// </summary>
        UniTask<NetworkResponse<ProfileSetImage>> SetProfileImageAsync(
            CrewNo crewNo,
            Action<ProfileSetImage> onSuccess = null,
            Action<Proto> onError = null);

        /// <summary>
        /// Sets the one-line intro (자기소개). Mirrors the go handler
        /// (<c>go/lobbyd/route/user/profile_set_intro.go</c>): validates rune length
        /// (&lt;= <c>ProfileIntroMaxLength</c>) then persists it; an empty intro clears it.
        /// Rejects too-long (<c>ProfileIntroTooLong</c>) — the forbidden-name check is
        /// server-only (pushd), dropped in the localbackend build.
        /// </summary>
        UniTask<NetworkResponse<ProfileSetIntro>> SetProfileIntroAsync(
            string intro,
            Action<ProfileSetIntro> onSuccess = null,
            Action<Proto> onError = null);
    }
}
