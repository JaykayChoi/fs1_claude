using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Core.Navigation;
using FS1.Models;
using FS1.Network;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.SceneManagement;
using VContainer;
#if FS1_INCLUDE_LOCALBACKEND && !UNITY_ANDROID && !UNITY_IOS
using FS1.Steam;
#endif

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

#if UNITY_ANDROID || UNITY_IOS
            // Prevent the device from dimming or locking the screen while the game is running.
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
#endif

#if FS1_INCLUDE_LOCALBACKEND && !UNITY_ANDROID && !UNITY_IOS
            // Steamworks init — attempted before CMS / network so the Steam client
            // is ready by the time LoginView calls ISteamIdProvider.GetSteamIdAsync.
            // Init failure is non-fatal: SteamIdProvider falls back to a mock ID
            // derived from SystemInfo.deviceUniqueIdentifier, so the login flow
            // continues even when Steam is not running (Editor / CI / dev machines
            // without a Steam client installed).
            bool steamOk = SteamRuntime.Init();
            if (!steamOk)
            {
                Debug.LogWarning("[Bootstrap] Steam init failed; SteamIdProvider will use mock.");
            }
#endif

            await InitializeCmsAsync();
            await InitializeNetworkAsync();

            string nextScene = accountStore.IsLoggedIn
                ? SceneNames.Homestead
                : SceneNames.Login;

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
