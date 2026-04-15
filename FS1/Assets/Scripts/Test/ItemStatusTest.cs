using UnityEngine;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Test
{
    /// <summary>
    /// Integration test for ItemStatus.
    /// To test: 1) Start lobbyd server (cd go and go run ./lobbyd)
    ///          2) Attach this to any GameObject in scene
    ///          3) Press Play
    /// </summary>
    public class ItemStatusTest : MonoBehaviour
    {
        [SerializeField]
        private string password = "Pa1234$!";

        private string account;

        private void Start()
        {
            // Use a unique account ID each run to avoid DB pollution and test isolation
            account = System.Guid.NewGuid().ToString("N").Substring(0, 8);

            ClientNetwork.Instance.OnSessionExpired += HandleSessionExpired;
            ClientNetwork.Instance.OnNetworkError += HandleNetworkError;
            ClientNetwork.Instance.On<ItemStatus>(HandleItemStatus);

            TestItemStatus();
        }

        private async void TestItemStatus()
        {
            Debug.Log($"[ItemStatusTest] === Starting test with account: {account} ===");

            // Step 1: Login
            var loginResult = await ClientNetwork.Instance.ReqDevLogin(account, password);

            if (!loginResult.IsSuccess)
            {
                if (loginResult.ErrorData != null)
                    Debug.LogError($"[ItemStatusTest] Login failed: {loginResult.ErrorData.Info.Code}");
                else
                    Debug.LogError("[ItemStatusTest] Login failed: unknown error");
                return;
            }

            Debug.Log($"[ItemStatusTest] Login success — SessionId: {loginResult.Data.SessionId}, AccountId: {loginResult.Data.AccountId}");

            // Step 2: Request ItemStatus
            Debug.Log("[ItemStatusTest] Requesting ItemStatus...");
            var itemResult = await ClientNetwork.Instance.ReqItemStatus();

            if (itemResult.IsSuccess)
            {
                int count = itemResult.Data.Items?.Count ?? 0;
                Debug.Log($"[ItemStatusTest] ItemStatus success — {count} item(s) loaded");
            }
            else
            {
                if (itemResult.ErrorData != null)
                    Debug.LogError($"[ItemStatusTest] ItemStatus failed: {itemResult.ErrorData.Info.Code}");
                else
                    Debug.LogError("[ItemStatusTest] ItemStatus failed: unknown error");
            }
        }

        private void HandleItemStatus(ItemStatus data)
        {
            int itemCount = data.Items?.Count ?? 0;
            int dpCount = data.DpTransformedItems?.Count ?? 0;
            Debug.Log($"[ItemStatusTest] ItemStore populated — Items: {itemCount}, DpTransformedItems: {dpCount}");
        }

        private void HandleSessionExpired()
        {
            Debug.LogWarning("[ItemStatusTest] Session expired!");
        }

        private void HandleNetworkError(string error)
        {
            Debug.LogError($"[ItemStatusTest] Network error: {error}");
        }

        private void OnDestroy()
        {
            var net = ClientNetwork.Instance;
            if (net != null)
            {
                net.OnSessionExpired -= HandleSessionExpired;
                net.OnNetworkError -= HandleNetworkError;
                net.Off<ItemStatus>(HandleItemStatus);
            }
        }
    }
}
