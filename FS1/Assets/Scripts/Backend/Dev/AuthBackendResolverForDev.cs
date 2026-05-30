// AuthBackendResolverForDev is the DEV-build runtime dispatcher: it reads BuildMode at call time
// and delegates to the matching backend. It only exists in builds where LocalAuthBackend is
// also compiled in (FS1_INCLUDE_LOCALBACKEND). Release builds register a single fixed
// IAuthBackend directly in ProjectLifetimeScope and never use this resolver.
#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Backend.Local;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network.Core;
using FS1.Network.L2C;
using FS1.Backend.Remote;

namespace FS1.Backend.Dev
{
    /// <summary>
    /// IAuthBackend implementation that selects the correct backend based on
    /// the active <see cref="BuildMode"/>. Registered as <see cref="IAuthBackend"/>
    /// so callers are decoupled from the concrete backend.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><description>
    /// <see cref="BuildMode.Dev"/> and <see cref="BuildMode.Release"/>: delegates
    /// to <see cref="RemoteAuthBackend"/> (server-backed login).
    /// </description></item>
    /// <item><description>
    /// <see cref="BuildMode.Steam"/>: delegates to <see cref="LocalAuthBackend"/>
    /// (synthesized local Login, no server session).
    /// </description></item>
    /// </list>
    /// </remarks>
    public sealed class AuthBackendResolverForDev : IAuthBackend
    {
        private readonly IReadOnlyBuildModeState buildModeState;
        private readonly RemoteAuthBackend networkAuthBackend;
        private readonly LocalAuthBackend localAuthBackend;

        public AuthBackendResolverForDev(
            IReadOnlyBuildModeState buildModeState,
            RemoteAuthBackend networkAuthBackend,
            LocalAuthBackend localAuthBackend)
        {
            this.buildModeState = buildModeState;
            this.networkAuthBackend = networkAuthBackend;
            this.localAuthBackend = localAuthBackend;
        }

        /// <inheritdoc/>
        public UniTask<NetworkResponse<Login>> AuthenticateAsync(
            IAuthRequest request, CancellationToken ct)
        {
            switch (buildModeState.Current)
            {
                case BuildMode.Dev:
                case BuildMode.Release:
                    return networkAuthBackend.AuthenticateAsync(request, ct);
                case BuildMode.Steam:
                    return localAuthBackend.AuthenticateAsync(request, ct);
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(buildModeState.Current),
                        buildModeState.Current,
                        "Unknown BuildMode.");
            }
        }
    }
}
#endif
