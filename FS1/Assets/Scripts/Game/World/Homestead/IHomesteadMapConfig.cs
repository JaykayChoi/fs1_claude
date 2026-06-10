namespace FS1.Game.World.Homestead
{
    // Narrow read-only view of HomesteadConfig consumed by Homestead tile-map /
    // owned-area code. Consumers (OwnedAreaService, HomesteadFenceBinder,
    // SettlementRuleBasedTileMapBuilder, HomesteadCloudOverlayController's
    // editor bake) inject this instead of the concrete HomesteadConfig so they
    // cannot read unrelated subsystems' fields.
    //
    // See GameConfig.cs for the global "no public fields, only narrow
    // interfaces" rule that motivates this split.
    //
    // ExpansionCount is intentionally exposed read-only. The current value is
    // an Inspector-edited dev toggle ("temporary; will move to server data"
    // per HomesteadConfig.cs); when the server-driven path lands, this property
    // will be backed by AccountStore instead and the HomesteadConfig field
    // deleted — consumers reading IHomesteadMapConfig.ExpansionCount will not
    // need to change.
    public interface IHomesteadMapConfig
    {
        int MapSideLengthInTiles { get; }
        int SeaBandWidth { get; }
        int SandSeaBandWidth { get; }
        int SandBandWidth { get; }
        int GrassSandBandWidth { get; }
        int ExpansionCount { get; }
    }
}
