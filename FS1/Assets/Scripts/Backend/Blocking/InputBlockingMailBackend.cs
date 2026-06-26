using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Models.Application;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Blocking
{
    /// <summary>
    /// Default-on input-blocking decorator for the Mail domain. Read / Receive /
    /// ReceiveAll / Delete block (player gestures); RefreshStatus is exempt (a
    /// background status refresh). Forwards through
    /// <see cref="IServerRequestBlockService.Track"/>; the exempt label is a Track
    /// pass-through. The composition root binds this as the public
    /// <see cref="IMailBackend"/> via a factory that injects the underlying concrete
    /// as <c>inner</c> — no marker interface, no concrete change.
    /// </summary>
    public sealed class InputBlockingMailBackend : IMailBackend
    {
        private readonly IMailBackend inner;
        private readonly IServerRequestBlockService blockService;

        public InputBlockingMailBackend(
            IMailBackend inner,
            IServerRequestBlockService blockService)
        {
            this.inner = inner;
            this.blockService = blockService;
        }

        public UniTask<NetworkResponse<MailStatus>> RefreshStatusAsync(
            Action<MailStatus> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.RefreshStatusAsync(onSuccess, onError),
                ServerRequestExemptions.MailRefreshStatus);

        public UniTask<NetworkResponse<MailRead>> ReadAsync(
            List<MailId> mailIds,
            Action<MailRead> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.ReadAsync(mailIds, onSuccess, onError),
                "Mail.Read");

        public UniTask<NetworkResponse<MailReceive>> ReceiveAsync(
            MailId mailId,
            Action<MailReceive> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.ReceiveAsync(mailId, onSuccess, onError),
                "Mail.Receive");

        public UniTask<NetworkResponse<MailReceiveAll>> ReceiveAllAsync(
            Action<MailReceiveAll> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.ReceiveAllAsync(onSuccess, onError),
                "Mail.ReceiveAll");

        public UniTask<NetworkResponse<MailDelete>> DeleteAsync(
            List<MailId> mailIds,
            Action<MailDelete> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.DeleteAsync(mailIds, onSuccess, onError),
                "Mail.Delete");
    }
}
