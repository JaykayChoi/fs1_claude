using UnityEngine;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.L2C;
using FS1.Network.Errors;
using FS1.Network.Store;

namespace FS1.Test
{
    /// <summary>
    /// Integration test for dev login.
    /// To test: 1) Start lobbyd server (cd go and go run ./lobbyd)
    ///          2) Attach this to any GameObject in scene
    ///          3) Press Play
    /// </summary>
    public class DevLoginTest : MonoBehaviour
    {
        [SerializeField]
        private string account = "testuser";

        [SerializeField]
        private string password = "Pa1234$!";

        private void Start()
        {
            var store = AccountStore.Instance;

            ClientNetwork.Instance.OnSessionExpired += HandleSessionExpired;
            ClientNetwork.Instance.OnNetworkError += HandleNetworkError;

            // Pick one:
            TestWithAwait();
            // TestWithCallback();
        }

        private async void TestWithAwait()
        {
            Debug.Log("[DevLoginTest] === await pattern ===");

            var result = await ClientNetwork.Instance.ReqDevLogin(account, password);

            if (result.IsSuccess)
            {
                Debug.Log($"[await] Login success!");
                Debug.Log($"  SessionId: {result.Data.SessionId}");
                Debug.Log($"  AccountId: {result.Data.AccountId}");
                Debug.Log($"  Nickname: {result.Data.Nickname}");
                Debug.Log($"  AccountStore.IsLoggedIn: {AccountStore.Instance.IsLoggedIn}");
            }
            else if (result.ErrorData != null)
            {
                Debug.LogError($"[await] Login error: {result.ErrorData.Info.Code}");
            }
        }

        private void TestWithCallback()
        {
            Debug.Log("[DevLoginTest] === callback pattern ===");

            ClientNetwork.Instance.ReqDevLogin(account, password,
                onSuccess: login =>
                {
                    Debug.Log($"[callback] Login success!");
                    Debug.Log($"  SessionId: {login.SessionId}");
                    Debug.Log($"  AccountId: {login.AccountId}");
                    Debug.Log($"  Nickname: {login.Nickname}");
                    Debug.Log($"  AccountStore.IsLoggedIn: {AccountStore.Instance.IsLoggedIn}");
                },
                onError: error =>
                {
                    Debug.LogError($"[callback] Login error: {error.Code} ({error.Dev})");
                }
            );
        }

        private void HandleSessionExpired()
        {
            Debug.LogWarning("[DevLoginTest] Session expired!");
        }

        private void HandleNetworkError(string error)
        {
            Debug.LogError($"[DevLoginTest] Network error: {error}");
        }

        private void OnDestroy()
        {
            var net = ClientNetwork.Instance;
            if (net != null)
            {
                net.OnSessionExpired -= HandleSessionExpired;
                net.OnNetworkError -= HandleNetworkError;
            }
        }
    }
}
