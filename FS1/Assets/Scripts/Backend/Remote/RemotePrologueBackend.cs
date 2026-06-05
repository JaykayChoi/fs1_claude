using System;
using Cysharp.Threading.Tasks;
using FS1.Network.Core;
using FS1.Network.Clients;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Remote
{
    // Server-backed IPrologueBackend: thin pass-through to ILobbyClient.
    public sealed class RemotePrologueBackend : IPrologueBackend
    {
        private readonly ILobbyClient lobby;

        public RemotePrologueBackend(ILobbyClient lobby)
        {
            this.lobby = lobby;
        }

        public UniTask<NetworkResponse<PrologueCompleted>> CompleteAsync(
            Action<PrologueCompleted> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqPrologueCompleted(onSuccess, onError);
    }
}
