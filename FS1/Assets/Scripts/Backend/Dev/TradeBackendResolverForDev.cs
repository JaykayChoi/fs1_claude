// TradeBackendResolverForDev is the DEV-build runtime dispatcher: it reads BuildMode at call
// time and delegates each ITradeBackend call to the matching backend. It only exists in builds
// where LocalTradeBackend is also compiled in (FS1_INCLUDE_LOCALBACKEND). Steam release registers
// a single fixed ITradeBackend (LocalTradeBackend) directly in ProjectLifetimeScope and never uses
// this resolver; network/mobile builds register RemoteTradeBackend directly.
#if FS1_INCLUDE_LOCALBACKEND
using System;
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
    /// ITradeBackend implementation that selects the correct backend based on the active
    /// <see cref="BuildMode"/>, mirroring <see cref="CargoBackendResolverForDev"/>.
    /// Registered as <see cref="ITradeBackend"/> so callers are decoupled from the concrete
    /// backend.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><description>
    /// <see cref="BuildMode.Dev"/> and <see cref="BuildMode.Release"/>: delegates to
    /// <see cref="RemoteTradeBackend"/> (server-backed, wraps ILobbyClient).
    /// </description></item>
    /// <item><description>
    /// <see cref="BuildMode.Steam"/>: delegates to <see cref="LocalTradeBackend"/> (the localbackend
    /// authority — validates against the shared in-memory Secure* item/fleet models, persists,
    /// publishes).
    /// </description></item>
    /// </list>
    /// The injected <see cref="LocalTradeBackend"/> validates against the SAME shared
    /// LocalItemModel / LocalFleetModel singletons the Item / Fleet loaders populate, so the model
    /// a trade validates is the model login filled.
    /// </remarks>
    public sealed class TradeBackendResolverForDev : ITradeBackend
    {
        private readonly IReadOnlyBuildModeState buildMode;
        private readonly RemoteTradeBackend remote;
        private readonly LocalTradeBackend local;

        public TradeBackendResolverForDev(
            IReadOnlyBuildModeState buildMode,
            RemoteTradeBackend remote,
            LocalTradeBackend local)
        {
            this.buildMode = buildMode;
            this.remote = remote;
            this.local = local;
        }

        /// <inheritdoc/>
        public UniTask<NetworkResponse<TradePortStatus>> GetPortStatusAsync(
            PortNo portNo,
            Action<TradePortStatus> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.GetPortStatusAsync(portNo, onSuccess, onError)
                : remote.GetPortStatusAsync(portNo, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<TradeBuy>> BuyAsync(
            PortNo portNo, GoodsNo goodsNo, int totalPrice, int count,
            Action<TradeBuy> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.BuyAsync(portNo, goodsNo, totalPrice, count, onSuccess, onError)
                : remote.BuyAsync(portNo, goodsNo, totalPrice, count, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<TradeSell>> SellAsync(
            PortNo portNo, GoodsNo goodsNo, int totalPrice, int count,
            Action<TradeSell> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.SellAsync(portNo, goodsNo, totalPrice, count, onSuccess, onError)
                : remote.SellAsync(portNo, goodsNo, totalPrice, count, onSuccess, onError);
    }
}
#endif
