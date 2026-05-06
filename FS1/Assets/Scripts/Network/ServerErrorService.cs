using System;
using System.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Toast;
using FS1.Models;
using FS1.Network.Errors;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FS1.Network
{
    public sealed class ServerErrorService : IDisposable
    {
        private const string TableName = "ServerError";
        private const string LoginSceneName = "LoginScene";
        private const int CloseDelayMs = 2000;

        private readonly ClientNetwork clientNetwork;
        private readonly AccountStore accountStore;
        private readonly IItemStore itemStore;
        private readonly IFacilityStore facilityStore;
        private readonly ICrewStore crewStore;

        public ServerErrorService(
            ClientNetwork clientNetwork,
            AccountStore accountStore,
            IItemStore itemStore,
            IFacilityStore facilityStore,
            ICrewStore crewStore)
        {
            this.clientNetwork = clientNetwork;
            this.accountStore = accountStore;
            this.itemStore = itemStore;
            this.facilityStore = facilityStore;
            this.crewStore = crewStore;
            clientNetwork.OnServerError += HandleServerError;
        }

        public void Dispose()
        {
            clientNetwork.OnServerError -= HandleServerError;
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
                    clientNetwork.Session.ClearSession();
                    SceneManager.LoadScene(LoginSceneName);
                    break;
            }
        }

        private static async Task QuitAfterDelayAsync()
        {
            try
            {
                await Task.Delay(CloseDelayMs);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[ServerErrorService] Quit delay interrupted: {e.Message}");
            }
            Application.Quit();
        }
    }
}
