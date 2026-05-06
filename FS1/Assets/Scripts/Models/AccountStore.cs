using FS1.Cms;
using FS1.Network;
using FS1.Network.L2C;
using UnityEngine;

namespace FS1.Models
{
    public class AccountStore : IAccountStore
    {
        public Login LoginData { get; private set; }
        public bool IsLoggedIn => LoginData != null;
        public AccountId AccountId => LoginData?.AccountId ?? default;
        public UserId UserId => LoginData?.UserId ?? default;
        public string Nickname => LoginData?.Nickname ?? "";
        public int HomesteadExpansionCount => LoginData?.HomesteadExpansionCount ?? 0;

        public AccountStore(ClientNetwork clientNetwork)
        {
            clientNetwork.On<Login>(HandleLogin);
            clientNetwork.OnSessionExpired += HandleSessionExpired;
        }

        public void ClearLoginData()
        {
            LoginData = null;
        }

        private void HandleLogin(Login login)
        {
            LoginData = login;
            Debug.Log(
                $"[AccountStore] Login saved: AccountId={login.AccountId}, Nickname={login.Nickname}");
        }

        private void HandleSessionExpired()
        {
            LoginData = null;
            Debug.Log("[AccountStore] Session expired, data cleared");
        }
    }
}
