using FS1.Backend;
using FS1.Models;
using FS1.Models.Application;

namespace FS1.ViewModels.Port
{
    // Creates a fresh MarketBuyPopupViewModel per open, seeded with the goods row the user
    // pressed 구매 on. Mirrors PortPopupViewModelFactory: it holds the shared singleton stores
    // and stamps each new VM with the per-open argument so the popup View can own the VM's
    // lifetime (factory-created VMs are not DI-managed — the owning View disposes them, though
    // this VM holds no subscriptions to dispose).
    public sealed class MarketBuyPopupViewModelFactory
    {
        private readonly ITradeBackend tradeBackend;
        private readonly IItemStore itemStore;
        private readonly IFleetStore fleetStore;
        private readonly IReadOnlyPortHudState portHudState;
        private readonly FS1.Cms.ICmsProvider cms;
        private readonly ITradeStore tradeStore;

        public MarketBuyPopupViewModelFactory(
            ITradeBackend tradeBackend,
            IItemStore itemStore,
            IFleetStore fleetStore,
            IReadOnlyPortHudState portHudState,
            FS1.Cms.ICmsProvider cms,
            ITradeStore tradeStore)
        {
            this.tradeBackend = tradeBackend;
            this.itemStore = itemStore;
            this.fleetStore = fleetStore;
            this.portHudState = portHudState;
            this.cms = cms;
            this.tradeStore = tradeStore;
        }

        public MarketBuyPopupViewModel Create(MarketGoodsRow goods)
        {
            var vm = new MarketBuyPopupViewModel(
                tradeBackend, itemStore, fleetStore, portHudState, cms, tradeStore);
            vm.Initialize(goods);
            return vm;
        }
    }
}
