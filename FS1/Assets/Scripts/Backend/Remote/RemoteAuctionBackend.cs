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
    // Server-backed IAuctionBackend: thin pass-through to ILobbyClient (auction/*).
    public sealed class RemoteAuctionBackend : IAuctionBackend
    {
        private readonly ILobbyClient lobby;

        // The go server rejects self-purchase (AuctionCannotBuyOwn) — see IAuctionBackend.
        public bool AllowsSelfBuy => false;

        public RemoteAuctionBackend(ILobbyClient lobby)
        {
            this.lobby = lobby;
        }

        public UniTask<NetworkResponse<AuctionStatus>> StatusAsync(
            Action<AuctionStatus> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqAuctionStatus(onSuccess, onError);

        public UniTask<NetworkResponse<AuctionRegister>> RegisterAsync(
            EAuctionCategory category, ItemNo productNo, ItemId itemId, long price, int count,
            Action<AuctionRegister> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqAuctionRegister(category, productNo, itemId, price, count, onSuccess, onError);

        public UniTask<NetworkResponse<AuctionQueryProducts>> QueryProductsAsync(
            EAuctionCategory category, EAuctionSortPolicy sortPolicy, int page,
            IReadOnlyList<ItemNo> productNos = null,
            Action<AuctionQueryProducts> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqAuctionQueryProducts(category, sortPolicy, page, productNos, onSuccess, onError);

        public UniTask<NetworkResponse<AuctionQuerySalePrices>> QuerySalePricesAsync(
            EAuctionCategory category, ItemNo productNo,
            Action<AuctionQuerySalePrices> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqAuctionQuerySalePrices(category, productNo, onSuccess, onError);

        public UniTask<NetworkResponse<AuctionBuy>> BuyAsync(
            AuctionProductId id,
            Action<AuctionBuy> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqAuctionBuy(id, onSuccess, onError);

        public UniTask<NetworkResponse<AuctionCancel>> CancelAsync(
            AuctionProductId id,
            Action<AuctionCancel> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqAuctionCancel(id, onSuccess, onError);

        public UniTask<NetworkResponse<AuctionReceiveProceeds>> ReceiveProceedsAsync(
            List<AuctionProductId> ids,
            Action<AuctionReceiveProceeds> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqAuctionReceiveProceeds(ids, onSuccess, onError);

        public UniTask<NetworkResponse<AuctionReregister>> ReregisterAsync(
            AuctionProductId id, long price,
            Action<AuctionReregister> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqAuctionReregister(id, price, onSuccess, onError);
    }
}
