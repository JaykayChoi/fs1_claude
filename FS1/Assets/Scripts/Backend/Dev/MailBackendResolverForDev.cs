// MailBackendResolverForDev is the DEV-build runtime dispatcher: it reads BuildMode at
// call time and delegates each IMailBackend call to the matching backend. It only exists
// in builds where LocalMailBackend is also compiled in (FS1_INCLUDE_LOCALBACKEND). Steam
// release registers a single fixed IMailBackend (LocalMailBackend) directly in
// ProjectLifetimeScope and never uses this resolver; network/mobile builds register
// RemoteMailBackend directly. Verbatim mirror of FleetBackendResolverForDev.
#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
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
    /// IMailBackend implementation that selects the correct backend based on the active
    /// <see cref="BuildMode"/>, mirroring <see cref="FleetBackendResolverForDev"/>.
    /// Registered as <see cref="IMailBackend"/> so callers are decoupled from the concrete
    /// backend.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><description>
    /// <see cref="BuildMode.Dev"/> and <see cref="BuildMode.Release"/>: delegates to
    /// <see cref="RemoteMailBackend"/> (server-backed, wraps ILobbyClient).
    /// </description></item>
    /// <item><description>
    /// <see cref="BuildMode.Steam"/>: delegates to <see cref="LocalMailBackend"/> (the
    /// localbackend authority — validates against its in-memory Secure* model, persists, publishes).
    /// </description></item>
    /// </list>
    /// The injected <see cref="LocalMailBackend"/> is the SAME single instance registered
    /// as the ILocalStatusLoader, so the model the loader populated is the model the
    /// mutations validate.
    /// </remarks>
    public sealed class MailBackendResolverForDev : IMailBackend
    {
        private readonly IReadOnlyBuildModeState buildMode;
        private readonly RemoteMailBackend remote;
        private readonly LocalMailBackend local;

        public MailBackendResolverForDev(
            IReadOnlyBuildModeState buildMode,
            RemoteMailBackend remote,
            LocalMailBackend local)
        {
            this.buildMode = buildMode;
            this.remote = remote;
            this.local = local;
        }

        /// <inheritdoc/>
        public UniTask<NetworkResponse<MailStatus>> RefreshStatusAsync(
            Action<MailStatus> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.RefreshStatusAsync(onSuccess, onError)
                : remote.RefreshStatusAsync(onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<MailRead>> ReadAsync(
            List<MailId> mailIds,
            Action<MailRead> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.ReadAsync(mailIds, onSuccess, onError)
                : remote.ReadAsync(mailIds, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<MailReceive>> ReceiveAsync(
            MailId mailId,
            Action<MailReceive> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.ReceiveAsync(mailId, onSuccess, onError)
                : remote.ReceiveAsync(mailId, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<MailReceiveAll>> ReceiveAllAsync(
            Action<MailReceiveAll> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.ReceiveAllAsync(onSuccess, onError)
                : remote.ReceiveAllAsync(onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<MailDelete>> DeleteAsync(
            List<MailId> mailIds,
            Action<MailDelete> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.DeleteAsync(mailIds, onSuccess, onError)
                : remote.DeleteAsync(mailIds, onSuccess, onError);
    }
}
#endif
