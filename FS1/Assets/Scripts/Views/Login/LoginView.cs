using System;
using System.Threading;
using UnityEngine;
using Cysharp.Threading.Tasks;
using UnityEngine.UIElements;
using VContainer;
using FS1.Core.Assets;
using FS1.Factories;
using FS1.ViewModels.Login;

namespace FS1.Views.Login
{
    /// <summary>
    /// Login screen controller for the variant-build layout. Manages three
    /// login modes (Dev / Release / Steam) via a build-switcher radio panel,
    /// and connects the dev-form inputs to <see cref="LoginViewModel"/>.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class LoginView : MonoBehaviour
    {
        private enum BuildMode { Dev, Release, Steam }

        private LoginViewModel viewModel;
        private IAssetLoader assetLoader;
        private PopupFactory<LoadGamePopupView> loadGamePopupFactory;

        [Inject]
        public void Construct(
            LoginViewModel viewModel,
            IAssetLoader assetLoader,
            PopupFactory<LoadGamePopupView> loadGamePopupFactory)
        {
            this.viewModel = viewModel;
            this.assetLoader = assetLoader;
            this.loadGamePopupFactory = loadGamePopupFactory;
        }

        private VisualElement root;

        // Background
        private VisualElement backgroundElement;
        private VisualElement vignetteElement;
        private Texture2D vignetteTexture;

        // Dev form
        private VisualElement devFormElement;
        private TextField devIdInput;
        private TextField devPwInput;
        private Button devSubmitButton;

        // Mobile buttons
        private VisualElement releaseButtonsElement;
        private VisualElement googleIconElement;
        private VisualElement appleIconElement;
        private VisualElement guestIconElement;

        // Card + Build switcher
        private VisualElement cardElement;
        private VisualElement buildSwitcherElement;
        private Button buildOptDev;
        private Button buildOptRelease;
        private Button buildOptSteam;

        // Steam screen
        private VisualElement steamScreenElement;
        private Button steamBtnContinue;
        private Button steamBtnNew;
        private Button steamBtnLoad;
        private Button steamBtnSettings;
        private Button steamBtnQuit;

        // Touch to Start
        private VisualElement touchToStartElement;
        private VisualElement touchToStartImg;
        private bool isTouchToStartVisible;
        private float breathTimer;
        private const float BreathCycleDuration = 2.0f;
        private const float BreathMinOpacity = 0.3f;
        private const float BreathMaxOpacity = 1.0f;

        // Loading indicator
        private VisualElement loadingElement;
        private VisualElement loadingCompass;
        private bool isLoadingVisible;
        private float compassAngle;
        private const float CompassDegreesPerSecond = 120f;

        // Error
        private Label errorLabel;

        private BuildMode currentMode = BuildMode.Dev;

        [SerializeField]
        private Texture2D backgroundImage;

        private const string BackgroundAddress = "title-bg-7";

        private async UniTaskVoid Start()
        {
            if (viewModel == null)
            {
                Debug.LogError(
                    "[LoginView] LoginViewModel not injected. " +
                    "Ensure LoginLifetimeScope exists in LoginScene with " +
                    "parentReference.TypeName = " +
                    "\"FS1.Core.DI.ProjectLifetimeScope\".");
                return;
            }

            root = GetComponent<UIDocument>().rootVisualElement;
            QueryElements();
            SetupPlaceholders();
            BindEvents();
            ApplyBuildMode(BuildMode.Dev);

            CancellationToken ct = this.GetCancellationTokenOnDestroy();
            try
            {
                await SetupBackgroundAsync(ct);
                await SetupMobileButtonIconsAsync(ct);
                await SetupLoadingImagesAsync(ct);
                await LoadIconAsync(touchToStartImg, "touch-to-start", ct);
                SetupVignette();
            }
            catch (OperationCanceledException)
            {
            }
        }

        private void OnDestroy()
        {
            if (devIdInput != null)
            {
                UnbindEvents();
            }

            viewModel?.Dispose();
            if (vignetteTexture != null)
            {
                Destroy(vignetteTexture);
            }
        }

        private void QueryElements()
        {
            backgroundElement = root.Q<VisualElement>("login__background");
            vignetteElement = root.Q<VisualElement>(className: "login__background-vignette");

            devFormElement = root.Q<VisualElement>("login__dev-form");
            devIdInput = root.Q<TextField>("login__dev-id");
            devPwInput = root.Q<TextField>("login__dev-pw");
            devSubmitButton = root.Q<Button>("login__dev-submit");

            releaseButtonsElement = root.Q<VisualElement>("login__release-buttons");
            googleIconElement = root.Q<VisualElement>("login__google-icon");
            appleIconElement = root.Q<VisualElement>("login__apple-icon");
            guestIconElement = root.Q<VisualElement>("login__guest-icon");

#if UNITY_ANDROID
            var appleButton = root.Q<Button>("login__apple-button");
            if (appleButton != null)
            {
                appleButton.style.display = DisplayStyle.None;
            }
#endif

            cardElement = root.Q<VisualElement>("login__card");
            buildSwitcherElement = root.Q<VisualElement>("login__build-switcher");
            buildOptDev = root.Q<Button>("login__build-opt-dev");
            buildOptRelease = root.Q<Button>("login__build-opt-release");
            buildOptSteam = root.Q<Button>("login__build-opt-steam");

            errorLabel = root.Q<Label>("login__error-label");

            touchToStartElement = root.Q<VisualElement>("login__touch-to-start");
            touchToStartImg = root.Q<VisualElement>("login__touch-to-start-img");

            loadingElement = root.Q<VisualElement>("login__loading");
            loadingCompass = root.Q<VisualElement>("login__loading-compass");

            steamScreenElement = root.Q<VisualElement>("login__steam-screen");
            steamBtnContinue = root.Q<Button>("login__steam-btn-continue");
            steamBtnNew = root.Q<Button>("login__steam-btn-new");
            steamBtnLoad = root.Q<Button>("login__steam-btn-load");
            steamBtnSettings = root.Q<Button>("login__steam-btn-settings");
            steamBtnQuit = root.Q<Button>("login__steam-btn-quit");

            // Continue starts hidden — it should only appear once LocalBackend
            // confirms at least one save row exists for the active Steam user.
            // SetSteamContinueVisible(true) is the toggle point. Done in C# (not
            // USS) because the same .login__steam-btn class is shared with the
            // always-visible buttons; a modifier class would be redundant.
            if (steamBtnContinue != null)
            {
                steamBtnContinue.style.display = DisplayStyle.None;
            }
        }

        private async UniTask SetupBackgroundAsync(CancellationToken ct)
        {
            if (backgroundImage == null)
            {
                backgroundImage =
                    await assetLoader.LoadCachedAsync<Texture2D>(
                        BackgroundAddress, ct);
            }

            if (backgroundImage != null && backgroundElement != null)
            {
                backgroundElement.style.backgroundImage =
                    new StyleBackground(backgroundImage);
            }
        }

        private async UniTask SetupMobileButtonIconsAsync(CancellationToken ct)
        {
            await LoadIconAsync(googleIconElement, "google-icon", ct);
            await LoadIconAsync(appleIconElement, "apple-icon", ct);
            await LoadIconAsync(guestIconElement, "guest-icon", ct);
        }

        private async UniTask LoadIconAsync(
            VisualElement element, string address, CancellationToken ct)
        {
            if (element == null)
            {
                return;
            }

            var texture =
                await assetLoader.LoadCachedAsync<Texture2D>(address, ct);
            if (texture != null)
            {
                element.style.backgroundImage =
                    new StyleBackground(texture);
            }
        }

        private async UniTask SetupLoadingImagesAsync(CancellationToken ct)
        {
            var divider = root.Q<VisualElement>("login__loading-divider");
            await LoadIconAsync(divider, "loading-divider", ct);
            await LoadIconAsync(loadingCompass, "loading-compass", ct);
        }

        private void Update()
        {
            if (isLoadingVisible && loadingCompass != null)
            {
                compassAngle += CompassDegreesPerSecond * Time.deltaTime;
                if (compassAngle >= 360f)
                {
                    compassAngle -= 360f;
                }

                loadingCompass.style.rotate =
                    new StyleRotate(new Rotate(compassAngle));
            }

            if (isTouchToStartVisible && touchToStartImg != null)
            {
                breathTimer += Time.deltaTime;
                float t = (Mathf.Sin(breathTimer * Mathf.PI * 2f
                    / BreathCycleDuration) + 1f) * 0.5f;
                float opacity = Mathf.Lerp(
                    BreathMinOpacity, BreathMaxOpacity, t);
                touchToStartImg.style.opacity = opacity;
            }
        }

        /// <summary>
        /// Shows or hides the "Touch to Start" overlay. Reusable for any
        /// login context where the user taps to begin (Steam auto-login,
        /// mobile with stored credentials, etc.). Touch event handling is
        /// wired separately per login method.
        /// </summary>
        public void SetTouchToStartVisible(bool visible)
        {
            isTouchToStartVisible = visible;
            breathTimer = 0f;

            touchToStartElement.style.display =
                visible ? DisplayStyle.Flex : DisplayStyle.None;

            if (visible)
            {
                touchToStartImg.style.opacity = BreathMaxOpacity;
            }
        }

        /// <summary>
        /// Shows or hides the Continue button at the top of the Steam menu.
        /// Per spec the button must only appear when the active Steam user
        /// has at least one save row. The LocalBackend save layer is the
        /// authoritative source; it calls this method after listing saves
        /// for the resolved steam_id. No-op when the Steam screen is not
        /// the active build mode — the button is inside the Steam overlay,
        /// so its computed visibility is irrelevant outside Steam mode.
        /// </summary>
        public void SetSteamContinueVisible(bool visible)
        {
            if (steamBtnContinue == null)
            {
                return;
            }

            steamBtnContinue.style.display =
                visible ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>
        /// Shows or hides the loading indicator. Reusable for any async
        /// operation in the login scene (login, status load, patch download).
        /// When visible, the card (dev form / release buttons) and build
        /// switcher are hidden.
        /// </summary>
        public void SetLoadingIndicatorVisible(bool visible)
        {
            isLoadingVisible = visible;

            loadingElement.style.display =
                visible ? DisplayStyle.Flex : DisplayStyle.None;

            if (visible)
            {
                compassAngle = 0f;
                cardElement.style.display = DisplayStyle.None;
                buildSwitcherElement.style.display = DisplayStyle.None;
                SetTouchToStartVisible(false);
            }
            else
            {
                cardElement.style.display = DisplayStyle.Flex;
                buildSwitcherElement.style.display = DisplayStyle.Flex;
                ApplyBuildMode(currentMode);
            }
        }

        /// <summary>
        /// Creates a vertical gradient texture darker at top and bottom edges
        /// to approximate the reference's radial vignette overlay. USS cannot
        /// produce radial-gradient, so this painted texture is the closest
        /// match within UI Toolkit constraints.
        /// </summary>
        private void SetupVignette()
        {
            if (vignetteElement == null)
            {
                return;
            }

            int width = 1;
            int height = 128;
            vignetteTexture = new Texture2D(
                width, height, TextureFormat.RGBA32, false);
            vignetteTexture.wrapMode = TextureWrapMode.Clamp;

            var pixels = new Color[height];
            for (int y = 0; y < height; y++)
            {
                // 0 = bottom, 1 = top (texture coordinates)
                float t = (float)y / (height - 1);

                // Darker at top (0.45 alpha) and bottom (0.35 alpha),
                // lightest around 38% from bottom (the reference's radial
                // center) where the title text sits.
                float center = 0.38f;
                float dist = Mathf.Abs(t - center);
                float alpha = Mathf.Lerp(0.0f, 0.50f, dist * 1.6f);
                alpha = Mathf.Clamp01(alpha);

                pixels[y] = new Color(0f, 0f, 0f, alpha);
            }

            vignetteTexture.SetPixels(pixels);
            vignetteTexture.Apply();

            vignetteElement.style.backgroundImage =
                new StyleBackground(vignetteTexture);
            vignetteElement.style.backgroundColor =
                new StyleColor(StyleKeyword.None);
        }

        private void SetupPlaceholders()
        {
            if (devIdInput != null)
            {
                devIdInput.textEdition.placeholder = "id";
                RegisterPlaceholderFocusToggle(devIdInput, "id");
            }

            if (devPwInput != null)
            {
                devPwInput.textEdition.placeholder = "password";
                RegisterPlaceholderFocusToggle(devPwInput, "password");
            }
        }

        /// <summary>
        /// Hides placeholder text on focus so the caret is clearly visible,
        /// and restores it on blur if the field is still empty.
        /// </summary>
        private static void RegisterPlaceholderFocusToggle(
            TextField field, string placeholder)
        {
            field.RegisterCallback<FocusInEvent>(_ =>
            {
                field.textEdition.placeholder = "";
            });
            field.RegisterCallback<FocusOutEvent>(_ =>
            {
                if (string.IsNullOrEmpty(field.value))
                {
                    field.textEdition.placeholder = placeholder;
                }
            });
        }

        private void BindEvents()
        {
            devIdInput.RegisterValueChangedCallback(OnIdChanged);
            devPwInput.RegisterValueChangedCallback(OnPwChanged);
            devSubmitButton.clicked += OnDevSubmitClicked;

            buildOptDev.clicked += OnBuildDevClicked;
            buildOptRelease.clicked += OnBuildReleaseClicked;
            buildOptSteam.clicked += OnBuildSteamClicked;

            steamBtnContinue.clicked += OnSteamContinueClickedPlaceholder;
            steamBtnNew.clicked += OnSteamNewClickedPlaceholder;
            steamBtnLoad.clicked += OnSteamLoadClicked;
            steamBtnSettings.clicked += OnSteamSettingsClickedPlaceholder;
            steamBtnQuit.clicked += OnSteamQuitClicked;

            viewModel.IsLoading.ValueChanged += OnLoadingChanged;
            viewModel.ErrorMessage.ValueChanged += OnErrorChanged;
            viewModel.AllStatusLoaded += OnAllStatusLoadedHandler;
        }

        private void UnbindEvents()
        {
            devIdInput.UnregisterValueChangedCallback(OnIdChanged);
            devPwInput.UnregisterValueChangedCallback(OnPwChanged);
            devSubmitButton.clicked -= OnDevSubmitClicked;

            buildOptDev.clicked -= OnBuildDevClicked;
            buildOptRelease.clicked -= OnBuildReleaseClicked;
            buildOptSteam.clicked -= OnBuildSteamClicked;

            steamBtnContinue.clicked -= OnSteamContinueClickedPlaceholder;
            steamBtnNew.clicked -= OnSteamNewClickedPlaceholder;
            steamBtnLoad.clicked -= OnSteamLoadClicked;
            steamBtnSettings.clicked -= OnSteamSettingsClickedPlaceholder;
            steamBtnQuit.clicked -= OnSteamQuitClicked;

            viewModel.IsLoading.ValueChanged -= OnLoadingChanged;
            viewModel.ErrorMessage.ValueChanged -= OnErrorChanged;
            viewModel.AllStatusLoaded -= OnAllStatusLoadedHandler;
        }

        // ── Input handlers ──

        private void OnIdChanged(ChangeEvent<string> evt)
        {
            viewModel.Account.Value = evt.newValue;
        }

        private void OnPwChanged(ChangeEvent<string> evt)
        {
            viewModel.Password.Value = evt.newValue;
        }

        private async void OnDevSubmitClicked()
        {
#if UNITY_EDITOR
            if (string.IsNullOrEmpty(devIdInput.value))
            {
                (string cachedAccount, string cachedPassword) =
                    DevLoginCache.Load();
                if (!string.IsNullOrEmpty(cachedAccount))
                {
                    devIdInput.SetValueWithoutNotify(cachedAccount);
                    devPwInput.SetValueWithoutNotify(cachedPassword);
                    viewModel.Account.Value = cachedAccount;
                    viewModel.Password.Value = cachedPassword;
                }
            }

            if (!string.IsNullOrEmpty(viewModel.Account.Value))
            {
                DevLoginCache.Save(
                    viewModel.Account.Value, viewModel.Password.Value);
            }
#endif
            await viewModel.LoginAsync();
        }

        // ── Build mode switching ──

        private void OnBuildDevClicked()
        {
            viewModel.ErrorMessage.Value = "";
            ApplyBuildMode(BuildMode.Dev);
        }

        private void OnBuildReleaseClicked()
        {
            viewModel.ErrorMessage.Value = "";
            ApplyBuildMode(BuildMode.Release);
        }

        private void OnBuildSteamClicked()
        {
            viewModel.ErrorMessage.Value = "";
            ApplyBuildMode(BuildMode.Steam);
        }

        /// <summary>
        /// Switches the visible card content and active radio indicator based
        /// on the selected build mode. Steam mode used to show the
        /// touch-to-start image overlay; it now shows the login__steam-screen
        /// overlay (EA ribbon + sm-btn menu + Discord pill + version tag).
        /// The touch-to-start element is preserved in the DOM so future call
        /// sites can still use SetTouchToStartVisible(true) on demand.
        /// </summary>
        private void ApplyBuildMode(BuildMode mode)
        {
            currentMode = mode;

            bool showDev = mode == BuildMode.Dev;
            bool showRelease = mode == BuildMode.Release;
            bool showSteam = mode == BuildMode.Steam;

            devFormElement.style.display =
                showDev ? DisplayStyle.Flex : DisplayStyle.None;
            releaseButtonsElement.style.display =
                showRelease ? DisplayStyle.Flex : DisplayStyle.None;
            steamScreenElement.style.display =
                showSteam ? DisplayStyle.Flex : DisplayStyle.None;

            // Steam mode no longer drives the touch-to-start overlay.
            // The overlay remains an opt-in API for future auto-login flows.
            SetTouchToStartVisible(false);

            SetBuildOptActive(buildOptDev, mode == BuildMode.Dev);
            SetBuildOptActive(buildOptRelease, mode == BuildMode.Release);
            SetBuildOptActive(buildOptSteam, mode == BuildMode.Steam);
        }

        private static void SetBuildOptActive(Button opt, bool active)
        {
            opt.EnableInClassList("login__build-opt--active", active);
        }

        // ── ViewModel callbacks ──

        private void OnLoadingChanged(bool isLoading)
        {
            devSubmitButton.SetEnabled(!isLoading);
            devSubmitButton.EnableInClassList(
                "login__dev-submit--loading", isLoading);
            SetLoadingIndicatorVisible(isLoading);
        }

        private void OnErrorChanged(string error)
        {
            errorLabel.text = error ?? "";
        }

        private void OnAllStatusLoadedHandler()
        {
            // Scene transition handled by LoginViewModel via IGameSceneService.
        }

        // ── Steam screen handlers ──

        private void OnSteamLoadClicked()
        {
            loadGamePopupFactory.Open();
        }

        private void OnSteamQuitClicked()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void OnSteamContinueClickedPlaceholder()
        {
            // Placeholder per spec — Continue is intended to load the save
            // with the most recent last_played_at via LocalBackend.SaveBackend
            // once that layer exists. The button is hidden by default and only
            // becomes visible through SetSteamContinueVisible(true), so this
            // handler should never fire until the LocalBackend hookup arrives.
            Debug.Log("[LoginView] Continue button — placeholder, not implemented.");
        }

        private void OnSteamNewClickedPlaceholder()
        {
            // Placeholder per spec — no New Game flow exists yet. Logging
            // keeps QA aware that the click registered without side effects.
            Debug.Log("[LoginView] New Game button — placeholder, not implemented.");
        }

        private void OnSteamSettingsClickedPlaceholder()
        {
            // Placeholder per spec — Settings screen does not exist yet.
            Debug.Log("[LoginView] Settings button — placeholder, not implemented.");
        }

#if UNITY_EDITOR
        public void DevLoginForCliTest(string account, string password)
        {
            devIdInput.value = account;
            devPwInput.value = password;
            OnDevSubmitClicked();
        }
#endif
    }
}
