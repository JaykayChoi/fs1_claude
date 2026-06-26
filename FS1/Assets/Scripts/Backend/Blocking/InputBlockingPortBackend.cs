using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Models.Application;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Blocking
{
    /// <summary>
    /// Default-on input-blocking decorator for the Port (여관/inn) domain. ReqCrewHire
    /// blocks (the hire gesture); ReqPortStatus + ReqCrewPortStatus are exempt (reads:
    /// the port-store boot loader and the per-port inn snapshot fired on inn open).
    /// Forwards through <see cref="IServerRequestBlockService.Track"/>; exempt labels
    /// are Track pass-throughs. The composition root binds this as the public
    /// <see cref="IPortBackend"/> via a factory that injects the underlying concrete
    /// as <c>inner</c> — no marker interface, no concrete change.
    /// </summary>
    public sealed class InputBlockingPortBackend : IPortBackend
    {
        private readonly IPortBackend inner;
        private readonly IServerRequestBlockService blockService;

        public InputBlockingPortBackend(
            IPortBackend inner,
            IServerRequestBlockService blockService)
        {
            this.inner = inner;
            this.blockService = blockService;
        }

        public UniTask<NetworkResponse<PortStatus>> ReqPortStatusAsync(
            Action<PortStatus> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.ReqPortStatusAsync(onSuccess, onError),
                ServerRequestExemptions.PortReqPortStatus);

        public UniTask<NetworkResponse<CrewPortStatus>> ReqCrewPortStatusAsync(
            PortNo portNo,
            Action<CrewPortStatus> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.ReqCrewPortStatusAsync(portNo, onSuccess, onError),
                ServerRequestExemptions.PortReqCrewPortStatus);

        public UniTask<NetworkResponse<CrewHire>> ReqCrewHireAsync(
            PortNo portNo, CrewNo crewNo,
            Action<CrewHire> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.ReqCrewHireAsync(portNo, crewNo, onSuccess, onError),
                "Port.ReqCrewHire");
    }
}
