using System;
using FS1.Cms;
using FS1.Network.Clients;
using UnityEngine;

namespace FS1.ViewModels.Ocean
{
    public sealed class PortPopupViewModelFactory
    {
        private readonly ILobbyClient lobby;

        public PortPopupViewModelFactory(ILobbyClient lobby)
        {
            this.lobby = lobby;
        }

        public PortPopupViewModel Create(CmsPortRow port, int? etaSeconds, PortPopupButtonMode mode,
            Func<Vector2> getCurrentFleetPos)
        {
            var vm = new PortPopupViewModel(lobby);
            vm.Initialize(port, etaSeconds, mode, getCurrentFleetPos);
            return vm;
        }
    }
}
