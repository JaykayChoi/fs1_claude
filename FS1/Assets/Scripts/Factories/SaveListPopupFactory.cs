#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.ViewModels.Login;
using FS1.Views.Login;
using VContainer;
using VContainer.Unity;
using UnityEngine;
using FS1.Backend.Dto;

namespace FS1.Factories
{
    /// <summary>
    /// Dedicated factory for <see cref="SaveListView"/> (not generic
    /// <see cref="PopupFactory{TView}"/> because <see cref="Open"/> requires a
    /// <see cref="SaveListMode"/> argument — per UI_RULE.md §Popup Factory).
    /// </summary>
    /// <remarks>
    /// Registered as VContainer singleton. Lazily instantiates the
    /// <see cref="SaveListView"/> and <see cref="ConfirmPopupView"/>
    /// prefabs on first open via <see cref="IObjectResolver.Instantiate"/> so
    /// VContainer injects all dependencies (including <c>PopupManager</c>
    /// through <c>PopupViewBase.InjectPopupManager</c>). Both instances are
    /// marked <c>DontDestroyOnLoad</c> so they survive scene transitions.
    /// </remarks>
    public sealed class SaveListPopupFactory
    {
        private readonly IObjectResolver resolver;
        private readonly SaveListView saveListPrefab;
        private readonly ConfirmPopupView confirmDeletePrefab;
        private readonly SaveListViewModelFactory viewModelFactory;

        private SaveListView cachedView;
        private ConfirmPopupView cachedConfirmDelete;

        public SaveListPopupFactory(
            IObjectResolver resolver,
            SaveListView saveListPrefab,
            ConfirmPopupView confirmDeletePrefab,
            SaveListViewModelFactory viewModelFactory)
        {
            this.resolver = resolver;
            this.saveListPrefab = saveListPrefab;
            this.confirmDeletePrefab = confirmDeletePrefab;
            this.viewModelFactory = viewModelFactory;
        }

        /// <summary>
        /// Opens the save list in the given <paramref name="mode"/>.
        /// </summary>
        /// <param name="mode">
        /// <see cref="SaveListMode.LoadGame"/> to let the player load a save;
        /// <see cref="SaveListMode.ManageSaves"/> to let them delete saves when
        /// the 100-save cap is reached.
        /// </param>
        /// <param name="onLoadSelected">
        /// Optional callback invoked with the <see cref="SaveId"/> the player
        /// chose to load. If null, only the view's built-in <c>RequestClose</c>
        /// runs after load selection. Wired by <c>LoginView.Steam.cs</c> so it
        /// can call <c>LoadSaveAsync</c> then <c>LoginAsync</c> after the popup
        /// closes.
        /// </param>
        /// <param name="onClosed">
        /// Optional callback invoked when the popup closes (load, delete-all,
        /// multiple deletes, or backdrop dismiss). Wired by <c>LoginView.Steam.cs</c>
        /// to refresh the Continue button visibility — because this method now
        /// returns at open-time (instant open, async populate), the caller cannot
        /// await the popup's close, so it hooks this instead. Set fresh on every
        /// open so the cached View notifies the current caller.
        /// </param>
        /// <param name="ct">
        /// CancellationToken forwarded to the ViewModel initialisation call.
        /// Pass <c>this.GetCancellationTokenOnDestroy()</c> from the caller.
        /// </param>
        /// <remarks>
        /// This method returns as soon as the popup is shown — the encrypted-DB
        /// cold open (slow) runs AFTER <c>OpenPopup</c>, so the panel appears
        /// instantly (empty/loading) and the list fills in when the load completes.
        /// Awaiting this call therefore resolves at open-time, not close-time.
        /// </remarks>
        public async UniTask Open(
            SaveListMode mode,
            Action<SaveId> onLoadSelected = null,
            Action onClosed = null,
            CancellationToken ct = default)
        {
            EnsureInstances();

            // Create a fresh ViewModel (not yet populated — InitializeAsync runs
            // after the popup is shown so the slow encrypted-DB cold open does not
            // delay the panel appearing).
            SaveListViewModel vm = viewModelFactory.Create(mode);
            vm.OnLoadClicked = onLoadSelected;

            // Bind and open IMMEDIATELY so the panel paints at once (empty list,
            // both footer buttons disabled). Bind disposes any previous ViewModel.
            cachedView.Bind(vm);
            cachedView.SetOnClosed(onClosed);
            cachedView.OpenPopup();

            // Capture the open's cancellation token AFTER OpenPopup — the View
            // creates openCts inside OnPopupOpened, so OpenToken is only valid
            // once the popup is open. A re-open cancels this token, which guards
            // the post-load refresh below against firing on a stale open.
            CancellationToken openToken = cachedView.OpenToken;

            // Now load the (possibly slow) save list, then repaint.
            await vm.InitializeAsync(mode, ct);

            // Guard: if the user closed (and possibly reopened) the popup while
            // the load was in flight, openToken is cancelled — skip the refresh so
            // we do not repaint a closed popup or clobber a newer open's list.
            if (!openToken.IsCancellationRequested)
            {
                cachedView.RefreshList();
            }
        }

        /// <summary>
        /// Shows a single-button acknowledge dialog (reusing the shared
        /// <see cref="ConfirmPopupView"/>) for a notice the player can only dismiss —
        /// e.g. a save refused because it was written by a newer client, or a migration
        /// that could not complete and was rolled back. Awaits until dismissed. Reuses
        /// the same cached confirm instance the delete flow uses (per UI_RULE.md — do
        /// not author a bespoke popup).
        /// </summary>
        public async UniTask ShowAcknowledge(string title, string message)
        {
            EnsureInstances();
            await cachedConfirmDelete.OpenAcknowledgeAsync(title, message);
        }

        // ── Private helpers ────────────────────────────────────────────────────

        private void EnsureInstances()
        {
            if (cachedView == null)
            {
                // resolver.Instantiate triggers VContainer injection on all
                // [Inject] methods on the instantiated prefab, including
                // PopupViewBase.InjectPopupManager.
                cachedView = resolver.Instantiate(saveListPrefab);
                UnityEngine.Object.DontDestroyOnLoad(cachedView.gameObject);

                // Instantiate the shared confirm sub-popup the same way so its
                // PopupManager dep is injected. Hand it to SaveListView via the
                // dedicated setter (not a constructor dep — the View is a
                // MonoBehaviour and receives deps through [Inject] methods only).
                cachedConfirmDelete = resolver.Instantiate(confirmDeletePrefab);
                UnityEngine.Object.DontDestroyOnLoad(cachedConfirmDelete.gameObject);

                // The confirm popup is eagerly instantiated here but only opened
                // later (on a Delete click). Its UXML root defaults to visible, so
                // without this it would render its empty card on top of the screen
                // and become apparent the moment SaveListView closes. Hide it now;
                // OpenPopupAsync flips it back to visible when actually needed.
                cachedConfirmDelete.HideUntilOpened();

                cachedView.SetConfirmDeletePopup(cachedConfirmDelete);
            }
        }
    }
}
#endif
