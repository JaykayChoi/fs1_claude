using System;
using FS1.Models;
using VContainer.Unity;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// Scene binder that advances the homestead owned area after a successful 공관 tile expand,
    /// without a relog. It subscribes to <see cref="IAccountStore.HomesteadExpansionCountChanged"/>
    /// (raised when the L2C.ExpandTile response updates the count) and calls
    /// <see cref="IOwnedAreaService.Refresh"/>, which recomputes the bounds and fires
    /// BoundsChanged — closing the lazy-recompute gap the Refresh() TODO warns about (nothing else
    /// calls it). Downstream subscribers such as HomesteadFenceBinder react to BoundsChanged and
    /// re-place the fence / passability for the new area.
    ///
    /// Pure C# entry point (not a MonoBehaviour) registered scene-scoped via RegisterEntryPoint in
    /// HomesteadLifetimeScope — it wires a Store event to a scene service and needs no scene
    /// GameObject, mirroring HomesteadArrivalCommitter's lifecycle (subscribe in Initialize,
    /// unsubscribe in Dispose). Scene-scoped so it lives exactly as long as OwnedAreaService.
    /// </summary>
    public sealed class HomesteadOwnedAreaBinder : IInitializable, IDisposable
    {
        private readonly IAccountStore accountStore;
        private readonly IOwnedAreaService ownedArea;

        public HomesteadOwnedAreaBinder(IAccountStore accountStore, IOwnedAreaService ownedArea)
        {
            this.accountStore = accountStore;
            this.ownedArea = ownedArea;
        }

        // DI_GUIDE Rule 3/4: event subscription is a side effect, so it lives here (Initialize runs
        // right after the scope builds), not in the constructor.
        public void Initialize()
        {
            accountStore.HomesteadExpansionCountChanged += OnExpansionCountChanged;
        }

        public void Dispose()
        {
            accountStore.HomesteadExpansionCountChanged -= OnExpansionCountChanged;
        }

        private void OnExpansionCountChanged()
        {
            // The count is already updated on AccountStore (the event is raised after the field is
            // set), so Refresh() re-reads it via the composite IHomesteadMapConfig and re-centres
            // the bounds for the new area.
            ownedArea.Refresh();
        }
    }
}
