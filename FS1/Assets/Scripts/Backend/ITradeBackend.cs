using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend
{
    // Domain port for trade (교역소) reads + mutations. Gameplay (the Market /
    // Port popups) injects this instead of ILobbyClient so the transport stays a
    // call-site detail. Like the other domain ports it ships the full triad —
    // RemoteTradeBackend (online, wraps ILobbyClient) + LocalTradeBackend (localbackend
    // authority) selected at the composition root — so trade works identically in
    // every build with no client-side mode branch. Signatures mirror ILobbyClient 1:1.
    public interface ITradeBackend
    {
        // port_status — read-only 시세 fetch. SendAsync publishes L2C.TradePortStatus
        // on NetworkEventBus, so TradeStore updates itself; callers usually Forget()
        // this and re-read the cache once TradeStore.GoodsChanged fires.
        UniTask<NetworkResponse<TradePortStatus>> GetPortStatusAsync(
            PortNo portNo,
            Action<TradePortStatus> onSuccess = null,
            Action<Proto> onError = null);

        // buy — purchase `count` of `goodsNo` for `totalPrice` (the TAX-INCLUDED total for the whole
        // quantity, computed by TradePriceCalculator.BuyTotal — NOT a per-unit price). The server/
        // localbackend re-validates it against its own GetBuyTotal and charges it AS-IS (never × count).
        // The L2C.TradeBuy response carries the updated fleet + the gold ItemDiff (cost); the diff routes
        // to ItemStore via the endpoint-agnostic ItemDiffEvent (NetworkClientBase).
        UniTask<NetworkResponse<TradeBuy>> BuyAsync(
            PortNo portNo, GoodsNo goodsNo, int totalPrice, int count,
            Action<TradeBuy> onSuccess = null,
            Action<Proto> onError = null);

        // sell — sell `count` of `goodsNo` from FirstFleet cargo for `totalPrice` (the TAX-INCLUDED
        // total for the whole quantity, from TradePriceCalculator.SellTotal — inverse of buy: cargo →
        // gold CREDIT). The server/localbackend re-validates it against GetSellTotal and credits it
        // AS-IS (never × count). The L2C.TradeSell response carries the updated fleet + the gold ItemDiff
        // (credit), routed to ItemStore via ItemDiffEvent, and the recomputed port goods, ingested by
        // TradeStore.
        UniTask<NetworkResponse<TradeSell>> SellAsync(
            PortNo portNo, GoodsNo goodsNo, int totalPrice, int count,
            Action<TradeSell> onSuccess = null,
            Action<Proto> onError = null);
    }
}
