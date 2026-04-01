using UnityEngine;
using FS1.Cms;
using FS1.Network.L2C;

namespace FS1.Network.Store
{
    public class AccountStore : MonoBehaviour
    {
        private static AccountStore instance;

        public static AccountStore Instance
        {
            get
            {
                if (instance == null)
                {
                    var go = new GameObject("[AccountStore]");
                    instance = go.AddComponent<AccountStore>();
                    DontDestroyOnLoad(go);
                }
                return instance;
            }
        }

        public Login LoginData { get; private set; }
        public bool IsLoggedIn => LoginData != null;
        public AccountId AccountId => LoginData?.AccountId ?? default;
        public UserId UserId => LoginData?.UserId ?? default;
        public string Nickname => LoginData?.Nickname ?? "";

        private ClientNetwork clientNetworkRef;

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }
            instance = this;
            DontDestroyOnLoad(gameObject);

            clientNetworkRef = ClientNetwork.Instance;
            clientNetworkRef.On<Login>(HandleLogin);
            clientNetworkRef.OnSessionExpired += HandleSessionExpired;
        }

        private void HandleLogin(Login login)
        {
            LoginData = login;
            Debug.Log($"[AccountStore] Data saved: AccountId={login.AccountId}, Nickname={login.Nickname}");
        }

        private void HandleSessionExpired()
        {
            LoginData = null;
            Debug.Log("[AccountStore] Session expired, data cleared");
        }

        private void OnDestroy()
        {
            if (instance == this)
            {
                if (clientNetworkRef != null)
                {
                    clientNetworkRef.Off<Login>(HandleLogin);
                    clientNetworkRef.OnSessionExpired -= HandleSessionExpired;
                    clientNetworkRef = null;
                }
                instance = null;
            }
        }
    }
}
