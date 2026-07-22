using FS1.Network.L2C;

namespace FS1.Models.Application
{
    /// <summary>
    /// Read-only view of the "친구 마을 방문" (friend homestead visit) state. It is seeded by
    /// GameSceneService before a gated full-reload of HomesteadScene and read at scene-build time by
    /// the visitor-aware systems: FacilitySpawner sources the friend's Facilities, OwnedAreaService
    /// sizes the map from HomesteadExpansionCount, HomesteadLifetimeScope suppresses own-player
    /// systems, and the HUD shows the single go-home medal.
    ///
    /// Not reactive: IsVisiting only changes across a scene reload, and every consumer reads it fresh
    /// when the fresh scene is built — there is nothing to observe mid-scene.
    /// </summary>
    public interface IReadOnlyFriendVisitState
    {
        bool IsVisiting { get; }

        // The active visit payload — the owner summary, the read-only Facilities placement, and the
        // owner's HomesteadExpansionCount (owned-area/map size). Null while not visiting.
        FriendVisit Current { get; }
    }

    /// <summary>
    /// Writable friend-visit state. Mutated ONLY by GameSceneService, the friend-visit navigation
    /// owner: SetVisiting before an enter/re-visit reload, Clear before the go-home reload.
    /// </summary>
    public interface IFriendVisitState : IReadOnlyFriendVisitState
    {
        void SetVisiting(FriendVisit payload);
        void Clear();
    }

    public sealed class FriendVisitState : IFriendVisitState
    {
        public bool IsVisiting { get; private set; }

        public FriendVisit Current { get; private set; }

        public void SetVisiting(FriendVisit payload)
        {
            Current = payload;
            IsVisiting = payload != null;
        }

        public void Clear()
        {
            Current = null;
            IsVisiting = false;
        }
    }
}
