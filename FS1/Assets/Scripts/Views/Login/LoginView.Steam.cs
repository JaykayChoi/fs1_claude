#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Factories;
using FS1.Backend.Local;
using FS1.Models;
using FS1.Backend;
using UnityEngine;
using VContainer;
using FS1.Backend.Dto;
using FS1.Steam;

namespace FS1.Views.Login
{
    /// <summary>
    /// Steam-specific partial of <see cref="LoginView"/>. Compiled only under
    /// <c>#if FS1_INCLUDE_LOCALBACKEND</c>. Holds:
    /// <list type="bullet">
    /// <item><description>Steam service fields injected via <c>[Inject] ConstructSteam</c>.</description></item>
    /// <item><description>Continue / New / Load handler bodies.</description></item>
    /// <item><description>Continue-button visibility logic driven on Steam mode entry.</description></item>
    /// <item><description>Steam-related CLI test helpers.</description></item>
    /// </list>
    /// All code here references <c>ISaveBackend</c>, <c>ISteamIdProvider</c>, and
    /// <c>SaveListPopupFactory</c> — types that only exist when the define is ON.
    /// </summary>
    public sealed partial class LoginView
    {
        // ── Steam service fields ───────────────────────────────────────────────
        // Populated by ConstructSteam which VContainer discovers via the [Inject]
        // attribute. VContainer collects ALL [Inject]-tagged methods on a type
        // (not just one), so both Construct (base file) and ConstructSteam (this
        // file) are called when the container injects the view.

        private SaveListPopupFactory saveListPopupFactory;
        private ISaveBackend saveBackend;
        private ISteamIdProvider steamIdProvider;

        [Inject]
        public void ConstructSteam(
            SaveListPopupFactory saveListPopupFactory,
            ISaveBackend saveBackend,
            ISteamIdProvider steamIdProvider)
        {
            this.saveListPopupFactory = saveListPopupFactory;
            this.saveBackend = saveBackend;
            this.steamIdProvider = steamIdProvider;
        }

        // ── Partial-method implementations ────────────────────────────────────

        // Called from LoginView.Construct after the base deps are stored.
        // No body needed here — VContainer discovers ConstructSteam via its
        // own [Inject] reflection scan. The partial method is a compile-time
        // sentinel so the base file's call site stays valid when this partial
        // is excluded.
        partial void ConstructSteamPartial() { }

        // Wires Continue, New, and Load buttons into the event system.
        partial void BindSteamHandlers()
        {
            if (steamBtnContinue != null)
            {
                steamBtnContinue.clicked += OnSteamContinueClickedAsync;
            }
            if (steamBtnNew != null)
            {
                steamBtnNew.clicked += OnSteamNewClickedAsync;
            }
            if (steamBtnLoad != null)
            {
                steamBtnLoad.clicked += OnSteamLoadClicked;
            }
        }

        // Removes the button event bindings added in BindSteamHandlers.
        partial void UnbindSteamHandlers()
        {
            if (steamBtnContinue != null)
            {
                steamBtnContinue.clicked -= OnSteamContinueClickedAsync;
            }
            if (steamBtnNew != null)
            {
                steamBtnNew.clicked -= OnSteamNewClickedAsync;
            }
            if (steamBtnLoad != null)
            {
                steamBtnLoad.clicked -= OnSteamLoadClicked;
            }
        }

        // Called from ApplyBuildMode when Steam mode is selected. Schedules
        // the Continue button visibility refresh asynchronously so the UI
        // switch completes before any I/O runs.
        partial void OnSteamModeEntered()
        {
            UpdateContinueButtonVisibilityAsync(
                this.GetCancellationTokenOnDestroy()).Forget();
        }

        // ── Continue button visibility ─────────────────────────────────────────

        /// <summary>
        /// Lists saves for the current Steam user and shows or hides the
        /// Continue button depending on whether at least one save exists.
        /// </summary>
        private async UniTaskVoid UpdateContinueButtonVisibilityAsync(
            CancellationToken ct)
        {
            try
            {
                ulong steamId = await steamIdProvider.GetSteamIdAsync(ct);
                var saves = await saveBackend.ListSavesAsync(steamId, ct);

                // The DB may have been refused for a version reason (newer-client save,
                // or a migration that failed and was rolled back + preserved). The engine
                // left the file untouched; surface a notice and hide Continue so the user
                // is not stuck on a save this build can't open.
                if (saveBackend.IsOpenedDbUnreadableForVersion)
                {
                    SetSteamContinueVisible(false);
                    await ShowVersionUnreadablePopupAsync(null);
                    return;
                }

                SetSteamContinueVisible(saves.Count > 0);
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                Debug.LogException(e);
                SetSteamContinueVisible(false);
            }
        }

        // ── Steam button entry shims (async void → async UniTask impl) ─────────

        // async void is the entry point because Button.clicked delegates are
        // void. Each shim immediately delegates to an async UniTask impl so
        // the testable logic is awaitable.

        private async void OnSteamContinueClickedAsync()
        {
            await OnSteamContinueAsyncImpl(this.GetCancellationTokenOnDestroy());
        }

        private async void OnSteamNewClickedAsync()
        {
            await OnSteamNewAsyncImpl(this.GetCancellationTokenOnDestroy());
        }

        // OnSteamLoadClicked is async void because it awaits the popup.
        private async void OnSteamLoadClicked()
        {
            CancellationToken ct = this.GetCancellationTokenOnDestroy();
            await saveListPopupFactory.Open(
                SaveListMode.LoadGame,
                onLoadSelected: async saveId =>
                {
                    // Show the loading state as soon as the user picks a save and
                    // the popup closes — the LoadSaveAsync cold-open below runs
                    // before LoginAsync sets IsLoading.
                    ShowLoginLoading(true);
                    var loadResult = await saveBackend.LoadSaveAsync(saveId, ct);
                    if (!loadResult.IsSuccess)
                    {
                        Debug.LogWarning(
                            $"[LoginView] LoadSaveAsync failed: {loadResult.Error}");
                        ShowLoginLoading(false);
                        if (IsVersionUnreadable(loadResult.Error))
                        {
                            await ShowVersionUnreadablePopupAsync(loadResult.Error);
                        }
                        return;
                    }
                    // On success the scene unloads, so no explicit hide is needed.
                    await viewModel.LoginAsync(BuildMode.Steam, ct);
                },
                // Refresh Continue visibility when the popup closes — deleting all
                // saves inside the popup must hide Continue. Close-driven because
                // Open returns at open-time (instant open), so a post-await refresh
                // would run before any delete happens.
                onClosed: () => UpdateContinueButtonVisibilityAsync(ct).Forget(),
                ct: ct);
        }

        // ── Async impl methods (awaitable, testable) ──────────────────────────

        /// <summary>
        /// Loads the most-recently-played save (saves[0] is ordered by
        /// <c>last_played_at DESC</c>) and proceeds to login.
        /// </summary>
        internal async UniTask OnSteamContinueAsyncImpl(CancellationToken ct)
        {
            // Show the loading state at the START of the flow — the cold-open
            // (GetSteamId + ListSaves + LoadSave) below runs before LoginAsync
            // sets IsLoading, so this is the earliest point the user can see it.
            ShowLoginLoading(true);
            try
            {
                ulong steamId = await steamIdProvider.GetSteamIdAsync(ct);
                var saves = await saveBackend.ListSavesAsync(steamId, ct);
                if (saves.Count == 0)
                {
                    // No saves exist — hide Continue so the user can't re-click,
                    // and restore the menu so they aren't stuck on the spinner.
                    SetSteamContinueVisible(false);
                    ShowLoginLoading(false);
                    return;
                }

                var loadResult = await saveBackend.LoadSaveAsync(saves[0].SaveId, ct);
                if (!loadResult.IsSuccess)
                {
                    Debug.LogWarning(
                        $"[LoginView] Continue: LoadSaveAsync failed: {loadResult.Error}");
                    ShowLoginLoading(false);
                    if (IsVersionUnreadable(loadResult.Error))
                    {
                        await ShowVersionUnreadablePopupAsync(loadResult.Error);
                    }
                    return;
                }

                // On success the scene unloads, so no explicit hide is needed.
                await viewModel.LoginAsync(BuildMode.Steam, ct);
            }
            catch (OperationCanceledException)
            {
                ShowLoginLoading(false);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                ShowLoginLoading(false);
            }
        }

        /// <summary>
        /// Creates a new save and proceeds to login. If the 100-save cap is
        /// reached, opens Manage Saves so the user can free a slot first.
        /// </summary>
        internal async UniTask OnSteamNewAsyncImpl(CancellationToken ct)
        {
            // Show the loading state at the START of the flow (same rationale as
            // OnSteamContinueAsyncImpl — the cold-open precedes IsLoading).
            ShowLoginLoading(true);
            try
            {
                ulong steamId = await steamIdProvider.GetSteamIdAsync(ct);
                var result = await saveBackend.CreateNewSaveAsync(steamId, ct);

                if (result.Error == NewSaveError.SaveLimitReached)
                {
                    // Open Manage Saves so the user can delete a save and free
                    // a slot. After closing the popup, return without logging in
                    // — the user must click New Game again. onClosed refreshes the
                    // Continue button visibility once the popup is dismissed (a
                    // delete here changes the save count). Restore the menu first
                    // so it is visible behind / after the Manage Saves popup.
                    ShowLoginLoading(false);
                    await saveListPopupFactory.Open(
                        SaveListMode.ManageSaves,
                        onClosed: () =>
                            UpdateContinueButtonVisibilityAsync(ct).Forget(),
                        ct: ct);
                    return;
                }

                if (!result.IsSuccess)
                {
                    Debug.LogWarning(
                        $"[LoginView] CreateNewSaveAsync failed: {result.Error}");
                    ShowLoginLoading(false);
                    return;
                }

                // On success the scene unloads, so no explicit hide is needed.
                await viewModel.LoginAsync(BuildMode.Steam, ct);
            }
            catch (OperationCanceledException)
            {
                ShowLoginLoading(false);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                ShowLoginLoading(false);
            }
        }

        // ── Version-refusal notice ─────────────────────────────────────────────

        // True for the version-refusal errors the engine returns when it leaves the
        // per-user DB untouched: a save written by a NEWER client, or a migration that
        // failed / produced an invalid schema and was rolled back + preserved.
        private static bool IsVersionUnreadable(LoadSaveError? error)
        {
            return error == LoadSaveError.SaveFromNewerVersion
                || error == LoadSaveError.MigrationProducedInvalidSchema;
        }

        // Shows a single-button acknowledge popup when the save DB cannot be used for a
        // version reason. The engine has already refused safely and left the file +
        // .bak untouched; this only informs the player to update/repair. Reuses the
        // shared ConfirmPopupView via SaveListPopupFactory (per UI_RULE.md — no bespoke
        // popup). A null error (the ListSaves path, which cannot carry a specific code)
        // uses a generic message covering both refusal causes without over-claiming.
        private UniTask ShowVersionUnreadablePopupAsync(LoadSaveError? error)
        {
            string title;
            string message;
            if (error == LoadSaveError.MigrationProducedInvalidSchema)
            {
                title = "Save Needs Repair";
                message =
                    "This save could not be upgraded. Please update the game to the latest version.";
            }
            else if (error == LoadSaveError.SaveFromNewerVersion)
            {
                title = "Update Required";
                message =
                    "This save was made by a newer version of the game. Please update.";
            }
            else
            {
                title = "Update Required";
                message =
                    "This save can't be opened by this version of the game. Please update.";
            }
            return saveListPopupFactory.ShowAcknowledge(title, message);
        }

        // ── CLI test helpers ───────────────────────────────────────────────────
        // All gated #if UNITY_EDITOR so they are stripped from player builds.
        // Signatures match the plan's Phase 5 acceptance criteria exactly.

#if UNITY_EDITOR
        /// <summary>
        /// Applies Steam build mode then runs the New Game flow end-to-end.
        /// Used by the orchestrator via <c>unity-cli exec</c> (SMOKE-2).
        /// </summary>
        public async UniTask SteamNewGameForCliTest()
        {
            ApplyBuildMode(BuildMode.Steam);
            await OnSteamNewAsyncImpl(this.GetCancellationTokenOnDestroy());
        }

        /// <summary>
        /// Applies Steam build mode then runs the Continue (load-most-recent)
        /// flow end-to-end. Used for SMOKE-3.
        /// </summary>
        public async UniTask SteamContinueForCliTest()
        {
            ApplyBuildMode(BuildMode.Steam);
            await OnSteamContinueAsyncImpl(this.GetCancellationTokenOnDestroy());
        }

        /// <summary>
        /// Applies Steam build mode then directly loads the specified save and
        /// calls LoginAsync. Used for SMOKE-3 Load Game path.
        /// </summary>
        public async UniTask SteamLoadGameForCliTest(SaveId targetSave)
        {
            ApplyBuildMode(BuildMode.Steam);
            CancellationToken ct = this.GetCancellationTokenOnDestroy();
            var loadResult = await saveBackend.LoadSaveAsync(targetSave, ct);
            if (loadResult.IsSuccess)
            {
                await viewModel.LoginAsync(BuildMode.Steam, ct);
            }
        }
#endif
    }
}
#endif
