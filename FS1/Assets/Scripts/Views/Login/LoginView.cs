using UnityEngine;
using Cysharp.Threading.Tasks;
using UnityEngine.UIElements;
using VContainer;
using FS1.ViewModels.Login;

namespace FS1.Views.Login
{
    [RequireComponent(typeof(UIDocument))]
    public sealed class LoginView : MonoBehaviour
    {
        private LoginViewModel viewModel;

        [Inject]
        public void Construct(LoginViewModel viewModel)
        {
            this.viewModel = viewModel;
        }
        private VisualElement root;

        private TextField accountInput;
        private TextField passwordInput;
        private Button submitButton;
        private Label errorLabel;
        private VisualElement backgroundElement;
        private Texture2D buttonGradientTexture;

        [SerializeField]
        private Texture2D backgroundImage;

        private const string BackgroundPath =
            "Art/UI/Backgrounds/tropical-beach-bg";

        private void Start()
        {
            if (viewModel == null)
            {
                Debug.LogError("[LoginView] LoginViewModel not injected. Ensure LoginLifetimeScope exists in LoginScene with parentReference.TypeName = \"FS1.Core.DI.ProjectLifetimeScope\".");
                return;
            }
            root = GetComponent<UIDocument>().rootVisualElement;
            QueryElements();
            SetupBackground();
            SetupButtonGradient();
            SetupSocialIcons();
            SetupPlaceholders();
            BindEvents();
        }

        private void OnDestroy()
        {
            UnbindEvents();
            viewModel?.Dispose();
            if (buttonGradientTexture != null)
            {
                Destroy(buttonGradientTexture);
            }
        }

        private void QueryElements()
        {
            accountInput = root.Q<TextField>("login__account-input");
            passwordInput = root.Q<TextField>("login__password-input");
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

        private void SetupButtonGradient()
        {
            if (submitButton == null)
            {
                return;
            }

            int width = 256;
            int height = 1;
            buttonGradientTexture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            buttonGradientTexture.wrapMode = TextureWrapMode.Clamp;

            var darkGold = new Color(0.463f, 0.388f, 0f);
            var brightGold = new Color(0.992f, 0.847f, 0.157f);

            var pixels = new Color[width];
            for (int x = 0; x < width; x++)
            {
                float t = (float)x / (width - 1);
                pixels[x] = Color.Lerp(darkGold, brightGold, t);
            }

            buttonGradientTexture.SetPixels(pixels);
            buttonGradientTexture.Apply();

            submitButton.style.backgroundImage =
                new StyleBackground(buttonGradientTexture);
            submitButton.style.backgroundColor =
                new StyleColor(StyleKeyword.None);
        }

        private void SetupSocialIcons()
        {
            LoadIcon("login__google-button", "Art/UI/Icons/btn-google");
            LoadIcon("login__apple-button", "Art/UI/Icons/btn-apple");
            LoadIcon("login__facebook-button", "Art/UI/Icons/btn-facebook");
            LoadIcon("login__language-icon", "Art/UI/Icons/icon-globe");
            LoadIcon("login__settings-icon", "Art/UI/Icons/icon-settings");
        }

        private void LoadIcon(string elementName, string resourcePath)
        {
            var element = root.Q<VisualElement>(elementName);
            if (element == null)
            {
                return;
            }

            var texture = Resources.Load<Texture2D>(resourcePath);
            if (texture != null)
            {
                element.style.backgroundImage = new StyleBackground(texture);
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
            submitButton.clicked += OnSubmitClicked;

            viewModel.IsLoading.ValueChanged += OnLoadingChanged;
            viewModel.ErrorMessage.ValueChanged += OnErrorChanged;
            viewModel.AllStatusLoaded += OnAllStatusLoadedHandler;
        }

        private void UnbindEvents()
        {
            accountInput.UnregisterValueChangedCallback(OnAccountChanged);
            passwordInput.UnregisterValueChangedCallback(OnPasswordChanged);
            submitButton.clicked -= OnSubmitClicked;

            viewModel.IsLoading.ValueChanged -= OnLoadingChanged;
            viewModel.ErrorMessage.ValueChanged -= OnErrorChanged;
            viewModel.AllStatusLoaded -= OnAllStatusLoadedHandler;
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
#if UNITY_EDITOR
            if (string.IsNullOrEmpty(accountInput.value))
            {
                (string cachedAccount, string cachedPassword) = DevLoginCache.Load();
                if (!string.IsNullOrEmpty(cachedAccount))
                {
                    accountInput.SetValueWithoutNotify(cachedAccount);
                    passwordInput.SetValueWithoutNotify(cachedPassword);
                    viewModel.Account.Value = cachedAccount;
                    viewModel.Password.Value = cachedPassword;
                }
            }

            if (!string.IsNullOrEmpty(viewModel.Account.Value))
            {
                DevLoginCache.Save(viewModel.Account.Value, viewModel.Password.Value);
            }
#endif
            await viewModel.LoginAsync();
        }

        private void OnLoadingChanged(bool isLoading)
        {
            submitButton.SetEnabled(!isLoading);
            submitButton.EnableInClassList(
                "login__submit-button--loading", isLoading);
        }

        private void OnErrorChanged(string error)
        {
            errorLabel.text = error ?? "";
            errorLabel.EnableInClassList(
                "hidden", string.IsNullOrEmpty(error));
        }

        private void OnAllStatusLoadedHandler()
        {
            // Scene transition handled by LoginViewModel via IGameSceneService.
        }

#if UNITY_EDITOR
        public void DevLoginForCliTest(string account, string password)
        {
            accountInput.value = account;
            passwordInput.value = password;
            OnSubmitClicked();
        }
#endif
    }
}
