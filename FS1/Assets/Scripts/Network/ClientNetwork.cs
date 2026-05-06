using System;
using System.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.C2L;
using FS1.Network.L2C;
using FS1.Network.Errors;
using UnityEngine;

namespace FS1.Network
{
    public class ClientNetwork : MonoBehaviour
    {
        private static ClientNetwork Singleton;

        public static ClientNetwork Instance
        {
            get
            {
                if (Singleton == null)
                {
                    var go = new GameObject("[ClientNetwork]");
                    Singleton = go.AddComponent<ClientNetwork>();
                    DontDestroyOnLoad(go);
                }
                return Singleton;
            }
        }

        private NetworkSession session = new NetworkSession();
        public NetworkSession Session => session;

        private readonly NetworkEventBus eventBus = new NetworkEventBus();

        // Shared events (not per-request)
        public event Action OnSessionExpired;
        public event Action<string> OnNetworkError;
        public event Action<Errors.Proto> OnServerError;

        // Global event bus for Store-like subscriptions
        public void On<T>(Action<T> handler) => eventBus.Subscribe(handler);
        public void Off<T>(Action<T> handler) => eventBus.Unsubscribe(handler);

        private void Awake()
        {
            if (Singleton != null && Singleton != this)
            {
                Destroy(gameObject);
                return;
            }
            Singleton = this;
            DontDestroyOnLoad(gameObject);
        }

        private void Update()
        {
            if (session.ShouldPing())
            {
                _ = ReqPing();
            }
        }

        private void OnDestroy()
        {
            if (Singleton == this)
            {
                eventBus.Clear();
                Singleton = null;
            }
        }

        private void OnApplicationQuit()
        {
            if (Singleton == this)
            {
                Singleton = null;
            }
        }

        // === Request Methods ===

        public async Task<NetworkResponse<Login>> ReqDevLogin(
            string account,
            string password,
            Action<Login> onSuccess = null,
            Action<Proto> onError = null)
        {
            var packet = new DevLogin
            {
                Account = account,
                Password = password,
                Client = CreateLoginClient()
            };

            string url = NetworkConfig.Instance.ServerAddress + NetworkConfig.Routes.LoginDev;
            var response = await HttpTransport.PostAsync<DevLogin, Login>(url, packet);

            if (response.IsSuccess)
            {
                session.StoreLoginData(response.Data);
                onSuccess?.Invoke(response.Data);
                eventBus.Publish(response.Data);
                Debug.Log($"[ClientNetwork] Login success: AccountId={response.Data.AccountId}, Nickname={response.Data.Nickname}");
            }
            else
            {
                HandleError(response, onError);
            }

            return response;
        }

        private async Task ReqPing()
        {
            var packet = new C2L.Ping
            {
                CurrentUs = new I64Id((long)(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1000))
            };

            string url = NetworkConfig.Instance.ServerAddress + NetworkConfig.Routes.Ping;
            var response = await HttpTransport.PostAsync<C2L.Ping, Pong>(
                url, packet, session.GetSessionHeaders());

            if (response.IsSuccess)
            {
                session.ScheduleNextPing();
            }
        }

        // === Status Requests ===

        public async Task<NetworkResponse<L2C.ItemStatus>> ReqItemStatus(
            Action<L2C.ItemStatus> onSuccess = null,
            Action<Proto> onError = null)
        {
            var packet = new C2L.ItemStatus();
            string url = NetworkConfig.Instance.ServerAddress + NetworkConfig.Routes.ItemStatus;
            var response = await HttpTransport.PostAsync<C2L.ItemStatus, L2C.ItemStatus>(
                url, packet, session.GetSessionHeaders());

            if (response.IsSuccess)
            {
                onSuccess?.Invoke(response.Data);
                eventBus.Publish(response.Data);
                Debug.Log($"[ClientNetwork] ItemStatus loaded: {response.Data.Items?.Count ?? 0} items");
            }
            else
            {
                HandleError(response, onError);
            }
            return response;
        }

        public async Task<NetworkResponse<L2C.FacilityStatus>> ReqFacilityStatus(
            Action<L2C.FacilityStatus> onSuccess = null,
            Action<Proto> onError = null)
        {
            var packet = new C2L.FacilityStatus();
            string url = NetworkConfig.Instance.ServerAddress + NetworkConfig.Routes.FacilityStatus;
            var response = await HttpTransport.PostAsync<C2L.FacilityStatus, L2C.FacilityStatus>(
                url, packet, session.GetSessionHeaders());

            if (response.IsSuccess)
            {
                onSuccess?.Invoke(response.Data);
                eventBus.Publish(response.Data);
                Debug.Log($"[ClientNetwork] FacilityStatus loaded: {response.Data.Facilities?.Count ?? 0} facilities");
            }
            else
            {
                HandleError(response, onError);
            }
            return response;
        }

        public async Task<NetworkResponse<L2C.FacilityKeep>> ReqFacilityKeep(
            FacilityId facilityId,
            Action<L2C.FacilityKeep> onSuccess = null,
            Action<Proto> onError = null)
        {
            var packet = new C2L.FacilityKeep { FacilityId = facilityId };
            string url = NetworkConfig.Instance.ServerAddress + NetworkConfig.Routes.FacilityKeep;
            var response = await HttpTransport.PostAsync<C2L.FacilityKeep, L2C.FacilityKeep>(
                url, packet, session.GetSessionHeaders());

            if (response.IsSuccess)
            {
                onSuccess?.Invoke(response.Data);
                eventBus.Publish(response.Data);
            }
            else
            {
                HandleError(response, onError);
            }
            return response;
        }

        public async Task<NetworkResponse<L2C.FacilityMove>> ReqFacilityMove(
            FacilityId facilityId, int posX, int posY,
            Action<L2C.FacilityMove> onSuccess = null,
            Action<Proto> onError = null)
        {
            var packet = new C2L.FacilityMove { FacilityId = facilityId, PosX = posX, PosY = posY };
            string url = NetworkConfig.Instance.ServerAddress + NetworkConfig.Routes.FacilityMove;
            var response = await HttpTransport.PostAsync<C2L.FacilityMove, L2C.FacilityMove>(
                url, packet, session.GetSessionHeaders());

            if (response.IsSuccess)
            {
                onSuccess?.Invoke(response.Data);
                eventBus.Publish(response.Data);
            }
            else
            {
                HandleError(response, onError);
            }
            return response;
        }

        public async Task<NetworkResponse<L2C.CrewStatus>> ReqCrewStatus(
            Action<L2C.CrewStatus> onSuccess = null,
            Action<Proto> onError = null)
        {
            var packet = new C2L.CrewStatus();
            string url = NetworkConfig.Instance.ServerAddress + NetworkConfig.Routes.CrewStatus;
            var response = await HttpTransport.PostAsync<C2L.CrewStatus, L2C.CrewStatus>(
                url, packet, session.GetSessionHeaders());

            if (response.IsSuccess)
            {
                onSuccess?.Invoke(response.Data);
                eventBus.Publish(response.Data);
                Debug.Log($"[ClientNetwork] CrewStatus loaded: {response.Data.Crews?.Count ?? 0} crews");
            }
            else
            {
                HandleError(response, onError);
            }
            return response;
        }

        // === Cheat Requests ===

        public async Task<NetworkResponse<L2C.CheatItem>> ReqCheatItem(
            ItemNo no, long amount, int lv = 0,
            Action<L2C.CheatItem> onSuccess = null,
            Action<Proto> onError = null)
        {
            var packet = new C2L.CheatItem { No = no, Amount = amount, Lv = lv };
            string url = NetworkConfig.Instance.ServerAddress + NetworkConfig.Routes.CheatItem;
            var response = await HttpTransport.PostAsync<C2L.CheatItem, L2C.CheatItem>(
                url, packet, session.GetSessionHeaders());

            if (response.IsSuccess)
            {
                onSuccess?.Invoke(response.Data);
                eventBus.Publish(response.Data);
            }
            else
            {
                HandleError(response, onError);
            }
            return response;
        }

        public async Task<NetworkResponse<L2C.CheatNewUniqueItem>> ReqCheatNewUniqueItem(
            ItemNo no,
            Action<L2C.CheatNewUniqueItem> onSuccess = null,
            Action<Proto> onError = null)
        {
            var packet = new C2L.CheatNewUniqueItem { No = no };
            string url = NetworkConfig.Instance.ServerAddress + NetworkConfig.Routes.CheatNewUniqueItem;
            var response = await HttpTransport.PostAsync<C2L.CheatNewUniqueItem, L2C.CheatNewUniqueItem>(
                url, packet, session.GetSessionHeaders());

            if (response.IsSuccess)
            {
                onSuccess?.Invoke(response.Data);
                eventBus.Publish(response.Data);
            }
            else
            {
                HandleError(response, onError);
            }
            return response;
        }

        // === Shared Error Handling ===

        private void HandleError<T>(
            NetworkResponse<T> response,
            Action<Proto> onError)
        {
            if (response.StatusCode == 401)
            {
                session.ClearSession();
                OnSessionExpired?.Invoke();
                Debug.LogWarning("[ClientNetwork] Session expired");
            }
            else if (response.ErrorData != null)
            {
                var error = response.ErrorData.Info;
                if (error.Handle != Errors.EErrorHandle.None)
                {
                    OnServerError?.Invoke(error);
                }
                onError?.Invoke(error);
                Debug.LogWarning($"[ClientNetwork] Request error: {error.Code}");
            }
            else
            {
                OnNetworkError?.Invoke($"HTTP {response.StatusCode}");
                Debug.LogError($"[ClientNetwork] Network error: HTTP {response.StatusCode}");
            }
        }

        private LoginClient CreateLoginClient()
        {
            return new LoginClient
            {
                C2LVersion = NetworkConfig.Instance.C2LProtocolVersion,
                L2CVersion = NetworkConfig.Instance.L2CProtocolVersion,
                DeviceId = GetDeviceUuid(),
                Platform = "Bot",
                AppVersion = Application.version,
                Lang = EClientLanguage.En,
                Region = ""
            };
        }

        private static string GetDeviceUuid()
        {
            const string Key = "DeviceUuid";
            string stored = PlayerPrefs.GetString(Key, "");
            if (!string.IsNullOrEmpty(stored))
            {
                return stored;
            }

            string generated = System.Guid.NewGuid().ToString();
            PlayerPrefs.SetString(Key, generated);
            PlayerPrefs.Save();
            return generated;
        }
    }
}
