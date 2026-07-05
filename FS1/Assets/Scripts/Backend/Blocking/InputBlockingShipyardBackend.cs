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
    /// Default-on input-blocking decorator for the Shipyard domain. Both buildShip (the "start
    /// build" gesture) and getShip (the "collect ship" gesture) are player taps that mutate state,
    /// so BOTH block — there are no automatic follow-ups to exempt (unlike Fleet's Path/Arrive).
    /// Forwards through <see cref="IServerRequestBlockService.Track"/>. The composition root binds
    /// this as the public <see cref="FS1.Backend.IShipyardBackend"/> via a factory that injects the
    /// underlying concrete as <c>inner</c>.
    /// </summary>
    public sealed class InputBlockingShipyardBackend : FS1.Backend.IShipyardBackend
    {
        private readonly FS1.Backend.IShipyardBackend inner;
        private readonly IServerRequestBlockService blockService;

        public InputBlockingShipyardBackend(
            FS1.Backend.IShipyardBackend inner,
            IServerRequestBlockService blockService)
        {
            this.inner = inner;
            this.blockService = blockService;
        }

        public UniTask<NetworkResponse<FleetBuildShip>> BuildShipAsync(
            ShipNo shipNo,
            Action<FleetBuildShip> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.BuildShipAsync(shipNo, onSuccess, onError),
                "Shipyard.BuildShip");

        public UniTask<NetworkResponse<FleetGetShip>> GetShipAsync(
            Action<FleetGetShip> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.GetShipAsync(onSuccess, onError),
                "Shipyard.GetShip");
    }
}
