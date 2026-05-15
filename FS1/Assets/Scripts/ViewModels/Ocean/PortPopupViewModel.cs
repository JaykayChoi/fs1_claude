using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Models.Application;
using FS1.Network.Clients;
using UnityEngine;

namespace FS1.ViewModels.Ocean
{
    public enum PortPopupButtonMode { Move, Enter, Disabled }

    public sealed class PortPopupViewModel : IDisposable
    {
        private readonly ILobbyClient lobby;
        private readonly ICameraFollowService cameraFollowService;

        public CmsPortRow Port { get; private set; }
        public int? EtaSeconds { get; private set; }
        public PortPopupButtonMode ButtonMode { get; private set; }
        public ReactiveProperty<string> PortName { get; } = new ReactiveProperty<string>(string.Empty);

        // Resolves the fleet's *live* visual position at command time. Stored
        // as a closure rather than a snapshot so a Move click sent after the
        // ship has drifted (or arrived at its prior target) while the popup
        // was open still uses the current position — without this, the server
        // would re-stamp PosX/Y to the popup-open snapshot and the ship would
        // visibly snap backwards.
        private Func<Vector2> getCurrentFleetPos;

        public event Action CloseRequested;

        public PortPopupViewModel(ILobbyClient lobby, ICameraFollowService cameraFollowService)
        {
            this.lobby = lobby;
            this.cameraFollowService = cameraFollowService;
        }

        public void Initialize(CmsPortRow port, int? etaSeconds, PortPopupButtonMode mode,
            Func<Vector2> getCurrentFleetPos)
        {
            Port = port;
            EtaSeconds = etaSeconds;
            ButtonMode = mode;
            this.getCurrentFleetPos = getCurrentFleetPos;
            PortName.Value = port.Name;
        }

        public void MoveCommand()
        {
            switch (ButtonMode)
            {
                case PortPopupButtonMode.Move:
                    // A null closure here means the factory chain skipped
                    // wiring it — a programmer error. Sending (0,0) to the
                    // server would silently teleport the fleet to the world
                    // origin (the server trusts client PosX/Y verbatim), so
                    // prefer a logged no-op the next maintainer will see.
                    if (getCurrentFleetPos == null)
                    {
                        Debug.LogError("[PortPopupViewModel] getCurrentFleetPos missing; Move ignored.");
                        return;
                    }
                    Vector2 fresh = getCurrentFleetPos();
                    lobby.ReqFleetTarget(
                        Mathf.RoundToInt(fresh.x),
                        Mathf.RoundToInt(fresh.y),
                        Port.PosX, Port.PosY).Forget();
                    // Re-focus the camera on the fleet so the user immediately
                    // sees the ship begin its journey toward the target port,
                    // matching the cur-pos nav button's behavior.
                    cameraFollowService?.FocusFleet();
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
            getCurrentFleetPos = null;
        }
    }
}
