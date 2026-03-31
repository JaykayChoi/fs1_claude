using UnityEngine;
using UnityEngine.UIElements;
using FS1.ViewModels.Login;

namespace FS1.Views.Login
{
    [RequireComponent(typeof(UIDocument))]
    public sealed class LoginView : MonoBehaviour
    {
        private LoginViewModel viewModel;
        private VisualElement root;

        private TextField accountInput;
        private TextField passwordInput;
        private Button passwordToggle;
        private Button submitButton;
        private Label errorLabel;
        private VisualElement backgroundElement;

        [SerializeField]
        private Texture2D backgroundImage;

        private const string BackgroundPath =
            "Art/UI/Backgrounds/tropical-beach-bg";

        private void Start()
        {
            viewModel = new LoginViewModel();
            root = GetComponent<UIDocument>().rootVisualElement;
            QueryElements();
            SetupBackground();
            SetupPlaceholders();
            BindEvents();
        }

        private void OnDestroy()
        {
            UnbindEvents();
            viewModel?.Dispose();
        }

        private void QueryElements()
        {
            accountInput = root.Q<TextField>("login__account-input");
            passwordInput = root.Q<TextField>("login__password-input");
            passwordToggle = root.Q<Button>("login__password-toggle");
            submitButton = root.Q<Button>("login__submit-button");
            errorLabel = root.Q<Label>("login__error-label");
            backgroundElement = root.Q<VisualElement>("login__background");
        }

        private void SetupBackground()
        {
            if (backgroundImage == null)
            {
                backgroundImage = Resources.Load<Texture2D>(BackgroundPath);
            }

            if (backgroundImage != null && backgroundElement != null)
            {
                backgroundElement.style.backgroundImage =
                    new StyleBackground(backgroundImage);
            }
        }

        private void SetupPlaceholders()
        {
            if (accountInput != null)
            {
                accountInput.textEdition.placeholder = "Enter your unique ID";
            }

            if (passwordInput != null)
            {
                passwordInput.textEdition.placeholder =
                    "\u2022\u2022\u2022\u2022\u2022\u2022\u2022\u2022\u2022\u2022\u2022\u2022";
            }
        }

        private void BindEvents()
        {
            accountInput.RegisterValueChangedCallback(OnAccountChanged);
            passwordInput.RegisterValueChangedCallback(OnPasswordChanged);
            passwordToggle.clicked += viewModel.TogglePasswordVisibility;
            submitButton.clicked += OnSubmitClicked;

            viewModel.IsLoading.ValueChanged += OnLoadingChanged;
            viewModel.IsPasswordVisible.ValueChanged +=
                OnPasswordVisibilityChanged;
            viewModel.ErrorMessage.ValueChanged += OnErrorChanged;
        }

        private void UnbindEvents()
        {
            accountInput.UnregisterValueChangedCallback(OnAccountChanged);
            passwordInput.UnregisterValueChangedCallback(OnPasswordChanged);
            passwordToggle.clicked -= viewModel.TogglePasswordVisibility;
            submitButton.clicked -= OnSubmitClicked;

            viewModel.IsLoading.ValueChanged -= OnLoadingChanged;
            viewModel.IsPasswordVisible.ValueChanged -=
                OnPasswordVisibilityChanged;
            viewModel.ErrorMessage.ValueChanged -= OnErrorChanged;
        }

        private void OnAccountChanged(ChangeEvent<string> evt)
        {
            viewModel.Account.Value = evt.newValue;
        }

        private void OnPasswordChanged(ChangeEvent<string> evt)
        {
            viewModel.Password.Value = evt.newValue;
        }

        private async void OnSubmitClicked()
        {
            await viewModel.LoginAsync();
        }

        private void OnLoadingChanged(bool isLoading)
        {
            submitButton.SetEnabled(!isLoading);
            submitButton.EnableInClassList(
                "login__submit-button--loading", isLoading);
        }

        private void OnPasswordVisibilityChanged(bool isVisible)
        {
            passwordInput.isPasswordField = !isVisible;
        }

        private void OnErrorChanged(string error)
        {
            errorLabel.text = error ?? "";
            errorLabel.EnableInClassList(
                "hidden", string.IsNullOrEmpty(error));
        }
    }
}
