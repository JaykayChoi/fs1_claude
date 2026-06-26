using System;
using Cysharp.Threading.Tasks;
using FS1.Models.Application;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Blocking
{
    /// <summary>
    /// Default-on input-blocking decorator for the Prologue ACK port. The single op
    /// (mark prologue watched) blocks; it is fired fire-and-forget at the cutscene's
    /// end, so the brief block is hidden by the show-delay and the idempotent ack is
    /// harmless either way. Forwards through
    /// <see cref="IServerRequestBlockService.Track"/>; the composition root binds this
    /// as the public <see cref="IPrologueBackend"/> via a factory injecting the concrete.
    /// </summary>
    public sealed class InputBlockingPrologueBackend : IPrologueBackend
    {
        private readonly IPrologueBackend inner;
        private readonly IServerRequestBlockService blockService;

        public InputBlockingPrologueBackend(
            IPrologueBackend inner,
            IServerRequestBlockService blockService)
        {
            this.inner = inner;
            this.blockService = blockService;
        }

        public UniTask<NetworkResponse<PrologueCompleted>> CompleteAsync(
            Action<PrologueCompleted> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.CompleteAsync(onSuccess, onError),
                "Prologue.Complete");
    }
}
