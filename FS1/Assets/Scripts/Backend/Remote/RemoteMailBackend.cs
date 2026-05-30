using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Network.Clients;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Remote
{
    // Server-backed IMailBackend: thin pass-through to ILobbyClient.
    public sealed class RemoteMailBackend : IMailBackend
    {
        private readonly ILobbyClient lobby;

        public RemoteMailBackend(ILobbyClient lobby)
        {
            this.lobby = lobby;
        }

        public UniTask<NetworkResponse<MailStatus>> RefreshStatusAsync(
            Action<MailStatus> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqMailStatus(onSuccess, onError);

        public UniTask<NetworkResponse<MailRead>> ReadAsync(
            List<MailId> mailIds,
            Action<MailRead> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqMailRead(mailIds, onSuccess, onError);

        public UniTask<NetworkResponse<MailReceive>> ReceiveAsync(
            MailId mailId,
            Action<MailReceive> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqMailReceive(mailId, onSuccess, onError);

        public UniTask<NetworkResponse<MailReceiveAll>> ReceiveAllAsync(
            Action<MailReceiveAll> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqMailReceiveAll(onSuccess, onError);

        public UniTask<NetworkResponse<MailDelete>> DeleteAsync(
            List<MailId> mailIds,
            Action<MailDelete> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqMailDelete(mailIds, onSuccess, onError);
    }
}
