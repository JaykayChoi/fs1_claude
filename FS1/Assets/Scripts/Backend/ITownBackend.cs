using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend
{
    // Domain port for town (상업 발전/투자) mutations. Gameplay (a future 투자 popup) injects this
    // instead of ILobbyClient so the transport stays a call-site detail. Like the other domain ports
    // it ships the full triad — RemoteTownBackend (online, wraps ILobbyClient) + LocalTownBackend
    // (the localbackend authority) selected at the composition root — so invest works identically in
    // every build with no client-side mode branch. The signature mirrors ILobbyClient.ReqTownInvest.
    public interface ITownBackend
    {
        // town/invest — spend `goldCount` units of gold at `portNo`, converting it to invest points
        // (investValue = goldCount × InvestItemPointValue) that raise the port's shared commerce exp
        // (→ possibly its level) and add to the player's per-port accumulated-investment total. The
        // server/localbackend re-validates the per-action min/max bound + gold sufficiency and charges
        // `goldCount` AS-IS. The L2C.TownInvest response carries the new commerce (Level/Exp/Accum) +
        // the gold ItemDiff (cost), routed to ItemStore via the endpoint-agnostic ItemDiffEvent.
        UniTask<NetworkResponse<TownInvest>> InvestAsync(
            PortNo portNo, long goldCount,
            Action<TownInvest> onSuccess = null,
            Action<Proto> onError = null);
    }
}
