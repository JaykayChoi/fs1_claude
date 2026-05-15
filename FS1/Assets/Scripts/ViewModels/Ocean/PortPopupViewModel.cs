using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Network.Clients;
using UnityEngine;

namespace FS1.ViewModels.Ocean
{
    public enum PortPopupButtonMode { Move, Enter, Disabled }

    public sealed class PortPopupViewModel : IDisposable
    {
        private readonly ILobbyClient lobby;

        public CmsPortRow Port { get; private set; }
        public int? EtaSeconds { get; private set; }
        public PortPopupButtonMode ButtonMode { get; private set; }
        public Vector2 FleetPos { get; private set; }
        public ReactiveProperty<string> PortName { get; } = new ReactiveProperty<string>(string.Empty);

        public event Action CloseRequested;

        public PortPopupViewModel(ILobbyClient lobby)
        {
            this.lobby = lobby;
        }

        public void Initialize(CmsPortRow port, int? etaSeconds, PortPopupButtonMode mode, Vector2 fleetPos)
        {
            Port = port;
            EtaSeconds = etaSeconds;
            ButtonMode = mode;
            FleetPos = fleetPos;
            PortName.Value = port.Name;
        }

        public void MoveCommand()
        {
            switch (ButtonMode)
            {
                case PortPopupButtonMode.Move:
                    lobby.ReqFleetTarget((int)FleetPos.x, (int)FleetPos.y, Port.PosX, Port.PosY).Forget();
                    CloseRequested?.Invoke();
                    break;
                case PortPopupButtonMode.Enter:
                    // TODO(jaykay, 2026-05-15): 항구 입장 로직 구현 - 차후 작업.
                    break;
            }
        }

        public void RefreshLocalizedName()
        {
            if (Port != null)
            {
                PortName.Value = Port.Name;
            }
        }

        public void Dispose()
        {
            PortName.Dispose();
        }
    }
}
