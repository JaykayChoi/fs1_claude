// TownBackendResolverForDev is the DEV-build runtime dispatcher: it reads BuildMode at call time
// and delegates each ITownBackend call to the matching backend. It only exists in builds where
// LocalTownBackend is also compiled in (FS1_INCLUDE_LOCALBACKEND). Steam release registers a single
// fixed ITownBackend (LocalTownBackend) directly in ProjectLifetimeScope and never uses this
// resolver; network/mobile builds register RemoteTownBackend directly.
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
    /// ITownBackend implementation that selects the correct backend based on the active
    /// <see cref="BuildMode"/>, mirroring <see cref="TradeBackendResolverForDev"/>.
    /// Registered as the concrete (.AsSelf) so the InputBlocking decorator wraps it as the port.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><description>
    /// <see cref="BuildMode.Dev"/> and <see cref="BuildMode.Release"/>: delegates to
    /// <see cref="RemoteTownBackend"/> (server-backed, wraps ILobbyClient).
    /// </description></item>
    /// <item><description>
    /// <see cref="BuildMode.Steam"/>: delegates to <see cref="LocalTownBackend"/> (the localbackend
    /// authority — validates against the shared in-memory Secure* item/commerce/accum models,
    /// charges gold, applies the invest, publishes).
    /// </description></item>
    /// </list>
    /// </remarks>
    public sealed class TownBackendResolverForDev : ITownBackend
    {
        private readonly IReadOnlyBuildModeState buildMode;
        private readonly RemoteTownBackend remote;
        private readonly LocalTownBackend local;

        public TownBackendResolverForDev(
            IReadOnlyBuildModeState buildMode,
            RemoteTownBackend remote,
            LocalTownBackend local)
        {
            this.buildMode = buildMode;
            this.remote = remote;
            this.local = local;
        }

        /// <inheritdoc/>
        public UniTask<NetworkResponse<TownInvest>> InvestAsync(
            PortNo portNo, long goldCount,
            Action<TownInvest> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.InvestAsync(portNo, goldCount, onSuccess, onError)
                : remote.InvestAsync(portNo, goldCount, onSuccess, onError);
    }
}
#endif
