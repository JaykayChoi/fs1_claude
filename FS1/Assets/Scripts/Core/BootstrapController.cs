using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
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

        private async UniTaskVoid Start()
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

        private async UniTask InitializeCmsAsync()
        {
            await LocalizationSettings.InitializationOperation.Task;

            if (!CmsManager.IsInitialized)
            {
                CmsManager.Initialize();
                Debug.Log("[Bootstrap] CMS initialized");
            }
        }

        private UniTask InitializeNetworkAsync()
        {
            Debug.Log("[Bootstrap] Network initialized");
            return UniTask.CompletedTask;
        }
    }
}
