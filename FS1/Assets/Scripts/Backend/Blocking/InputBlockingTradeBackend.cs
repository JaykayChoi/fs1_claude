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
    /// Default-on input-blocking decorator for the Trade (교역소) domain. Buy / Sell
    /// block (real gold-spending gestures); GetPortStatus is exempt (a read fired on
    /// market open — no double-submit harm). Every method forwards through
    /// <see cref="IServerRequestBlockService.Track"/>; the exempt label is a Track
    /// pass-through (see <see cref="ServerRequestExemptions"/>). The composition root
    /// binds this as the public <see cref="ITradeBackend"/> via a factory that injects
    /// the underlying concrete as <c>inner</c> — no marker interface, no concrete change.
    /// </summary>
    public sealed class InputBlockingTradeBackend : ITradeBackend
    {
        private readonly ITradeBackend inner;
        private readonly IServerRequestBlockService blockService;

        public InputBlockingTradeBackend(
            ITradeBackend inner,
            IServerRequestBlockService blockService)
        {
            this.inner = inner;
            this.blockService = blockService;
        }

        public UniTask<NetworkResponse<TradePortStatus>> GetPortStatusAsync(
            PortNo portNo,
            Action<TradePortStatus> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.GetPortStatusAsync(portNo, onSuccess, onError),
                ServerRequestExemptions.TradeGetPortStatus);

        public UniTask<NetworkResponse<TradeBuy>> BuyAsync(
            PortNo portNo, GoodsNo goodsNo, int totalPrice, int count,
            Action<TradeBuy> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.BuyAsync(portNo, goodsNo, totalPrice, count, onSuccess, onError),
                "Trade.Buy");

        public UniTask<NetworkResponse<TradeSell>> SellAsync(
            PortNo portNo, GoodsNo goodsNo, int totalPrice, int count,
            Action<TradeSell> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.SellAsync(portNo, goodsNo, totalPrice, count, onSuccess, onError),
                "Trade.Sell");
    }
}
