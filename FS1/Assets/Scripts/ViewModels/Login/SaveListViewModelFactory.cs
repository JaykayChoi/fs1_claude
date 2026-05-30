#if FS1_INCLUDE_LOCALBACKEND
using FS1.LocalBackend;
using FS1.Network.Backends;
using FS1.Views.Login;

namespace FS1.ViewModels.Login
{
    /// <summary>
    /// Creates a fresh <see cref="SaveListViewModel"/> per popup open.
    /// Registered as a VContainer singleton; its <see cref="Create"/> factory
    /// method is called by <see cref="Factories.SaveListPopupFactory"/> each time
    /// the popup is opened so the list is always freshly fetched from the backend.
    /// </summary>
    public sealed class SaveListViewModelFactory
    {
        private readonly ISaveBackend saveBackend;
        private readonly ISteamIdProvider steamIdProvider;

        public SaveListViewModelFactory(ISaveBackend saveBackend, ISteamIdProvider steamIdProvider)
        {
            this.saveBackend = saveBackend;
            this.steamIdProvider = steamIdProvider;
        }

        /// <summary>
        /// Creates an uninitialised <see cref="SaveListViewModel"/> for the given
        /// mode. The caller must await
        /// <see cref="SaveListViewModel.InitializeAsync"/> before opening the
        /// popup so the save list is ready to display.
        /// </summary>
        public SaveListViewModel Create(SaveListMode mode)
        {
            return new SaveListViewModel(saveBackend, steamIdProvider);
        }
    }
}
#endif
