using System;
using FS1.Models;
using FS1.Models.Application;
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
        // Read-only friend-visit state (project-scoped). While visiting, this binder must NOT react
        // to the visitor's own expansion changes — see OnExpansionCountChanged.
        private readonly IReadOnlyFriendVisitState friendVisitState;

        public HomesteadOwnedAreaBinder(
            IAccountStore accountStore,
            IOwnedAreaService ownedArea,
            IReadOnlyFriendVisitState friendVisitState)
        {
            this.accountStore = accountStore;
            this.ownedArea = ownedArea;
            this.friendVisitState = friendVisitState;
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
            // VISITOR READ-ONLY: while visiting a friend's homestead the owned area is sized from
            // the FRIEND's expansion count (RuntimeHomesteadMapConfig branches on IsVisiting), so a
            // change to the visitor's OWN AccountStore expansion must not re-centre the visited map.
            // Ignore it — the own expansion resumes driving the map after go-home rebuilds the scene.
            if (friendVisitState != null && friendVisitState.IsVisiting)
            {
                return;
            }

            // The count is already updated on AccountStore (the event is raised after the field is
            // set), so Refresh() re-reads it via the composite IHomesteadMapConfig and re-centres
            // the bounds for the new area.
            ownedArea.Refresh();
        }
    }
}
