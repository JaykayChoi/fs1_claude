using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend
{
    // Domain port for mail operations. RefreshStatusAsync covers MailStore's
    // status re-fetch (the one place a Store called ILobbyClient directly). The
    // mutations mirror ILobbyClient 1:1; a future LocalMailBackend will validate
    // against the encrypted DB and publish the matching L2C events.
    public interface IMailBackend
    {
        UniTask<NetworkResponse<MailStatus>> RefreshStatusAsync(
            Action<MailStatus> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<MailRead>> ReadAsync(
            List<MailId> mailIds,
            Action<MailRead> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<MailReceive>> ReceiveAsync(
            MailId mailId,
            Action<MailReceive> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<MailReceiveAll>> ReceiveAllAsync(
            Action<MailReceiveAll> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<MailDelete>> DeleteAsync(
            List<MailId> mailIds,
            Action<MailDelete> onSuccess = null,
            Action<Proto> onError = null);
    }
}
