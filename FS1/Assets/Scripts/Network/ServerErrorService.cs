using System;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Navigation;
using FS1.Core.Toast;
using FS1.Models;
using FS1.Network.Clients;
using FS1.Network.Core;
using FS1.Network.Errors;
using UnityEngine;

namespace FS1.Network
{
    // Interprets every Proto error's EErrorHandle (Toast/Close/Login) into the matching
    // client reaction — toast, delayed quit, or a forced logout that clears Stores and
    // returns to LoginScene. Subscribes to BOTH lobby.OnServerError (online, raised by
    // NetworkClientBase.HandleError) and the Proto event on NetworkEventBus (localbackend
    // rejects, published by LocalReject since Local*Backend calls never pass through
    // NetworkClientBase) — the two sources are mutually exclusive per error, so this is
    // the single funnel regardless of backend.
    public sealed class ServerErrorService : IDisposable
    {
        private const string TableName = "ServerError";
        private const int CloseDelayMs = 2000;

        private readonly NetworkEventBus eventBus;
        private readonly ILobbyClient lobby;
        private readonly AccountStore accountStore;
        private readonly IItemStore itemStore;
        private readonly IFacilityStore facilityStore;
        private readonly ICrewStore crewStore;
        private readonly IGameSceneService gameScene;

        public ServerErrorService(
            NetworkEventBus eventBus, ILobbyClient lobby,
            AccountStore accountStore,
            IItemStore itemStore,
            IFacilityStore facilityStore,
            ICrewStore crewStore,
            IGameSceneService gameScene)
        {
            this.eventBus = eventBus;
            this.lobby = lobby;
            this.accountStore = accountStore;
            this.itemStore = itemStore;
            this.facilityStore = facilityStore;
            this.crewStore = crewStore;
            this.gameScene = gameScene;
            lobby.OnServerError += HandleServerError;

            // Localbackend bridge: Local*Backend rejects never pass through NetworkClientBase
            // (no HTTP), so LocalReject publishes the failure Proto on the bus instead.
            // Online never publishes Proto on the bus (HandleError raises OnServerError
            // directly), so the two sources can never double-fire for one error.
            eventBus.Subscribe<Proto>(HandleServerError);
        }

        public void Dispose()
        {
            lobby.OnServerError -= HandleServerError;
            eventBus.Unsubscribe<Proto>(HandleServerError);
        }

        private void HandleServerError(Proto error)
        {
            var codeStr = error.Code.ToString();
            var msg = CmsLocalization.Get(TableName, codeStr, codeStr);

            switch (error.Handle)
            {
                case EErrorHandle.Toast:
                    ToastMsg.Show(msg);
                    break;
                case EErrorHandle.Close:
                    ToastMsg.Show(msg);
                    _ = QuitAfterDelayAsync();
                    break;
                case EErrorHandle.Login:
                    accountStore.ClearLoginData();
                    itemStore.Clear();
                    facilityStore.Clear();
                    crewStore.Clear();
                    lobby.Session.ClearSession();
                    gameScene.LoadLogin();
                    break;
            }
        }

        private static async UniTask QuitAfterDelayAsync()
        {
            try
            {
                await UniTask.Delay(CloseDelayMs);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[ServerErrorService] Quit delay interrupted: {e.Message}");
            }
            Application.Quit();
        }
    }
}
