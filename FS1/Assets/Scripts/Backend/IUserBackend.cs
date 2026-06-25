using System;
using Cysharp.Threading.Tasks;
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
    }
}
