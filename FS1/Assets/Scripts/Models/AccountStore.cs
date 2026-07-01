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

        // Mutable, single-source homestead expansion count. Seeded from the login packet in
        // HandleLogin, then advanced ONLY by the L2C.ExpandTile event (HandleExpandTile). This
        // field — NOT LoginData.HomesteadExpansionCount — is the sole read path for the public
        // property below: after an expand the login snapshot goes stale, so routing the property
        // through this field kills the dual-source-of-truth hazard (a reader that consulted
        // LoginData directly would see the pre-expand value). This is still a pure L2C cache: the
        // count is written only by subscribing to server events (Login + ExpandTile), never by
        // client-side validation (STEAM_BUILD_MODE Cheat-Defense: no Secure*/validation on a Store).
        private int homesteadExpansionCount;

        public Login LoginData { get; private set; }
        public bool IsLoggedIn => LoginData != null;
        public AccountId AccountId => LoginData?.AccountId ?? default;
        public UserId UserId => LoginData?.UserId ?? default;
        public string Nickname => LoginData?.Nickname ?? "";
        public int HomesteadExpansionCount => homesteadExpansionCount;

        public event Action HomesteadExpansionCountChanged;

        // True once the user has watched the prologue cutscene (login packet flag,
        // identical in go-server and Steam localbackend modes). False before login — the
        // gating branch only reads this right after a successful login.
        public bool IsPrologueSeen => LoginData?.IsPrologueSeen ?? false;

        public AccountStore(NetworkEventBus eventBus, ILobbyClient lobby)
        {
            this.eventBus = eventBus;
            this.lobby = lobby;
            eventBus.Subscribe<Login>(HandleLogin);
            // Second L2C subscription (same Store mechanism as Login): the ExpandTile response
            // carries the post-expand server-authoritative count. Online and localbackend both
            // publish this identical event, so the Store stays mode-agnostic.
            eventBus.Subscribe<ExpandTile>(HandleExpandTile);
            lobby.OnSessionExpired += HandleSessionExpired;
        }

        public void Dispose()
        {
            eventBus.Unsubscribe<Login>(HandleLogin);
            eventBus.Unsubscribe<ExpandTile>(HandleExpandTile);
            lobby.OnSessionExpired -= HandleSessionExpired;
        }

        public void ClearLoginData()
        {
            LoginData = null;
            homesteadExpansionCount = 0;
        }

        private void HandleLogin(Login login)
        {
            LoginData = login;
            // Seed the mutable count from the login snapshot. From here it is advanced only by
            // HandleExpandTile — LoginData is never read for the count again.
            homesteadExpansionCount = login.HomesteadExpansionCount;
            Debug.Log(
                $"[AccountStore] Login saved: AccountId={login.AccountId}, Nickname={login.Nickname}");
        }

        // Ingests the server-authoritative post-expand count and notifies subscribers. The Store
        // never validates or derives this value — it trusts the authority (go server or
        // localbackend), exactly as it trusts the Login packet.
        private void HandleExpandTile(ExpandTile resp)
        {
            homesteadExpansionCount = resp.NewHomesteadExpansionCount;
            OnHomesteadExpansionCountChanged();
        }

        private void HandleSessionExpired()
        {
            LoginData = null;
            homesteadExpansionCount = 0;
            Debug.Log("[AccountStore] Session expired, data cleared");
        }

        private void OnHomesteadExpansionCountChanged()
        {
            HomesteadExpansionCountChanged?.Invoke();
        }
    }
}
