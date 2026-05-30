// PostLoginLoaderResolverForDev is the DEV-build runtime dispatcher for IPostLoginGameStateLoader:
// it reads BuildMode at call time and delegates to the matching impl. It only exists in builds
// where LocalPostLoginGameStateLoader is also compiled in (FS1_INCLUDE_LOCALBACKEND). Release
// builds register a single fixed IPostLoginGameStateLoader directly in ProjectLifetimeScope and
// never use this resolver. Mirrors AuthBackendResolverForDev exactly.
#if FS1_INCLUDE_LOCALBACKEND
using System;
using Cysharp.Threading.Tasks;
using FS1.Backend.Local;
using FS1.Models;
using FS1.Models.Application;
using FS1.Backend.Remote;

namespace FS1.Backend.Dev
{
    /// <summary>
    /// IPostLoginGameStateLoader implementation that selects the correct backend
    /// based on the active <see cref="BuildMode"/>. Registered as
    /// <see cref="IPostLoginGameStateLoader"/> in dev builds where both Network
    /// and Local impls are compiled in.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><description>
    /// <see cref="BuildMode.Dev"/> and <see cref="BuildMode.Release"/>: delegates
    /// to <see cref="RemotePostLoginGameStateLoader"/> (server-backed state load).
    /// </description></item>
    /// <item><description>
    /// <see cref="BuildMode.Steam"/>: delegates to <see cref="LocalPostLoginGameStateLoader"/>
    /// (publishes typed empty events; no server calls).
    /// </description></item>
    /// </list>
    /// </remarks>
    public sealed class PostLoginLoaderResolverForDev : IPostLoginGameStateLoader
    {
        private readonly IReadOnlyBuildModeState buildModeState;
        private readonly RemotePostLoginGameStateLoader networkLoader;
        private readonly LocalPostLoginGameStateLoader localLoader;

        public PostLoginLoaderResolverForDev(
            IReadOnlyBuildModeState buildModeState,
            RemotePostLoginGameStateLoader networkLoader,
            LocalPostLoginGameStateLoader localLoader)
        {
            this.buildModeState = buildModeState;
            this.networkLoader = networkLoader;
            this.localLoader = localLoader;
        }

        /// <inheritdoc/>
        public UniTask LoadAllAsync()
        {
            switch (buildModeState.Current)
            {
                case BuildMode.Dev:
                case BuildMode.Release:
                    return networkLoader.LoadAllAsync();
                case BuildMode.Steam:
                    return localLoader.LoadAllAsync();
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
