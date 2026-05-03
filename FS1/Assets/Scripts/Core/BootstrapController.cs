using System.Threading.Tasks;
using FS1.Cms;
using FS1.Models;
using FS1.Network;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.SceneManagement;
using VContainer;

namespace FS1.Core
{
    public class BootstrapController : MonoBehaviour
    {
        private AccountStore accountStore;

        [Inject]
        public void Construct(AccountStore accountStore)
        {
            this.accountStore = accountStore;
        }

        private async void Start()
        {
            Debug.Log("[Bootstrap] Initializing...");

            await InitializeCmsAsync();
            await InitializeNetworkAsync();

            string nextScene = accountStore.IsLoggedIn
                ? "HomesteadScene"
                : "LoginScene";

            Debug.Log($"[Bootstrap] Loading {nextScene}");
            SceneManager.LoadScene(nextScene);
        }

        private async Task InitializeCmsAsync()
        {
            await LocalizationSettings.InitializationOperation.Task;

            if (!CmsManager.IsInitialized)
            {
                CmsManager.Initialize();
                Debug.Log("[Bootstrap] CMS initialized");
            }
        }

        private Task InitializeNetworkAsync()
        {
            var _ = ClientNetwork.Instance;
            Debug.Log("[Bootstrap] Network initialized");
            return Task.CompletedTask;
        }
    }
}
