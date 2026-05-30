#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Backend.Local;
using FS1.Backend;
using FS1.Views.Login;
using UnityEngine;
using FS1.Backend.Dto;
using FS1.Steam;

namespace FS1.ViewModels.Login
{
    /// <summary>
    /// Presentation state for <see cref="SaveListView"/>. Created fresh per open
    /// via <see cref="SaveListViewModelFactory"/>; NOT a VContainer singleton.
    /// </summary>
    /// <remarks>
    /// Owns the <see cref="ISaveBackend.ListSavesAsync"/> call made at open time
    /// and exposes the resulting list to the view. Action callbacks are set by
    /// <see cref="Factories.SaveListPopupFactory"/> before the popup opens so the
    /// caller can react to Load/Delete selections without the view knowing about
    /// the login flow.
    /// </remarks>
    public sealed class SaveListViewModel : IDisposable
    {
        private readonly ISaveBackend saveBackend;
        private readonly ISteamIdProvider steamIdProvider;

        /// <summary>Current display mode (LoadGame or ManageSaves).</summary>
        public SaveListMode Mode { get; private set; }

        /// <summary>
        /// Saves loaded when the popup opened, ordered by last-played descending
        /// (the backend guarantees this ordering).
        /// </summary>
        public IReadOnlyList<SaveFileInfo> Items { get; private set; }
            = new List<SaveFileInfo>();

        /// <summary>
        /// Set by the factory before <see cref="SaveListView.Bind"/> is called.
        /// Invoked by the view when the user clicks Load on a save row.
        /// </summary>
        public Action<SaveId> OnLoadClicked { get; set; }

        /// <summary>
        /// Set by the factory before <see cref="SaveListView.Bind"/> is called.
        /// Invoked by the view when the user confirms deletion of a save row.
        /// </summary>
        public Action<SaveId> OnDeleteClicked { get; set; }

        public SaveListViewModel(ISaveBackend saveBackend, ISteamIdProvider steamIdProvider)
        {
            this.saveBackend = saveBackend;
            this.steamIdProvider = steamIdProvider;
        }

        /// <summary>
        /// Initialises the ViewModel for a given mode. Must be awaited before the
        /// view is opened so <see cref="Items"/> is populated.
        /// </summary>
        public async UniTask InitializeAsync(SaveListMode mode, CancellationToken ct)
        {
            Mode = mode;
            try
            {
                ulong steamId = await steamIdProvider.GetSteamIdAsync(ct);
                Items = await saveBackend.ListSavesAsync(steamId, ct);
            }
            catch (OperationCanceledException)
            {
                // Caller cancelled — Items stays empty; view won't open.
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Items = new List<SaveFileInfo>();
            }
        }

        /// <summary>
        /// Deletes the save with the given id and refreshes <see cref="Items"/>.
        /// Called by the view after confirmation.
        /// </summary>
        public async UniTask DeleteAsync(SaveId saveId, CancellationToken ct)
        {
            try
            {
                await saveBackend.DeleteSaveAsync(saveId, ct);
                // Refresh the list so the view reflects the deletion immediately.
                ulong steamId = await steamIdProvider.GetSteamIdAsync(ct);
                Items = await saveBackend.ListSavesAsync(steamId, ct);
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        public void Dispose()
        {
            OnLoadClicked = null;
            OnDeleteClicked = null;
        }
    }
}
#endif
