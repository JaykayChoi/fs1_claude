using FS1.Cms;
using FS1.Core.Navigation;
using FS1.Models.Application;
using FS1.Network.Clients;
using FS1.Backend;

namespace FS1.ViewModels.Ocean
{
    public sealed class PortPopupViewModelFactory
    {
        private readonly IFleetBackend fleetBackend;
        private readonly ICameraFollowService cameraFollowService;
        private readonly IGameSceneService gameScene;

        public PortPopupViewModelFactory(IFleetBackend fleetBackend, ICameraFollowService cameraFollowService, IGameSceneService gameScene)
        {
            this.fleetBackend = fleetBackend;
            this.cameraFollowService = cameraFollowService;
            this.gameScene = gameScene;
        }

        public PortPopupViewModel Create(CmsPortRow port, int? etaSeconds, PortPopupButtonMode mode,
            int navigableTargetX, int navigableTargetY)
        {
            var vm = new PortPopupViewModel(fleetBackend, cameraFollowService, gameScene);
            vm.Initialize(port, etaSeconds, mode, navigableTargetX, navigableTargetY);
            return vm;
        }
    }
}
