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
    /// Default-on input-blocking decorator for the Town (상업 발전/투자) domain. Invest blocks (a real
    /// gold-spending gesture). The method forwards through <see cref="IServerRequestBlockService.Track"/>;
    /// the composition root binds this as the public <see cref="ITownBackend"/> via a factory that injects
    /// the underlying concrete as <c>inner</c> — no marker interface, no concrete change (mirror
    /// <see cref="InputBlockingTradeBackend"/>).
    /// </summary>
    public sealed class InputBlockingTownBackend : ITownBackend
    {
        private readonly ITownBackend inner;
        private readonly IServerRequestBlockService blockService;

        public InputBlockingTownBackend(
            ITownBackend inner,
            IServerRequestBlockService blockService)
        {
            this.inner = inner;
            this.blockService = blockService;
        }

        public UniTask<NetworkResponse<TownInvest>> InvestAsync(
            PortNo portNo, long goldCount,
            Action<TownInvest> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.InvestAsync(portNo, goldCount, onSuccess, onError),
                "Town.Invest");
    }
}
