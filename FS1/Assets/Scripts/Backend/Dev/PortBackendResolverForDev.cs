// PortBackendResolverForDev is the DEV-build runtime dispatcher: it reads BuildMode at call
// time and delegates each IPortBackend call to the matching backend. It only exists in builds
// where LocalPortBackend is also compiled in (FS1_INCLUDE_LOCALBACKEND). Steam release registers
// a single fixed IPortBackend (LocalPortBackend) directly; network/mobile registers
// RemotePortBackend directly. Mirrors FacilityBackendResolverForDev.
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
    public sealed class PortBackendResolverForDev : IPortBackend
    {
        private readonly IReadOnlyBuildModeState buildMode;
        private readonly RemotePortBackend remote;
        private readonly LocalPortBackend local;

        public PortBackendResolverForDev(
            IReadOnlyBuildModeState buildMode, RemotePortBackend remote, LocalPortBackend local)
        {
            this.buildMode = buildMode;
            this.remote = remote;
            this.local = local;
        }

        public UniTask<NetworkResponse<PortStatus>> ReqPortStatusAsync(
            Action<PortStatus> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.ReqPortStatusAsync(onSuccess, onError)
                : remote.ReqPortStatusAsync(onSuccess, onError);

        public UniTask<NetworkResponse<CrewPortStatus>> ReqCrewPortStatusAsync(
            PortNo portNo, Action<CrewPortStatus> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.ReqCrewPortStatusAsync(portNo, onSuccess, onError)
                : remote.ReqCrewPortStatusAsync(portNo, onSuccess, onError);

        public UniTask<NetworkResponse<CrewHire>> ReqCrewHireAsync(
            PortNo portNo, CrewNo crewNo, Action<CrewHire> onSuccess = null, Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.ReqCrewHireAsync(portNo, crewNo, onSuccess, onError)
                : remote.ReqCrewHireAsync(portNo, crewNo, onSuccess, onError);
    }
}
#endif
