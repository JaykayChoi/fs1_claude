using FS1.Cms;
using FS1.Models.Application;
using FS1.Network.Clients;
using FS1.Backend;

namespace FS1.ViewModels.Ocean
{
    public sealed class PortPopupViewModelFactory
    {
        private readonly IFleetBackend fleetBackend;
        private readonly ICameraFollowService cameraFollowService;
        private readonly IPortHudService portHudService;

        public PortPopupViewModelFactory(IFleetBackend fleetBackend, ICameraFollowService cameraFollowService, IPortHudService portHudService)
        {
            this.fleetBackend = fleetBackend;
            this.cameraFollowService = cameraFollowService;
            this.portHudService = portHudService;
        }

        public PortPopupViewModel Create(CmsPortRow port, int? etaSeconds, PortPopupButtonMode mode,
            int navigableTargetX, int navigableTargetY)
        {
            var vm = new PortPopupViewModel(fleetBackend, cameraFollowService, portHudService);
            vm.Initialize(port, etaSeconds, mode, navigableTargetX, navigableTargetY);
            return vm;
        }
    }
}
