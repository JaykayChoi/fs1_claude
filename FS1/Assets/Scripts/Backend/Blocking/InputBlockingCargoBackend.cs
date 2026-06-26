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
    /// Default-on input-blocking decorator for the Cargo (선창 적재·하역) domain. All
    /// three moves block — each is a player gesture from the storage popup worth
    /// guarding against double-submit. Forwards through
    /// <see cref="IServerRequestBlockService.Track"/>; the composition root binds this
    /// as the public <see cref="ICargoBackend"/> via a factory that injects the
    /// underlying concrete as <c>inner</c> — no marker interface, no concrete change.
    /// </summary>
    public sealed class InputBlockingCargoBackend : ICargoBackend
    {
        private readonly ICargoBackend inner;
        private readonly IServerRequestBlockService blockService;

        public InputBlockingCargoBackend(
            ICargoBackend inner,
            IServerRequestBlockService blockService)
        {
            this.inner = inner;
            this.blockService = blockService;
        }

        public UniTask<NetworkResponse<ItemLoadCargo>> LoadCargoAsync(
            DefaultFleetNo fleetIdx, ItemNo itemNo, int count,
            Action<ItemLoadCargo> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.LoadCargoAsync(fleetIdx, itemNo, count, onSuccess, onError),
                "Cargo.LoadCargo");

        public UniTask<NetworkResponse<ItemUnloadCargo>> UnloadCargoAsync(
            DefaultFleetNo fleetIdx, ItemNo itemNo, int count,
            Action<ItemUnloadCargo> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.UnloadCargoAsync(fleetIdx, itemNo, count, onSuccess, onError),
                "Cargo.UnloadCargo");

        public UniTask<NetworkResponse<ItemUnloadAllCargo>> UnloadAllCargoAsync(
            DefaultFleetNo fleetIdx,
            Action<ItemUnloadAllCargo> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.UnloadAllCargoAsync(fleetIdx, onSuccess, onError),
                "Cargo.UnloadAllCargo");
    }
}
