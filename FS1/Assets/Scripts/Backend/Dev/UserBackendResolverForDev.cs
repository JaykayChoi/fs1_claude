// UserBackendResolverForDev is the DEV-build runtime dispatcher: it reads BuildMode at
// call time and delegates each IUserBackend call to the matching backend. It only exists
// in builds where LocalUserBackend is also compiled in (FS1_INCLUDE_LOCALBACKEND). Steam
// release registers a single fixed IUserBackend (LocalUserBackend) directly in
// ProjectLifetimeScope and never uses this resolver; network/mobile builds register
// RemoteUserBackend directly.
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
    /// IUserBackend implementation that selects the correct backend based on the active
    /// <see cref="BuildMode"/>, mirroring <see cref="PrologueBackendResolverForDev"/>.
    /// Registered as <see cref="IUserBackend"/> so callers are decoupled from the
    /// concrete backend.
    /// </summary>
    public sealed class UserBackendResolverForDev : IUserBackend
    {
        private readonly IReadOnlyBuildModeState buildMode;
        private readonly RemoteUserBackend remote;
        private readonly LocalUserBackend local;

        public UserBackendResolverForDev(
            IReadOnlyBuildModeState buildMode,
            RemoteUserBackend remote,
            LocalUserBackend local)
        {
            this.buildMode = buildMode;
            this.remote = remote;
            this.local = local;
        }

        /// <inheritdoc/>
        public UniTask<NetworkResponse<RegisterNickname>> RegisterNicknameAsync(
            string nickname,
            Action<RegisterNickname> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.RegisterNicknameAsync(nickname, onSuccess, onError)
                : remote.RegisterNicknameAsync(nickname, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<ExpandTile>> ExpandTileAsync(
            Action<ExpandTile> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.ExpandTileAsync(onSuccess, onError)
                : remote.ExpandTileAsync(onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<ProfileSetImage>> SetProfileImageAsync(
            CrewNo crewNo,
            Action<ProfileSetImage> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.SetProfileImageAsync(crewNo, onSuccess, onError)
                : remote.SetProfileImageAsync(crewNo, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<ProfileSetIntro>> SetProfileIntroAsync(
            string intro,
            Action<ProfileSetIntro> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.SetProfileIntroAsync(intro, onSuccess, onError)
                : remote.SetProfileIntroAsync(intro, onSuccess, onError);
    }
}
#endif
