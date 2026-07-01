using FS1.Backend;
using FS1.Cms;
using FS1.Models;

namespace FS1.ViewModels.Homestead
{
    /// <summary>
    /// Builds a fresh <see cref="GoverPopupViewModel"/> per popup open. View construction stays
    /// out of VContainer — the factory injects the shared provider / backend / stores once, and
    /// the popup view requests a new VM whenever it opens or the locale changes.
    /// </summary>
    public sealed class GoverPopupViewModelFactory
    {
        private readonly ICmsProvider cms;
        private readonly IUserBackend userBackend;
        private readonly IItemStore itemStore;
        private readonly IAccountStore accountStore;

        public GoverPopupViewModelFactory(
            ICmsProvider cms,
            IUserBackend userBackend,
            IItemStore itemStore,
            IAccountStore accountStore)
        {
            this.cms = cms;
            this.userBackend = userBackend;
            this.itemStore = itemStore;
            this.accountStore = accountStore;
        }

        public GoverPopupViewModel Create()
        {
            var vm = new GoverPopupViewModel();
            vm.Initialize(cms, userBackend, itemStore, accountStore);
            return vm;
        }
    }
}
