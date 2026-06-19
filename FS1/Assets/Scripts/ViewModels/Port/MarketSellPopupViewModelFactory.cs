using FS1.Backend;
using FS1.Models;
using FS1.Models.Application;

namespace FS1.ViewModels.Port
{
    // Creates a fresh MarketSellPopupViewModel per open, seeded with the cargo row the user
    // pressed 판매 on. Mirrors MarketBuyPopupViewModelFactory: it holds the shared singleton
    // stores and stamps each new VM with the per-open argument so the popup can own the VM's
    // lifetime (factory-created VMs are not DI-managed; this VM holds no subscriptions to dispose).
    public sealed class MarketSellPopupViewModelFactory
    {
        private readonly ITradeBackend tradeBackend;
        private readonly IFleetStore fleetStore;
        private readonly IReadOnlyPortHudState portHudState;
        private readonly IRewardPresentationService rewardPresentationService;

        public MarketSellPopupViewModelFactory(
            ITradeBackend tradeBackend,
            IFleetStore fleetStore,
            IReadOnlyPortHudState portHudState,
            IRewardPresentationService rewardPresentationService)
        {
            this.tradeBackend = tradeBackend;
            this.fleetStore = fleetStore;
            this.portHudState = portHudState;
            this.rewardPresentationService = rewardPresentationService;
        }

        public MarketSellPopupViewModel Create(MarketSellRow goods)
        {
            var vm = new MarketSellPopupViewModel(
                tradeBackend, fleetStore, portHudState, rewardPresentationService);
            vm.Initialize(goods);
            return vm;
        }
    }
}
