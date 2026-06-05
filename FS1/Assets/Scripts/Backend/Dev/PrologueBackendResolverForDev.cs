// PrologueBackendResolverForDev is the DEV-build runtime dispatcher: it reads BuildMode at
// call time and delegates each IPrologueBackend call to the matching backend. It only exists
// in builds where LocalPrologueBackend is also compiled in (FS1_INCLUDE_LOCALBACKEND). Steam
// release registers a single fixed IPrologueBackend (LocalPrologueBackend) directly in
// ProjectLifetimeScope and never uses this resolver; network/mobile builds register
// RemotePrologueBackend directly.
#if FS1_INCLUDE_LOCALBACKEND
using System;
using Cysharp.Threading.Tasks;
using FS1.Backend.Local;
using FS1.Backend.Remote;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Dev
{
    /// <summary>
    /// IPrologueBackend implementation that selects the correct backend based on the active
    /// <see cref="BuildMode"/>, mirroring <see cref="FacilityBackendResolverForDev"/>.
    /// Registered as <see cref="IPrologueBackend"/> so callers are decoupled from the
    /// concrete backend.
    /// </summary>
    public sealed class PrologueBackendResolverForDev : IPrologueBackend
    {
        private readonly IReadOnlyBuildModeState buildMode;
        private readonly RemotePrologueBackend remote;
        private readonly LocalPrologueBackend local;

        public PrologueBackendResolverForDev(
            IReadOnlyBuildModeState buildMode,
            RemotePrologueBackend remote,
            LocalPrologueBackend local)
        {
            this.buildMode = buildMode;
            this.remote = remote;
            this.local = local;
        }

        /// <inheritdoc/>
        public UniTask<NetworkResponse<PrologueCompleted>> CompleteAsync(
            Action<PrologueCompleted> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.CompleteAsync(onSuccess, onError)
                : remote.CompleteAsync(onSuccess, onError);
    }
}
#endif
