using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Assets;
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
        private IAssetLoader assetLoader;

        [Inject]
        public void Construct(AccountStore accountStore, IAssetLoader assetLoader)
        {
            this.accountStore = accountStore;
            this.assetLoader = assetLoader;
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
                await CmsManager.InitializeAsync(assetLoader, this.GetCancellationTokenOnDestroy());
                Debug.Log("[Bootstrap] CMS initialized (async via IAssetLoader)");
            }
        }

        private UniTask InitializeNetworkAsync()
        {
            Debug.Log("[Bootstrap] Network initialized");
            return UniTask.CompletedTask;
        }
    }
}
