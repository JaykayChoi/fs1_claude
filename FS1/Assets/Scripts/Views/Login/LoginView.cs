using System;
using System.Threading;
using UnityEngine;
using Cysharp.Threading.Tasks;
using UnityEngine.UIElements;
using UnityEngine.Localization.Settings;
using VContainer;
using FS1.Core.Assets;
using FS1.Core.Toast;
using FS1.Core.UI;
using FS1.Models;
using FS1.Models.Application;
using FS1.ViewModels.Login;

namespace FS1.Views.Login
{
    /// <summary>
    /// Login screen controller for the variant-build layout. Manages three
    /// login modes (Dev / Release / Steam) via a build-switcher radio panel,
    /// and connects the dev-form inputs to <see cref="LoginViewModel"/>.
    /// </summary>
    /// <remarks>
    /// Implemented as a C# partial class split across two files:
    /// <list type="bullet">
    /// <item><description><c>LoginView.cs</c> (this file) — always compiled; Dev/Release/common logic.</description></item>
    /// <item><description><c>LoginView.Steam.cs</c> — compiled only under <c>#if FS1_INCLUDE_LOCALBACKEND</c>;
    ///   Steam handler bodies + <see cref="Factories.SaveListPopupFactory"/> injection.</description></item>
    /// </list>
    /// The partial-method hooks (<c>ConstructSteamPartial</c>, <c>BindSteamHandlers</c>,
    /// <c>UnbindSteamHandlers</c>, <c>OnSteamModeEntered</c>) erase to nothing when the
    /// Steam partial is excluded, so the base file compiles standalone in Mobile builds.
    /// </remarks>
    [RequireComponent(typeof(UIDocument))]
    public sealed partial class LoginView : MonoBehaviour
    {
        // Always-present fields injected by the base Construct method.
        private LoginViewModel viewModel;
        private IAssetLoader assetLoader;
        private IBuildModeService buildModeService;

        [Inject]
        public void Construct(
            LoginViewModel viewModel,
            IAssetLoader assetLoader,
            IBuildModeService buildModeService)
        {
            this.viewModel = viewModel;
            this.assetLoader = assetLoader;
            this.buildModeService = buildModeService;
            // Invoke the Steam partial's post-construct hook so it can record
            // its own dependencies. Erases to nothing when Steam partial is
            // excluded (Mobile build).
            ConstructSteamPartial();
        }

        // Erasable partial-method hooks — no access modifier, void, no out params.
        // These erase to nothing when LoginView.Steam.cs is excluded.
        partial void ConstructSteamPartial();
        partial void BindSteamHandlers();
        partial void UnbindSteamHandlers();
        partial void OnSteamModeEntered();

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
        private Button googleButton;
        private Button appleButton;
        private Button guestButton;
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
        private VisualElement steamMenuElement;
        private Button steamBtnContinue;
        private Button steamBtnNew;
        private Button steamBtnLoad;
        private Button steamBtnSettings;
        private Button steamBtnQuit;

        // Bottom-right version cluster (login root, not the Steam overlay).
        // versionLabel shows in every mode; discordPill only in Release/Steam.
        private Label versionLabel;
        private VisualElement discordPill;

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

        // Error
        private Label errorLabel;

        private BuildMode currentMode = BuildMode.Dev;

        [SerializeField]
        private Texture2D backgroundImage;

        private const string BackgroundAddress = "title-bg-7";

        // Placeholder build version shown in Release/Steam. No real version
        // source exists yet (see UXML comment); kept here so ApplyBuildMode can
        // restore it after Dev mode overwrites the label with the dev-day text.
        private const string PlaceholderVersionText = "v0.42.7 · build 21847";

        // Localization table + key for the Dev-mode version label. The entry is
        // "Dev Day {0}\n\nSince Mar 29, 2026"; {0} is the inclusive day count
        // since DevDayBaseline.
        private const string CommonUiTable = "CommonUI";
        private const string DevDaysKey = "Loc_Dev_Days";

        // Day 1 of development. The Dev-mode label counts inclusively from here
        // (baseline date = Day 1), so the argument is (today - baseline) + 1.
        private static readonly DateTime DevDayBaseline = new DateTime(2026, 3, 29);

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
            ApplyBuildMode(ResolveInitialBuildMode());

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

            // Do NOT dispose viewModel here — LoginViewModel is VContainer-managed (Lifetime.Scoped
            // in LoginLifetimeScope), so the container disposes it on scene-scope teardown
            // (CLIENT_RULE §10.12). A View-side Dispose would double-dispose it.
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
            googleButton = root.Q<Button>("login__google-button");
            appleButton = root.Q<Button>("login__apple-button");
            guestButton = root.Q<Button>("login__guest-button");
            googleIconElement = root.Q<VisualElement>("login__google-icon");
            appleIconElement = root.Q<VisualElement>("login__apple-icon");
            guestIconElement = root.Q<VisualElement>("login__guest-icon");

#if UNITY_ANDROID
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
            steamMenuElement = root.Q<VisualElement>("login__steam-menu");
            steamBtnContinue = root.Q<Button>("login__steam-btn-continue");
            steamBtnNew = root.Q<Button>("login__steam-btn-new");
            steamBtnLoad = root.Q<Button>("login__steam-btn-load");
            steamBtnSettings = root.Q<Button>("login__steam-btn-settings");
            steamBtnQuit = root.Q<Button>("login__steam-btn-quit");

            // Version cluster lives at the login root now (moved out of
            // login__steam-screen) so it is queryable in every build mode.
            versionLabel = root.Q<Label>("login__steam-version");
            discordPill = root.Q<VisualElement>("login__steam-discord");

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
                compassAngle = CompassSpinner.Advance(
                    compassAngle, loadingCompass, Time.deltaTime);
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
        /// Shows or hides the login loading state for the Steam menu flows
        /// (Continue / New Game / Load Selected). Hides the Steam menu button
        /// group and the build switcher and shows the shared loading indicator
        /// (the rotating compass + "Loading..." label) overlaying the login
        /// content; the inverse restores the menu so the user is not stranded on
        /// a spinner after a failure / cancel.
        ///
        /// Wired at click time (start of the Steam login flows) rather than only
        /// on <c>LoginViewModel.IsLoading</c>, because the slow cold-open
        /// (GetSteamId + ListSaves + LoadSave) runs BEFORE LoginAsync sets
        /// IsLoading — so toggling visibility only inside LoginAsync would show
        /// the spinner too late. On success the scene unloads, so no explicit
        /// hide is needed; on the error / cancel / !IsSuccess / SaveLimitReached
        /// paths the caller passes <c>false</c> to bring the menu back.
        ///
        /// Reuses the existing loading indicator — the user can later swap in a
        /// dedicated Steam loading image by replacing the compass/divider assets
        /// referenced by SetupLoadingImagesAsync.
        /// </summary>
        public void ShowLoginLoading(bool visible)
        {
            isLoadingVisible = visible;

            if (loadingElement != null)
            {
                loadingElement.style.display =
                    visible ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (visible)
            {
                compassAngle = 0f;

                // Hide the Steam menu (Continue / New Game / Load Game / Settings
                // / Quit) and the build switcher so the spinner is the only thing
                // on screen during the cold-open. The steam-screen container stays
                // visible so its background ribbon/discord chrome remains; only the
                // interactive menu group is hidden.
                if (steamMenuElement != null)
                {
                    steamMenuElement.style.display = DisplayStyle.None;
                }
                if (buildSwitcherElement != null)
                {
                    buildSwitcherElement.style.display = DisplayStyle.None;
                }
            }
            else
            {
                // Restore the menu + switcher on failure / cancel.
                if (steamMenuElement != null)
                {
                    steamMenuElement.style.display = DisplayStyle.Flex;
                }
                if (buildSwitcherElement != null)
                {
                    buildSwitcherElement.style.display = DisplayStyle.Flex;
                }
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

            googleButton.clicked += OnMobileButtonClicked;
            appleButton.clicked += OnMobileButtonClicked;
            guestButton.clicked += OnMobileButtonClicked;

            buildOptDev.clicked += OnBuildDevClicked;
            buildOptRelease.clicked += OnBuildReleaseClicked;
            buildOptSteam.clicked += OnBuildSteamClicked;

            // Settings and Quit are always-compiled Steam screen buttons that
            // do not depend on LocalBackend types.
            steamBtnSettings.clicked += OnSteamSettingsClickedPlaceholder;
            steamBtnQuit.clicked += OnSteamQuitClicked;

            // Steam-specific handlers (Continue, New, Load) are bound by the
            // Steam partial. Erases to nothing in Mobile builds.
            BindSteamHandlers();

            viewModel.IsLoading.ValueChanged += OnLoadingChanged;
            viewModel.ErrorMessage.ValueChanged += OnErrorChanged;
            viewModel.AllStatusLoaded += OnAllStatusLoadedHandler;
            viewModel.ToastRequested += OnToastRequested;
        }

        private void UnbindEvents()
        {
            devIdInput.UnregisterValueChangedCallback(OnIdChanged);
            devPwInput.UnregisterValueChangedCallback(OnPwChanged);
            devSubmitButton.clicked -= OnDevSubmitClicked;

            googleButton.clicked -= OnMobileButtonClicked;
            appleButton.clicked -= OnMobileButtonClicked;
            guestButton.clicked -= OnMobileButtonClicked;

            buildOptDev.clicked -= OnBuildDevClicked;
            buildOptRelease.clicked -= OnBuildReleaseClicked;
            buildOptSteam.clicked -= OnBuildSteamClicked;

            steamBtnSettings.clicked -= OnSteamSettingsClickedPlaceholder;
            steamBtnQuit.clicked -= OnSteamQuitClicked;

            // Steam-specific handler unbinding lives in the Steam partial.
            UnbindSteamHandlers();

            viewModel.IsLoading.ValueChanged -= OnLoadingChanged;
            viewModel.ErrorMessage.ValueChanged -= OnErrorChanged;
            viewModel.AllStatusLoaded -= OnAllStatusLoadedHandler;
            viewModel.ToastRequested -= OnToastRequested;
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
            // async void entry (Button.clicked is void); LoginAsync contains its own
            // IsLoading re-entry guard and catch-all, so no try/catch is needed here.
            // The destroy token follows the Steam shim convention so a mid-flight
            // destroy cancels the awaited auth call instead of leaking it.
            await viewModel.LoginAsync(BuildMode.Dev, this.GetCancellationTokenOnDestroy());
        }

        // ── Mobile button handlers ──

        private void OnMobileButtonClicked()
        {
            ToastMsg.Show("서버에 접속할 수 없습니다. Steam build 를 선택하여 이용해주세요");
        }

        private void OnToastRequested(string message)
        {
            ToastMsg.Show(message);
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

            // Notify BuildModeState so that IReadOnlyBuildModeState.Current is
            // kept in sync with what the switcher radio reflects. AuthBackendResolverForDev
            // reads this state to route AuthenticateAsync to the correct backend.
            buildModeService.Apply(mode);

            bool showDev = mode == BuildMode.Dev;
            bool showRelease = mode == BuildMode.Release;
            bool showSteam = mode == BuildMode.Steam;

            devFormElement.style.display =
                showDev ? DisplayStyle.Flex : DisplayStyle.None;
            releaseButtonsElement.style.display =
                showRelease ? DisplayStyle.Flex : DisplayStyle.None;
            steamScreenElement.style.display =
                showSteam ? DisplayStyle.Flex : DisplayStyle.None;

            // Bottom-right version cluster (lives at the login root, not the
            // Steam overlay). Dev shows the localized "Dev Day N" text and hides
            // the Discord pill; Release and Steam are identical — placeholder
            // build string + visible Discord pill. The dev-day string is
            // recomputed here from local time each time Dev mode is applied (no
            // midnight rollover refresh needed for the login scene).
            ApplyVersionCluster(showDev);

            // Steam mode no longer drives the touch-to-start overlay.
            // The overlay remains an opt-in API for future auto-login flows.
            SetTouchToStartVisible(false);

            SetBuildOptActive(buildOptDev, mode == BuildMode.Dev);
            SetBuildOptActive(buildOptRelease, mode == BuildMode.Release);
            SetBuildOptActive(buildOptSteam, mode == BuildMode.Steam);

            // When switching to Steam mode, trigger the Continue button
            // visibility check (lists saves to decide whether to show it).
            // Implemented in LoginView.Steam.cs; erases to nothing in Mobile.
            if (showSteam)
            {
                OnSteamModeEntered();
            }
        }

        /// <summary>
        /// Applies the bottom-right version cluster for the active build mode.
        /// In Dev, the version label shows the localized "Dev Day N" string
        /// (CommonUI/Loc_Dev_Days with the inclusive day count) and the Discord
        /// pill is hidden. In Release/Steam (<paramref name="showDev"/> false),
        /// the label shows the placeholder build string and the pill is shown.
        /// </summary>
        private void ApplyVersionCluster(bool showDev)
        {
            if (showDev)
            {
                // Inclusive count: baseline date is Day 1, so add 1.
                int devDay = (DateTime.Now.Date - DevDayBaseline).Days + 1;
                // Pass the day count via the IList<object> arguments overload so
                // it binds to the Smart-format {0} argument, not the Locale param
                // of the (table, entry, Locale, ...) overload.
                versionLabel.text = LocalizationSettings.StringDatabase
                    .GetLocalizedString(
                        CommonUiTable, DevDaysKey, new object[] { devDay });
            }
            else
            {
                versionLabel.text = PlaceholderVersionText;
            }

            discordPill.style.display =
                showDev ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private static void SetBuildOptActive(Button opt, bool active)
        {
            opt.EnableInClassList("login__build-opt--active", active);
        }

        /// <summary>
        /// Resolves which build mode to pre-select when the login scene opens:
        /// the one the user last successfully logged in with, persisted by
        /// <see cref="LoginViewModel"/> under
        /// <see cref="LoginViewModel.LastLoginModeKey"/>. Falls back to
        /// <see cref="BuildMode.Steam"/> when no value is stored (fresh install)
        /// or the stored string cannot be parsed — Steam is the localbackend mode, so
        /// a first launch works without a lobby server, in the editor and in
        /// every build flavor alike. All three switcher options are always
        /// present (none are runtime-gated), so any successfully parsed mode is
        /// always selectable — no availability check is needed.
        /// </summary>
        private static BuildMode ResolveInitialBuildMode()
        {
            string saved =
                PlayerPrefs.GetString(LoginViewModel.LastLoginModeKey, "");
            return Enum.TryParse(saved, out BuildMode mode)
                ? mode
                : BuildMode.Steam;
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

        // ── Steam screen handlers (always-compiled, no LocalBackend deps) ──

        private void OnSteamQuitClicked()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void OnSteamSettingsClickedPlaceholder()
        {
            // Settings screen does not exist yet. Log keeps QA aware the click
            // registered without side effects.
            Debug.Log("[LoginView] Settings button — not implemented yet.");
        }

        // ── Test helpers ───────────────────────────────────────────────────────

#if UNITY_EDITOR
        /// <summary>
        /// Drives the build-mode switcher without a UI click. Used by the
        /// orchestrator via <c>unity-cli exec</c> for smoke testing.
        /// Lives in the base file because <see cref="ApplyBuildMode"/> only
        /// depends on always-present fields.
        /// </summary>
        public void ApplyBuildModeForCliTest(BuildMode mode)
        {
            ApplyBuildMode(mode);
        }

        /// <summary>
        /// Drives the dev-login form without UI interaction.
        /// </summary>
        public void DevLoginForCliTest(string account, string password)
        {
            devIdInput.value = account;
            devPwInput.value = password;
            OnDevSubmitClicked();
        }
#endif
    }
}
