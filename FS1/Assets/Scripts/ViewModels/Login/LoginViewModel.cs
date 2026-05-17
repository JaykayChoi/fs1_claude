using System;
using Cysharp.Threading.Tasks;
using FS1.Core.Base;
using FS1.Core.Navigation;
using FS1.Network;
using FS1.Network.Clients;
using UnityEngine;

namespace FS1.ViewModels.Login
{
    public sealed class LoginViewModel : ViewModelBase
    {
        private readonly ILobbyClient lobby;
        private readonly IGameSceneService gameScene;
        private readonly IAuthCredentialStore credentialStore;
        private readonly IPostLoginGameStateLoader stateLoader;
        private readonly SessionRecoveryManager sessionRecovery;

        public ReactiveProperty<string> Account { get; } = new("");
        public ReactiveProperty<string> Password { get; } = new("");
        public ReactiveProperty<bool> IsLoading { get; } = new(false);
        public ReactiveProperty<string> ErrorMessage { get; } = new("");
        public event Action LoginSucceeded;
        public event Action AllStatusLoaded;

        public LoginViewModel(
            ILobbyClient lobby,
            IGameSceneService gameScene,
            IAuthCredentialStore credentialStore,
            IPostLoginGameStateLoader stateLoader,
            SessionRecoveryManager sessionRecovery)
        {
            this.lobby = lobby;
            this.gameScene = gameScene;
            this.credentialStore = credentialStore;
            this.stateLoader = stateLoader;
            this.sessionRecovery = sessionRecovery;
        }

        public async UniTask LoginAsync()
        {
            if (IsLoading.Value)
            {
                return;
            }

            string account = Account.Value?.Trim();
            string password = Password.Value;

            if (string.IsNullOrEmpty(account))
            {
                ErrorMessage.Value = "Please enter your ID.";
                return;
            }

            if (string.IsNullOrEmpty(password))
            {
                ErrorMessage.Value = "Please enter your password.";
                return;
            }

            ErrorMessage.Value = "";
            IsLoading.Value = true;

            // SessionRecoveryManager 의 external-login 가드 — try/finally 로 wrap.
            // login 흐름 await 중 OnSessionExpired (e.g. 동시 ping 의 stale 401) 가
            // 도착해도 SessionRecoveryManager 가 parallel recovery 스폰 안 함. 사용자
            // 화면이 두 번 전이되는 race 방지.
            sessionRecovery.BeginExternalLogin();
            try
            {
                var result = await lobby.ReqDevLogin(account, password);

                if (result.IsSuccess)
                {
                    Debug.Log($"[LoginViewModel] Login success: {result.Data.Nickname}");
                    // Phase I: 자동 re-login 위해 credential 보관. process lifetime
                    // 만 유지 (MemoryAuthCredentialStore). production 에서는 secure
                    // storage 로 교체 (SESSION_TODO).
                    credentialStore.SaveDevCredential(account, password);
                    LoginSucceeded?.Invoke();

                    await stateLoader.LoadAllAsync();

                    IsLoading.Value = false;
                    AllStatusLoaded?.Invoke();
                    gameScene.LoadHomestead();
                }
                else
                {
                    IsLoading.Value = false;

                    if (result.ErrorData != null)
                    {
                        ErrorMessage.Value = $"Login failed: {result.ErrorData.Info.Code}";
                    }
                    else
                    {
                        ErrorMessage.Value = "Network error. Please try again.";
                    }
                }
            }
            finally
            {
                sessionRecovery.EndExternalLogin();
            }
        }

        public override void Dispose()
        {
            Account.Dispose();
            Password.Dispose();
            IsLoading.Dispose();
            ErrorMessage.Dispose();
        }
    }
}
