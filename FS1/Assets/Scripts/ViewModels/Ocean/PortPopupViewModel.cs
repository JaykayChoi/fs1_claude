using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Core.Navigation;
using FS1.Models.Application;
using FS1.Network.Clients;
using FS1.Backend;
using UnityEngine;

namespace FS1.ViewModels.Ocean
{
    public enum PortPopupButtonMode { Move, Enter, Disabled }

    public sealed class PortPopupViewModel : IDisposable
    {
        private readonly IFleetBackend fleetBackend;
        private readonly ICameraFollowService cameraFollowService;
        private readonly IGameSceneService gameScene;

        public CmsPortRow Port { get; private set; }
        public int? EtaSeconds { get; private set; }
        public PortPopupButtonMode ButtonMode { get; private set; }
        public ReactiveProperty<string> PortName { get; } = new ReactiveProperty<string>(string.Empty);

        // Navigable target the server can accept. Port.PosX/Y itself may sit on
        // a land tile (Seville, e.g.) — the server rejects raw land coords with
        // InvalidParam, so OceanSceneManager pre-snaps the port location to the
        // nearest sea tile via FindNearestSeaPosition before opening this popup.
        // MoveCommand sends this pre-snapped value instead of Port.PosX/Y.
        public int NavigableTargetX { get; private set; }
        public int NavigableTargetY { get; private set; }

        public event Action CloseRequested;

        public PortPopupViewModel(IFleetBackend fleetBackend, ICameraFollowService cameraFollowService, IGameSceneService gameScene)
        {
            this.fleetBackend = fleetBackend;
            this.cameraFollowService = cameraFollowService;
            this.gameScene = gameScene;
        }

        public void Initialize(CmsPortRow port, int? etaSeconds, PortPopupButtonMode mode,
            int navigableTargetX, int navigableTargetY)
        {
            Port = port;
            EtaSeconds = etaSeconds;
            ButtonMode = mode;
            NavigableTargetX = navigableTargetX;
            NavigableTargetY = navigableTargetY;
            PortName.Value = port.Name;
        }

        public void MoveCommand()
        {
            switch (ButtonMode)
            {
                case PortPopupButtonMode.Move:
                    // Server is now authoritative for the leg's start (derived
                    // from the previous leg's expected_pos). The client's live
                    // visual position is no longer part of the wire payload —
                    // the `fresh` closure is intentionally not invoked here.
                    //
                    // Send the navigable target — Port.PosX/Y itself can be land
                    // (e.g. Seville's port marker sits on a land tile); the server
                    // would reject that with InvalidParam. The pre-snap happens
                    // in OceanSceneManager.HandlePortClicked.
                    fleetBackend.TargetAsync(NavigableTargetX, NavigableTargetY).Forget();
                    // Re-focus the camera on the fleet so the user immediately
                    // sees the ship begin its journey toward the target port,
                    // matching the cur-pos nav button's behavior.
                    cameraFollowService?.FocusFleet();
                    CloseRequested?.Invoke();
                    break;
                case PortPopupButtonMode.Enter:
                    // Order matters: see plan R-PopupRace — do NOT swap these two
                    // lines. CloseRequested → PortPopupView.RequestClose →
                    // PopupManager.UnregisterPopup runs synchronously in this
                    // call frame. The popup MUST be unregistered before the scene
                    // transition, otherwise the ESC chain (Popup → Hud → Menu)
                    // routes ESC into the stale popup.
                    // Non-homestead port entry now SWAPS to the dedicated PortScene
                    // (Port HUD as its root) instead of opening the Port HUD overlay.
                    CloseRequested?.Invoke();
                    gameScene.LoadPortAsync(Port).Forget();
                    break;
            }
        }

        // All market items for this port. Consumers iterate this list
        // to build trade-item UI rows.
        public List<CmsItemRow> GetMarketItems()
        {
            if (Port?.MarketItemNosRows == null)
            {
                return new List<CmsItemRow>();
            }

            return new List<CmsItemRow>(Port.MarketItemNosRows);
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
