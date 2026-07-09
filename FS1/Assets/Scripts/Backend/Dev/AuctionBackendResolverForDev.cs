// AuctionBackendResolverForDev is the DEV-build runtime dispatcher: it reads BuildMode at call
// time and delegates each IAuctionBackend call to the matching backend. It only exists in builds
// where LocalAuctionBackend is also compiled in (FS1_INCLUDE_LOCALBACKEND). Steam release
// registers a single fixed IAuctionBackend (LocalAuctionBackend) directly in
// ProjectLifetimeScope and never uses this resolver; network/mobile builds register
// RemoteAuctionBackend directly. Verbatim mirror of ShipyardBackendResolverForDev.
#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend.Local;
using FS1.Backend.Remote;
using FS1.Cms;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Dev
{
    /// <summary>
    /// IAuctionBackend implementation that selects the correct backend based on the active
    /// <see cref="BuildMode"/>, mirroring <see cref="ShipyardBackendResolverForDev"/>.
    /// </summary>
    public sealed class AuctionBackendResolverForDev : IAuctionBackend
    {
        private readonly IReadOnlyBuildModeState buildMode;
        private readonly RemoteAuctionBackend remote;
        private readonly LocalAuctionBackend local;

        public AuctionBackendResolverForDev(
            IReadOnlyBuildModeState buildMode,
            RemoteAuctionBackend remote,
            LocalAuctionBackend local)
        {
            this.buildMode = buildMode;
            this.remote = remote;
            this.local = local;
        }

        /// <inheritdoc/>
        public bool AllowsSelfBuy
            => buildMode.Current == BuildMode.Steam ? local.AllowsSelfBuy : remote.AllowsSelfBuy;

        /// <inheritdoc/>
        public UniTask<NetworkResponse<AuctionStatus>> StatusAsync(
            Action<AuctionStatus> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.StatusAsync(onSuccess, onError)
                : remote.StatusAsync(onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<AuctionRegister>> RegisterAsync(
            EAuctionCategory category, ItemNo productNo, ItemId itemId, long price, int count,
            Action<AuctionRegister> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.RegisterAsync(category, productNo, itemId, price, count, onSuccess, onError)
                : remote.RegisterAsync(category, productNo, itemId, price, count, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<AuctionQueryProducts>> QueryProductsAsync(
            EAuctionCategory category, EAuctionSortPolicy sortPolicy, int page,
            IReadOnlyList<ItemNo> productNos = null,
            Action<AuctionQueryProducts> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.QueryProductsAsync(category, sortPolicy, page, productNos, onSuccess, onError)
                : remote.QueryProductsAsync(category, sortPolicy, page, productNos, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<AuctionQuerySalePrices>> QuerySalePricesAsync(
            EAuctionCategory category, ItemNo productNo,
            Action<AuctionQuerySalePrices> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.QuerySalePricesAsync(category, productNo, onSuccess, onError)
                : remote.QuerySalePricesAsync(category, productNo, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<AuctionBuy>> BuyAsync(
            AuctionProductId id,
            Action<AuctionBuy> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.BuyAsync(id, onSuccess, onError)
                : remote.BuyAsync(id, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<AuctionCancel>> CancelAsync(
            AuctionProductId id,
            Action<AuctionCancel> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.CancelAsync(id, onSuccess, onError)
                : remote.CancelAsync(id, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<AuctionReceiveProceeds>> ReceiveProceedsAsync(
            List<AuctionProductId> ids,
            Action<AuctionReceiveProceeds> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.ReceiveProceedsAsync(ids, onSuccess, onError)
                : remote.ReceiveProceedsAsync(ids, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<AuctionReregister>> ReregisterAsync(
            AuctionProductId id, long price,
            Action<AuctionReregister> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.ReregisterAsync(id, price, onSuccess, onError)
                : remote.ReregisterAsync(id, price, onSuccess, onError);
    }
}
#endif
