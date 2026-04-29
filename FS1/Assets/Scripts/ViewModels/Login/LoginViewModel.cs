using System;
using System.Threading.Tasks;
using FS1.Core.Base;
using FS1.Network;
using UnityEngine;

namespace FS1.ViewModels.Login
{
    // LEGACY DI EXCEPTION:
    // LoginViewModel is currently created manually by LoginView in LoginScene.
    // LoginScene does not have a LoginLifetimeScope yet, so this ViewModel is not
    // VContainer-managed and still uses ClientNetwork.Instance directly.
    //
    // Do NOT copy this pattern to new ViewModels.
    // New ViewModels must receive ClientNetwork through constructor injection.
    public sealed class LoginViewModel : ViewModelBase
    {
        public ReactiveProperty<string> Account { get; } = new("");
        public ReactiveProperty<string> Password { get; } = new("");
        public ReactiveProperty<bool> IsLoading { get; } = new(false);
        public ReactiveProperty<string> ErrorMessage { get; } = new("");
        public event Action LoginSucceeded;
        public event Action AllStatusLoaded;

        public async Task LoginAsync()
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

            var result = await ClientNetwork.Instance.ReqDevLogin(account, password);

            if (result.IsSuccess)
            {
                Debug.Log($"[LoginViewModel] Login success: {result.Data.Nickname}");
                LoginSucceeded?.Invoke();

                await LoadAllStatusAsync();

                IsLoading.Value = false;
                AllStatusLoaded?.Invoke();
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

        private async Task LoadAllStatusAsync()
        {
            await ClientNetwork.Instance.ReqItemStatus();
            await ClientNetwork.Instance.ReqFacilityStatus();
            await ClientNetwork.Instance.ReqCrewStatus();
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
