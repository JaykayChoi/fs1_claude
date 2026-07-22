using FS1.Core.Config;
using FS1.Models;
using FS1.Models.Application;

namespace FS1.Game.World.Homestead
{
    // DI-constructed composite that satisfies IHomesteadMapConfig from TWO sources:
    //   - the STATIC map-band dimensions delegate to the HomesteadConfig ScriptableObject, and
    //   - ExpansionCount is read LIVE from AccountStore.
    //
    // Why this class exists: HomesteadConfig is a pre-built asset registered via
    // RegisterInstance, so it cannot take an IAccountStore constructor dependency — yet the
    // server-authoritative expansion count now lives in AccountStore (advanced by the
    // L2C.ExpandTile event). Rather than orphan IHomesteadMapConfig.ExpansionCount by injecting
    // the store directly into OwnedAreaService, this composite keeps the count ON the interface:
    // consumers (OwnedAreaService, HomesteadFenceBinder) inject IHomesteadMapConfig unchanged and
    // transparently read a value that reflects a mid-session expand without a relog. See the
    // IHomesteadMapConfig.cs:12-17 comment predicting exactly this AccountStore-backed move.
    public sealed class RuntimeHomesteadMapConfig : IHomesteadMapConfig
    {
        // The map-band values are explicit interface implementations on the SO, so they are read
        // through the IHomesteadMapConfig upcast (HomesteadConfig : IHomesteadMapConfig).
        private readonly IHomesteadMapConfig mapFields;
        private readonly IAccountStore accountStore;
        // Read-only friend-visit state (project-scoped). When visiting, the owned-area/map size is
        // sourced from the friend's expansion count in the visit payload instead of the visitor's
        // own AccountStore — see ExpansionCount.
        private readonly IReadOnlyFriendVisitState friendVisitState;

        public RuntimeHomesteadMapConfig(
            HomesteadConfig mapFields,
            IAccountStore accountStore,
            IReadOnlyFriendVisitState friendVisitState)
        {
            this.mapFields = mapFields;
            this.accountStore = accountStore;
            this.friendVisitState = friendVisitState;
        }

        public int MapSideLengthInTiles => mapFields.MapSideLengthInTiles;
        public int SeaBandWidth => mapFields.SeaBandWidth;
        public int SandSeaBandWidth => mapFields.SandSeaBandWidth;
        public int SandBandWidth => mapFields.SandBandWidth;
        public int GrassSandBandWidth => mapFields.GrassSandBandWidth;

        // The ONLY field re-sourced at runtime; everything above is static map geometry.
        // READ-ONLY VISITOR INVARIANT: while visiting a friend's homestead the owned-area/map size
        // must reflect the OWNER, so the expansion count comes from the friend's visit payload —
        // never the visitor's own AccountStore (reading own state to size the friend's map would be
        // both wrong and a forbidden own-state coupling). Outside a visit this is the live own count
        // advanced by L2C.ExpandTile.
        public int ExpansionCount =>
            friendVisitState != null && friendVisitState.IsVisiting
                ? friendVisitState.Current.HomesteadExpansionCount
                : accountStore.HomesteadExpansionCount;
    }
}
