using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Core.Base;
using FS1.Core.Navigation;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network;
using FS1.Backend;
using UnityEngine;
using FS1.Backend.Dto;

namespace FS1.ViewModels.Login
{
    public sealed class LoginViewModel : ViewModelBase
    {
        // PlayerPrefs key for the build mode the user last successfully logged in
        // with. LoginView.Start reads this back to pre-select the switcher, so the
        // key is owned here as the single source of truth for both the write site
        // (this ViewModel) and the read site (the View) to prevent drift.
        public const string LastLoginModeKey = "LastLoginMode";

        private readonly IAuthBackend authBackend;
        private readonly IGameSceneService gameScene;
        private readonly IAuthCredentialStore credentialStore;
        private readonly IPostLoginGameStateLoader stateLoader;
        private readonly SessionRecoveryManager sessionRecovery;
        private readonly IBuildModeService buildModeService;

        // Prologue gating (the single branch point in the login flow): the login
        // packet flag decides whether the cutscene overlay plays before Homestead;
        // the backend port records completion (fire-and-forget, idempotent).
        private readonly IAccountStore accountStore;
        private readonly FS1.Core.UI.IPrologueOverlay prologueOverlay;
        private readonly IPrologueBackend prologueBackend;

        public ReactiveProperty<string> Account { get; } = new("");
        public ReactiveProperty<string> Password { get; } = new("");
        public ReactiveProperty<bool> IsLoading { get; } = new(false);
        public ReactiveProperty<string> ErrorMessage { get; } = new("");
        public event Action LoginSucceeded;
        public event Action AllStatusLoaded;

        // TODO: 개발 서버 셋팅 후 제거
        public event Action<string> ToastRequested;
        private const string NoServerMessage = "서버에 접속할 수 없습니다. Steam build 를 선택하여 이용해주세요";

        public LoginViewModel(
            IAuthBackend authBackend,
            IGameSceneService gameScene,
            IAuthCredentialStore credentialStore,
            IPostLoginGameStateLoader stateLoader,
            SessionRecoveryManager sessionRecovery,
            IBuildModeService buildModeService,
            IAccountStore accountStore,
            FS1.Core.UI.IPrologueOverlay prologueOverlay,
            IPrologueBackend prologueBackend)
        {
            this.authBackend = authBackend;
            this.gameScene = gameScene;
            this.credentialStore = credentialStore;
            this.stateLoader = stateLoader;
            this.sessionRecovery = sessionRecovery;
            this.buildModeService = buildModeService;
            this.accountStore = accountStore;
            this.prologueOverlay = prologueOverlay;
            this.prologueBackend = prologueBackend;
        }

        // mode is the BuildMode the caller has selected (Dev, Release, or Steam).
        // For Dev/Release the account and password fields are validated first;
        // Steam mode bypasses that check because it uses SteamAuthRequest (no
        // credentials). Writing the mode before the backend call ensures
        // IReadOnlyBuildModeState.Current is set before AuthBackendResolverForDev and
        // SessionRecoveryManager read it. The ct parameter is threaded into
        // AuthenticateAsync (and the prologue playback) so callers can cancel
        // mid-flight; the scene-load coordinator deliberately owns its own token.
        public async UniTask LoginAsync(BuildMode mode, CancellationToken ct = default)
        {
            if (IsLoading.Value)
            {
                return;
            }

            // Credential validation only applies to Dev/Release modes. Steam
            // mode authenticates through LocalAuthBackend which reads the active
            // save context — no username/password required.
            if (mode != BuildMode.Steam)
            {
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
            }

            ErrorMessage.Value = "";
            IsLoading.Value = true;

            // True from prologue-playback success until its post-reveal fade-out is
            // dispatched. Hoisted to method scope so the OUTER catch can tear the
            // overlay down if LoadHomesteadAsync throws AFTER the prologue played —
            // otherwise its retained full-screen black frame (sortingOrder above the
            // login UI) would trap the user behind an invisible error screen.
            bool prologuePlayed = false;

            // Write the mode to BuildModeState so that AuthBackendResolverForDev and
            // SessionRecoveryManager.RunRecoveryAsync read the correct mode when
            // they are invoked during this login flow.
            buildModeService.Apply(mode);

            // SessionRecoveryManager 의 external-login 가드 — try/finally 로 wrap.
            // login 흐름 await 중 OnSessionExpired (e.g. 동시 ping 의 stale 401) 가
            // 도착해도 SessionRecoveryManager 가 parallel recovery 스폰 안 함. 사용자
            // 화면이 두 번 전이되는 race 방지.
            sessionRecovery.BeginExternalLogin();
            try
            {
                // 부팅(최초 로그인) 시 gateway URL 해석 — EnableGateway=true 면 ReqStatus
                // 로 동적 lobbyd / pushd URL 을 먼저 받아 NetworkConfig 에 적용한 뒤 로그인
                // 한다. 이게 없으면 gatewayd 는 세션 만료(recovery) 시에만 호출돼, 첫
                // 접속은 EnableGateway 설정과 무관하게 늘 hardcoded ServerAddress 로
                // lobbyd 에 직접 붙었다. buildModeService.Apply(mode) 직후라 Steam 모드는
                // 메서드 내부에서 skip 된다. gatewayd 장애 시엔 hardcoded URL 로
                // fallback 하므로(에러/거부는 즉시, 무응답 hang 은 StatusClient 의
                // 타임아웃이 끊어서) 이 호출이 로그인을 무한정 막지 않는다.
                await sessionRecovery.ResolveGatewayUrlsIfEnabledAsync();

                // Build the request based on the current mode. SteamAuthRequest
                // carries no credentials (the active save context is set by the
                // caller before LoginAsync is invoked). DevAuthRequest carries the
                // account/password already validated above.
                IAuthRequest request = mode == BuildMode.Steam
                    ? (IAuthRequest)new SteamAuthRequest()
                    : new DevAuthRequest(Account.Value?.Trim(), Password.Value);

                var result = await authBackend.AuthenticateAsync(request, ct);

                if (result.IsSuccess)
                {
                    Debug.Log($"[LoginViewModel] Login success: {result.Data.Nickname}");

                    // Remember the method that just succeeded so the next launch
                    // defaults the build switcher to it (LoginView.Start reads it
                    // back). Stored as the enum name, not the UI label, so it round
                    // trips through Enum.TryParse. Persisted in every build — kept
                    // OUTSIDE the dev-only #if below so Release/Steam logins are
                    // remembered too. Save() mirrors the DeviceUuid precedent in
                    // LobbyClient.
                    PlayerPrefs.SetString(LastLoginModeKey, mode.ToString());
                    PlayerPrefs.Save();

                    // Persist credentials only for Dev/Release modes so
                    // SessionRecoveryManager can auto-re-login on session expiry.
                    // Steam mode has no session-expiry concept; skipping prevents
                    // stale dev credentials from surviving into a Steam session.
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    if (mode != BuildMode.Steam)
                    {
                        credentialStore.SaveDevCredential(
                            Account.Value?.Trim(), Password.Value);
                    }
#endif
                    LoginSucceeded?.Invoke();

                    await stateLoader.LoadAllAsync();

                    // IsLoading is intentionally NOT set false here. The spinner must stay
                    // up through the gated transition (AC2) — clearing it before the await
                    // was the Steam login-UI flicker root cause and is wrong for Dev too.
                    // On success LoadHomesteadAsync unloads LoginScene, so IsLoading is moot;
                    // on timeout/throw the catch+finally below resets it, swapping the
                    // spinner for the error/retry surface (AC6).
                    AllStatusLoaded?.Invoke();

                    // ── Prologue gating — the SINGLE branch point (identical in
                    // go-server and Steam localbackend modes; the flag arrives in the Login
                    // packet either way). Flag 0 ⇒ the overlay plays the full
                    // cutscene over the still-loaded LoginScene and returns with its
                    // final black frame retained; BOTH branches then run the same
                    // unmodified LoadHomesteadAsync below (the black frame doubles
                    // as an extra cover over the load). Failure containment: any
                    // prologue exception is logged + the overlay torn down, and the
                    // flow falls through to the same Homestead load — a broken
                    // cutscene must never block game entry (the flag stays 0, so it
                    // replays next login).
                    if (!accountStore.IsPrologueSeen)
                    {
                        try
                        {
                            Debug.Log("[LoginViewModel] prologue not seen — playing cutscene");
                            await prologueOverlay.PlayAsync(ct);
                            prologuePlayed = true;

                            // Completion is FIRE-AND-FORGET (idempotent on the
                            // server / local impl): never block or await before the
                            // scene load; a lost call just replays the prologue next
                            // login — designed at-least-once behavior, not a bug.
                            CompletePrologueAsync().Forget();
                        }
                        catch (Exception prologueEx)
                        {
                            Debug.LogException(prologueEx);
                            prologueOverlay.HideImmediate();
                        }
                    }

                    // Gated login→Homestead transition: keeps LoginScene visible (spinner up)
                    // until every async homestead visual is loaded and placed, then reveals
                    // pop-in-free. No ct — the coordinator owns its own per-attempt token
                    // (CLIENT_RULE §3: the ViewModel does not mutate gameplay state; the
                    // coordinator owns the "SceneLoading" blocker). A timeout/load-throw
                    // propagates to the catch below.
                    await gameScene.LoadHomesteadAsync();

                    // The reveal is complete (HUD already created beneath the overlay's
                    // retained black frame) — fade the cover out and tear it down.
                    // Fire-and-forget: the fade is cosmetic and must not extend the
                    // login flow's failure surface.
                    if (prologuePlayed)
                    {
                        prologueOverlay.FadeOutAndHideAsync().Forget();
                        // The fade-out path owns teardown from here; the catch below
                        // must not double-teardown a successfully handed-off overlay.
                        prologuePlayed = false;
                    }
                }
                else
                {
                    if (result.ErrorData != null)
                    {
                        ErrorMessage.Value = $"Login failed: {result.ErrorData.Info.Code}";
                    }
                    else
                    {
                        ErrorMessage.Value = "Network error. Please try again.";
                    }

                    if (mode == BuildMode.Dev)
                    {
                        // TODO: 개발 서버 셋팅 후 제거
                        ToastRequested?.Invoke(NoServerMessage);
                    }
                }
            }
            catch (Exception e)
            {
                // AuthenticateAsync or LoadAllAsync can throw (transport failure,
                // backend exception, cancellation). Without a catch the spinner would
                // stay up forever — IsLoading is reset in finally below, but we also
                // surface the failure to the user and log the full exception so the
                // cause is diagnosable. The success path's scene transition has not
                // run when we land here, so the user remains on the login screen.
                Debug.LogException(e);
                ErrorMessage.Value = "Login error. Please try again.";

                if (mode == BuildMode.Dev)
                {
                    // TODO: 개발 서버 셋팅 후 제거
                    ToastRequested?.Invoke(NoServerMessage);
                }

                // Stuck-overlay containment (review fix): if the prologue played but
                // LoadHomesteadAsync threw before the post-reveal fade-out dispatched,
                // the overlay still holds its full-screen black frame ABOVE the login
                // error UI — tear it down so the user can see and retry.
                if (prologuePlayed)
                {
                    prologueOverlay.HideImmediate();
                }
            }
            finally
            {
                // EndExternalLogin and the IsLoading reset MUST always run, even on
                // exception, so SessionRecoveryManager doesn't stay in a half-state
                // and the UI never gets stuck in the loading spinner. On the success
                // path the scene has already transitioned, making this reset a
                // harmless no-op; on failure/exception it clears the spinner.
                IsLoading.Value = false;
                sessionRecovery.EndExternalLogin();
            }
        }

        // Fire-and-forget prologue completion: log-warn on every failure path (the
        // overlay already played; a lost/failed call only means a replay next login,
        // which is the designed behavior — never surface it as a login error).
        private async UniTaskVoid CompletePrologueAsync()
        {
            try
            {
                var result = await prologueBackend.CompleteAsync();
                if (!result.IsSuccess)
                {
                    Debug.LogWarning(
                        "[LoginViewModel] prologueCompleted rejected " +
                        $"(code={result.ErrorData?.Info?.Code}) — prologue will replay next login.");
                }
                else
                {
                    Debug.Log("[LoginViewModel] prologue completion recorded");
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning(
                    $"[LoginViewModel] prologueCompleted failed ({e.Message}) — " +
                    "prologue will replay next login.");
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
