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
    // Server-backed ITradeBackend: thin pass-through to ILobbyClient. The lobby
    // methods already publish their L2C response on NetworkEventBus via
    // NetworkClientBase.SendAsync (port_status → TradeStore; buy's ItemDiff →
    // ItemStore through ItemDiffEvent), so there are no extra side effects here
    // (mirror RemoteFacilityBackend).
    public sealed class RemoteTradeBackend : ITradeBackend
    {
        private readonly ILobbyClient lobby;

        public RemoteTradeBackend(ILobbyClient lobby)
        {
            this.lobby = lobby;
        }

        public UniTask<NetworkResponse<TradePortStatus>> GetPortStatusAsync(
            PortNo portNo,
            Action<TradePortStatus> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqTradePortStatus(portNo, onSuccess, onError);

        public UniTask<NetworkResponse<TradeBuy>> BuyAsync(
            PortNo portNo, GoodsNo goodsNo, int totalPrice, int count,
            Action<TradeBuy> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqTradeBuy(portNo, goodsNo, totalPrice, count, onSuccess, onError);

        public UniTask<NetworkResponse<TradeSell>> SellAsync(
            PortNo portNo, GoodsNo goodsNo, int totalPrice, int count,
            Action<TradeSell> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqTradeSell(portNo, goodsNo, totalPrice, count, onSuccess, onError);
    }
}
