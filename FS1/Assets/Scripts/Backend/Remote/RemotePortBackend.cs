using System;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Network.Clients;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Remote
{
    // Server-backed IPortBackend: thin pass-through to ILobbyClient. The lobby
    // methods already publish their L2C response on NetworkEventBus via
    // NetworkClientBase (crew/hire's granted crew → CrewStore, its ItemDiff →
    // ItemStore through ItemDiffEvent), so there are no extra side effects here
    // (mirror RemoteTradeBackend / RemoteFacilityBackend).
    public sealed class RemotePortBackend : IPortBackend
    {
        private readonly ILobbyClient lobby;

        public RemotePortBackend(ILobbyClient lobby)
        {
            this.lobby = lobby;
        }

        public UniTask<NetworkResponse<PortStatus>> ReqPortStatusAsync(
            Action<PortStatus> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqPortStatus(onSuccess, onError);

        public UniTask<NetworkResponse<CrewPortStatus>> ReqCrewPortStatusAsync(
            PortNo portNo,
            Action<CrewPortStatus> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqCrewPortStatus(portNo, onSuccess, onError);

        public UniTask<NetworkResponse<CrewHire>> ReqCrewHireAsync(
            PortNo portNo, CrewNo crewNo,
            Action<CrewHire> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqCrewHire(portNo, crewNo, onSuccess, onError);
    }
}
