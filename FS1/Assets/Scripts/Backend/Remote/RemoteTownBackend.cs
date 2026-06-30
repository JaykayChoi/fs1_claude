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
    // Server-backed ITownBackend: thin pass-through to ILobbyClient. The lobby method already
    // publishes its L2C response on NetworkEventBus via NetworkClientBase.SendAsync (the invest's
    // ItemDiff → ItemStore through ItemDiffEvent), so there are no extra side effects here (mirror
    // RemoteTradeBackend).
    public sealed class RemoteTownBackend : ITownBackend
    {
        private readonly ILobbyClient lobby;

        public RemoteTownBackend(ILobbyClient lobby)
        {
            this.lobby = lobby;
        }

        public UniTask<NetworkResponse<TownInvest>> InvestAsync(
            PortNo portNo, long goldCount,
            Action<TownInvest> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqTownInvest(portNo, goldCount, onSuccess, onError);
    }
}
