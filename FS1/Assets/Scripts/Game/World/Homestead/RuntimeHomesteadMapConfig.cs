using FS1.Core.Config;
using FS1.Models;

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

        public RuntimeHomesteadMapConfig(HomesteadConfig mapFields, IAccountStore accountStore)
        {
            this.mapFields = mapFields;
            this.accountStore = accountStore;
        }

        public int MapSideLengthInTiles => mapFields.MapSideLengthInTiles;
        public int SeaBandWidth => mapFields.SeaBandWidth;
        public int SandSeaBandWidth => mapFields.SandSeaBandWidth;
        public int SandBandWidth => mapFields.SandBandWidth;
        public int GrassSandBandWidth => mapFields.GrassSandBandWidth;

        // The ONLY field re-sourced from the store; everything above is static map geometry.
        public int ExpansionCount => accountStore.HomesteadExpansionCount;
    }
}
