using FS1.Backend;
using FS1.Cms;
using FS1.Core.Navigation;
using FS1.Models;
using FS1.Models.Application;

namespace FS1.ViewModels.Ocean
{
    public sealed class PortPopupViewModelFactory
    {
        private readonly IFleetBackend fleetBackend;
        private readonly ITradeBackend tradeBackend;
        private readonly ITradeStore tradeStore;
        private readonly ICameraFollowService cameraFollowService;
        private readonly IGameSceneService gameScene;
        private readonly ICmsProvider cms;

        public PortPopupViewModelFactory(
            IFleetBackend fleetBackend,
            ITradeBackend tradeBackend,
            ITradeStore tradeStore,
            ICameraFollowService cameraFollowService,
            IGameSceneService gameScene,
            ICmsProvider cms)
        {
            this.fleetBackend = fleetBackend;
            this.tradeBackend = tradeBackend;
            this.tradeStore = tradeStore;
            this.cameraFollowService = cameraFollowService;
            this.gameScene = gameScene;
            this.cms = cms;
        }

        public PortPopupViewModel Create(CmsPortRow port, int? etaSeconds, PortPopupButtonMode mode,
            int navigableTargetX, int navigableTargetY)
        {
            var vm = new PortPopupViewModel(fleetBackend, tradeBackend, tradeStore,
                cameraFollowService, gameScene, cms);
            vm.Initialize(port, etaSeconds, mode, navigableTargetX, navigableTargetY);
            return vm;
        }
    }
}
