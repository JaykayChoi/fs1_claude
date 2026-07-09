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
    /// Default-on input-blocking decorator for the Auction domain. The five mutations
    /// (register / buy / cancel / receiveProceeds / reregister) are player gestures that move
    /// value, so they block. Status and QueryProducts are user-gesture READS (marketplace
    /// open / page browse — no double-submit harm), individually exempt via
    /// <see cref="ServerRequestExemptions"/> (the Trade.GetPortStatus precedent). Forwards
    /// through <see cref="IServerRequestBlockService.Track"/>. The composition root binds this
    /// as the public <see cref="FS1.Backend.IAuctionBackend"/> via a factory that injects the
    /// underlying concrete as <c>inner</c>.
    /// </summary>
    public sealed class InputBlockingAuctionBackend : FS1.Backend.IAuctionBackend
    {
        private readonly FS1.Backend.IAuctionBackend inner;
        private readonly IServerRequestBlockService blockService;

        public bool AllowsSelfBuy => inner.AllowsSelfBuy;

        public InputBlockingAuctionBackend(
            FS1.Backend.IAuctionBackend inner,
            IServerRequestBlockService blockService)
        {
            this.inner = inner;
            this.blockService = blockService;
        }

        public UniTask<NetworkResponse<AuctionStatus>> StatusAsync(
            Action<AuctionStatus> onSuccess = null,
            Action<Proto> onError = null)
            // Exempt read — still routed through Track (its IsExempt branch short-circuits),
            // the sibling-decorator pattern (Trade.GetPortStatus), so the exemption stays in
            // ONE place (ServerRequestExemptions) and future Track instrumentation covers it.
            => blockService.Track(
                inner.StatusAsync(onSuccess, onError),
                ServerRequestExemptions.AuctionStatus);

        public UniTask<NetworkResponse<AuctionRegister>> RegisterAsync(
            EAuctionCategory category, ItemNo productNo, ItemId itemId, long price, int count,
            Action<AuctionRegister> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.RegisterAsync(category, productNo, itemId, price, count, onSuccess, onError),
                "Auction.Register");

        public UniTask<NetworkResponse<AuctionQueryProducts>> QueryProductsAsync(
            EAuctionCategory category, EAuctionSortPolicy sortPolicy, int page,
            IReadOnlyList<ItemNo> productNos = null,
            Action<AuctionQueryProducts> onSuccess = null,
            Action<Proto> onError = null)
            // Exempt read — routed through Track like StatusAsync above.
            => blockService.Track(
                inner.QueryProductsAsync(category, sortPolicy, page, productNos, onSuccess, onError),
                ServerRequestExemptions.AuctionQueryProducts);

        public UniTask<NetworkResponse<AuctionQuerySalePrices>> QuerySalePricesAsync(
            EAuctionCategory category, ItemNo productNo,
            Action<AuctionQuerySalePrices> onSuccess = null,
            Action<Proto> onError = null)
            // Exempt read — 시세 lookups fire on item-select / popup-open, never as a
            // double-submit hazard.
            => blockService.Track(
                inner.QuerySalePricesAsync(category, productNo, onSuccess, onError),
                ServerRequestExemptions.AuctionQuerySalePrices);

        public UniTask<NetworkResponse<AuctionBuy>> BuyAsync(
            AuctionProductId id,
            Action<AuctionBuy> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(inner.BuyAsync(id, onSuccess, onError), "Auction.Buy");

        public UniTask<NetworkResponse<AuctionCancel>> CancelAsync(
            AuctionProductId id,
            Action<AuctionCancel> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(inner.CancelAsync(id, onSuccess, onError), "Auction.Cancel");

        public UniTask<NetworkResponse<AuctionReceiveProceeds>> ReceiveProceedsAsync(
            List<AuctionProductId> ids,
            Action<AuctionReceiveProceeds> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.ReceiveProceedsAsync(ids, onSuccess, onError),
                "Auction.ReceiveProceeds");

        public UniTask<NetworkResponse<AuctionReregister>> ReregisterAsync(
            AuctionProductId id, long price,
            Action<AuctionReregister> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.ReregisterAsync(id, price, onSuccess, onError),
                "Auction.Reregister");
    }
}
