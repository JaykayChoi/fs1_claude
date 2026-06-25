using System;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Clients;
using FS1.Network.L2C;
using UnityEngine;

namespace FS1.Models
{
    public class AccountStore : IAccountStore, IDisposable
    {
        private readonly NetworkEventBus eventBus;
        private readonly ILobbyClient lobby;

        public Login LoginData { get; private set; }
        public bool IsLoggedIn => LoginData != null;
        public AccountId AccountId => LoginData?.AccountId ?? default;
        public UserId UserId => LoginData?.UserId ?? default;
        public string Nickname => LoginData?.Nickname ?? "";
        public int HomesteadExpansionCount => LoginData?.HomesteadExpansionCount ?? 0;

        // True once the user has watched the prologue cutscene (login packet flag,
        // identical in go-server and Steam localbackend modes). False before login — the
        // gating branch only reads this right after a successful login.
        public bool IsPrologueSeen => LoginData?.IsPrologueSeen ?? false;

        public AccountStore(NetworkEventBus eventBus, ILobbyClient lobby)
        {
            this.eventBus = eventBus;
            this.lobby = lobby;
            eventBus.Subscribe<Login>(HandleLogin);
            lobby.OnSessionExpired += HandleSessionExpired;
        }

        public void Dispose()
        {
            eventBus.Unsubscribe<Login>(HandleLogin);
            lobby.OnSessionExpired -= HandleSessionExpired;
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
