using System.Threading.Tasks;
using FS1.Core.Base;
using FS1.Network;
using UnityEngine;

namespace FS1.ViewModels.Login
{
    public sealed class LoginViewModel : ViewModelBase
    {
        public ReactiveProperty<string> Account { get; } = new("");
        public ReactiveProperty<string> Password { get; } = new("");
        public ReactiveProperty<bool> IsLoading { get; } = new(false);
        public ReactiveProperty<bool> IsPasswordVisible { get; } = new(false);
        public ReactiveProperty<string> ErrorMessage { get; } = new("");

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

            IsLoading.Value = false;

            if (result.IsSuccess)
            {
                Debug.Log($"[LoginViewModel] Login success: {result.Data.Nickname}");
            }
            else if (result.ErrorData != null)
            {
                ErrorMessage.Value = $"Login failed: {result.ErrorData.Info.Code}";
            }
            else
            {
                ErrorMessage.Value = "Network error. Please try again.";
            }
        }

        public void TogglePasswordVisibility()
        {
            IsPasswordVisible.Value = !IsPasswordVisible.Value;
        }

        public override void Dispose()
        {
            Account.Dispose();
            Password.Dispose();
            IsLoading.Dispose();
            IsPasswordVisible.Dispose();
            ErrorMessage.Dispose();
        }
    }
}
