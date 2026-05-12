using Cysharp.Threading.Tasks;
using UnityEngine;
using VContainer;
using FS1.Network.Clients;

namespace FS1.Network
{
    public sealed class ClientNetworkBootstrap : MonoBehaviour
    {
        private ILobbyClient lobbyClient;

        [Inject]
        public void Construct(ILobbyClient lobbyClient)
        {
            this.lobbyClient = lobbyClient;
        }

        private void Update()
        {
            if (lobbyClient != null && lobbyClient.Session.ShouldPing())
            {
                lobbyClient.ReqPing().Forget();
            }
        }
    }
}
