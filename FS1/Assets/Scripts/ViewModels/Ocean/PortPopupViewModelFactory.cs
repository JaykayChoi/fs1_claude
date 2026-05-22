using FS1.Cms;
using FS1.Models.Application;
using FS1.Network.Clients;

namespace FS1.ViewModels.Ocean
{
    public sealed class PortPopupViewModelFactory
    {
        private readonly ILobbyClient lobby;
        private readonly ICameraFollowService cameraFollowService;
        private readonly IPortHudService portHudService;

        public PortPopupViewModelFactory(ILobbyClient lobby, ICameraFollowService cameraFollowService, IPortHudService portHudService)
        {
            this.lobby = lobby;
            this.cameraFollowService = cameraFollowService;
            this.portHudService = portHudService;
        }

        public PortPopupViewModel Create(CmsPortRow port, int? etaSeconds, PortPopupButtonMode mode,
            int navigableTargetX, int navigableTargetY)
        {
            var vm = new PortPopupViewModel(lobby, cameraFollowService, portHudService);
            vm.Initialize(port, etaSeconds, mode, navigableTargetX, navigableTargetY);
            return vm;
        }
    }
}
