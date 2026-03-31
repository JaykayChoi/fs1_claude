using System.Threading.Tasks;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Store;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FS1.Core
{
    public class BootstrapController : MonoBehaviour
    {
        private async void Start()
        {
            Debug.Log("[Bootstrap] Initializing...");

            await InitializeCmsAsync();
            await InitializeNetworkAsync();

            string nextScene = AccountStore.Instance.IsLoggedIn
                ? "MainScene"
                : "LoginScene";

            Debug.Log($"[Bootstrap] Loading {nextScene}");
            SceneManager.LoadScene(nextScene);
        }

        private Task InitializeCmsAsync()
        {
            if (!CmsManager.IsInitialized)
            {
                CmsManager.Initialize();
                Debug.Log("[Bootstrap] CMS initialized");
            }

            return Task.CompletedTask;
        }

        private Task InitializeNetworkAsync()
        {
            // Ensures the singleton is created and DontDestroyOnLoad
            var _ = ClientNetwork.Instance;
            Debug.Log("[Bootstrap] Network initialized");
            return Task.CompletedTask;
        }
    }
}
